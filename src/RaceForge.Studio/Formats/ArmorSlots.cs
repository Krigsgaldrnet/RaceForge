using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RaceForge.Studio.Formats;

/// <summary>
/// Wrath paperdoll slots from Head through Ranged, with Tabard appended after Ranged.
/// Existing ids are not renumbered. These ids are paperdoll slots, not M2 attachment bones.
/// </summary>
public sealed record ArmorSlot(string Id, string Label)
{
    public static IReadOnlyList<ArmorSlot> All { get; } =
    [
        new("head", "Head"),
        new("neck", "Neck"),
        new("shoulder", "Shoulder"),
        new("shirt", "Shirt"),
        new("chest", "Chest"),
        new("waist", "Waist"),
        new("legs", "Legs"),
        new("feet", "Feet"),
        new("wrist", "Wrist"),
        new("hands", "Hands"),
        new("finger1", "Finger 1"),
        new("finger2", "Finger 2"),
        new("trinket1", "Trinket 1"),
        new("trinket2", "Trinket 2"),
        new("back", "Back"),
        new("mainhand", "Main hand"),
        new("offhand", "Off hand"),
        new("ranged", "Ranged"),
        new("tabard", "Tabard"),
        new("sheath-main", "Sheath: weapon on the back"),
        new("sheath-off", "Sheath: off hand on the back"),
        new("sheath-shield", "Sheath: shield on the back"),
        new("sheath-hip-left", "Sheath: left hip"),
        new("sheath-hip-right", "Sheath: right hip"),
        new("shoulder-right", "Shoulder: second (right)")
    ];

    public bool IsSheath => Id.StartsWith("sheath-", StringComparison.Ordinal);

    public static ArmorSlot Head { get; } = All[0];

    private static readonly Dictionary<string, ArmorSlot> ById =
        All.ToDictionary(slot => slot.Id, StringComparer.Ordinal);

    public static bool IsKnown(string id) => ById.ContainsKey(id);

    public override string ToString() => Label;
}

/// <param name="StaysStill">False (the default): the piece rides on the bone under it when the body moves. True: it stays where it was placed.</param>
public sealed record ArmorSlotState(Vector3 Position, Vector3 RotationDegrees, Vector3 Scale, string? ModelPath, bool StaysStill = false)
{
    public static ArmorSlotState Empty { get; } = new(Vector3.Zero, Vector3.Zero, Vector3.One, null);

    public bool IsEmpty =>
        ModelPath is null
        && Position == Vector3.Zero
        && RotationDegrees == Vector3.Zero
        && Scale == Vector3.One;

    public MeshEdit ToEdit() => new(true, Position, RotationDegrees, Scale);
}

/// <summary>A piece to draw on the body. Texture is optional; Glow adds it as light, the way spell effects look.</summary>
public readonly record struct SlotDraw(string Id, ModelMesh Mesh, Matrix4x4 World, DecodedTexture? Texture = null, bool Glow = false);

public static class ArmorSlotDraw
{
    /// <summary>
    /// Slot-local transform, then the character mesh transform. Row-vector order.
    /// </summary>
    public static Matrix4x4 Matrix(MeshEdit character, ArmorSlotState slot) =>
        slot.ToEdit().DrawMatrix() * character.DrawMatrix();
}

public sealed class ArmorSlotHistory
{
    public const int FormatVersion = 1;
    public const string RelativePath = "Armor/slot-offsets.json";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly Dictionary<string, ArmorSlotState> _slots = new(StringComparer.Ordinal);
    private readonly Stack<Dictionary<string, ArmorSlotState>> _undo = new();
    private readonly Stack<Dictionary<string, ArmorSlotState>> _redo = new();
    private bool _blocked;

