using System.Numerics;
using System.Text.Json;

namespace RaceForge.Studio.Formats;

/// <summary>
/// Armor drawn onto the model in the viewer. The patch is stored in the project.
/// The source .m2 is not rewritten. A smaller camera distance makes the patch smaller.
/// </summary>
public static class ArmorPaint
{
    public const string PathToken = "raceforge:paint";
    public const float BrushPixels = 18f;

    public static float WorldRadius(float pixels, float distance, float viewHeight)
    {
        if (viewHeight < 1f)
            viewHeight = 1f;
        if (distance < 0.05f)
            distance = 0.05f;
        var worldHeight = 2f * distance * MathF.Tan(MathF.PI / 8f);
        return Math.Max(0.001f, pixels * worldHeight / viewHeight);
    }

    public static ModelMesh Stamp(Vector3 point, Vector3 normal, float radius)
    {
        var length = normal.Length();
        var n = length < 0.0001f ? Vector3.UnitZ : normal / length;
        var helper = MathF.Abs(n.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX;
        var u = Vector3.Normalize(Vector3.Cross(helper, n));
        var v = Vector3.Cross(n, u);
        var center = point + n * 0.002f;
        Vector3[] corners =
        [
            center,
            center + u * radius,
            center + v * radius,
            center - u * radius,
            center - v * radius
        ];
        var positions = new float[corners.Length * 3];
        var normals = new float[corners.Length * 3];
        for (var i = 0; i < corners.Length; i++)
        {
            positions[i * 3] = corners[i].X;
            positions[i * 3 + 1] = corners[i].Y;
            positions[i * 3 + 2] = corners[i].Z;
            normals[i * 3] = n.X;
            normals[i * 3 + 1] = n.Y;
            normals[i * 3 + 2] = n.Z;
        }
        uint[] indices = [0, 1, 2, 0, 2, 3, 0, 3, 4, 0, 4, 1];
        return Mesh(positions, normals, indices);
    }

    public static ModelMesh Merge(ModelMesh? existing, ModelMesh stamp)
    {
        if (existing is null || existing.Positions.Length == 0)
            return stamp;
        var positions = new float[existing.Positions.Length + stamp.Positions.Length];
        var normals = new float[existing.Normals.Length + stamp.Normals.Length];
        existing.Positions.CopyTo(positions, 0);
        stamp.Positions.CopyTo(positions, existing.Positions.Length);
        existing.Normals.CopyTo(normals, 0);
        stamp.Normals.CopyTo(normals, existing.Normals.Length);
        var shift = (uint)(existing.Positions.Length / 3);
        var indices = new uint[existing.Indices.Length + stamp.Indices.Length];
        existing.Indices.CopyTo(indices, 0);
        for (var i = 0; i < stamp.Indices.Length; i++)
            indices[existing.Indices.Length + i] = stamp.Indices[i] + shift;
        return Mesh(positions, normals, indices);
    }

    public static string PathFor(string projectDirectory, string slotId) =>
        Path.Combine(Path.GetFullPath(projectDirectory), "Armor", "paint-" + slotId + ".json");

    public static void Save(string projectDirectory, string slotId, ModelMesh mesh)
    {
        var path = PathFor(projectDirectory, slotId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var document = new PaintFile
        {
            Positions = mesh.Positions,
            Indices = mesh.Indices
        };
        File.WriteAllText(path, JsonSerializer.Serialize(document));
    }

    public static ModelMesh? Load(string projectDirectory, string slotId)
    {
        var path = PathFor(projectDirectory, slotId);
        if (!File.Exists(path))
            return null;
        try
        {
            var document = JsonSerializer.Deserialize<PaintFile>(File.ReadAllText(path));
            if (document?.Positions is null || document.Indices is null || document.Positions.Length < 9 || document.Indices.Length < 3)
                return null;
            var normals = new float[document.Positions.Length];
            return Mesh(document.Positions, normals, document.Indices);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static ModelMesh Mesh(float[] positions, float[] normals, uint[] indices)
    {
        var count = positions.Length / 3;
        return new ModelMesh
        {
            SourcePath = PathToken,
            SkinPath = PathToken,
            Name = "Drawn armor",
            Version = 0,
            Positions = positions,
            Normals = normals,
            Indices = indices,
            BoundsMin = Vector3.Zero,
            BoundsMax = Vector3.One,
            Sequences = [],
            Bones = [],
            Uvs = new float[count * 2],
            BoneWeights = new byte[count * 4],
            BoneIndices = new byte[count * 4],
            Notes = ["Drawn on the model in the viewer. It is not an item from the client, and the source model was not rewritten."]
        };
    }

    private sealed class PaintFile
    {
        public float[]? Positions { get; set; }
        public uint[]? Indices { get; set; }
    }
}

public readonly record struct TriangleKey(uint A, uint B, uint C)
{
    public static TriangleKey From(uint a, uint b, uint c)
    {
        if (a > b)
            (a, b) = (b, a);
        if (b > c)
            (b, c) = (c, b);
        if (a > b)
            (a, b) = (b, a);
        return new TriangleKey(a, b, c);
    }
}

/// <summary>
/// Hides triangles in the view. The source model is not rewritten.
/// </summary>
public static class MeshErase
{
    public static void Collect(HashSet<TriangleKey> erased, float[] positions, uint[] indices, Vector3 point, float radius)
    {
        var limit = radius * radius;
        for (var i = 0; i + 2 < indices.Length; i += 3)
        {
            var a = At(positions, indices[i]);
            var b = At(positions, indices[i + 1]);
            var c = At(positions, indices[i + 2]);
            var center = (a + b + c) / 3f;
            if (Vector3.DistanceSquared(center, point) <= limit)
                erased.Add(TriangleKey.From(indices[i], indices[i + 1], indices[i + 2]));
        }
    }

    public static uint[] Filter(uint[] indices, IReadOnlySet<TriangleKey> erased)
    {
        var kept = new List<uint>(indices.Length);
        for (var i = 0; i + 2 < indices.Length; i += 3)
        {
            if (erased.Contains(TriangleKey.From(indices[i], indices[i + 1], indices[i + 2])))
                continue;
            kept.Add(indices[i]);
            kept.Add(indices[i + 1]);
            kept.Add(indices[i + 2]);
        }
        return kept.ToArray();
    }

    public static HashSet<TriangleKey> Load(string? projectDirectory, string? modelPath)
    {
        var erased = new HashSet<TriangleKey>();
        if (string.IsNullOrWhiteSpace(projectDirectory) || string.IsNullOrWhiteSpace(modelPath))
            return erased;
        var path = Path.Combine(projectDirectory, "Edits", "hidden-triangles.json");
        if (!File.Exists(path))
            return erased;
        try
        {
            var document = JsonSerializer.Deserialize<ErasedFile>(File.ReadAllText(path));
            if (document?.Model != Path.GetFullPath(modelPath) || document.Triangles is null)
                return erased;
            foreach (var triangle in document.Triangles)
            {
                if (triangle.Length == 3)
                    erased.Add(TriangleKey.From(triangle[0], triangle[1], triangle[2]));
            }
        }
        catch (Exception)
        {
            return erased;
        }
        return erased;
    }

    public static void Save(string? projectDirectory, string modelPath, IReadOnlySet<TriangleKey> erased)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory))
            return;
        var path = Path.Combine(projectDirectory, "Edits", "hidden-triangles.json");
        if (erased.Count == 0)
        {
            if (File.Exists(path))
                File.Delete(path);
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var document = new ErasedFile
        {
            Model = Path.GetFullPath(modelPath),
            Triangles = erased.Select(key => new[] { key.A, key.B, key.C }).ToList()
        };
        File.WriteAllText(path, JsonSerializer.Serialize(document));
    }

    private sealed class ErasedFile
    {
        public string? Model { get; set; }
        public List<uint[]>? Triangles { get; set; }
    }

    private static Vector3 At(float[] positions, uint index)
    {
        var o = (int)index * 3;
        if (o < 0 || o + 2 >= positions.Length)
            return Vector3.Zero;
        return new Vector3(positions[o], positions[o + 1], positions[o + 2]);
    }
}
