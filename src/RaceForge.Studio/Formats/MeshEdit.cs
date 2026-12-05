using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RaceForge.Studio.Formats;

/// <summary>
/// Draw-time transform for one parsed mesh. The source M2 and skin are not inputs to the save path.
/// Rotation is degrees about the file origin, applied X, then Y, then Z, in the Z-up right-handed space.
/// Scale is per axis about that same origin. Row-vector order is scale, then rotation, then translation.
/// </summary>
public sealed record MeshEdit(bool Visible, Vector3 Position, Vector3 RotationDegrees, Vector3 Scale)
{
    public static MeshEdit Identity { get; } = new(true, Vector3.Zero, Vector3.Zero, Vector3.One);

    public Matrix4x4 DrawMatrix()
    {
        var radians = RotationDegrees * (MathF.PI / 180f);
        var scale = Matrix4x4.CreateScale(Scale);
        var rotation = Matrix4x4.CreateRotationX(radians.X)
            * Matrix4x4.CreateRotationY(radians.Y)
            * Matrix4x4.CreateRotationZ(radians.Z);
        var translation = Matrix4x4.CreateTranslation(Position);
        return scale * rotation * translation;
    }

    public Vector3 TransformPoint(Vector3 point) => Vector3.Transform(point, DrawMatrix());

    /// <summary>
    /// System.Numerics matrix which, after the viewport's transpose upload, is the inverse-transpose normal matrix.
    /// A singular scale (a zero axis) falls back to identity lighting.
    /// </summary>
    public static Matrix4x4 NormalMatrix(Matrix4x4 model)
    {
        if (!Matrix4x4.Invert(model, out var inverse))
            return Matrix4x4.Identity;
        return Matrix4x4.Transpose(inverse);
    }
}

public sealed class MeshEditHistory
{
    public const int FormatVersion = 1;
    public const string ProjectFileName = "model-edits.json";
    public const string SidecarSuffix = ".raceforge-edit.json";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    private readonly Dictionary<string, MeshEdit> _others = new(StringComparer.Ordinal);
    private readonly Stack<MeshEdit> _undo = new();
    private readonly Stack<MeshEdit> _redo = new();
    private MeshEdit _current;
    private bool _blocked;

    private MeshEditHistory(string storePath, string key, MeshEdit current, bool blocked, string? loadError)
    {
        StorePath = storePath;
        Key = key;
        _current = current;
        _blocked = blocked;
        LastError = loadError;
    }

    public string StorePath { get; }
    public string Key { get; }
    public MeshEdit Current => _current;
    public bool CanUndo => _undo.Count > 0 && !_blocked;
    public bool CanRedo => _redo.Count > 0 && !_blocked;
    public string? LastError { get; private set; }
    public event Action? Changed;

    public static string SidecarPath(string modelPath) => Path.GetFullPath(modelPath) + SidecarSuffix;

