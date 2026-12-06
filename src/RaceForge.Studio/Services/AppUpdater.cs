using System.Diagnostics;
using System.Net.Http.Headers;

namespace RaceForge.Studio.Services;

/// <summary>
/// Updates the app from the main branch of the official GitHub repository: download/version.txt names the newest
/// version and download/RaceForge-Setup.exe is its installer (installer\build-installer.ps1 writes both). When the
/// version is newer, the installer is downloaded, and a small script waits for this app to close, runs it silently
/// into this app's folder (the WoW folder page is skipped, so settings stay), and starts the app again.
/// </summary>
public static class AppUpdater
{
    public const string Repository = "ilusixn/RaceForge";
    public const string DownloadPage = "https://github.com/" + Repository + "/tree/main/download";
    private const string LatestCommitApi = "https://api.github.com/repos/" + Repository + "/commits/main";
    private const string InstallerName = "RaceForge-Setup.exe";

    /// <summary>The download folder at one commit (or at main): raw links by branch are cached for minutes, by commit they are exact.</summary>
    private static string RawFolder(string commit) => $"https://raw.githubusercontent.com/{Repository}/{commit}/download/";

    public sealed record Release(Version Version, string Tag, string AssetName, string AssetUrl, long Size, string Notes);

    /// <summary>This build's version (the csproj Version).</summary>
    public static Version Current => Normal(typeof(AppUpdater).Assembly.GetName().Version ?? new Version(0, 0));

    /// <summary>1.2 and 1.2.0.0 compare equal: missing parts count as 0.</summary>
    private static Version Normal(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));

    /// <summary>The newest version on main, or null with a message saying why there is nothing to install.</summary>
    public static async Task<(Release? Release, string Message)> CheckAsync(CancellationToken cancel = default)
    {
        try
        {
            using var http = Client();
            // Read both files from main's newest commit, so a just-pushed update is seen and the installer matches
            // its version. If the API is unreachable (it allows 60 calls an hour per address), main itself is used.
            var commit = "main";
            using (var latest = new HttpRequestMessage(HttpMethod.Get, LatestCommitApi))
            {
                latest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github.sha"));
                using var answer = await http.SendAsync(latest, cancel);
                var sha = answer.IsSuccessStatusCode ? (await answer.Content.ReadAsStringAsync(cancel)).Trim() : "";
                if (sha.Length == 40 && sha.All(Uri.IsHexDigit))
                    commit = sha;
            }
            using var response = await http.GetAsync(RawFolder(commit) + "version.txt", cancel);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return (null, $"No installer is published at {DownloadPage} yet. Nothing was changed.");
            if (!response.IsSuccessStatusCode)
                return (null, $"GitHub answered {(int)response.StatusCode} {response.ReasonPhrase}. Try again later. Nothing was changed.");
            var version = ParseVersion(await response.Content.ReadAsStringAsync(cancel));
            if (version is null)
                return (null, "The published version number could not be read. Nothing was changed.");
            if (version <= Current)
                return (null, $"You have the latest version ({Current.ToString(3)}).");
            var installer = RawFolder(commit) + InstallerName;
            long size = 0;
            using (var head = await http.SendAsync(new HttpRequestMessage(HttpMethod.Head, installer), cancel))
                size = head.Content.Headers.ContentLength ?? 0;
            return (new Release(version, "v" + version.ToString(3), InstallerName, installer, size, ""),
                $"Version {version.ToString(3)} is available (this is {Current.ToString(3)}).");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return (null, $"Could not reach GitHub to check for updates. {ex.Message}");
        }
    }

    /// <summary>The version in version.txt: its first line, such as 0.2.0 or v0.2.0. Null when it is not a version.</summary>
    public static Version? ParseVersion(string text)
    {
        var line = text.Split('\n')[0].Trim().TrimStart('﻿').TrimStart('v', 'V');
        return Version.TryParse(line, out var parsed) ? Normal(parsed) : null;
    }

    /// <summary>
    /// Downloads the installer, then starts the script that waits for this app to close, installs over its folder
    /// and starts it again. Returns null when ready (close the app next), else why it stopped.
    /// </summary>
    public static async Task<string?> PrepareAsync(Release release, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var appFolder = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        if (!CanWrite(appFolder))
            return $"This app's folder ({appFolder}) cannot be written to, so it cannot update itself. Download the new installer from {DownloadPage}.";
        // A unique folder per attempt: the restarted app used to inherit this as its working directory,
        // so deleting the same v0.1.1 path on the next Update click failed with "in use".
        var work = Path.Combine(Path.GetTempPath(), "RaceForgeUpdate",
            release.Tag + "-" + Guid.NewGuid().ToString("N")[..8]);
        var setup = Path.Combine(work, InstallerName);
        try
        {
            Directory.CreateDirectory(work);
            using (var http = Client())
            using (var response = await http.GetAsync(release.AssetUrl, HttpCompletionOption.ResponseHeadersRead, cancel))
            {
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength ?? release.Size;
                await using var from = await response.Content.ReadAsStreamAsync(cancel);
                await using var to = File.Create(setup);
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
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or TaskCanceledException)
        {
            return $"The installer could not be downloaded. {ex.Message} Nothing was changed.";
        }
        if (!LooksLikeProgram(setup))
            return "The downloaded installer is not a Windows program. Nothing was changed.";

        var script = Path.Combine(work, "apply-update.cmd");
        var pid = Environment.ProcessId;
        var exe = Path.Combine(appFolder, ExeName);
        var log = Path.Combine(work, "setup.log");
        var result = Path.Combine(work, "result.txt");
        var last = Path.Combine(Path.GetTempPath(), "RaceForgeUpdate", "last-result.txt");
        File.WriteAllText(script, string.Join("\r\n",
            "@echo off",
            "setlocal",
            ":wait",
            $"tasklist /FI \"PID eq {pid}\" | find \"{pid}\" >nul && (timeout /t 1 /nobreak >nul & goto wait)",
            "timeout /t 1 /nobreak >nul",
            // /SILENT shows only the progress; /SKIPWOW keeps the WoW folder already in Settings.
            // /NOCLOSEAPPLICATIONS: this process has already exited. /LOG records why a silent install failed.
            $"\"{setup}\" /SILENT /SUPPRESSMSGBOXES /NORESTART /NOCLOSEAPPLICATIONS /SKIPWOW /DIR=\"{appFolder}\" /LOG=\"{log}\"",
            $"echo %ERRORLEVEL% > \"{result}\"",
            $"echo %ERRORLEVEL% > \"{last}\"",
            $"start \"\" /D \"{appFolder}\" \"{exe}\"",
            ""));
        // cmd must not use the update folder as its working directory: `start` would pass that cwd to the
        // restarted app, which then cannot delete the folder.
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{script}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            WorkingDirectory = Path.GetTempPath()
        });
        return null;
    }

    private const string ExeName = "RaceForge.Studio.exe";

    /// <summary>A Windows program starts with MZ; a GitHub error page or a cut download does not.</summary>
    private static bool LooksLikeProgram(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            return file.Length > 1_000_000 && file.ReadByte() == 'M' && file.ReadByte() == 'Z';
        }
        catch (IOException)
        {
            return false;
        }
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
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("RaceForge-Studio", Current.ToString(3)));
        return http;
    }
}
