using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using RaceForge.Studio.Formats;

namespace RaceForge.Studio.Services;

public enum ProjectExportStatus
{
    Ok,
    Failed
}

public sealed record ProjectExportResult(ProjectExportStatus Status, string Message, string? ExportDirectory, string? ValidationPath)
{
    public bool IsOk => Status == ProjectExportStatus.Ok;
}

/// <summary>
/// Copies files the open project already has into Exports/&lt;timestamp&gt; and writes validation.txt.
/// Male and female SD model paths are required. HD paths are copied when stored. A slot model is copied only when that file exists.
/// </summary>
public static class ProjectExport
{
    private static readonly string[] ForbiddenExtensions = [".dbc", ".mpq", ".sql", ".cpp", ".h", ".hpp", ".c", ".cc", ".cxx"];

    public static ProjectExportResult Export(string? projectDirectory, string? clientDirectory, DateTimeOffset? stamp = null)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory) || !Directory.Exists(projectDirectory))
            return new ProjectExportResult(ProjectExportStatus.Failed, "Export failed. There is no open project to export.", null, null);

        var exportDirectory = Path.GetFullPath(UniqueExportDirectory(projectDirectory, stamp ?? DateTimeOffset.Now));
        Directory.CreateDirectory(exportDirectory);

        var copied = new List<string>();
        var racePath = Path.Combine(projectDirectory, "Metadata", "race.json");
        var race = ProjectRace.Open(projectDirectory);

        if (File.Exists(racePath))
            copied.Add(CopyInto(exportDirectory, racePath, Path.Combine(exportDirectory, "Metadata", "race.json")));

        var editsPath = Path.Combine(projectDirectory, "Metadata", MeshEditHistory.ProjectFileName);
        if (File.Exists(editsPath))
            copied.Add(CopyInto(exportDirectory, editsPath, Path.Combine(exportDirectory, "Metadata", MeshEditHistory.ProjectFileName)));

        var slotsPath = ArmorSlotHistory.PathFor(projectDirectory);
        if (File.Exists(slotsPath))
            copied.Add(CopyInto(exportDirectory, slotsPath, Path.Combine(exportDirectory, "Armor", "slot-offsets.json")));

        if (!File.Exists(racePath))
        {
            var validation = WriteReport(
                exportDirectory,
                ProjectExportStatus.Failed,
                "The project has no Metadata/race.json.",
                copied,
                ["not read"],
                [],
                [],
                [],
                "Unknown",
                "Unknown",
                "Unknown",
                [],
                []);
            return new ProjectExportResult(ProjectExportStatus.Failed, "Export failed. The project has no Metadata/race.json. " + validation, exportDirectory, validation);
        }
        if (!race.IsLoaded)
        {
            var validation = WriteReport(
                exportDirectory,
                ProjectExportStatus.Failed,
                race.LastError ?? "Metadata/race.json could not be read. It was not overwritten.",
                copied,
                ["not read"],
                [],
                [],
                [],
                "Unknown",
                "Unknown",
                "Unknown",
                [],
                []);
            return new ProjectExportResult(ProjectExportStatus.Failed, "Export failed. Metadata/race.json could not be read. It was not overwritten. " + validation, exportDirectory, validation);
        }

        var current = ReadCurrent(racePath);
        var missingRequired = new List<string>();
        var missingOptional = new List<string>();
        var missingSlots = new List<string>();
        var missingTextures = new List<string>();
        var missingClient = new List<string>();
        var missingServer = new List<string>();
        CopyRequiredModel("male", StringField(current, "maleModel"), Path.Combine(exportDirectory, "Models", "male"), exportDirectory, projectDirectory, clientDirectory, copied, missingRequired);
        CopyRequiredModel("female", StringField(current, "femaleModel"), Path.Combine(exportDirectory, "Models", "female"), exportDirectory, projectDirectory, clientDirectory, copied, missingRequired);
        CopyOptionalModel("male HD", StringField(current, "maleModelHd"), Path.Combine(exportDirectory, "Models", "male-hd"), exportDirectory, projectDirectory, clientDirectory, copied, missingOptional);
        CopyOptionalModel("female HD", StringField(current, "femaleModelHd"), Path.Combine(exportDirectory, "Models", "female-hd"), exportDirectory, projectDirectory, clientDirectory, copied, missingOptional);
        CopySlotModels(projectDirectory, clientDirectory, slotsPath, exportDirectory, copied, missingSlots);
        CollectTextures(current, projectDirectory, clientDirectory, missingTextures);
        var animations = AnimationReport(StringField(current, "animations"));
        var clientReport = DependencyReport(StringField(current, "clientDependencies"), projectDirectory, clientDirectory, missingClient);
        var serverReport = DependencyReport(StringField(current, "serverDependencies"), projectDirectory, clientDirectory, missingServer);

        var status = missingRequired.Count == 0 ? ProjectExportStatus.Ok : ProjectExportStatus.Failed;
        var reason = status == ProjectExportStatus.Ok
            ? "No required model path is missing."
            : "A required model path is missing.";
        var report = WriteReport(exportDirectory, status, reason, copied, missingRequired, missingOptional, missingSlots, missingTextures, animations, clientReport, serverReport, missingClient, missingServer);
        var message = status == ProjectExportStatus.Ok
            ? "Export is Ok. No required model path is missing. " + report
            : "Export failed. A required model path is missing. " + report;
        return new ProjectExportResult(status, message, exportDirectory, report);
    }

    private static void CopyRequiredModel(
        string label,
        string storedPath,
        string destinationDirectory,
        string exportDirectory,
        string projectDirectory,
        string? clientDirectory,
        List<string> copied,
        List<string> missingRequired)
    {
        if (storedPath.Length == 0)
        {
            missingRequired.Add($"{label}: (none stored)");
            return;
        }
        var source = ResolveExisting(storedPath, projectDirectory, clientDirectory);
        if (source is null || !TryCopyModel(exportDirectory, source, destinationDirectory, out var relative))
        {
            missingRequired.Add($"{label}: {storedPath}");
            return;
        }
        copied.Add(relative);
        CopySiblingSkin(exportDirectory, source, destinationDirectory, copied);
    }

    private static void CopyOptionalModel(
        string label,
        string storedPath,
        string destinationDirectory,
        string exportDirectory,
        string projectDirectory,
        string? clientDirectory,
        List<string> copied,
        List<string> missingOptional)
    {
        if (storedPath.Length == 0)
            return;
        var source = ResolveExisting(storedPath, projectDirectory, clientDirectory);
        if (source is null || !TryCopyModel(exportDirectory, source, destinationDirectory, out var relative))
        {
            missingOptional.Add($"{label}: {storedPath}");
            return;
        }
        copied.Add(relative);
        CopySiblingSkin(exportDirectory, source, destinationDirectory, copied);
    }

    private static void CopySiblingSkin(string exportDirectory, string source, string destinationDirectory, List<string> copied)
    {
        if (!source.EndsWith(".m2", StringComparison.OrdinalIgnoreCase))
            return;
        var skin = M2Parser.SkinPathFor(source, 0);
        if (!File.Exists(skin))
            return;
        var destination = Path.Combine(destinationDirectory, Path.GetFileName(skin));
        if (File.Exists(destination))
            return;
        copied.Add(CopyInto(exportDirectory, skin, destination));
    }

    private static void CopySlotModels(
        string projectDirectory,
        string? clientDirectory,
        string slotsPath,
        string exportDirectory,
        List<string> copied,
        List<string> missingSlots)
    {
        if (!File.Exists(slotsPath))
            return;
        var history = ArmorSlotHistory.Open(projectDirectory);
        if (history.Blocked)
        {
            missingSlots.Add("Armor/slot-offsets.json could not be read. Slot model paths were not copied.");
            return;
        }
        foreach (var slot in ArmorSlot.All)
        {
            var stored = history.Get(slot.Id).ModelPath;
            if (string.IsNullOrWhiteSpace(stored) || TestShapes.IsToken(stored))
                continue;
            var source = ResolveExisting(stored, projectDirectory, clientDirectory);
            if (source is null || !TryCopyModel(exportDirectory, source, Path.Combine(exportDirectory, "Models", "slots", slot.Id), out var relative))
            {
                missingSlots.Add($"{slot.Id}: {stored}");
                continue;
            }
            copied.Add(relative);
        }
    }

    private static bool TryCopyModel(string exportDirectory, string source, string destinationDirectory, out string relative)
    {
        relative = "";
        if (ForbiddenExtensions.Contains(Path.GetExtension(source), StringComparer.OrdinalIgnoreCase))
            return false;
        Directory.CreateDirectory(destinationDirectory);
        var destination = Path.Combine(destinationDirectory, Path.GetFileName(source));
        File.Copy(source, destination, overwrite: false);
        relative = Relative(exportDirectory, destination);
        return true;
    }

    private static string CopyInto(string exportDirectory, string source, string destination)
    {
        var directory = Path.GetDirectoryName(destination);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.Copy(source, destination, overwrite: false);
        return Relative(exportDirectory, destination);
    }

    private static string Relative(string exportDirectory, string destination) =>
        Path.GetRelativePath(exportDirectory, destination).Replace('\\', '/');

    private static void CollectTextures(JsonObject? current, string projectDirectory, string? clientDirectory, List<string> missing)
    {
        if (current is null)
            return;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in current)
        {
            if (property.Value is not JsonValue value || !value.TryGetValue<string>(out var text) || string.IsNullOrEmpty(text))
                continue;
            foreach (var token in text.Split([' ', '\t', '\r', '\n', ';', ','], StringSplitOptions.RemoveEmptyEntries))
            {
                var path = token.Trim().Trim('"', '\'', '(', ')');
                if (!path.EndsWith(".blp", StringComparison.OrdinalIgnoreCase) || !seen.Add(path))
                    continue;
                if (ResolveExisting(path, projectDirectory, clientDirectory) is null)
                    missing.Add(path);
            }
        }
    }

    private static string AnimationReport(string stored)
    {
        if (stored.Length == 0 || stored.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
            return "Unknown";
        return stored;
    }

    private static string DependencyReport(string stored, string projectDirectory, string? clientDirectory, List<string> missing)
    {
        if (stored.Length == 0 || stored.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
            return "Unknown";
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in stored.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || !seen.Add(line))
                continue;
            var bytes = line.LastIndexOf(" (", StringComparison.Ordinal);
            var path = bytes > 0 && line.EndsWith("bytes)", StringComparison.Ordinal) ? line[..bytes].Trim() : line;
            if (path.Length == 0 || path.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
                continue;
            if (ResolveExisting(path, projectDirectory, clientDirectory) is null)
                missing.Add(path);
        }
        return "";
    }

    private static string WriteReport(
        string exportDirectory,
        ProjectExportStatus status,
        string reason,
        IReadOnlyList<string> copied,
        IReadOnlyList<string> missingRequired,
        IReadOnlyList<string> missingOptional,
        IReadOnlyList<string> missingSlots,
        IReadOnlyList<string> missingTextures,
        string animations,
        string clientReport,
        string serverReport,
        IReadOnlyList<string> missingClient,
        IReadOnlyList<string> missingServer)
    {
        var builder = new StringBuilder();
        builder.Append("Result: ").Append(status == ProjectExportStatus.Ok ? "Ok" : "Failed").Append('\n');
        builder.Append("Reason: ").Append(reason).Append("\n\n");
        AppendSection(builder, "Copied files:", copied);
        AppendSection(builder, "Missing required models:", missingRequired);
        AppendSection(builder, "Missing optional models:", missingOptional);
        AppendSection(builder, "Missing slot models:", missingSlots);
        AppendSection(builder, "Missing textures:", missingTextures);
        builder.Append("Animations:\n").Append(animations).Append("\n\n");
        if (clientReport == "Unknown")
            builder.Append("Missing client dependencies:\nUnknown\n\n");
        else
            AppendSection(builder, "Missing client dependencies:", missingClient);
        if (serverReport == "Unknown")
            builder.Append("Missing server dependencies:\nUnknown\n\n");
        else
            AppendSection(builder, "Missing server dependencies:", missingServer);
        var path = Path.Combine(exportDirectory, "validation.txt");
        File.WriteAllText(path, builder.ToString());
        return path;
    }

    private static void AppendSection(StringBuilder builder, string heading, IReadOnlyList<string> lines)
    {
        builder.Append(heading).Append('\n');
        if (lines.Count == 0)
            builder.Append("none\n\n");
        else
        {
            foreach (var line in lines)
                builder.Append(line).Append('\n');
            builder.Append('\n');
        }
    }

    private static JsonObject? ReadCurrent(string racePath)
    {
        if (JsonNode.Parse(File.ReadAllText(racePath)) is not JsonObject root)
            return null;
        return root["current"] as JsonObject;
    }

    private static string StringField(JsonObject? current, string name)
    {
        if (current?[name] is JsonValue value && value.TryGetValue<string>(out var text) && text is not null)
            return text.Trim();
        return "";
    }

    private static string? ResolveExisting(string storedPath, string projectDirectory, string? clientDirectory)
    {
        foreach (var candidate in Candidates(storedPath, projectDirectory, clientDirectory))
        {
            if (File.Exists(candidate))
                return Path.GetFullPath(candidate);
        }
        return null;
    }

    private static IEnumerable<string> Candidates(string storedPath, string projectDirectory, string? clientDirectory)
    {
        if (Path.IsPathRooted(storedPath))
        {
            yield return storedPath;
            yield break;
        }
        yield return Path.Combine(projectDirectory, storedPath);
        if (!string.IsNullOrWhiteSpace(clientDirectory))
            yield return Path.Combine(clientDirectory, storedPath);
    }

    private static string UniqueExportDirectory(string projectDirectory, DateTimeOffset when)
    {
        var folderName = when.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        var exportDirectory = Path.Combine(projectDirectory, "Exports", folderName);
        var suffix = 2;
        while (Directory.Exists(exportDirectory))
        {
            exportDirectory = Path.Combine(projectDirectory, "Exports", folderName + "-" + suffix.ToString(CultureInfo.InvariantCulture));
            suffix++;
        }
        return exportDirectory;
    }
}