    public static (string StorePath, string Key) Locate(string modelPath, string? projectDirectory)
    {
        var full = Path.GetFullPath(modelPath);
        if (string.IsNullOrWhiteSpace(projectDirectory))
            return (SidecarPath(full), Path.GetFileName(full));

        var project = Path.GetFullPath(projectDirectory);
        var store = Path.Combine(project, "Metadata", ProjectFileName);
        var relative = Path.GetRelativePath(project, full);
        var outside = relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative);
        var key = outside ? full.Replace('\\', '/') : relative.Replace('\\', '/');
        return (store, key);
    }

    public static MeshEditHistory Open(string modelPath, string? projectDirectory)
    {
        var (store, key) = Locate(modelPath, projectDirectory);
        if (!File.Exists(store))
            return new MeshEditHistory(store, key, MeshEdit.Identity, blocked: false, loadError: null);

        MeshEditFile? document;
        try
        {
            document = JsonSerializer.Deserialize<MeshEditFile>(File.ReadAllText(store), Json);
        }
        catch (Exception ex)
        {
            return new MeshEditHistory(store, key, MeshEdit.Identity, blocked: true, $"Could not read {store}. {ex.Message}");
        }
        if (document is null)
            return new MeshEditHistory(store, key, MeshEdit.Identity, blocked: true, $"{store} is empty.");
        if (document.FormatVersion != FormatVersion)
        {
            return new MeshEditHistory(
                store,
                key,
                MeshEdit.Identity,
                blocked: true,
                $"{store} format version is {document.FormatVersion}. This build reads version {FormatVersion} only and did not change the file.");
        }

        var others = new Dictionary<string, MeshEdit>(StringComparer.Ordinal);
        MeshEdit current = MeshEdit.Identity;
        foreach (var (entryKey, dto) in document.Meshes)
        {
            if (!TryConvert(dto, out var edit, out var error))
            {
                return new MeshEditHistory(store, key, MeshEdit.Identity, blocked: true, $"{store} entry \"{entryKey}\" {error} The file was not changed.");
            }
            if (string.Equals(entryKey, key, StringComparison.Ordinal))
                current = edit;
            else
                others[entryKey] = edit;
        }

        var history = new MeshEditHistory(store, key, current, blocked: false, loadError: null);
        foreach (var pair in others)
            history._others[pair.Key] = pair.Value;
        return history;
    }

    public bool Commit(MeshEdit next)
    {
        if (_blocked)
            return false;
        if (next == _current)
            return false;
        _undo.Push(_current);
        _redo.Clear();
        _current = next;
        Persist();
        Changed?.Invoke();
        return true;
    }

    public bool Undo()
    {
        if (!CanUndo)
            return false;
        _redo.Push(_current);
        _current = _undo.Pop();
        Persist();
        Changed?.Invoke();
        return true;
    }

    public bool Redo()
    {
        if (!CanRedo)
            return false;
        _undo.Push(_current);
        _current = _redo.Pop();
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
            var document = new MeshEditFile { FormatVersion = FormatVersion };
            foreach (var pair in _others)
                document.Meshes[pair.Key] = ToDto(pair.Value);
            document.Meshes[Key] = ToDto(_current);
            File.WriteAllText(StorePath, JsonSerializer.Serialize(document, Json));
            LastError = null;
        }
        catch (Exception ex)
        {
            LastError = $"Could not write {StorePath}. {ex.Message}";
        }
    }

    private static bool TryConvert(MeshEditDto dto, out MeshEdit edit, out string error)
    {
        edit = MeshEdit.Identity;
        if (!TryVector(dto.Position, "position", out var position, out error))
            return false;
        if (!TryVector(dto.RotationDegrees, "rotationDegrees", out var rotation, out error))
            return false;
        if (!TryVector(dto.Scale, "scale", out var scale, out error))
            return false;
        edit = new MeshEdit(dto.Visible, position, rotation, scale);
        return true;
    }

    private static bool TryVector(float[]? values, string name, out Vector3 vector, out string error)
    {
        vector = Vector3.Zero;
        if (values is null || values.Length != 3)
        {
            error = $"has a {name} that is not three numbers.";
            return false;
        }
        if (!float.IsFinite(values[0]) || !float.IsFinite(values[1]) || !float.IsFinite(values[2]))
        {
            error = $"has a non-finite {name}.";
            return false;
        }
        vector = new Vector3(values[0], values[1], values[2]);
        error = "";
        return true;
    }

    private static MeshEditDto ToDto(MeshEdit edit) => new()
    {
        Visible = edit.Visible,
        Position = [edit.Position.X, edit.Position.Y, edit.Position.Z],
        RotationDegrees = [edit.RotationDegrees.X, edit.RotationDegrees.Y, edit.RotationDegrees.Z],
        Scale = [edit.Scale.X, edit.Scale.Y, edit.Scale.Z]
    };

    public static bool TryParseNumber(string? text, out float value)
    {
        var trimmed = text?.Trim() ?? "";
        if (float.TryParse(trimmed, NumberStyles.Float, CultureInfo.CurrentCulture, out value) && float.IsFinite(value))
            return true;
        return float.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);
    }
}

public sealed class MeshEditFile
{
    public int FormatVersion { get; set; } = MeshEditHistory.FormatVersion;
    public Dictionary<string, MeshEditDto> Meshes { get; set; } = new();
}

public sealed class MeshEditDto
{
    public bool Visible { get; set; } = true;
    public float[] Position { get; set; } = [0f, 0f, 0f];
    public float[] RotationDegrees { get; set; } = [0f, 0f, 0f];
    public float[] Scale { get; set; } = [1f, 1f, 1f];
}
