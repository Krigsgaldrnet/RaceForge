using RaceForge.Studio.Formats;
using RaceForge.Studio.Models;
using WiseOwl.Casc;

namespace RaceForge.Studio.Services;

/// <summary>
/// Opens the WoW install path from Settings with WiseOwl.Casc. That library reads local
/// archives only. It does not contact a CDN and it has no TACT key store.
/// </summary>
public sealed partial class CascLocalService : IDisposable
{
    public const string NoPathMessage = "No WoW install path is set. Nothing is listed.";
    public const string NoDataMessage = "This path has no CASC data. Nothing is listed.";

    public static string? ResolveInstall(string? configured)
    {
        if (HasBuildInfo(configured) || HasCascData(configured) || HasMpqData(configured))
            return configured;
        var nestedMpq = ClientInstall.ResolveClientPath(configured);
        if (HasMpqData(nestedMpq))
            return nestedMpq;
        foreach (var candidate in StandardInstalls())
        {
            if (HasBuildInfo(candidate))
                return candidate;
        }
        return null;
    }

    public static bool HasBuildInfo(string? installPath) =>
        !string.IsNullOrWhiteSpace(installPath) && File.Exists(Path.Combine(installPath, ".build.info"));

    /// <summary>
    /// A CASC install laid out as Data\config and Data\data, whether or not .build.info is there. Some launchers
    /// remove that file and write it back when the game starts.
    /// </summary>
    public static bool HasCascData(string? installPath) =>
        !string.IsNullOrWhiteSpace(installPath)
        && Directory.Exists(Path.Combine(installPath, "Data", "config"))
        && Directory.Exists(Path.Combine(installPath, "Data", "data"));

