using System.Security.Cryptography;
using System.Text;
using RaceForge.Studio.Models;

namespace RaceForge.Studio.Services;

/// <summary>
/// Clients that keep their files in MPQ archives (3.3.5a, Ascension, CoA and other private-server clients) instead of
/// CASC. The archives in Data and its subfolders are opened in the client's order, patches over base archives, and a
/// file is read from the newest archive that holds it. The model names come from each archive's own (listfile) and,
/// when the community listfile is there, from probing its names; the result is saved as this client's own listfile,
/// so the next open is quick.
/// </summary>
public sealed partial class CascLocalService
{
    private List<WowMpq>? _mpq;
    private List<CascFileEntry> _mpqModels = [];
    private string _mpqCache = "";

    /// <summary>True while an MPQ client is open (not a retail CASC install).</summary>
    public bool IsMpqClient
    {
        get
        {
            lock (_gate)
                return _mpq is not null;
        }
    }

    /// <summary>The models found in the open MPQ client.</summary>
    public IReadOnlyList<CascFileEntry> MpqModels
    {
        get
        {
            lock (_gate)
                return _mpqModels;
        }
    }

    /// <summary>A client folder whose Data folder holds .MPQ archives.</summary>
    public static bool HasMpqData(string? installPath) =>
        !string.IsNullOrWhiteSpace(installPath) && Directory.Exists(Path.Combine(installPath, "Data"))
        && Directory.EnumerateFiles(Path.Combine(installPath, "Data"), "*.mpq").Any(IsMpqFile);

