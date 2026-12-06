using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RaceForge.Studio.Formats;

public sealed record RaceFieldDiff(string Field, string Label, string Original, string Current);

/// <summary>
/// Working copy of one stored custom-race snapshot inside an open project.
/// Name, description, faction, the SD model paths, the optional HD model paths, and the SD/HD choice can be edited.
/// Race id changes only through <see cref="ChangeRaceId"/>.
/// </summary>
public sealed class ProjectRace
{
    public const int FormatVersion = 1;
    public const string RelativePath = "Metadata/race.json";

    private static readonly HashSet<string> Editable = new(StringComparer.Ordinal)
    {
        "name", "description", "faction", "maleModel", "femaleModel", "maleModelHd", "femaleModelHd", "modelDetail"
    };

    public const string DetailSd = "sd";
    public const string DetailHd = "hd";

    public bool EditingHd => Get("modelDetail").Equals(DetailHd, StringComparison.OrdinalIgnoreCase);

    public string DetailLabel => EditingHd
        ? "Editing HD. Use as male body and Use as female body store the HD paths. The SD paths stay as they are."
        : "Editing SD. Use as male body and Use as female body store the SD paths. HD paths are optional.";

    private readonly Stack<string> _undo = new();
    private readonly Stack<string> _redo = new();
    private JsonObject? _original;
    private JsonObject? _current;
    private string? _originalText;

    private ProjectRace(string directory)
    {
        StorePath = string.IsNullOrWhiteSpace(directory)
            ? ""
            : Path.Combine(directory, RelativePath.Replace('/', Path.DirectorySeparatorChar));
    }

    public event Action? Changed;

    public bool IsLoaded { get; private set; }
    public string? LastError { get; private set; }
    public string StorePath { get; }
    public string PackageKey { get; private set; } = "";
    public string? OriginalText => _originalText;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public int? RaceId => _current is null ? null : ReadInt(_current["raceId"]);

    public static ProjectRace Open(string? projectDirectory)
    {
        var race = new ProjectRace(projectDirectory ?? "");
        if (!string.IsNullOrWhiteSpace(projectDirectory))
            race.Load();
        return race;
    }

    public static ProjectRace Import(string projectDirectory, string snapshotJson)
    {
        var race = new ProjectRace(projectDirectory);
        if (string.IsNullOrWhiteSpace(projectDirectory))
        {
            race.LastError = "Open a project before copying a race snapshot.";
            return race;
        }
        if (!TryParseSnapshot(snapshotJson, out var original, out var error) || original is null)
        {
            race.LastError = error;
            return race;
        }
        race._originalText = snapshotJson;
        race._original = original;
        race._current = original.DeepClone() as JsonObject;
        race.PackageKey = ReadString(original["packageKey"]);
        if (race._current is null)
        {
            race.LastError = "The stored snapshot could not be copied.";
            return race;
        }
        race.IsLoaded = true;
        race.Persist();
        return race;
    }

    public string Get(string field)
    {
        return TryGet(field, out var value) ? value : "";
    }

    public bool TryGet(string field, out string value)
    {
        value = "";
        if (_current is null || !_current.ContainsKey(field))
            return false;
        value = Canonical(_current[field]);
        return true;
    }

    public bool SetField(string field, string value)
    {
        if (!IsLoaded || _current is null || !Editable.Contains(field))
            return false;
        value ??= "";
        if (Get(field) == value)
            return false;
        Push();
        if (field == "description" && value.Length == 0 && _original is not null && !_original.ContainsKey("description"))
            _current.Remove("description");
        else
            _current[field] = value;
        Persist();
        Changed?.Invoke();
        return true;
    }

    /// <summary>Stores export choices (start zone, icon path) that are not the name/model editors.</summary>
    public bool SetMeta(string field, string value)
    {
        if (!IsLoaded || _current is null || string.IsNullOrWhiteSpace(field) || field is "formatVersion" or "original" or "current")
            return false;
        value ??= "";
        if (Get(field) == value)
            return true;
        Push();
        _current[field] = value;
        Persist();
        Changed?.Invoke();
        return true;
    }

    public bool ChangeRaceId(int id)
    {
        if (!IsLoaded || _current is null || id < 0)
            return false;
        if (ReadInt(_current["raceId"]) == id)
            return false;
        Push();
        _current["raceId"] = id;
        Persist();
        Changed?.Invoke();
        return true;
    }

    public bool Undo() => Step(_undo, _redo);

    public bool Redo() => Step(_redo, _undo);