    private static IEnumerable<string> StandardInstalls()
    {
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "World of Warcraft");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "World of Warcraft");
    }

    private readonly object _gate = new();
    private CascStorage? _storage;
    private byte[]? _rootBytes;
    private string? _dataDir;
    private Dictionary<string, CascFileEntry> _byName = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, CascFileEntry> _byId = new(StringComparer.OrdinalIgnoreCase);
    private string? _mirror;

    public string Describe(string? installPath)
    {
        if (string.IsNullOrWhiteSpace(installPath))
            return NoPathMessage;
        if (HasCascData(installPath) && !HasBuildInfo(installPath))
            return CascBuildInfo.Discover(installPath).Count > 0
                ? $"{installPath} has no .build.info, but its Data\\config build configuration can be read instead. Open local CASC uses that."
                : $"{installPath} has CASC data but no .build.info, and no build configuration under Data\\config. Nothing is listed.";
        if (!Directory.Exists(installPath) || !File.Exists(Path.Combine(installPath, ".build.info")))
            return NoDataMessage;
        return $"A .build.info file is in {installPath}. Open local CASC to enumerate files. Nothing is listed until that open finishes.";
    }

    public CascOpenResult Open(string? installPath)
    {
        lock (_gate)
            Close();
        if (string.IsNullOrWhiteSpace(installPath))
            return new CascOpenResult(false, NoPathMessage, []);
        if (!HasBuildInfo(installPath) && HasCascData(installPath))
            return OpenDerived(installPath);
        if (!HasBuildInfo(installPath) && HasMpqData(installPath))
            return OpenMpq(installPath);
        if (!Directory.Exists(installPath) || !File.Exists(Path.Combine(installPath, ".build.info")))
            return new CascOpenResult(false, NoDataMessage, []);

        // The open and the walk over millions of paths take seconds: they run without the lock, so the UI asking
        // CanExtract meanwhile is answered at once (no) instead of freezing until the walk ends.
        CascStorage storage;
        try
        {
            storage = CascStorage.OpenLocal(installPath);
        }
        catch (Exception ex)
        {
            return new CascOpenResult(false, $"This path has no CASC data that could be opened. Nothing is listed. {ex.Message}", []);
        }

        var dataDir = Path.Combine(installPath, "Data", "data");
        if (storage.Config.VfsRoot is null)
        {
            Publish(storage, dataDir, [], []);
            // Classic root (9.x and other clients without a TVFS tree): the root has no path, so it is read from the
            // build config's root key; model names come from the community listfile matched against it.
            var root = RootFromConfig();
            var message = root.Ok
                ? $"Opened {installPath}. Version {storage.Build.Version}. The build config has a classic root of {_rootBytes!.Length:N0} bytes and no TVFS file tree: model names come from the listfile, matched against this root."
                : $"Opened {installPath}. Version {storage.Build.Version}, but its classic root could not be read: {root.Message}";
            return new CascOpenResult(true, message, []);
        }

        List<string> names;
        try
        {
            names = storage.DiagnosticPaths(_ => true).ToList();
        }
        catch (Exception ex)
        {
            Publish(storage, dataDir, [], []);
            return new CascOpenResult(true, $"Opened {installPath}. The TVFS file tree could not be enumerated. Nothing is listed. {ex.Message}", []);
        }

        var files = new List<CascFileEntry>(names.Count);
        var byName = new Dictionary<string, CascFileEntry>(StringComparer.OrdinalIgnoreCase);
        var byId = new Dictionary<string, CascFileEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
        {
            if (string.IsNullOrWhiteSpace(name) || !storage.TryResolvePath(name, out var key))
                continue;
            var entry = new CascFileEntry(name, key.ToString());
            files.Add(entry);
            byName[name] = entry;
            byId[entry.Id] = entry;
        }
        Publish(storage, dataDir, byName, byId);
        return new CascOpenResult(
            true,
            $"Opened {installPath}. Version {storage.Build.Version}. Enumerated {files.Count} TVFS path(s).",
            files);
    }

    private void Publish(CascStorage storage, string dataDir, Dictionary<string, CascFileEntry> byName, Dictionary<string, CascFileEntry> byId, string? mirror = null)
    {
        lock (_gate)
        {
            _storage = storage;
            _dataDir = dataDir;
            _byName = byName;
            _byId = byId;
            _mirror = mirror;
        }
    }

    /// <summary>
    /// Opens an install whose launcher removed .build.info by reading its Data\config build configurations. Each
    /// candidate is opened through a temporary mirror (a junction to the real Data folder and a generated
    /// .build.info); the first whose encoding table and root are in the local archives wins, newest first.
    /// Nothing in the game folder is written.
    /// </summary>
    private CascOpenResult OpenDerived(string installPath)
    {
        var choices = CascBuildInfo.Discover(installPath);
        if (choices.Count == 0)
            return new CascOpenResult(false,
                $"{installPath} has Data\\config and Data\\data but no .build.info, and none of the files under Data\\config is a readable build configuration. Nothing is listed.", []);
        var notes = new List<string>();
        foreach (var choice in choices.Take(8))
        {
            CascStorage? storage = null;
            var mirror = "";
            try
            {
                mirror = CascBuildInfo.CreateMirror(installPath, choice);
                storage = CascStorage.OpenLocal(mirror);
                if (!storage.Contains(storage.Config.EncodingEncodingKey))
                {
                    notes.Add($"{choice.BuildKey} ({choice.Label}): its encoding table is not in the local index");
                    storage.Dispose();
                    CascBuildInfo.RemoveMirror(mirror);
                    continue;
                }
                Publish(storage, Path.Combine(installPath, "Data", "data"), [], [], mirror);
                var root = RootFromConfig();
                if (!root.Ok)
                {
                    notes.Add($"{choice.BuildKey} ({choice.Label}): {root.Message}");
                    lock (_gate)
                        Close();
                    continue;
                }
                return new CascOpenResult(true,
                    $"Opened {installPath} from its build configuration {choice.BuildKey} ({choice.Label}) because .build.info is absent. "
                    + $"The root is {_rootBytes!.Length:N0} bytes. Model names come from the listfile, matched against this root.", []);
            }
            catch (Exception ex)
            {
                storage?.Dispose();
                if (mirror.Length > 0)
                    CascBuildInfo.RemoveMirror(mirror);
                notes.Add($"{choice.BuildKey} ({choice.Label}): {ex.Message}");
            }
        }
        lock (_gate)
            Close();
        return new CascOpenResult(false,
            $"None of the {choices.Count} build configuration(s) in {installPath}\\Data\\config matches the files installed there. Nothing is listed. "
            + string.Join(" ", notes.Take(4)), []);
    }

    /// <summary>
    /// The install's classic root, read from the content key its build configuration names. A client without a TVFS
    /// tree has a root with no path, so it cannot be reached by name; the build config names it directly.
    /// </summary>
    private CascExtractResult RootFromConfig()
    {
        CascExtractResult result;
        lock (_gate)
            result = ReadRootFromConfig();
        if (result.Ok)
            RootReady?.Invoke();
        return result;
    }

    private CascExtractResult ReadRootFromConfig()
    {
        {
            if (_storage is null)
                return new CascExtractResult(false, "Open the install first. Nothing was extracted.", null, 0);
            if (_rootBytes is null)
            {
                var text = _storage.Config.RootContentKey.ToString();
                if (string.IsNullOrWhiteSpace(text) || text.All(ch => ch == '0'))
                    return new CascExtractResult(false, "This build configuration has no root content key. Nothing was extracted.", null, 0);
                if (!ContentKey.TryParse(text, out var content))
                    return new CascExtractResult(false, "The build configuration's root key is not a content key. Nothing was extracted.", null, 0);
                byte[] bytes;
                try
                {
                    if (!_storage.TryGetEncodingKey(content, out var encoding))
                        return new CascExtractResult(false, "The root content key is not in this install's encoding table. Nothing was extracted.", null, 0);
                    if (!_storage.Contains(encoding))
                        return new CascExtractResult(false, "The root file is not in the local archives. Nothing was extracted.", null, 0);
                    bytes = _storage.Read(encoding);
                }
                catch (Exception ex)
                {
                    return new CascExtractResult(false, "The root could not be read. " + ex.Message, null, 0);
                }
                if (bytes.Length < 24 || System.Text.Encoding.ASCII.GetString(bytes, 0, 4) != "TSFM")
                    return new CascExtractResult(false, $"The root key names a {bytes.Length:N0}-byte file that is not a TSFM root. Nothing was extracted.", null, 0);
                _rootBytes = bytes;
            }
            return WriteCache(".root", _rootBytes);
        }
    }

    public (bool Ok, string Message, IReadOnlyList<CascFileEntry> Files) ModelsInRoot(IReadOnlyList<ModelName> models, byte[] root)
    {
        lock (_gate)
        {
            if (_mpq is not null)
                return (_mpqModels.Count > 0, $"{_mpqModels.Count} models are in this client's MPQ archives.", _mpqModels);
            if (_storage is null)
                return (false, "Open the install first. No models were listed.", []);
            _rootBytes = root;
        }
        RootReady?.Invoke();
        // Reading the root is the slow part and touches no shared state, so it runs without the lock.
        var wanted = new HashSet<uint>();
        var paths = new Dictionary<uint, string>();
        foreach (var model in models)
        {
            wanted.Add(model.Id);
            paths.TryAdd(model.Id, model.Path);
        }
        var read = WoWRoot.Read(root, wanted);
        if (!read.Ok && read.ContentKeys.Count == 0)
            return (false, read.Message, []);
        lock (_gate)
        {
            if (_storage is null)
                return (false, "Open the install first. No models were listed.", []);
            var found = new List<CascFileEntry>();
            foreach (var pair in read.ContentKeys)
            {
                WiseOwl.Casc.EncodingKey encoding = default;
                var present = false;
                foreach (var content in pair.Value)
                {
                    if (TryEncoding(content, out encoding) && _storage.Contains(encoding))
                    {
                        present = true;
                        break;
                    }
                }
                if (!present)
                    continue;
                if (!paths.TryGetValue(pair.Key, out var path))
                    continue;
                var entry = new CascFileEntry(path, encoding.ToString());
                found.Add(entry);
                _byName[path] = entry;
                _byId[entry.Id] = entry;
            }
            found.Sort((left, right) => string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase));
            return (found.Count > 0, read.Message + $" {found.Count} models are in the local archives.", found);
        }
    }

    /// <summary>The file data ids among <paramref name="files"/> that the local archives hold. Empty until the root is read.</summary>
    public HashSet<uint> Present(IReadOnlyList<ModelName> files)
    {
        lock (_gate)
        {
            var present = new HashSet<uint>();
            // An MPQ client names its files and has no data ids: its own listing is the answer, so every file counts as present.
            if (_mpq is not null)
            {
                present.Add(0);
                return present;
            }
            if (_storage is null || _rootBytes is null)
                return present;
            var read = WoWRoot.Read(_rootBytes, files.Select(file => file.Id).ToHashSet());
            foreach (var pair in read.ContentKeys)
            {
                foreach (var content in pair.Value)
                {
                    if (TryEncoding(content, out var encoding) && _storage.Contains(encoding))
                    {
                        present.Add(pair.Key);
                        break;
                    }
                }
            }
            return present;
        }
    }

    /// <summary>
    /// The bytes of <paramref name="fileDataId"/> with every encrypted BLTE chunk left as zeros, for tables such as
    /// ItemDisplayInfo whose newest rows are encrypted. WdcTable skips the encrypted sections, so the zeros are never read.
    /// </summary>
    public byte[]? ReadSkippingEncrypted(uint fileDataId)
    {
        lock (_gate)
        {
            if (_mpq is not null || _storage is null || _rootBytes is null || _dataDir is null)
                return null;
            foreach (var content in WoWRoot.ContentKeysFor(_rootBytes, fileDataId) ?? [])
            {
                if (!TryEncoding(content, out var encoding) || !_storage.Contains(encoding))
                    continue;
                try
                {
                    return _storage.Read(encoding);
                }
                catch (CascEncryptedContentException)
                {
                }
                if (!_storage.Index.TryGetLocation(encoding, out var at))
                    return null;
                var archive = Path.Combine(_dataDir, $"data.{at.ArchiveIndex:D3}");
                using var stream = File.OpenRead(archive);
                stream.Position = at.Offset;
                var envelope = new byte[at.Size];
                stream.ReadExactly(envelope);
                return BlteChunks.Decode(envelope.AsSpan(30).ToArray(), TactKeys.Get);
            }
            return null;
        }
    }

    /// <summary>Raised once file data ids can be extracted, which needs both the storage and the root.</summary>
    public event Action? RootReady;

    public bool CanExtract
    {
        get
        {
            lock (_gate)
                return _mpq is not null || (_storage is not null && _rootBytes is not null);
        }
    }

    public void RememberRoot(byte[] root)
    {
        lock (_gate)
            _rootBytes = root;
        RootReady?.Invoke();
    }

    public CascExtractResult ExtractFileData(uint fileDataId, string cacheName)
    {
        lock (_gate)
        {
            // MPQ clients name every file, so the name the caller would cache it under is the file's own name.
            if (_mpq is not null)
                return ExtractMpq(cacheName);
            if (_storage is null || _rootBytes is null)
                return new CascExtractResult(false, "Open the install first. Nothing was extracted.", null, 0);
            var keys = WoWRoot.ContentKeysFor(_rootBytes, fileDataId);
            if (keys is null)
                return new CascExtractResult(false, $"File data id {fileDataId} is not in the root. Nothing was extracted.", null, 0);
            WiseOwl.Casc.EncodingKey encoding = default;
            var present = false;
            foreach (var content in keys)
            {
                if (TryEncoding(content, out encoding) && _storage.Contains(encoding))
                {
                    present = true;
                    break;
                }
            }
            if (!present)
                return new CascExtractResult(false, $"File data id {fileDataId} is not in the local archives. Nothing was extracted.", null, 0);
            var entry = new CascFileEntry(cacheName, encoding.ToString());
            _byName[cacheName] = entry;
            _byId[entry.Id] = entry;
            return Write(entry);
        }
    }

    private bool TryEncoding(byte[] contentKey, out EncodingKey encoding)
    {
        encoding = default;
        if (_storage is null || contentKey.Length != 16)
            return false;
        var content = ContentKey.FromBytes(contentKey);
        return _storage.TryGetEncodingKey(content, out encoding);
    }

    public IReadOnlyList<CascFileEntry> ModelsPresent(IReadOnlyList<string> paths)
    {
        lock (_gate)
        {
            if (_mpq is not null)
                return paths.Where(path => !string.IsNullOrWhiteSpace(path) && _mpq.Any(archive => archive.Find(path.Replace('/', '\\')) == WowMpq.Presence.Present))
                    .Select(path => new CascFileEntry(path, path)).ToList();
            if (_storage is null)
                return [];
            var found = new List<CascFileEntry>();
            foreach (var path in paths)
            {
                if (string.IsNullOrWhiteSpace(path) || !_storage.TryResolvePath(path, out var key))
                    continue;
                var entry = new CascFileEntry(path, key.ToString());
                found.Add(entry);
                _byName[path] = entry;
                _byId[entry.Id] = entry;
            }
            return found;
        }
    }

    public CascExtractResult Extract(string nameOrId)
    {
        lock (_gate)
        {
            if (_mpq is not null)
                return nameOrId.Trim().Length == 0
                    ? new CascExtractResult(false, "Type a file name. Nothing was extracted.", null, 0)
                    : ExtractMpq(nameOrId);
            if (_storage is null)
                return new CascExtractResult(false, "Open the install first. Nothing was extracted.", null, 0);
            var query = nameOrId.Trim();
            if (query.Length == 0)
                return new CascExtractResult(false, "Type a name or id from the enumerated files. Nothing was extracted.", null, 0);
            if (query.Equals(".root", StringComparison.OrdinalIgnoreCase) && !_storage.TryResolvePath(query, out _))
                return RootFromConfig();
            if (_byName.TryGetValue(query, out var byName))
                return Write(byName);
            if (_byId.TryGetValue(query, out var byId))
                return Write(byId);
            if (_storage.TryResolvePath(query, out var resolved))
            {
                var entry = new CascFileEntry(query, resolved.ToString());
                _byName[query] = entry;
                _byId[entry.Id] = entry;
                return Write(entry);
            }
            if (query.All(char.IsAsciiDigit))
                return new CascExtractResult(false, "FileDataIDs are not listed. Nothing was extracted.", null, 0);
            return new CascExtractResult(false, "That name or id is not in the enumerated files. Nothing was extracted.", null, 0);
        }
    }

    public void Dispose()
    {
        lock (_gate)
            Close();
    }

    private CascExtractResult Write(CascFileEntry entry)
    {
        if (_storage is null)
            return new CascExtractResult(false, "Open the install first. Nothing was extracted.", null, 0);
        if (!EncodingKey.TryParse(entry.Id, out var key) || !_storage.Contains(key))
            return new CascExtractResult(false, "That file is not in the local archives. Nothing was downloaded.", null, 0);

        byte[] bytes;
        try
        {
            bytes = _storage.Read(key);
        }
        catch (CascEncryptedContentException ex)
        {
            return new CascExtractResult(false, ex.Message + " Nothing was extracted.", null, 0);
        }
        catch (Exception ex)
        {
            return new CascExtractResult(false, ex.Message + " Nothing was extracted.", null, 0);
        }
        return WriteCache(entry.Name, bytes);
    }

    private static CascExtractResult WriteCache(string name, byte[] bytes)
    {
        var dest = CachePath(name);
        var directory = Path.GetDirectoryName(dest);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var partial = dest + ".partial";
        File.WriteAllBytes(partial, bytes);
        var size = new FileInfo(partial).Length;
        if (size != bytes.LongLength)
        {
            File.Delete(partial);
            return new CascExtractResult(false, $"Extracted size {size} does not match decoded size {bytes.LongLength}. The partial file was deleted.", null, size);
        }
        File.Move(partial, dest, overwrite: true);
        var finalSize = new FileInfo(dest).Length;
        if (finalSize != bytes.LongLength)
            return new CascExtractResult(false, $"The cache file is {finalSize} bytes and the decoded file is {bytes.LongLength}.", dest, finalSize);
        return new CascExtractResult(true, $"Extracted {name}. {finalSize} bytes at {dest}. The file size matches the decoded bytes.", dest, finalSize);
    }

    private void Close()
    {
        CloseMpq();
        _storage?.Dispose();
        _storage = null;
        _rootBytes = null;
        _dataDir = null;
        if (_mirror is not null)
            CascBuildInfo.RemoveMirror(_mirror);
        _mirror = null;
        _byName = new Dictionary<string, CascFileEntry>(StringComparer.OrdinalIgnoreCase);
        _byId = new Dictionary<string, CascFileEntry>(StringComparer.OrdinalIgnoreCase);
    }

    private static string CachePath(string name, string? root = null)
    {
        var parts = name.Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var safe = new List<string>();
        foreach (var part in parts)
        {
            if (part is "." or "..")
                continue;
            var cleaned = string.Join("_", part.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));
            if (cleaned.Length > 0)
                safe.Add(cleaned);
        }
        if (safe.Count == 0)
            safe.Add("file");
        return Path.Combine([root ?? AppPaths.CascCache, .. safe]);
    }
}
