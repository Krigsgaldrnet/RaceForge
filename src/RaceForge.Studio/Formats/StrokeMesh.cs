using System.Numerics;
using System.Text.Json;

namespace RaceForge.Studio.Formats;

/// <summary>
/// A line or a spike drawn in 3D on the model. Points are stored in the model's rest pose with the
/// surface normal under each one and the nearest mesh vertex, so the shape can follow a pose.
/// </summary>
public sealed class Stroke3D
{
    public const string ShapeLine = "line";
    public const string ShapeSpike = "spike";

    public int Id { get; set; }
    public string Shape { get; set; } = ShapeLine;
    /// <summary>Six numbers per point: position, then surface normal.</summary>
    public List<float> Points { get; set; } = [];
    /// <summary>Nearest mesh vertex for each point.</summary>
    public List<int> Anchors { get; set; } = [];
    public float Radius { get; set; } = 0.02f;
    /// <summary>How far the center of the line floats above the surface, in radiuses.</summary>
    public float Lift { get; set; } = 0.4f;
    public bool PointyStart { get; set; }
    public bool PointyEnd { get; set; } = true;
    /// <summary>The share of the line that narrows toward a pointy end, from 0.05 to 1.</summary>
    public float TipLength { get; set; } = 0.35f;
    /// <summary>Spike length in model units.</summary>
    public float Length { get; set; } = 0.15f;
    public int Sides { get; set; } = 10;
    public byte R { get; set; } = 220;
    public byte G { get; set; } = 220;
    public byte B { get; set; } = 220;
    public float Opacity { get; set; } = 1f;
    public float Metal { get; set; }
    public float Glow { get; set; }

    public int PointCount => Points.Count / 6;

    public string Label => Shape == ShapeSpike
        ? $"Spike {Id}  ·  length {Length:0.###}, width {Radius * 2:0.###}"
        : $"Line {Id}  ·  {PointCount} points, width {Radius * 2:0.###}";

    public override string ToString() => Label;
}

/// <summary>Turns 3D strokes into triangles. Twelve floats per vertex: position, normal, color with opacity, metal, glow.</summary>
public static class StrokeMesh
{
    public const int VertexFloats = 12;
    public const string RelativeFolder = "Paint";

    public static (float[] Vertices, uint[] Indices) Build(IReadOnlyList<Stroke3D> strokes, float[]? restPositions, float[]? drawnPositions)
    {
        var vertices = new List<float>();
        var indices = new List<uint>();
        foreach (var stroke in strokes)
        {
            var points = new List<(Vector3 Position, Vector3 Normal)>();
            for (var i = 0; i < stroke.PointCount; i++)
            {
                var position = new Vector3(stroke.Points[i * 6], stroke.Points[i * 6 + 1], stroke.Points[i * 6 + 2]);
                var normal = new Vector3(stroke.Points[i * 6 + 3], stroke.Points[i * 6 + 4], stroke.Points[i * 6 + 5]);
                if (restPositions is not null && drawnPositions is not null && !ReferenceEquals(restPositions, drawnPositions) && i < stroke.Anchors.Count)
                {
                    var anchor = stroke.Anchors[i] * 3;
                    if (anchor >= 0 && anchor + 2 < restPositions.Length && anchor + 2 < drawnPositions.Length)
                    {
                        position += new Vector3(
                            drawnPositions[anchor] - restPositions[anchor],
                            drawnPositions[anchor + 1] - restPositions[anchor + 1],
                            drawnPositions[anchor + 2] - restPositions[anchor + 2]);
                    }
                }
                points.Add((position, normal.LengthSquared() < 1e-8f ? Vector3.UnitZ : Vector3.Normalize(normal)));
            }
            if (points.Count == 0)
                continue;
            if (stroke.Shape == Stroke3D.ShapeSpike)
                AddSpike(vertices, indices, stroke, points[0].Position, points[0].Normal);
            else
                AddLine(vertices, indices, stroke, points);
        }
        return (vertices.ToArray(), indices.ToArray());
    }

