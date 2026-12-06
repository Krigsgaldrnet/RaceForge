namespace RaceForge.Studio.Services;

/// <summary>
/// Reads model paths from a community listfile. The file is id;path lines.
/// Paths that are not in the file are not invented.
/// </summary>
public readonly record struct ModelName(uint Id, string Path);

public static class WoWListfile
{
    public static IEnumerable<string> CandidatePaths()
    {
        yield return Path.Combine(AppPaths.Root, "listfile.txt");
        yield return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "wow.export",
            "User Data",
            "Default",
            "casc",
            "listfile",
            "listfile.txt");
    }

    /// <summary>The community listfile (wowdev/wow-listfile on GitHub): every known game path with its file id.</summary>
    public const string CommunityUrl = "https://github.com/wowdev/wow-listfile/releases/latest/download/community-listfile.csv";

    /// <summary>Where a downloaded listfile is kept; <see cref="Find"/> looks here first.</summary>
    public static string DownloadPath => Path.Combine(AppPaths.Root, "listfile.txt");

    /// <summary>Downloads the community listfile. Returns null when it is in place, else why not.</summary>
    public static async Task<string?> DownloadAsync(IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var partial = DownloadPath + ".partial";
        try
        {
            Directory.CreateDirectory(AppPaths.Root);
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(20) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("RaceForge-Studio");
            using var response = await http.GetAsync(CommunityUrl, HttpCompletionOption.ResponseHeadersRead, cancel);
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? 0;
            await using (var from = await response.Content.ReadAsStreamAsync(cancel))
            await using (var to = File.Create(partial))
            {
                var buffer = new byte[1 << 16];
                long done = 0;
                int read;
                while ((read = await from.ReadAsync(buffer, cancel)) > 0)
                {
                    await to.WriteAsync(buffer.AsMemory(0, read), cancel);
                    done += read;
                    if (total > 0)
                        progress?.Report(done / (double)total);
                }
            }
            // A listfile is "id;path" lines; an error page is not.
            using (var check = new StreamReader(partial))
            {
                var first = await check.ReadLineAsync(cancel) ?? "";
                var split = first.IndexOf(';');
                if (split <= 0 || !uint.TryParse(first.AsSpan(0, split), out _))
                    throw new InvalidDataException("The download is not a listfile.");
            }
            File.Move(partial, DownloadPath, overwrite: true);
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidDataException or UnauthorizedAccessException)
        {
            try
            {
                File.Delete(partial);
            }
            catch (IOException)
            {
            }
            return ex.Message;
        }
    }

    public static string? Find()
    {
        foreach (var path in CandidatePaths())
        {
            if (File.Exists(path))
                return path;
        }
        return null;
    }

    public static List<ModelName> Models(string listfilePath)
    {
        var models = new List<ModelName>();
        foreach (var line in File.ReadLines(listfilePath))
        {
            var split = line.IndexOf(';');
            if (split <= 0 || split >= line.Length - 1)
                continue;
            if (!uint.TryParse(line.AsSpan(0, split), out var id))
                continue;
            var path = line[(split + 1)..].Trim().Replace('\\', '/');
            if (path.EndsWith(".m2", StringComparison.OrdinalIgnoreCase))
                models.Add(new ModelName(id, path));
        }
        return models;
    }

    public static uint? FileDataId(string listfilePath, string wantedPath)
    {
        var wanted = wantedPath.Replace('\\', '/');
        foreach (var line in File.ReadLines(listfilePath))
        {
            var split = line.IndexOf(';');
            if (split <= 0 || split >= line.Length - 1)
                continue;
            var path = line[(split + 1)..].Trim().Replace('\\', '/');
            if (!path.Equals(wanted, StringComparison.OrdinalIgnoreCase))
                continue;
            return uint.TryParse(line.AsSpan(0, split), out var id) ? id : null;
        }
        return null;
    }
}
