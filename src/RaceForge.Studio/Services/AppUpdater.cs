using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text.Json;

namespace RaceForge.Studio.Services;

/// <summary>
/// Updates the app from the latest release of the official GitHub repository: reads the release, downloads its
/// Windows zip, unpacks it beside the temp folder, and leaves a small script that copies it over this folder once
/// the app has closed, then starts the new exe. Only github.com release assets are downloaded.
/// </summary>
public static class AppUpdater
{
    public const string Repository = "ilusixn/RaceForge";
    public const string ReleasesPage = "https://github.com/" + Repository + "/releases";
    private const string LatestApi = "https://api.github.com/repos/" + Repository + "/releases/latest";

    public sealed record Release(Version Version, string Tag, string AssetName, string AssetUrl, long Size, string Notes);

    /// <summary>This build's version (the csproj Version).</summary>
    public static Version Current => Normal(typeof(AppUpdater).Assembly.GetName().Version ?? new Version(0, 0));

    /// <summary>1.2 and 1.2.0.0 compare equal: missing parts count as 0.</summary>
    private static Version Normal(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));

    /// <summary>The newest release, or null with a message saying why there is none to install.</summary>
    public static async Task<(Release? Release, string Message)> CheckAsync(CancellationToken cancel = default)
    {
        try
        {
            using var http = Client();
            using var response = await http.GetAsync(LatestApi, cancel);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return (null, $"No public release was found at {ReleasesPage}. Nothing was changed.");
            if (!response.IsSuccessStatusCode)
                return (null, $"GitHub answered {(int)response.StatusCode} {response.ReasonPhrase}. Try again later. Nothing was changed.");
            var release = Parse(await response.Content.ReadAsStringAsync(cancel));
            if (release is null)
                return (null, "The latest release has no Windows .zip to install. Nothing was changed.");
            return release.Version > Current
                ? (release, $"Version {release.Version} is available (this is {Current}).")
                : (null, $"You have the latest version ({Current}).");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return (null, $"Could not reach GitHub to check for updates. {ex.Message}");
        }
    }

    /// <summary>
    /// The release in a GitHub "latest release" answer: its version from the tag (v1.2.3 or 1.2.3) and the .zip asset,
    /// a win-x64 one first. Null when the tag is not a version or there is no zip on github.com.
    /// </summary>
    public static Release? Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var tag = root.TryGetProperty("tag_name", out var tagValue) ? tagValue.GetString() ?? "" : "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var parsed))
            return null;
        var version = Normal(parsed);
        if (root.TryGetProperty("draft", out var draft) && draft.GetBoolean())
            return null;
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return null;
        var zips = assets.EnumerateArray()
            .Select(asset => (
                Name: asset.TryGetProperty("name", out var name) ? name.GetString() ?? "" : "",
                Url: asset.TryGetProperty("browser_download_url", out var url) ? url.GetString() ?? "" : "",
                Size: asset.TryGetProperty("size", out var size) ? size.GetInt64() : 0))
            .Where(asset => asset.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                && Uri.TryCreate(asset.Url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host == "github.com")
            .OrderBy(asset => asset.Name.Contains("win-x64", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ToList();
        if (zips.Count == 0)
            return null;
        var notes = root.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "";
        return new Release(version, tag, zips[0].Name, zips[0].Url, zips[0].Size, notes);
    }

    /// <summary>
    /// Downloads and unpacks the release, then starts the script that waits for this app to close, copies the new
    /// files over its folder and starts it again. Returns null when ready (close the app next), else why it stopped.
    /// </summary>
    public static async Task<string?> PrepareAsync(Release release, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var appFolder = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        if (!CanWrite(appFolder))
            return $"This app's folder ({appFolder}) cannot be written to, so it cannot update itself. Download the new version from {ReleasesPage}.";
        var work = Path.Combine(Path.GetTempPath(), "RaceForgeUpdate", release.Tag);
        var zip = Path.Combine(work, release.AssetName);
        var unpacked = Path.Combine(work, "files");
        try
        {
            if (Directory.Exists(work))
                Directory.Delete(work, recursive: true);
            Directory.CreateDirectory(work);
            using (var http = Client())
            using (var response = await http.GetAsync(release.AssetUrl, HttpCompletionOption.ResponseHeadersRead, cancel))
            {
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength ?? release.Size;
                await using var from = await response.Content.ReadAsStreamAsync(cancel);
                await using var to = File.Create(zip);
                var buffer = new byte[81920];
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
            ZipFile.ExtractToDirectory(zip, unpacked);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or TaskCanceledException)
        {
            return $"The update could not be downloaded or unpacked. {ex.Message} Nothing was changed.";
        }

        // A zip may hold the files directly or inside one folder.
        var source = FindAppFolder(unpacked);
        if (source is null)
            return $"The release zip has no {ExeName}. Nothing was changed.";

        var script = Path.Combine(work, "apply-update.cmd");
        var pid = Environment.ProcessId;
        File.WriteAllText(script, string.Join("\r\n",
            "@echo off",
            ":wait",
            $"tasklist /FI \"PID eq {pid}\" | find \"{pid}\" >nul && (timeout /t 1 /nobreak >nul & goto wait)",
            $"robocopy \"{source}\" \"{appFolder}\" /E /R:5 /W:1 /NFL /NDL /NJH /NJS /NP >nul",
            $"start \"\" \"{Path.Combine(appFolder, ExeName)}\"",
            ""));
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{script}\"") { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = work });
        return null;
    }

    private const string ExeName = "RaceForge.Studio.exe";

    private static string? FindAppFolder(string unpacked)
    {
        if (File.Exists(Path.Combine(unpacked, ExeName)))
            return unpacked;
        return Directory.EnumerateFiles(unpacked, ExeName, SearchOption.AllDirectories).Select(Path.GetDirectoryName).FirstOrDefault();
    }

    private static bool CanWrite(string folder)
    {
        try
        {
            var probe = Path.Combine(folder, ".update-probe");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static HttpClient Client()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("RaceForge-Studio", Current.ToString()));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return http;
    }
}
