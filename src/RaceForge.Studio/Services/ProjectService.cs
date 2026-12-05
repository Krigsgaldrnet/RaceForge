using System.Text.Json;
using RaceForge.Studio.Models;

namespace RaceForge.Studio.Services;

public sealed class ProjectService
{
    public const string ProjectFileName = "Project.json";

    public static readonly string[] RelativeDirectories =
    [
        "Metadata",
        "Models/Male",
        "Models/Female",
        "Models/Shared",
        "Skeletons",
        "Animations",
        "Textures",
        "Materials",
        "Armor",
        "Sounds",
        "Customization",
        "RacialAbilities",
        "Client",
        "Server",
        "Dependencies",
        "Exports",
        "Logs"
    ];

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly LogService _log;
    private readonly DatabaseService _database;

    public ProjectService(LogService log, DatabaseService database)
    {
        _log = log;
        _database = database;
    }

    public RaceProjectDocument? Current { get; private set; }
    public string? DirectoryPath { get; private set; }
    public bool IsDirty { get; private set; }

    public event Action? Changed;

    public OperationResult Create(string name, string parentDirectory, int? chrRacesId, string? notes)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0)
            return new OperationResult(false, "The project needs a name.");
        if (trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return new OperationResult(false, "The project name contains a character Windows cannot use in a folder name.");
        if (string.IsNullOrWhiteSpace(parentDirectory))
            return new OperationResult(false, "Choose a parent folder for the project.");

        var directory = Path.Combine(parentDirectory, trimmed);
        var projectFile = Path.Combine(directory, ProjectFileName);
        if (File.Exists(projectFile))
            return new OperationResult(false, $"A project already exists at {directory}.");
        if (Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any())
            return new OperationResult(false, $"The folder {directory} already has files. Choose another name or an empty folder.");

        var now = DateTimeOffset.Now;
        var document = new RaceProjectDocument
        {
            Id = Guid.NewGuid().ToString("D"),
            Name = trimmed,
            ChrRacesId = chrRacesId,
            Notes = notes?.Trim() ?? "",
            CreatedUtc = now,
            ModifiedUtc = now
        };

        Directory.CreateDirectory(directory);
        foreach (var relative in RelativeDirectories)
            Directory.CreateDirectory(Path.Combine(directory, relative));
        WriteDocument(directory, document);
        _database.UpsertProject(document, directory);
        SetCurrent(document, directory, dirty: false);
        _log.Info($"Created project \"{document.Name}\" at {directory}.");
        return new OperationResult(true, $"Created {directory}.");
    }

    public OperationResult Open(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return new OperationResult(false, "That folder does not exist.");
        var projectFile = Path.Combine(directory, ProjectFileName);
        if (!File.Exists(projectFile))
            return new OperationResult(false, $"No {ProjectFileName} in {directory}. RaceForge only opens a folder it created or that already has that file.");

        RaceProjectDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<RaceProjectDocument>(File.ReadAllText(projectFile));
        }
        catch (Exception ex)
        {
            return new OperationResult(false, $"{ProjectFileName} could not be read: {ex.Message}");
        }
        if (document is null)
            return new OperationResult(false, $"{ProjectFileName} is empty.");
        if (document.FormatVersion != RaceProjectDocument.CurrentFormatVersion)
            return new OperationResult(false, $"{ProjectFileName} format version is {document.FormatVersion}. This build reads version {RaceProjectDocument.CurrentFormatVersion} only.");
        if (string.IsNullOrWhiteSpace(document.Id) || string.IsNullOrWhiteSpace(document.Name))
            return new OperationResult(false, $"{ProjectFileName} is missing an id or a name.");

        foreach (var relative in RelativeDirectories)
            Directory.CreateDirectory(Path.Combine(directory, relative));

        _database.UpsertProject(document, directory);
        SetCurrent(document, directory, dirty: false);
        _log.Info($"Opened project \"{document.Name}\" from {directory}.");
        return new OperationResult(true, $"Opened {document.Name}.");
    }

    public OperationResult Save()
    {
        if (Current is null || DirectoryPath is null)
            return new OperationResult(false, "There is no open project to save.");
        Current.ModifiedUtc = DateTimeOffset.Now;
        WriteDocument(DirectoryPath, Current);
        _database.UpsertProject(Current, DirectoryPath);
        IsDirty = false;
        _log.Info($"Saved {Path.Combine(DirectoryPath, ProjectFileName)}.");
        Changed?.Invoke();
        return new OperationResult(true, "Project saved.");
    }

    public void UpdateFields(string name, int? chrRacesId, string notes)
    {
        if (Current is null)
            return;
        var trimmed = name.Trim();
        if (trimmed.Length == 0)
            trimmed = Current.Name;
        if (Current.Name == trimmed && Current.ChrRacesId == chrRacesId && Current.Notes == notes)
            return;
        Current.Name = trimmed;
        Current.ChrRacesId = chrRacesId;
        Current.Notes = notes;
        IsDirty = true;
        Changed?.Invoke();
    }

    public OperationResult IndexAssets()
    {
        if (Current is null || DirectoryPath is null)
            return new OperationResult(false, "Open or create a project before indexing. There is no project folder to scan.");

        var assets = new List<AssetRecord>();
        foreach (var file in Directory.EnumerateFiles(DirectoryPath, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(DirectoryPath, file);
            if (relative.Equals(ProjectFileName, StringComparison.OrdinalIgnoreCase))
                continue;
            var info = new FileInfo(file);
            assets.Add(new AssetRecord
            {
                RelativePath = relative.Replace('\\', '/'),
                Kind = Classify(relative),
                ByteSize = info.Length
            });
        }
        _database.ReplaceAssets(Current.Id, assets);
        _log.Info($"Indexed {assets.Count} file(s) in {DirectoryPath}.");
        Changed?.Invoke();
        return new OperationResult(true, $"Indexed {assets.Count} file(s).");
    }

    public static string Classify(string relativePath)
    {
        var extension = Path.GetExtension(relativePath).ToLowerInvariant();
        return extension switch
        {
            ".m2" or ".obj" or ".stl" => "model",
            ".skin" => "geoset",
            ".anim" => "animation",
            ".blp" => "texture",
            ".phys" => "physics",
            ".dbc" => "dbc",
            ".sql" => "sql",
            ".lua" => "lua",
            ".mpq" => "archive",
            ".wav" or ".ogg" or ".mp3" => "sound",
            ".json" => "json",
            ".txt" or ".md" => "text",
            "" => "file",
            _ => extension.TrimStart('.')
        };
    }

    private void SetCurrent(RaceProjectDocument document, string directory, bool dirty)
    {
        Current = document;
        DirectoryPath = directory;
        IsDirty = dirty;
        _log.SetProjectLog(directory);
        Changed?.Invoke();
    }

    private static void WriteDocument(string directory, RaceProjectDocument document)
    {
        var path = Path.Combine(directory, ProjectFileName);
        File.WriteAllText(path, JsonSerializer.Serialize(document, Json));
    }
}