    /// <summary>The radius of a line at a point along it, from 0 at the start to 1 at the end.</summary>
    public static float Profile(Stroke3D stroke, float along)
    {
        var tip = Math.Clamp(stroke.TipLength, 0.05f, 1f);
        var scale = 1f;
        if (stroke.PointyEnd && along > 1f - tip)
            scale = MathF.Min(scale, (1f - along) / tip);
        if (stroke.PointyStart && along < tip)
            scale = MathF.Min(scale, along / tip);
        return stroke.Radius * Math.Clamp(scale, 0f, 1f);
    }

    private static void AddLine(List<float> vertices, List<uint> indices, Stroke3D stroke, List<(Vector3 Position, Vector3 Normal)> points)
    {
        var path = Smooth(points);
        if (path.Count < 2)
            return;
        var sides = Math.Clamp(stroke.Sides, 3, 24);
        var lengths = new float[path.Count];
        for (var i = 1; i < path.Count; i++)
            lengths[i] = lengths[i - 1] + Vector3.Distance(path[i].Position, path[i - 1].Position);
        var total = lengths[^1];
        if (total < 1e-6f)
            return;
        var first = (uint)(vertices.Count / VertexFloats);
        for (var i = 0; i < path.Count; i++)
        {
            var tangent = i == 0
                ? path[1].Position - path[0].Position
                : i == path.Count - 1 ? path[i].Position - path[i - 1].Position : path[i + 1].Position - path[i - 1].Position;
            tangent = tangent.LengthSquared() < 1e-12f ? Vector3.UnitX : Vector3.Normalize(tangent);
            var up = path[i].Normal - tangent * Vector3.Dot(path[i].Normal, tangent);
            up = up.LengthSquared() < 1e-8f ? Perpendicular(tangent) : Vector3.Normalize(up);
            var side = Vector3.Cross(tangent, up);
            var radius = Profile(stroke, lengths[i] / total);
            var center = path[i].Position + path[i].Normal * (stroke.Radius * stroke.Lift);
            for (var k = 0; k < sides; k++)
            {
                var angle = k * MathF.Tau / sides;
                var outward = up * MathF.Cos(angle) + side * MathF.Sin(angle);
                AddVertex(vertices, stroke, center + outward * radius, radius < 1e-6f ? tangent * (i == 0 ? -1f : 1f) : outward);
            }
        }
        for (var i = 0; i + 1 < path.Count; i++)
        {
            for (var k = 0; k < sides; k++)
            {
                var a = first + (uint)(i * sides + k);
                var b = first + (uint)(i * sides + (k + 1) % sides);
                var c = first + (uint)((i + 1) * sides + k);
                var d = first + (uint)((i + 1) * sides + (k + 1) % sides);
                indices.Add(a); indices.Add(c); indices.Add(b);
                indices.Add(b); indices.Add(c); indices.Add(d);
            }
        }
        Cap(vertices, indices, stroke, first, sides, path[0].Position + path[0].Normal * (stroke.Radius * stroke.Lift), path[0].Position - path[1].Position, false);
        Cap(vertices, indices, stroke, first + (uint)((path.Count - 1) * sides), sides, path[^1].Position + path[^1].Normal * (stroke.Radius * stroke.Lift), path[^1].Position - path[^2].Position, true);
    }

    private static void Cap(List<float> vertices, List<uint> indices, Stroke3D stroke, uint ring, int sides, Vector3 center, Vector3 direction, bool end)
    {
        direction = direction.LengthSquared() < 1e-12f ? Vector3.UnitZ : Vector3.Normalize(direction);
        var middle = (uint)(vertices.Count / VertexFloats);
        AddVertex(vertices, stroke, center, direction);
        for (var k = 0; k < sides; k++)
        {
            var a = ring + (uint)k;
            var b = ring + (uint)((k + 1) % sides);
            if (end)
            {
                indices.Add(middle); indices.Add(a); indices.Add(b);
            }
            else
            {
                indices.Add(middle); indices.Add(b); indices.Add(a);
            }
        }
    }