    private static bool IsMpqFile(string path) => Path.GetExtension(path).Equals(".mpq", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The archives in load order, lowest priority first: base archives (common, expansion, lichking, the locale and
    /// speech ones), then every other archive (patches and custom ones), each group Data first, then its subfolders,
    /// by name. Later archives override earlier ones, as patch-3 overrides patch-2 in the client.
    /// </summary>
    public static List<string> ArchiveOrder(string installPath)
    {
        var data = Path.Combine(installPath, "Data");
        var files = Directory.EnumerateFiles(data).Where(IsMpqFile).Select(file => (File: file, Sub: 0))
            .Concat(Directory.EnumerateDirectories(data).SelectMany(dir => Directory.EnumerateFiles(dir).Where(IsMpqFile).Select(file => (File: file, Sub: 1))));
        return files
            .OrderBy(item => IsBaseArchive(Path.GetFileNameWithoutExtension(item.File)) ? 0 : 1)
            .ThenBy(item => item.Sub)
            .ThenBy(item => Path.GetFileNameWithoutExtension(item.File).ToLowerInvariant(), StringComparer.Ordinal)
            .Select(item => item.File)
            .ToList();
    }

    private static bool IsBaseArchive(string name)
    {
        var lower = name.ToLowerInvariant();
        return lower is "common" or "common-2" or "expansion" or "lichking"
            || lower.StartsWith("locale-") || lower.StartsWith("speech-") || lower.StartsWith("expansion-")
            || lower.StartsWith("lichking-") || lower.StartsWith("base-") || lower.StartsWith("backup-");
    }

    private CascOpenResult OpenMpq(string installPath)
    {
        var order = ArchiveOrder(installPath);
        var archives = new List<WowMpq>();
        var failed = new List<string>();
        foreach (var file in order)
        {
            var archive = WowMpq.Open(file, out var error);
            if (archive is null)
                failed.Add($"{Path.GetFileName(file)} ({error})");
            else
                archives.Add(archive);
        }
        if (archives.Count == 0)
            return new CascOpenResult(false, $"No MPQ archive in {Path.Combine(installPath, "Data")} could be opened. Nothing is listed.", []);

        var names = ClientListfile(installPath, archives, out var listNote);
        var entries = names.Where(ModelCatalog.IsModel).Select(name => new CascFileEntry(name, name)).ToList();
        GameTextures.UseClientNames(names.Where(IsSkinTexture));
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(installPath).ToLowerInvariant())))[..16];
        lock (_gate)
        {
            _mpq = archives;
            _mpqModels = entries;
            _mpqCache = Path.Combine(AppPaths.MpqCache, key);
            foreach (var entry in entries)
                _byName[entry.Name] = entry;
        }
        RootReady?.Invoke();
        var skipped = failed.Count > 0 ? $" {failed.Count} archive(s) could not be read and were skipped: {string.Join(", ", failed.Take(5))}." : "";
        return new CascOpenResult(true, $"Opened {installPath} ({archives.Count} MPQ archives). {entries.Count:N0} models found. {listNote}{skipped}", entries);
    }

    /// <summary>
    /// This client's model names, from its saved listfile when the archives have not changed, else worked out again:
    /// the names in each archive's own (listfile) plus, when the community listfile is there, its .m2 names that an
    /// archive holds. A name counts when the newest archive that mentions it holds it (a patch can delete a file).
    /// </summary>
    private static List<string> ClientListfile(string installPath, List<WowMpq> archives, out string note)
    {
        var stamp = Stamp(archives);
        var community = WoWListfile.Find();
        stamp += community is null ? "|no-community" : $"|{new FileInfo(community).Length}";
        stamp += "|blp"; // listfiles saved before textures were kept are made again
        var saved = ClientListfilePath(installPath);
        if (File.Exists(saved))
        {
            var lines = File.ReadAllLines(saved);
            if (lines.Length > 0 && lines[0] == "# " + stamp)
            {
                note = $"Model names from this client's listfile ({saved}).";
                return lines.Skip(1).Where(line => line.Length > 0 && line[0] != '#').ToList();
            }
        }

        var candidates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var archive in archives)
            foreach (var name in archive.ListFile())
                if (ModelCatalog.IsModel(name) || IsSkinTexture(name))
                    candidates.TryAdd(name.Replace('/', '\\'), name.Replace('/', '\\'));
        var fromArchives = candidates.Count;
        if (community is not null)
        {
            foreach (var model in WoWListfile.Models(community))
            {
                var name = model.Path.Replace('/', '\\');
                candidates.TryAdd(name, name);
            }
        }
        var found = new List<string>();
        foreach (var name in candidates.Values)
        {
            var hashed = new WowMpq.NameHash(name);
            for (var i = archives.Count - 1; i >= 0; i--)
            {
                var presence = archives[i].Find(hashed);
                if (presence == WowMpq.Presence.Absent)
                    continue;
                if (presence == WowMpq.Presence.Present)
                    found.Add(name);
                break;
            }
        }
        found.Sort(StringComparer.OrdinalIgnoreCase);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
            File.WriteAllLines(saved, [$"# {stamp}", $"# Models in {installPath}, made by RaceForge Studio. Delete this file to make it again.", .. found]);
        }
        catch (IOException)
        {
        }
        note = community is null
            ? $"Names came from the archives' own listfiles ({fromArchives:N0} names); this client's listfile was saved as {saved}. Models in archives without a listfile need the community listfile."
            : $"Names came from the archives' own listfiles and the community listfile; this client's listfile was saved as {saved}.";
        return found;
    }

    /// <summary>A .blp in a folder whose textures the game picks by database row: a creature's, a race's or an item's skins.</summary>
    private static bool IsSkinTexture(string name) =>
        name.EndsWith(".blp", StringComparison.OrdinalIgnoreCase)
        && (name.StartsWith("creature", StringComparison.OrdinalIgnoreCase) || name.StartsWith("character", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("item", StringComparison.OrdinalIgnoreCase) || name.StartsWith("spells", StringComparison.OrdinalIgnoreCase));

    /// <summary>Where the listfile made for a client is kept: one file per client folder.</summary>
    public static string ClientListfilePath(string installPath)
    {
        var folder = Path.GetFileName(Path.GetFullPath(installPath).TrimEnd('\\', '/'));
        var safe = string.Concat(folder.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_'));
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(installPath).ToLowerInvariant())))[..8];
        return Path.Combine(AppPaths.Root, "client-listfiles", $"{safe}-{key}.txt");
    }

    /// <summary>Names, sizes and times of the archives: a changed or added patch makes the listfile again.</summary>
    private static string Stamp(List<WowMpq> archives)
    {
        var text = new StringBuilder();
        foreach (var archive in archives)
        {
            var info = new FileInfo(archive.Path);
            text.Append(info.Name).Append(':').Append(info.Length).Append(':').Append(info.LastWriteTimeUtc.Ticks).Append(';');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..24];
    }

    /// <summary>A file of the open MPQ client, read from the newest archive that has it and written to this client's cache.</summary>
    private CascExtractResult ExtractMpq(string name)
    {
        var query = name.Trim().Replace('/', '\\');
        byte[]? bytes;
        string? from;
        try
        {
            (bytes, from) = ReadMpq(query);
        }
        catch (InvalidDataException ex)
        {
            return new CascExtractResult(false, $"{query}: {ex.Message} Nothing was extracted.", null, 0);
        }
        if (bytes is null)
            return new CascExtractResult(false, $"{query} is not in this client's archives. Nothing was extracted.", null, 0);
        var dest = CachePath(query, _mpqCache);
        WriteAtomic(dest, bytes);
        var anims = query.EndsWith(".m2", StringComparison.OrdinalIgnoreCase) ? ExtractAnims(query, dest) : 0;
        var note = anims > 0 ? $" {anims} .anim file(s) were extracted beside it, so its other animations play." : "";
        return new CascExtractResult(true, $"Extracted {query} from {from}. {bytes.LongLength} bytes at {dest}.{note}", dest, bytes.LongLength);
    }

    /// <summary>The file from the newest archive that holds it, or null when a patch deleted it or no archive has it.</summary>
    private (byte[]? Bytes, string? From) ReadMpq(string query)
    {
        var hashed = new WowMpq.NameHash(query);
        for (var i = _mpq!.Count - 1; i >= 0; i--)
        {
            var presence = _mpq[i].Find(hashed);
            if (presence == WowMpq.Presence.DeletedHere)
                break;
            if (presence == WowMpq.Presence.Present)
                return (_mpq[i].Read(query), Path.GetFileName(_mpq[i].Path));
        }
        return (null, null);
    }

    /// <summary>
    /// The .anim files of the model's sequences that are not stored in the M2 (walk, run, attacks on 3.3.5 bodies),
    /// written beside the extracted model so playback finds them. Returns how many were written.
    /// </summary>
    private int ExtractAnims(string query, string dest)
    {
        var folder = Path.GetDirectoryName(query) ?? "";
        var stem = Path.GetFileNameWithoutExtension(query);
        var written = 0;
        foreach (var sequence in Formats.M2Parser.Sequences(dest).Where(sequence => !sequence.KeysInFile))
        {
            var name = Path.Combine(folder, $"{stem}{sequence.Id:D4}-{sequence.VariationIndex:D2}.anim");
            var target = CachePath(name, _mpqCache);
            if (File.Exists(target))
                continue;
            try
            {
                if (ReadMpq(name).Bytes is { } anim)
                {
                    WriteAtomic(target, anim);
                    written++;
                }
            }
            catch (InvalidDataException)
            {
            }
        }
        return written;
    }

    private static void WriteAtomic(string dest, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        var partial = dest + ".partial";
        File.WriteAllBytes(partial, bytes);
        File.Move(partial, dest, overwrite: true);
    }

    private void CloseMpq()
    {
        if (_mpq is null)
            return;
        foreach (var archive in _mpq)
            archive.Dispose();
        _mpq = null;
        _mpqModels = [];
        GameTextures.Forget();
    }
}
