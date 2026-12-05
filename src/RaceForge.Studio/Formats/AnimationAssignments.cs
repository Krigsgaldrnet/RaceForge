using System.Text.Json;
using System.Text.Json.Serialization;

namespace RaceForge.Studio.Formats;

public sealed record AnimationSequence(int Index, ushort Id, ushort VariationIndex, string? Name, uint DurationMs = 0, uint Flags = 0, ushort AliasNext = 0)
{
    public bool KeysInFile => (Flags & BoneTrackPlayback.InFileFlag) != 0;

    public string Label => Name is null ? Id.ToString(System.Globalization.CultureInfo.InvariantCulture) : $"{Id} {Name}";

    public string MenuLabel => KeysInFile
        ? $"{Label}, {DurationMs} ms, keys in this file"
        : $"{Label}, {DurationMs} ms, keys not in this file";

    public override string ToString() => MenuLabel;
}

/// <summary>
/// Character animation roles taken from the WotLK AnimationData names.
/// A role with no sequence from the open file is missing. Nothing is invented to fill it.
/// </summary>
public sealed record CharacterSlot(string Id, ushort AnimationId, string Name)
{
    public static CharacterSlot Stand { get; } = Required("stand", 0);
    public static CharacterSlot Walk { get; } = Required("walk", 4);
    public static CharacterSlot AttackUnarmed { get; } = Required("attack-unarmed", 16);

    public static IReadOnlyList<CharacterSlot> Essential { get; } = [Stand, Walk, AttackUnarmed];

    /// <summary>Every role a sequence can be given. The three essential ones come first.</summary>
    public static IReadOnlyList<CharacterSlot> All { get; } = BuildAll();

    private static readonly Dictionary<string, CharacterSlot> ById =
        All.ToDictionary(slot => slot.Id, StringComparer.Ordinal);

    public static bool IsEssential(string id) => Essential.Any(slot => slot.Id == id);

    public static bool IsKnown(string id) => ById.ContainsKey(id);

    private static List<CharacterSlot> BuildAll()
    {
        (string Id, ushort Animation)[] extra =
        [
            ("run", 5), ("walk-backwards", 13), ("swim", 42), ("swim-idle", 41),
            ("jump-start", 37), ("jump", 38), ("jump-end", 39), ("fall", 40),
            ("death", 1), ("dead", 6), ("hit", 8), ("critical-hit", 10), ("stun", 14), ("kneel", 115),
            ("attack-1h", 17), ("attack-2h", 18), ("attack-2h-large", 19), ("attack-off", 20),
            ("attack-bow", 46), ("attack-rifle", 110), ("attack-thrown", 107),
            ("parry-unarmed", 21), ("parry-1h", 22), ("parry-2h", 23), ("shield-block", 24), ("dodge", 30),
            ("ready-unarmed", 25), ("ready-1h", 26), ("ready-2h", 27), ("ready-bow", 29),
            ("sheath", 89), ("sheath-hip", 90), ("spell-ready", 51), ("spell-directed", 53), ("spell-omni", 54),
            ("battle-roar", 55), ("mount", 91), ("sit", 97), ("sleep", 71), ("loot", 50),
            ("talk", 60), ("eat", 61), ("work", 62), ("bow", 66), ("wave", 67), ("cheer", 68), ("dance", 69),
            ("laugh", 70), ("rude", 73), ("roar", 74), ("kiss", 76), ("cry", 77), ("chicken", 78), ("beg", 79),
            ("applaud", 80), ("shout", 81), ("flex", 82), ("shy", 83), ("point", 84), ("salute", 113)
        ];
        var list = new List<CharacterSlot>(Essential);
        foreach (var (id, animation) in extra)
        {
            var name = AnimationNames.NameFor(animation);
            if (name is not null && list.All(slot => slot.AnimationId != animation))
                list.Add(new CharacterSlot(id, animation, name));
        }
        return list;
    }

    public override string ToString() => Name;

    private static CharacterSlot Required(string id, ushort animationId)
    {
        var name = AnimationNames.NameFor(animationId)
            ?? throw new InvalidOperationException($"Animation id {animationId} has no WotLK name.");
        return new CharacterSlot(id, animationId, name);
    }
}

public sealed class AnimationAssignmentHistory
{
    public const int FormatVersion = 1;
    public const string RelativePath = "Metadata/animation-assignments.json";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly Dictionary<string, ushort> _slots = new(StringComparer.Ordinal);
    private readonly Stack<Dictionary<string, ushort>> _undo = new();
    private readonly Stack<Dictionary<string, ushort>> _redo = new();
    private bool _blocked;

    private AnimationAssignmentHistory(string storePath, bool blocked, string? loadError)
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
        Path.Combine(Path.GetFullPath(projectDirectory), "Metadata", "animation-assignments.json");