    private static void AddSpike(List<float> vertices, List<uint> indices, Stroke3D stroke, Vector3 foot, Vector3 normal)
    {
        var sides = Math.Clamp(stroke.Sides, 3, 24);
        var u = Perpendicular(normal);
        var v = Vector3.Cross(normal, u);
        var length = MathF.Max(stroke.Length, 0.001f);
        var radius = MathF.Max(stroke.Radius, 0.0005f);
        var tipRadius = stroke.PointyEnd ? 0f : radius * 0.45f;
        var sink = foot - normal * (radius * 0.25f);
        var top = foot + normal * length;
        var first = (uint)(vertices.Count / VertexFloats);
        var slope = (radius - tipRadius) / length;
        for (var ring = 0; ring < 2; ring++)
        {
            var center = ring == 0 ? sink : top;
            var r = ring == 0 ? radius : tipRadius;
            for (var k = 0; k < sides; k++)
            {
                var angle = k * MathF.Tau / sides;
                var outward = u * MathF.Cos(angle) + v * MathF.Sin(angle);
                AddVertex(vertices, stroke, center + outward * r, Vector3.Normalize(outward + normal * slope));
            }
        }
        for (var k = 0; k < sides; k++)
        {
            var a = first + (uint)k;
            var b = first + (uint)((k + 1) % sides);
            var c = first + (uint)(sides + k);
            var d = first + (uint)(sides + (k + 1) % sides);
            indices.Add(a); indices.Add(b); indices.Add(c);
            indices.Add(b); indices.Add(d); indices.Add(c);
        }
        if (!stroke.PointyEnd)
            Cap(vertices, indices, stroke, first + (uint)sides, sides, top, normal, false);
    }

    private static void AddVertex(List<float> vertices, Stroke3D stroke, Vector3 position, Vector3 normal)
    {
        vertices.Add(position.X); vertices.Add(position.Y); vertices.Add(position.Z);
        vertices.Add(normal.X); vertices.Add(normal.Y); vertices.Add(normal.Z);
        vertices.Add(stroke.R / 255f); vertices.Add(stroke.G / 255f); vertices.Add(stroke.B / 255f);
        vertices.Add(Math.Clamp(stroke.Opacity, 0.02f, 1f));
        vertices.Add(Math.Clamp(stroke.Metal, 0f, 1f));
        vertices.Add(Math.Clamp(stroke.Glow, 0f, 1f));
    }

