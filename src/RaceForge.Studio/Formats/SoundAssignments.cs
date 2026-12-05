using System.Text.Json;
using System.Text.Json.Serialization;

namespace RaceForge.Studio.Formats;

public sealed record SoundEvent(string Id, string Name)
{
    public static SoundEvent Attack { get; } = new("attack", "Attack");
    public static SoundEvent Death { get; } = new("death", "Death");
    public static SoundEvent Footstep { get; } = new("footstep", "Footstep");
    public static IReadOnlyList<SoundEvent> All { get; } =
    [
        Attack, Death, Footstep,
        new("attack-critical", "Critical attack"),
        new("wound", "Taking damage"),
        new("wound-critical", "Taking heavy damage"),
        new("aggro", "Entering combat"),
        new("roar", "Roar"),
        new("laugh", "Laugh"),
        new("cry", "Cry"),
        new("cheer", "Cheer"),
        new("greeting", "Greeting"),
        new("farewell", "Farewell"),
        new("jump", "Jump"),
        new("land", "Landing"),
        new("swim", "Swimming"),
        new("spell-cast", "Casting a spell"),
        new("sheath", "Sheathing a weapon"),
        new("unsheath", "Drawing a weapon"),
        new("stand-idle", "Idle fidget"),
        new("error", "Cannot do that")
    ];

    public override string ToString() => Name;

    public static bool IsKnown(string id) => All.Any(item => item.Id == id);
}

public sealed record SoundAssignment(string Source, string File);

public sealed class SoundAssignmentHistory
{
    public const int FormatVersion = 1;
    public const string RelativePath = "Sounds/events.json";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly Dictionary<string, SoundAssignment> _events = new(StringComparer.Ordinal);
    private readonly Stack<Dictionary<string, SoundAssignment>> _undo = new();
    private readonly Stack<Dictionary<string, SoundAssignment>> _redo = new();
    private readonly string? _projectDirectory;
    private bool _blocked;

    private SoundAssignmentHistory(string? projectDirectory, string storePath, bool blocked, string? loadError)
    {
        _projectDirectory = projectDirectory;
        StorePath = storePath;
        _blocked = blocked;
        LastError = loadError;
    }

    public string StorePath { get; }
    public bool Blocked => _blocked;
    public bool CanUndo => _undo.Count > 0 && !_blocked;
    public bool CanRedo => _redo.Count > 0 && !_blocked;
    public string? LastError { get; private set; }
    public event Action? Changed;