    public IReadOnlyList<RaceFieldDiff> Differences()
    {
        if (!IsLoaded || _original is null || _current is null)
            return [];
        var keys = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var property in _original)
            keys.Add(property.Key);
        if (_current.ContainsKey("description"))
            keys.Add("description");
        var list = new List<RaceFieldDiff>();
        foreach (var key in keys)
        {
            var original = _original.ContainsKey(key) ? Canonical(_original[key]) : "";
            var current = _current.ContainsKey(key) ? Canonical(_current[key]) : "";
            if (original == current)
                continue;
            list.Add(new RaceFieldDiff(key, Label(key), original, current));
        }
        return list;
    }

    private bool Step(Stack<string> from, Stack<string> to)
    {
        if (!IsLoaded || _current is null || from.Count == 0)
            return false;
        to.Push(_current.ToJsonString());
        if (JsonNode.Parse(from.Pop()) is not JsonObject parsed)
            return false;
        _current = parsed;
        Persist();
        Changed?.Invoke();
        return true;
    }

    private void Push()
    {
        if (_current is null)
            return;
        _undo.Push(_current.ToJsonString());
        _redo.Clear();
    }

    private void Load()
    {
        if (!File.Exists(StorePath))
            return;
        JsonObject? root;
        try
        {
            root = JsonNode.Parse(File.ReadAllText(StorePath)) as JsonObject;
        }
        catch (Exception)
        {
            LastError = "Metadata/race.json could not be read. It was not overwritten.";
            return;
        }
        if (root is null || ReadInt(root["formatVersion"]) != FormatVersion)
        {
            LastError = "Metadata/race.json format is not version 1. It was not overwritten.";
            return;
        }
        if (root["original"] is not JsonValue originalValue || !originalValue.TryGetValue<string>(out var originalText))
        {
            LastError = "Metadata/race.json does not contain the stored snapshot. It was not overwritten.";
            return;
        }
        if (!TryParseSnapshot(originalText, out var original, out _) || original is null)
        {
            LastError = "Metadata/race.json does not contain the stored snapshot. It was not overwritten.";
            return;
        }
        if (root["current"] is not JsonObject current)
        {
            LastError = "Metadata/race.json has no working copy. It was not overwritten.";
            return;
        }
        _originalText = originalText;
        _original = original;
        _current = current.DeepClone() as JsonObject;
        PackageKey = ReadString(root["packageKey"]);
        if (PackageKey.Length == 0)
            PackageKey = ReadString(original["packageKey"]);
        if (_current is null)
        {
            LastError = "Metadata/race.json could not be loaded. It was not overwritten.";
            return;
        }
        IsLoaded = true;
    }

    private void Persist()
    {
        if (_current is null || _originalText is null || StorePath.Length == 0)
            return;
        var directory = Path.GetDirectoryName(StorePath);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);
        var root = new JsonObject
        {
            ["formatVersion"] = FormatVersion,
            ["packageKey"] = PackageKey,
            ["original"] = _originalText,
            ["current"] = _current.DeepClone()
        };
        File.WriteAllText(StorePath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static bool TryParseSnapshot(string snapshotJson, out JsonObject? original, out string error)
    {
        original = null;
        try
        {
            if (JsonNode.Parse(snapshotJson) is not JsonObject parsed)
            {
                error = "The stored snapshot is not a JSON object.";
                return false;
            }
            original = parsed;
            error = "";
            return true;
        }
        catch (Exception)
        {
            error = "The stored snapshot is not valid JSON.";
            return false;
        }
    }

    private static int? ReadInt(JsonNode? node)
    {
        if (node is not JsonValue value)
            return null;
        if (value.TryGetValue<int>(out var number))
            return number;
        if (value.TryGetValue<long>(out var wide) && wide is >= int.MinValue and <= int.MaxValue)
            return (int)wide;
        return null;
    }

    private static string ReadString(JsonNode? node)
    {
        if (node is JsonValue value && value.TryGetValue<string>(out var text))
            return text ?? "";
        return "";
    }

    private static string Canonical(JsonNode? node)
    {
        if (node is null)
            return "";
        if (node is JsonValue value)
        {
            if (value.TryGetValue<string>(out var text))
                return text ?? "";
            if (value.TryGetValue<bool>(out var flag))
                return flag ? "true" : "false";
            if (value.TryGetValue<int>(out var number))
                return number.ToString(CultureInfo.InvariantCulture);
            if (value.TryGetValue<long>(out var wide))
                return wide.ToString(CultureInfo.InvariantCulture);
            if (value.TryGetValue<double>(out var real))
                return real.ToString("G17", CultureInfo.InvariantCulture);
        }
        return node.ToJsonString();
    }

    private static string Label(string field) => field switch
    {
        "name" => "Name",
        "description" => "Description",
        "faction" => "Faction",
        "maleModel" => "Male SD model",
        "femaleModel" => "Female SD model",
        "maleModelHd" => "Male HD model",
        "femaleModelHd" => "Female HD model",
        "modelDetail" => "Model detail",
        "raceId" => "Race id",
        "racialAbilities" => "Racial abilities",
        "notes" => "Notes",
        "animations" => "Animations",
        "armorFit" => "Armor fit",
        _ => field
    };
}
