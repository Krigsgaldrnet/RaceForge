using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace RaceForge.Studio.Services;

/// <summary>
/// One build configuration file under <c>Data\config</c>, read on its own when the launcher has removed
/// <c>.build.info</c>. The file names the root and encoding keys of the installed build, which is everything the
/// CASC reader needs. The game folder is only read, never written.
/// </summary>
public sealed record CascBuildChoice(
    string BuildKey,
    string RootKey,
    string EncodingKey,
    string BuildName,
    string Version,
    string Product,
    DateTime LastWrite)
{
    public string Label => $"{Version} ({BuildName})";
}

/// <summary>
/// Derives the build information of a CASC install from its <c>Data\config</c> files. Some launchers delete
/// <c>.build.info</c> and write it back when the game starts; until then the install cannot be opened by a library
/// that insists on that file. This reads the build configurations directly, and opens them through a temporary
/// folder in the system temp directory that links to the install's <c>Data</c> folder and holds a generated
/// <c>.build.info</c>. Nothing is written into the game folder, and the link is only a name: the client's files are
/// untouched.
/// </summary>
public static class CascBuildInfo
{
    private const string Header = "# Build Configuration";
    private static readonly Regex VersionInBuildName = new(@"(\d+)patch([\d.]+)_", RegexOptions.Compiled);

    /// <summary>Every readable build configuration in the install, newest file first.</summary>
    public static IReadOnlyList<CascBuildChoice> Discover(string installPath)
    {
        var configRoot = Path.Combine(installPath, "Data", "config");
        if (!Directory.Exists(configRoot))
            return [];
        var choices = new List<CascBuildChoice>();
        foreach (var file in Directory.EnumerateFiles(configRoot, "*", SearchOption.AllDirectories))
        {
            try
            {
                var choice = Read(file);
                if (choice is not null)
                    choices.Add(choice);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
        return choices
            .OrderByDescending(choice => choice.LastWrite)
            .ThenByDescending(choice => choice.BuildKey, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Parses one build configuration file, or null when the file is not one.</summary>
    public static CascBuildChoice? Read(string path)
    {
        var buildKey = Path.GetFileName(path);
        if (buildKey.Length != 32 || !buildKey.All(Uri.IsHexDigit))
            return null;
        var info = new FileInfo(path);
        if (info.Length is 0 or > 64 * 1024)
            return null;
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var first = true;
        foreach (var line in File.ReadLines(path))
        {
            if (first)
            {
                first = false;
                if (!line.TrimStart('\uFEFF').StartsWith(Header, StringComparison.Ordinal))
                    return null;
                continue;
            }
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed[0] == '#')
                continue;
            var equals = trimmed.IndexOf('=');
            if (equals <= 0)
                continue;
            var key = trimmed[..equals].Trim();
            var value = trimmed[(equals + 1)..].Trim();
            if (key.Length > 0 && value.Length > 0)
                values.TryAdd(key, value);
        }
        if (!values.TryGetValue("root", out var root) || root.Length != 32
            || !values.TryGetValue("encoding", out var encoding) || encoding.Length < 32
            || !values.TryGetValue("build-name", out var buildName))
            return null;
        var encodingKey = encoding.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
        if (encodingKey.Length != 32)
            return null;
        values.TryGetValue("build-product", out var product);
        values.TryGetValue("build-uid", out var productId);
        return new CascBuildChoice(
            buildKey.ToLowerInvariant(),
            root.ToLowerInvariant(),
            encodingKey.ToLowerInvariant(),
            buildName,
            VersionOf(buildName),
            string.IsNullOrWhiteSpace(product) ? productId ?? "" : product,
            info.LastWriteTimeUtc);
    }

    /// <summary><c>WOW-45745patch9.2.7_Retail</c> becomes <c>9.2.7.45745</c>; other names are kept as they are.</summary>
    public static string VersionOf(string buildName)
    {
        var match = VersionInBuildName.Match(buildName);
        return match.Success ? $"{match.Groups[2].Value}.{match.Groups[1].Value}" : buildName;
    }

    /// <summary>
    /// A temporary install root that holds a generated <c>.build.info</c> naming this build, and a directory
    /// junction that points at the real <c>Data</c> folder. The caller disposes it with <see cref="RemoveMirror"/>.
    /// </summary>
    public static string CreateMirror(string installPath, CascBuildChoice choice)
    {
        var data = Path.Combine(Path.GetFullPath(installPath), "Data");
        if (!Directory.Exists(data))
            throw new DirectoryNotFoundException($"No Data folder in {installPath}.");
        var key = Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes(Path.GetFullPath(installPath).ToLowerInvariant() + "|" + choice.BuildKey)))[..12];
        var mirror = Path.Combine(Path.GetTempPath(), "RaceForge-CASC", key);
        RemoveMirror(mirror);
        Directory.CreateDirectory(mirror);
        var link = Path.Combine(mirror, "Data");
        if (!MakeLink(link, data))
        {
            try
            {
                Directory.Delete(mirror);
            }
            catch (IOException)
            {
            }
            throw new IOException($"A temporary link to {data} could not be created, so its build configuration cannot be read.");
        }
        var version = choice.Version;
        var product = string.IsNullOrWhiteSpace(choice.Product) ? "WoW" : choice.Product;
        File.WriteAllText(Path.Combine(mirror, ".build.info"),
            "Active!DEC:1|Build Key!HEX:16|CDN Key!HEX:16|Version!STRING:0|Branch!STRING:0|Tags!STRING:0|Product!STRING:0\n"
            + $"1|{choice.BuildKey}|{choice.BuildKey}|{version}|us|Windows x86_64|{product}\n");
        return mirror;
    }

    /// <summary>Removes the generated file and the link. The link is removed with rmdir, which never deletes what it points at.</summary>
    public static void RemoveMirror(string mirror)
    {
        if (!Directory.Exists(mirror))
            return;
        try
        {
            var info = Path.Combine(mirror, ".build.info");
            if (File.Exists(info))
                File.Delete(info);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        var link = Path.Combine(mirror, "Data");
        if (Directory.Exists(link))
            Run("rmdir", link);
        try
        {
            if (Directory.Exists(mirror) && !Directory.EnumerateFileSystemEntries(mirror).Any())
                Directory.Delete(mirror);
            var parent = Path.GetDirectoryName(mirror);
            if (parent is not null && Directory.Exists(parent) && !Directory.EnumerateFileSystemEntries(parent).Any())
                Directory.Delete(parent);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>A directory junction, which needs no administrator rights (unlike a symbolic link).</summary>
    private static bool MakeLink(string link, string target)
    {
        if (!Run("mklink", "/J", link, target))
            return false;
        return Directory.Exists(link);
    }

    private static bool Run(string command, params string[] arguments)
    {
        try
        {
            var start = new ProcessStartInfo("cmd.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            start.ArgumentList.Add("/c");
            start.ArgumentList.Add(command);
            foreach (var argument in arguments)
                start.ArgumentList.Add(argument);
            using var process = Process.Start(start);
            if (process is null)
                return false;
            process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            if (!process.WaitForExit(15_000))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception)
                {
                }
                return false;
            }
            return process.ExitCode == 0;
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }
}
