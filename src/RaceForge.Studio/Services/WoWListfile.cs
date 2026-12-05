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
