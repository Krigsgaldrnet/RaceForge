using RaceForge.Studio.Formats;

namespace RaceForge.Studio.Services;

/// <summary>Which model a project had open last, so opening the project shows that race again.</summary>
public static class ProjectModelMemory
{
    public const string FileName = "last-model.txt";

    public static void Remember(string? projectDirectory, string modelPath)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory) || !Directory.Exists(projectDirectory))
            return;
        try
        {
            var folder = Path.Combine(projectDirectory, "Metadata");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, FileName), Path.GetFullPath(modelPath));
        }
        catch (Exception)
        {
            // Remembering is a convenience; a read-only project still opens.
        }
    }

    /// <summary>The last model opened with this project, or else the race's male then female body. Null when none is on disk.</summary>
    public static string? ModelToRestore(string projectDirectory)
    {
        var candidates = new List<string>();
        try
        {
            var memory = Path.Combine(projectDirectory, "Metadata", FileName);
            if (File.Exists(memory))
                candidates.Add(File.ReadAllText(memory).Trim());
        }
        catch (Exception)
        {
        }
        var race = ProjectRace.Open(projectDirectory);
        if (race.IsLoaded)
        {
            var hd = race.EditingHd;
            foreach (var field in hd
                ? new[] { "maleModelHd", "femaleModelHd", "maleModel", "femaleModel" }
                : new[] { "maleModel", "femaleModel", "maleModelHd", "femaleModelHd" })
                candidates.Add(race.Get(field));
        }
        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate))
                continue;
            var full = Path.IsPathRooted(candidate) ? candidate : Path.Combine(projectDirectory, candidate);
            if (File.Exists(full))
                return full;
        }
        return null;
    }
}