    public static SoundAssignmentHistory Open(string? projectDirectory)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory))
        {
            return new SoundAssignmentHistory(null, "", blocked: true, "Open a project before assigning sounds. Assignments are stored in the project.");
        }

        var store = Path.Combine(Path.GetFullPath(projectDirectory), "Sounds", "events.json");
        if (!File.Exists(store))
            return new SoundAssignmentHistory(projectDirectory, store, blocked: false, loadError: null);

        SoundEventFile? document;
        try
        {
            document = JsonSerializer.Deserialize<SoundEventFile>(File.ReadAllText(store), Json);
        }
        catch (Exception ex)
        {
            return new SoundAssignmentHistory(projectDirectory, store, blocked: true, $"Could not read {store}. {ex.Message} The file was not changed.");
        }
        if (document is null)
            return new SoundAssignmentHistory(projectDirectory, store, blocked: true, $"{store} is empty. The file was not changed.");
        if (document.FormatVersion != FormatVersion)
        {
            return new SoundAssignmentHistory(
                projectDirectory,
                store,
                blocked: true,
                $"{store} format version is {document.FormatVersion}. This build reads version {FormatVersion} only and did not change the file.");
        }

        var history = new SoundAssignmentHistory(projectDirectory, store, blocked: false, loadError: null);
        foreach (var pair in document.Events)
        {
            if (!SoundEvent.IsKnown(pair.Key) || string.IsNullOrWhiteSpace(pair.Value.Source) || string.IsNullOrWhiteSpace(pair.Value.File))
            {
                return new SoundAssignmentHistory(
                    projectDirectory,
                    store,
                    blocked: true,
                    $"{store} event \"{pair.Key}\" is not a sound event this build knows, or it has no path. The file was not changed.");
            }
            history._events[pair.Key] = new SoundAssignment(pair.Value.Source, pair.Value.File);
        }
        return history;
    }

    public SoundAssignment? Get(string eventId) => _events.TryGetValue(eventId, out var assignment) ? assignment : null;

    public bool Assign(string eventId, string sourcePath)
    {
        if (_blocked || _projectDirectory is null || !SoundEvent.IsKnown(eventId))
        {
            LastError = _blocked ? LastError : "That is not a sound event this build knows.";
            return false;
        }
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
        {
            LastError = $"The sound file is not on disk: {sourcePath}";
            return false;
        }
        var extension = Path.GetExtension(sourcePath);
        if (!extension.Equals(".wav", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".ogg", StringComparison.OrdinalIgnoreCase))
        {
            LastError = "Choose a .wav or .ogg file.";
            return false;
        }

        var relative = "Sounds/" + eventId + extension.ToLowerInvariant();
        var destination = Path.Combine(_projectDirectory, "Sounds", eventId + extension.ToLowerInvariant());
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            if (!string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
                File.Copy(sourcePath, destination, overwrite: true);
        }
        catch (Exception ex)
        {
            LastError = $"Could not copy {sourcePath} into Sounds. {ex.Message}";
            return false;
        }

        var next = new SoundAssignment(Path.GetFullPath(sourcePath), relative);
        if (_events.TryGetValue(eventId, out var current) && current == next)
        {
            LastError = "That file is already assigned to this event.";
            return false;
        }
        _undo.Push(Copy(_events));
        _redo.Clear();
        _events[eventId] = next;
        Persist();
        Changed?.Invoke();
        return true;
    }

    public bool Undo()
    {
        if (!CanUndo)
            return false;
        _redo.Push(Copy(_events));
        Replace(_undo.Pop());
        Persist();
        Changed?.Invoke();
        return true;
    }

    public bool Redo()
    {
        if (!CanRedo)
            return false;
        _undo.Push(Copy(_events));
        Replace(_redo.Pop());
        Persist();
        Changed?.Invoke();
        return true;
    }

    public bool Clear(string eventId)
    {
        if (_blocked || !_events.ContainsKey(eventId))
            return false;
        _undo.Push(Copy(_events));
        _redo.Clear();
        _events.Remove(eventId);
        Persist();
        Changed?.Invoke();
        return true;
    }

    public string? Resolve(string eventId)
    {
        if (_projectDirectory is null || !_events.TryGetValue(eventId, out var assignment))
            return null;
        return Path.Combine(_projectDirectory, assignment.File.Replace('/', Path.DirectorySeparatorChar));
    }

    private void Replace(Dictionary<string, SoundAssignment> source)
    {
        _events.Clear();
        foreach (var pair in source)
            _events[pair.Key] = pair.Value;
    }

    private static Dictionary<string, SoundAssignment> Copy(Dictionary<string, SoundAssignment> source) =>
        new(source, StringComparer.Ordinal);

    private void Persist()
    {
        try
        {
            var directory = Path.GetDirectoryName(StorePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            var document = new SoundEventFile { FormatVersion = FormatVersion };
            foreach (var pair in _events.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                document.Events[pair.Key] = new SoundEventEntry { Source = pair.Value.Source, File = pair.Value.File };
            File.WriteAllText(StorePath, JsonSerializer.Serialize(document, Json));
            LastError = null;
        }
        catch (Exception ex)
        {
            LastError = $"Could not write {StorePath}. {ex.Message}";
        }
    }
}

public sealed class SoundEventFile
{
    public int FormatVersion { get; set; } = SoundAssignmentHistory.FormatVersion;
    public Dictionary<string, SoundEventEntry> Events { get; set; } = new();
}

public sealed class SoundEventEntry
{
    public string Source { get; set; } = "";
    public string File { get; set; } = "";
}