    public static AnimationAssignmentHistory Open(string? projectDirectory)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory))
        {
            return new AnimationAssignmentHistory("", blocked: true, "Open a project before assigning sequences. Assignments are stored in the project.");
        }

        var store = PathFor(projectDirectory);
        if (!File.Exists(store))
            return new AnimationAssignmentHistory(store, blocked: false, loadError: null);

        AnimationAssignmentFile? document;
        try
        {
            document = JsonSerializer.Deserialize<AnimationAssignmentFile>(File.ReadAllText(store), Json);
        }
        catch (Exception ex)
        {
            return new AnimationAssignmentHistory(store, blocked: true, $"Could not read {store}. {ex.Message} The file was not changed.");
        }
        if (document is null)
            return new AnimationAssignmentHistory(store, blocked: true, $"{store} is empty. The file was not changed.");
        if (document.FormatVersion != FormatVersion)
        {
            return new AnimationAssignmentHistory(
                store,
                blocked: true,
                $"{store} format version is {document.FormatVersion}. This build reads version {FormatVersion} only and did not change the file.");
        }

        var history = new AnimationAssignmentHistory(store, blocked: false, loadError: null);
        foreach (var pair in document.Slots)
        {
            if (!CharacterSlot.IsKnown(pair.Key) || pair.Value < 0 || pair.Value > ushort.MaxValue)
            {
                return new AnimationAssignmentHistory(
                    store,
                    blocked: true,
                    $"{store} slot \"{pair.Key}\" is not a character role this build knows or the animation id does not fit in a uint16. The file was not changed.");
            }
            history._slots[pair.Key] = (ushort)pair.Value;
        }
        return history;
    }

    public ushort? Get(string slotId) => _slots.TryGetValue(slotId, out var id) ? id : null;

    public bool Assign(string slotId, ushort animationId)
    {
        if (_blocked || !CharacterSlot.IsKnown(slotId))
            return false;
        if (_slots.TryGetValue(slotId, out var current) && current == animationId)
            return false;
        _undo.Push(Copy(_slots));
        _redo.Clear();
        _slots[slotId] = animationId;
        Persist();
        Changed?.Invoke();
        return true;
    }

    /// <summary>Gives every listed role its sequence in one undo step. Returns how many roles changed.</summary>
    public int AssignMany(IReadOnlyList<(string SlotId, ushort AnimationId)> pairs)
    {
        if (_blocked)
            return 0;
        var before = Copy(_slots);
        var changed = 0;
        foreach (var (slotId, animationId) in pairs)
        {
            if (!CharacterSlot.IsKnown(slotId))
                continue;
            if (_slots.TryGetValue(slotId, out var current) && current == animationId)
                continue;
            _slots[slotId] = animationId;
            changed++;
        }
        if (changed == 0)
            return 0;
        _undo.Push(before);
        _redo.Clear();
        Persist();
        Changed?.Invoke();
        return changed;
    }

    public bool Clear(string slotId)
    {
        if (_blocked || !_slots.ContainsKey(slotId))
            return false;
        _undo.Push(Copy(_slots));
        _redo.Clear();
        _slots.Remove(slotId);
        Persist();
        Changed?.Invoke();
        return true;
    }

    public bool Undo()
    {
        if (!CanUndo)
            return false;
        _redo.Push(Copy(_slots));
        Replace(_undo.Pop());
        Persist();
        Changed?.Invoke();
        return true;
    }

    public bool Redo()
    {
        if (!CanRedo)
            return false;
        _undo.Push(Copy(_slots));
        Replace(_redo.Pop());
        Persist();
        Changed?.Invoke();
        return true;
    }

    public IReadOnlyList<CharacterSlot> Missing(IReadOnlyList<AnimationSequence> sequences)
    {
        var present = sequences.Select(sequence => sequence.Id).ToHashSet();
        var missing = new List<CharacterSlot>();
        foreach (var slot in CharacterSlot.Essential)
        {
            if (!_slots.TryGetValue(slot.Id, out var assigned) || !present.Contains(assigned))
                missing.Add(slot);
        }
        return missing;
    }

    private void Replace(Dictionary<string, ushort> source)
    {
        _slots.Clear();
        foreach (var pair in source)
            _slots[pair.Key] = pair.Value;
    }

    private static Dictionary<string, ushort> Copy(Dictionary<string, ushort> source) =>
        new(source, StringComparer.Ordinal);

    private void Persist()
    {
        try
        {
            var directory = Path.GetDirectoryName(StorePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            var document = new AnimationAssignmentFile { FormatVersion = FormatVersion };
            foreach (var pair in _slots.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                document.Slots[pair.Key] = pair.Value;
            File.WriteAllText(StorePath, JsonSerializer.Serialize(document, Json));
            LastError = null;
        }
        catch (Exception ex)
        {
            LastError = $"Could not write {StorePath}. {ex.Message}";
        }
    }
}

public sealed class AnimationAssignmentFile
{
    public int FormatVersion { get; set; } = AnimationAssignmentHistory.FormatVersion;
    public Dictionary<string, int> Slots { get; set; } = new();
}