    private static Vector3 Perpendicular(Vector3 direction)
    {
        var helper = MathF.Abs(direction.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX;
        return Vector3.Normalize(Vector3.Cross(helper, direction));
    }

    /// <summary>One pass of corner cutting, so a hand-drawn line bends instead of kinking.</summary>
    private static List<(Vector3 Position, Vector3 Normal)> Smooth(List<(Vector3 Position, Vector3 Normal)> points)
    {
        if (points.Count < 3)
            return points;
        var result = new List<(Vector3, Vector3)> { points[0] };
        for (var i = 0; i + 1 < points.Count; i++)
        {
            var a = points[i];
            var b = points[i + 1];
            result.Add((Vector3.Lerp(a.Position, b.Position, 0.25f), Vector3.Normalize(Vector3.Lerp(a.Normal, b.Normal, 0.25f))));
            result.Add((Vector3.Lerp(a.Position, b.Position, 0.75f), Vector3.Normalize(Vector3.Lerp(a.Normal, b.Normal, 0.75f))));
        }
        result.Add(points[^1]);
        return result;
    }

    public static string PathFor(string projectDirectory, string modelPath) =>
        Path.Combine(PaintSurface.FolderFor(projectDirectory, modelPath), "strokes3d.json");

    public static List<Stroke3D> Load(string? projectDirectory, string? modelPath)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory) || string.IsNullOrWhiteSpace(modelPath))
            return [];
        var path = PathFor(projectDirectory, modelPath);
        if (!File.Exists(path))
            return [];
        try
        {
            return JsonSerializer.Deserialize<List<Stroke3D>>(File.ReadAllText(path)) ?? [];
        }
        catch (Exception)
        {
            return [];
        }
    }

    public static string? Save(string? projectDirectory, string modelPath, IReadOnlyList<Stroke3D> strokes)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory))
            return null;
        var path = PathFor(projectDirectory, modelPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (strokes.Count == 0)
        {
            File.Delete(path);
            return path;
        }
        File.WriteAllText(path, JsonSerializer.Serialize(strokes));
        return path;
    }

    /// <summary>Writes the drawn shapes as an OBJ with one color per vertex, which Blender and most tools read.</summary>
    public static string WriteObj(string path, float[] vertices, uint[] indices)
    {
        using var writer = new StreamWriter(path);
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        writer.WriteLine("# Drawn in WoW RaceForge Studio. Vertex colors follow each position.");
        var count = vertices.Length / VertexFloats;
        for (var i = 0; i < count; i++)
        {
            var o = i * VertexFloats;
            writer.WriteLine(string.Format(culture, "v {0:0.######} {1:0.######} {2:0.######} {3:0.###} {4:0.###} {5:0.###}", vertices[o], vertices[o + 1], vertices[o + 2], vertices[o + 6], vertices[o + 7], vertices[o + 8]));
        }
        for (var i = 0; i < count; i++)
        {
            var o = i * VertexFloats;
            writer.WriteLine(string.Format(culture, "vn {0:0.####} {1:0.####} {2:0.####}", vertices[o + 3], vertices[o + 4], vertices[o + 5]));
        }
        for (var i = 0; i + 2 < indices.Length; i += 3)
            writer.WriteLine($"f {indices[i] + 1}//{indices[i] + 1} {indices[i + 1] + 1}//{indices[i + 1] + 1} {indices[i + 2] + 1}//{indices[i + 2] + 1}");
        return $"Wrote {Path.GetFileName(path)} with {count} vertices and {indices.Length / 3} triangles.";
    }
}

/// <summary>Simple stand-in shapes for trying a placement before a real item model is chosen.</summary>
public static class TestShapes
{
    public const string Prefix = "raceforge:shape:";

    public sealed record Shape(string Id, string Label)
    {
        public string Token => Prefix + Id;
        public override string ToString() => Label;
    }

    public static IReadOnlyList<Shape> All { get; } =
    [
        new("helmet", "Helmet dome"),
        new("shoulder", "Shoulder pad"),
        new("buckle", "Belt buckle"),
        new("sword", "Sword"),
        new("shield", "Shield"),
        new("box", "Plain box")
    ];

    private static readonly Dictionary<string, ModelMesh> Cache = new(StringComparer.Ordinal);

    public static bool IsToken(string? path) => path is not null && path.StartsWith(Prefix, StringComparison.Ordinal);

    public static ModelMesh? Mesh(string token)
    {
        if (!IsToken(token))
            return null;
        if (Cache.TryGetValue(token, out var cached))
            return cached;
        var id = token[Prefix.Length..];
        var positions = new List<Vector3>();
        var indices = new List<uint>();
        switch (id)
        {
            case "helmet":
                Dome(positions, indices, new Vector3(0, 0, 0), 0.16f, 0.2f, 0.19f, 14, 7);
                break;
            case "shoulder":
                Dome(positions, indices, new Vector3(0, 0, 0), 0.13f, 0.16f, 0.09f, 12, 5);
                break;
            case "buckle":
                Box(positions, indices, new Vector3(0.02f, 0, 0), new Vector3(0.02f, 0.06f, 0.045f));
                break;
            case "sword":
                Box(positions, indices, new Vector3(0, 0, 0.42f), new Vector3(0.008f, 0.035f, 0.36f));
                Box(positions, indices, new Vector3(0, 0, 0.05f), new Vector3(0.015f, 0.11f, 0.014f));
                Box(positions, indices, new Vector3(0, 0, -0.04f), new Vector3(0.014f, 0.016f, 0.08f));
                break;
            case "shield":
                Dome(positions, indices, new Vector3(0, 0, 0), 0.24f, 0.3f, 0.05f, 16, 3);
                break;
            case "box":
                Box(positions, indices, Vector3.Zero, new Vector3(0.1f, 0.1f, 0.1f));
                break;
            default:
                return null;
        }
        var mesh = ToMesh(token, All.FirstOrDefault(shape => shape.Id == id)?.Label ?? id, positions, indices);
        Cache[token] = mesh;
        return mesh;
    }