    private ArmorSlotHistory(string storePath, bool blocked, string? loadError)
    {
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

    public static string PathFor(string projectDirectory) =>
        Path.Combine(Path.GetFullPath(projectDirectory), "Armor", "slot-offsets.json");

    public ArmorSlotState Get(string slotId) =>
        _slots.TryGetValue(slotId, out var state) ? state : ArmorSlotState.Empty;

    public static ArmorSlotHistory Open(string? projectDirectory)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory))
        {
            return new ArmorSlotHistory("", blocked: true, "Open a project before editing armor slots. Slot offsets are stored in the project.");
        }

        var store = PathFor(projectDirectory);
        if (!File.Exists(store))
            return new ArmorSlotHistory(store, blocked: false, loadError: null);

        ArmorSlotFile? document;
        try
        {
            document = JsonSerializer.Deserialize<ArmorSlotFile>(File.ReadAllText(store), Json);
        }
        catch (Exception ex)
        {
            return new ArmorSlotHistory(store, blocked: true, $"Could not read {store}. {ex.Message}");
        }
        if (document is null)
            return new ArmorSlotHistory(store, blocked: true, $"{store} is empty.");
        if (document.FormatVersion != FormatVersion)
        {
            return new ArmorSlotHistory(
                store,
                blocked: true,
                $"{store} format version is {document.FormatVersion}. This build reads version {FormatVersion} only and did not change the file.");
        }

        var history = new ArmorSlotHistory(store, blocked: false, loadError: null);
        foreach (var (id, dto) in document.Slots)
        {
            if (!ArmorSlot.IsKnown(id))
            {
                return new ArmorSlotHistory(store, blocked: true, $"{store} has \"{id}\", which is not a slot this build knows. The file was not changed.");
            }
            if (!TryConvert(dto, out var state, out var error))
            {
                return new ArmorSlotHistory(store, blocked: true, $"{store} slot \"{id}\" {error} The file was not changed.");
            }
            if (!state.IsEmpty)
                history._slots[id] = state;
        }
        return history;
    }

    public bool Commit(string slotId, ArmorSlotState next)
    {
        if (_blocked || !ArmorSlot.IsKnown(slotId))
            return false;
        if (Get(slotId) == next)
            return false;
        _undo.Push(Copy(_slots));
        _redo.Clear();
        if (next.IsEmpty)
            _slots.Remove(slotId);
        else
            _slots[slotId] = next;
        Persist();
        Changed?.Invoke();
        return true;
    }

    /// <summary>Shows a state while a handle is dragged: no undo step and no save until <see cref="Commit"/>.</summary>
    public void Preview(string slotId, ArmorSlotState state)
    {
        if (!_blocked && ArmorSlot.IsKnown(slotId))
            _slots[slotId] = state;
    }

    public bool Undo()
    {
        if (!CanUndo)
            return false;
        _redo.Push(Copy(_slots));
        _slots.Clear();
        foreach (var pair in _undo.Pop())
            _slots[pair.Key] = pair.Value;
        Persist();
        Changed?.Invoke();
        return true;
    }

    public bool Redo()
    {
        if (!CanRedo)
            return false;
        _undo.Push(Copy(_slots));
        _slots.Clear();
        foreach (var pair in _redo.Pop())
            _slots[pair.Key] = pair.Value;
        Persist();
        Changed?.Invoke();
        return true;
    }

    private void Persist()
    {
        try
        {
            var directory = Path.GetDirectoryName(StorePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            var document = new ArmorSlotFile { FormatVersion = FormatVersion };
            foreach (var pair in _slots.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                document.Slots[pair.Key] = ToDto(pair.Value);
            File.WriteAllText(StorePath, JsonSerializer.Serialize(document, Json));
            LastError = null;
        }
        catch (Exception ex)
        {
            LastError = $"Could not write {StorePath}. {ex.Message}";
        }
    }

    private static Dictionary<string, ArmorSlotState> Copy(Dictionary<string, ArmorSlotState> source) =>
        new(source, StringComparer.Ordinal);

    private static bool TryConvert(ArmorSlotDto dto, out ArmorSlotState state, out string error)
    {
        state = ArmorSlotState.Empty;
        if (!TryVector(dto.Position, "position", Vector3.Zero, out var position, out error))
            return false;
        if (!TryVector(dto.RotationDegrees, "rotationDegrees", Vector3.Zero, out var rotation, out error))
            return false;
        if (!TryVector(dto.Scale, "scale", Vector3.One, out var scale, out error))
            return false;
        var path = string.IsNullOrWhiteSpace(dto.ModelPath) ? null : dto.ModelPath;
        state = new ArmorSlotState(position, rotation, scale, path, dto.StaysStill == true);
        return true;
    }

    private static bool TryVector(float[]? values, string name, Vector3 fallback, out Vector3 vector, out string error)
    {
        if (values is null)
        {
            vector = fallback;
            error = "";
            return true;
        }
        if (values.Length != 3 || !float.IsFinite(values[0]) || !float.IsFinite(values[1]) || !float.IsFinite(values[2]))
        {
            vector = fallback;
            error = $"has a {name} that is not three finite numbers.";
            return false;
        }
        vector = new Vector3(values[0], values[1], values[2]);
        error = "";
        return true;
    }

    private static ArmorSlotDto ToDto(ArmorSlotState state) => new()
    {
        Position = [state.Position.X, state.Position.Y, state.Position.Z],
        RotationDegrees = [state.RotationDegrees.X, state.RotationDegrees.Y, state.RotationDegrees.Z],
        Scale = [state.Scale.X, state.Scale.Y, state.Scale.Z],
        ModelPath = state.ModelPath,
        StaysStill = state.StaysStill ? true : null
    };
}

public sealed class ArmorSlotFile
{
    public int FormatVersion { get; set; } = ArmorSlotHistory.FormatVersion;
    public Dictionary<string, ArmorSlotDto> Slots { get; set; } = new();
}

public sealed class ArmorSlotDto
{
    public float[]? Position { get; set; }
    public float[]? RotationDegrees { get; set; }
    public float[]? Scale { get; set; }
    public string? ModelPath { get; set; }
    public bool? StaysStill { get; set; }
}
