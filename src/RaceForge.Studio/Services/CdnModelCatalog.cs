using System.Text;
using RaceForge.Studio.Models;
using WiseOwl.Casc;
using WiseOwl.Casc.Configuration;
using WiseOwl.Casc.Encoding;
using WiseOwl.Casc.Tvfs;

namespace RaceForge.Studio.Services;

/// <summary>
/// Lists TVFS model paths from a Battle.net CDN build config and downloads one file.
/// Encrypted BLTE is not decrypted.
/// </summary>
public sealed class CdnModelCatalog
{
    private readonly CdnService _cdn;
    private readonly object _gate = new();
    private CdnBuild? _build;
    private TvfsManifest? _manifest;

    public CdnModelCatalog(CdnService cdn) => _cdn = cdn;

    public async Task<(bool Ok, string Message, IReadOnlyList<CascFileEntry> Files)> ListAsync(CdnBuild build)
    {
        var configDownload = await _cdn.LookupAsync(build, build.BuildConfig);
        if (!configDownload.Ok || configDownload.Row is null)
            return (false, configDownload.Message, []);
        BuildConfiguration config;
        try
        {
            config = BuildConfiguration.Parse(File.ReadAllLines(configDownload.Row.CachePath));
        }
        catch (Exception ex)
        {
            return (false, $"The build config could not be parsed. Nothing is listed. {ex.Message}", []);
        }
        var vfs = config.Values("vfs-root").ToArray();
        if (vfs.Length < 2)
            return (false, $"Build {build.VersionName} has no vfs-root. Classic roots are not listed. Nothing is listed.", []);

        byte[] root;
        try
        {
            root = await DownloadDecodedAsync(build, vfs[1], config);
        }
        catch (CascEncryptedContentException ex)
        {
            return (false, ex.Message + " Nothing is listed.", []);
        }
        catch (Exception ex)
        {
            return (false, ex.Message + " Nothing is listed.", []);
        }

        var models = new List<string>();
        TvfsManifest manifest;
        try
        {
            var subs = config.VfsManifestEncodingKeys().ToHashSet();
            manifest = TvfsManifest.Parse(
                root,
                subs.Contains,
                key => ReadSub(build, key, config),
                path =>
                {
                    if (path.EndsWith(".m2", StringComparison.OrdinalIgnoreCase))
                        models.Add(path);
                    return false;
                });
        }
        catch (CascEncryptedContentException ex)
        {
            return (false, ex.Message + " Nothing is listed.", []);
        }
        catch (Exception ex)
        {
            return (false, $"The TVFS manifest could not be read. Nothing is listed. {ex.Message}", []);
        }

        lock (_gate)
        {
            _build = build;
            _manifest = manifest;
        }
        var files = models.Select(path => new CascFileEntry(path, "")).ToList();
        return (true, $"CDN {build.Product} {build.VersionName}. {files.Count} .m2 path(s) from vfs-root. Encrypted files are not listed separately.", files);
    }

    public async Task<(bool Ok, string Message, string? ModelPath)> MaterializeAsync(string path)
    {
        CdnBuild? build;
        TvfsManifest? manifest;
        lock (_gate)
        {
            build = _build;
            manifest = _manifest;
        }
        if (build is null || manifest is null)
            return (false, "List CDN models first. Nothing was downloaded.", null);
        if (!manifest.TryResolve(path, out var key))
            return (false, $"{path} is not in the TVFS manifest. Nothing was downloaded.", null);
        byte[] bytes;
        try
        {
            bytes = await DownloadDecodedAsync(build, key.ToString(), null);
        }
        catch (CascEncryptedContentException ex)
        {
            return (false, ex.Message + " Nothing was downloaded.", null);
        }
        catch (Exception ex)
        {
            return (false, ex.Message + " Nothing was downloaded.", null);
        }
        var dest = CacheFile(path);
        WriteExact(dest, bytes);
        var skinNote = await TrySkinAsync(build, manifest, path);
        return (true, $"Downloaded {path}. {bytes.Length} decoded bytes at {dest}.{skinNote}", dest);
    }

    private async Task<string> TrySkinAsync(CdnBuild build, TvfsManifest manifest, string modelPath)
    {
        var skinPath = ModelFiles.SkinName(modelPath);
        if (!manifest.TryResolve(skinPath, out var key))
            return " The sibling 00.skin is not a TVFS path.";
        try
        {
            var bytes = await DownloadDecodedAsync(build, key.ToString(), null);
            WriteExact(CacheFile(skinPath), bytes);
            return $" Skin downloaded to {CacheFile(skinPath)}.";
        }
        catch (CascEncryptedContentException ex)
        {
            return " " + ex.Message + " The skin was not downloaded.";
        }
        catch (Exception ex)
        {
            return " " + ex.Message;
        }
    }

    private byte[] ReadSub(CdnBuild build, EncodingKey key, BuildConfiguration config)
    {
        return DownloadDecodedAsync(build, key.ToString(), config).GetAwaiter().GetResult();
    }

    private async Task<byte[]> DownloadDecodedAsync(CdnBuild build, string encodingKey, BuildConfiguration? config)
    {
        var downloaded = await _cdn.LookupAsync(build, encodingKey);
        if (!downloaded.Ok || downloaded.Row is null)
            throw new InvalidOperationException(downloaded.Message);
        var raw = File.ReadAllBytes(downloaded.Row.CachePath);
        if (raw.Length >= 4 && Encoding.ASCII.GetString(raw, 0, 4) == "BLTE")
            return Blte.Decode(raw);
        if (config is not null)
            return raw;
        return raw;
    }

    private static void WriteExact(string dest, byte[] bytes)
    {
        var directory = Path.GetDirectoryName(dest);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var partial = dest + ".partial";
        File.WriteAllBytes(partial, bytes);
        if (new FileInfo(partial).Length != bytes.LongLength)
        {
            File.Delete(partial);
            throw new IOException($"Wrote {new FileInfo(partial).Length} bytes and the decoded file is {bytes.LongLength}. The partial file was deleted.");
        }
        File.Move(partial, dest, overwrite: true);
    }

    private static string CacheFile(string name)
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
            safe.Add("model.m2");
        return Path.Combine([AppPaths.CdnCache, "models", .. safe]);
    }
}