    private static void Box(List<Vector3> positions, List<uint> indices, Vector3 center, Vector3 half)
    {
        var first = (uint)positions.Count;
        for (var i = 0; i < 8; i++)
        {
            positions.Add(center + new Vector3(
                (i & 1) == 0 ? -half.X : half.X,
                (i & 2) == 0 ? -half.Y : half.Y,
                (i & 4) == 0 ? -half.Z : half.Z));
        }
        uint[] faces = [0, 2, 1, 1, 2, 3, 4, 5, 6, 5, 7, 6, 0, 1, 4, 1, 5, 4, 2, 6, 3, 3, 6, 7, 0, 4, 2, 2, 4, 6, 1, 3, 5, 3, 7, 5];
        foreach (var face in faces)
            indices.Add(first + face);
    }

    /// <summary>Half an ellipsoid opening downward, with the rim at z = 0.</summary>
    private static void Dome(List<Vector3> positions, List<uint> indices, Vector3 center, float rx, float ry, float rz, int around, int rings)
    {
        var first = (uint)positions.Count;
        for (var r = 0; r <= rings; r++)
        {
            var phi = r * (MathF.PI / 2f) / rings;
            for (var k = 0; k < around; k++)
            {
                var theta = k * MathF.Tau / around;
                positions.Add(center + new Vector3(rx * MathF.Cos(phi) * MathF.Cos(theta), ry * MathF.Cos(phi) * MathF.Sin(theta), rz * MathF.Sin(phi)));
            }
        }
        for (var r = 0; r < rings; r++)
        {
            for (var k = 0; k < around; k++)
            {
                var a = first + (uint)(r * around + k);
                var b = first + (uint)(r * around + (k + 1) % around);
                var c = first + (uint)((r + 1) * around + k);
                var d = first + (uint)((r + 1) * around + (k + 1) % around);
                indices.Add(a); indices.Add(b); indices.Add(c);
                indices.Add(b); indices.Add(d); indices.Add(c);
            }
        }
    }

    private static ModelMesh ToMesh(string token, string name, List<Vector3> points, List<uint> triangles)
    {
        // Flat shading: one vertex per corner, so the stand-in reads as a solid shape.
        var positions = new float[triangles.Count * 3];
        var normals = new float[triangles.Count * 3];
        var indices = new uint[triangles.Count];
        for (var i = 0; i + 2 < triangles.Count; i += 3)
        {
            var a = points[(int)triangles[i]];
            var b = points[(int)triangles[i + 1]];
            var c = points[(int)triangles[i + 2]];
            var normal = Vector3.Cross(b - a, c - a);
            normal = normal.LengthSquared() < 1e-12f ? Vector3.UnitZ : Vector3.Normalize(normal);
            Vector3[] corner = [a, b, c];
            for (var k = 0; k < 3; k++)
            {
                var o = (i + k) * 3;
                positions[o] = corner[k].X;
                positions[o + 1] = corner[k].Y;
                positions[o + 2] = corner[k].Z;
                normals[o] = normal.X;
                normals[o + 1] = normal.Y;
                normals[o + 2] = normal.Z;
                indices[i + k] = (uint)(i + k);
            }
        }
        var count = positions.Length / 3;
        return new ModelMesh
        {
            SourcePath = token,
            SkinPath = token,
            Name = name,
            Version = 0,
            Positions = positions,
            Normals = normals,
            Indices = indices,
            BoundsMin = -Vector3.One,
            BoundsMax = Vector3.One,
            Sequences = [],
            Bones = [],
            Uvs = new float[count * 2],
            BoneWeights = new byte[count * 4],
            BoneIndices = new byte[count * 4],
            Notes = ["A stand-in shape made by RaceForge Studio for trying a placement. It is not an item from the client."]
        };
    }
}
