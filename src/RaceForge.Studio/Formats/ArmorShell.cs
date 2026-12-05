using System.Numerics;
using System.Text.Json;

namespace RaceForge.Studio.Formats;

/// <summary>
/// Armor drawn on the body: the triangles brushed for one slot become a raised plate that sits over the skin.
/// The plate is rebuilt from the body as drawn, so it follows every pose. The source model is not rewritten.
/// </summary>
public sealed class DrawnArmor
{
    public string Slot { get; set; } = "";
    public List<int> Triangles { get; set; } = [];
    /// <summary>How far the plate stands off the skin, as a share of the model's size.</summary>
    public float Thickness { get; set; } = 0.012f;
    /// <summary>Rounds of smoothing on the plate's outer face. 0 keeps the body's own facets.</summary>
    public int Smooth { get; set; } = 1;
    public byte R { get; set; } = 150;
    public byte G { get; set; } = 156;
    public byte B { get; set; } = 168;
    public float Opacity { get; set; } = 1f;
    public float Metal { get; set; } = 0.6f;
    public float Glow { get; set; }
    /// <summary>Game armor textures painted on the plate, each "section:file" with the file in the plate's textures folder.</summary>
    public List<string> TextureFiles { get; set; } = [];
    /// <summary>The game piece those textures came from, for the status line.</summary>
    public string? GamePiece { get; set; }
    /// <summary>Maps the body's texture coordinates onto the textures: Fit sets these to cover the drawn area.</summary>
    public float FitScaleU { get; set; } = 1f;
    public float FitScaleV { get; set; } = 1f;
    public float FitOffsetU { get; set; }
    public float FitOffsetV { get; set; }
    /// <summary>How big the textures look on the plate (1 is as laid out) and how far they are moved, as a share of their width and height.</summary>
    public float TexSize { get; set; } = 1f;
    public float TexShiftU { get; set; }
    public float TexShiftV { get; set; }
    /// <summary>How far the textures are turned on the plate, in degrees, around the middle of the drawn area.</summary>
    public float TexTurn { get; set; }
    /// <summary>Hidden on screen only, to work on what is under it (a shirt under a chest); it is still saved and exported.</summary>
    public bool Hidden { get; set; }
}

public static class ArmorShell
{
    public const string FolderName = "Drawn";

    public static string FolderFor(string projectDirectory, string modelPath) =>
        Path.Combine(Path.GetFullPath(projectDirectory), "Armor", FolderName, Path.GetFileNameWithoutExtension(modelPath));

    public static List<DrawnArmor> Load(string? projectDirectory, string? modelPath)
    {
        var list = new List<DrawnArmor>();
        if (string.IsNullOrWhiteSpace(projectDirectory) || string.IsNullOrWhiteSpace(modelPath))
            return list;
        var folder = FolderFor(projectDirectory, modelPath);
        if (!Directory.Exists(folder))
            return list;
        foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
        {
            try
            {
                var item = JsonSerializer.Deserialize<DrawnArmor>(File.ReadAllText(file));
                if (item is not null && item.Slot.Length > 0)
                    list.Add(item);
            }
            catch (Exception)
            {
                // A damaged file is skipped; the other slots still load.
            }
        }
        return list;
    }

    public static string? Save(string projectDirectory, string modelPath, DrawnArmor armor)
    {
        try
        {
            var folder = FolderFor(projectDirectory, modelPath);
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, armor.Slot + ".json");
            if (armor.Triangles.Count == 0)
            {
                File.Delete(path);
                return null;
            }
            File.WriteAllText(path, JsonSerializer.Serialize(armor, new JsonSerializerOptions { WriteIndented = true }));
            return null;
        }
        catch (Exception ex)
        {
            return $"Could not store the drawn armor. {ex.Message}";
        }
    }

    /// <summary>Triangles whose center lies inside the brush and that face the viewer's side of the surface.</summary>
    public static IEnumerable<int> TrianglesUnder(float[] positions, uint[] indices, Vector3 center, Vector3 normal, float radius, bool through)
    {
        var r2 = radius * radius;
        for (var t = 0; t * 3 + 2 < indices.Length; t++)
        {
            if (!Corners(positions, indices, t, out var a, out var b, out var c))
                continue;
            var middle = (a + b + c) / 3f;
            if (Vector3.DistanceSquared(middle, center) > r2)
                continue;
            if (!through)
            {
                var face = Vector3.Cross(b - a, c - a);
                if (Vector3.Dot(face, normal) <= 0)
                    continue;
            }
            yield return t;
        }
    }

    /// <summary>The triangle whose rest-pose center is nearest the mirror of this one across the model's middle (Y = 0).</summary>
    public static int MirrorTriangle(float[] rest, uint[] indices, int triangle, Vector3[]? centers = null)
    {
        if (!Corners(rest, indices, triangle, out var a, out var b, out var c))
            return -1;
        var middle = (a + b + c) / 3f;
        var target = new Vector3(middle.X, -middle.Y, middle.Z);
        var best = -1;
        var bestDistance = float.MaxValue;
        var count = indices.Length / 3;
        for (var t = 0; t < count; t++)
        {
            Vector3 m;
            if (centers is not null)
                m = centers[t];
            else if (Corners(rest, indices, t, out var p, out var q, out var r))
                m = (p + q + r) / 3f;
            else
                continue;
            var d = Vector3.DistanceSquared(m, target);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = t;
            }
        }
        return best;
    }

    public static Vector3[] Centers(float[] positions, uint[] indices)
    {
        var count = indices.Length / 3;
        var centers = new Vector3[count];
        for (var t = 0; t < count; t++)
            centers[t] = Corners(positions, indices, t, out var a, out var b, out var c) ? (a + b + c) / 3f : new Vector3(float.MaxValue);
        return centers;
    }

    /// <summary>
    /// Builds the plate in the twelve-float layout of <see cref="StrokeMesh"/>. Vertices that sit on the same spot
    /// (texture seams) are welded, so the plate has no cracks. Open edges get a side wall down to the skin.
    /// </summary>
    /// <param name="uvs">With <paramref name="uvOut"/>, the body's texture coordinates: the plate keeps them per corner, so a texture laid out like the body's fits it.</param>
    public static void Build(DrawnArmor armor, float[] positions, float[] normals, uint[] indices, float modelSize, List<float> vertices, List<uint> output, float[]? uvs = null, List<float>? uvOut = null, List<int>? sourceOut = null)
    {
        var withUv = uvs is not null && uvOut is not null;
        if (armor.Triangles.Count == 0)
            return;
        var thickness = MathF.Max(0.0005f, armor.Thickness * modelSize);
        var weldStep = MathF.Max(1e-5f, modelSize * 1e-4f);
        var weld = new Dictionary<(int, int, int), int>();
        var weldOf = new Dictionary<int, int>();
        var spots = new List<Vector3>();
        var spotNormals = new List<Vector3>();
        var triangles = new List<(int A, int B, int C)>();
        var corners = new List<(int A, int B, int C)>();
        int Spot(int vertex)
        {
            if (weldOf.TryGetValue(vertex, out var known))
                return known;
            var p = new Vector3(positions[vertex * 3], positions[vertex * 3 + 1], positions[vertex * 3 + 2]);
            var key = ((int)MathF.Round(p.X / weldStep), (int)MathF.Round(p.Y / weldStep), (int)MathF.Round(p.Z / weldStep));
            if (!weld.TryGetValue(key, out var id))
            {
                id = spots.Count;
                weld[key] = id;
                spots.Add(p);
                spotNormals.Add(Vector3.Zero);
            }
            weldOf[vertex] = id;
            return id;
        }
        foreach (var t in armor.Triangles.Distinct())
        {
            if (t < 0 || t * 3 + 2 >= indices.Length)
                continue;
            int ia = (int)indices[t * 3], ib = (int)indices[t * 3 + 1], ic = (int)indices[t * 3 + 2];
            if (ia * 3 + 2 >= positions.Length || ib * 3 + 2 >= positions.Length || ic * 3 + 2 >= positions.Length)
                continue;
            var a = Spot(ia);
            var b = Spot(ib);
            var c = Spot(ic);
            if (a == b || b == c || a == c)
                continue;
            triangles.Add((a, b, c));
            corners.Add((ia, ib, ic));
            var face = Vector3.Cross(spots[b] - spots[a], spots[c] - spots[a]);
            spotNormals[a] += face;
            spotNormals[b] += face;
            spotNormals[c] += face;
        }
        if (triangles.Count == 0)
            return;
        // Blend in the body's own normals so the plate follows curved skin smoothly.
        foreach (var (vertex, spot) in weldOf)
        {
            if (vertex * 3 + 2 < normals.Length)
            {
                var n = new Vector3(normals[vertex * 3], normals[vertex * 3 + 1], normals[vertex * 3 + 2]);
                if (n.LengthSquared() > 1e-10f && spotNormals[spot].LengthSquared() > 1e-16f)
                    spotNormals[spot] = Vector3.Normalize(spotNormals[spot]) + Vector3.Normalize(n) * 0.5f;
            }
        }
        for (var i = 0; i < spotNormals.Count; i++)
            spotNormals[i] = spotNormals[i].LengthSquared() < 1e-16f ? Vector3.UnitZ : Vector3.Normalize(spotNormals[i]);

        var edges = new Dictionary<(int, int), int>();
        foreach (var (a, b, c) in triangles)
        {
            foreach (var (from, to) in new[] { (a, b), (b, c), (c, a) })
            {
                var key = from < to ? (from, to) : (to, from);
                edges[key] = edges.TryGetValue(key, out var n) ? n + 1 : 1;
            }
        }
        var rim = new HashSet<int>();
        foreach (var (key, count) in edges)
        {
            if (count == 1)
            {
                rim.Add(key.Item1);
                rim.Add(key.Item2);
            }
        }

        var outer = new Vector3[spots.Count];
        for (var i = 0; i < spots.Count; i++)
            outer[i] = spots[i] + spotNormals[i] * thickness;
        // Smoothing moves inner points toward their neighbors; the rim stays put so the plate keeps its outline.
        var neighbors = new List<int>[spots.Count];
        foreach (var (key, _) in edges)
        {
            (neighbors[key.Item1] ??= []).Add(key.Item2);
            (neighbors[key.Item2] ??= []).Add(key.Item1);
        }
        for (var round = 0; round < Math.Clamp(armor.Smooth, 0, 6); round++)
        {
            var next = (Vector3[])outer.Clone();
            for (var i = 0; i < outer.Length; i++)
            {
                if (rim.Contains(i) || neighbors[i] is not { Count: > 0 } list)
                    continue;
                var sum = Vector3.Zero;
                foreach (var j in list)
                    sum += outer[j];
                var average = sum / list.Count;
                var target = average + spotNormals[i] * (Vector3.Dot(outer[i] - average, spotNormals[i]));
                next[i] = Vector3.Lerp(outer[i], target, 0.6f);
            }
            outer = next;
        }

        var color = new Vector4(armor.R / 255f, armor.G / 255f, armor.B / 255f, Math.Clamp(armor.Opacity, 0.05f, 1f));
        var first = (uint)(vertices.Count / StrokeMesh.VertexFloats);
        var top = new Dictionary<int, uint>();
        void Uv(int vertex)
        {
            if (!withUv)
                return;
            var ok = vertex * 2 + 1 < uvs!.Length;
            uvOut!.Add(ok ? uvs[vertex * 2] : 0f);
            uvOut.Add(ok ? uvs[vertex * 2 + 1] : 0f);
        }
        // With texture coordinates each body corner keeps its own vertex, so seams in the body's texture stay sharp.
        uint TopVertex(int spot, int vertex)
        {
            var key = withUv ? vertex : spot;
            if (top.TryGetValue(key, out var id))
                return id;
            id = first + (uint)top.Count;
            top[key] = id;
            Add(vertices, outer[spot], spotNormals[spot], color, armor.Metal, armor.Glow);
            Uv(vertex);
            sourceOut?.Add(vertex);
            return id;
        }
        for (var i = 0; i < triangles.Count; i++)
        {
            var (a, b, c) = triangles[i];
            var (ia, ib, ic) = corners[i];
            output.Add(TopVertex(a, ia));
            output.Add(TopVertex(b, ib));
            output.Add(TopVertex(c, ic));
        }
        // Side walls on open edges, from the plate down to just above the skin.
        var lift = thickness * 0.1f;
        for (var i = 0; i < triangles.Count; i++)
        {
            var (a, b, c) = triangles[i];
            var (ia, ib, ic) = corners[i];
            foreach (var (from, to, vFrom, vTo) in new[] { (a, b, ia, ib), (b, c, ib, ic), (c, a, ic, ia) })
            {
                var key = from < to ? (from, to) : (to, from);
                if (edges[key] != 1)
                    continue;
                var lowFrom = spots[from] + spotNormals[from] * lift;
                var lowTo = spots[to] + spotNormals[to] * lift;
                var side = Vector3.Cross(outer[to] - outer[from], spotNormals[from] + spotNormals[to]);
                side = side.LengthSquared() < 1e-16f ? spotNormals[from] : Vector3.Normalize(side);
                var baseId = (uint)(vertices.Count / StrokeMesh.VertexFloats);
                Add(vertices, outer[from], side, color, armor.Metal, armor.Glow);
                Add(vertices, outer[to], side, color, armor.Metal, armor.Glow);
                Add(vertices, lowTo, side, color, armor.Metal, armor.Glow);
                Add(vertices, lowFrom, side, color, armor.Metal, armor.Glow);
                Uv(vFrom);
                Uv(vTo);
                Uv(vTo);
                Uv(vFrom);
                sourceOut?.AddRange([vFrom, vTo, vTo, vFrom]);
                output.AddRange([baseId, baseId + 2, baseId + 1, baseId, baseId + 3, baseId + 2]);
            }
        }
    }

    private static void Add(List<float> vertices, Vector3 p, Vector3 n, Vector4 color, float metal, float glow)
    {
        vertices.Add(p.X); vertices.Add(p.Y); vertices.Add(p.Z);
        vertices.Add(n.X); vertices.Add(n.Y); vertices.Add(n.Z);
        vertices.Add(color.X); vertices.Add(color.Y); vertices.Add(color.Z); vertices.Add(color.W);
        vertices.Add(Math.Clamp(metal, 0f, 1f));
        vertices.Add(Math.Clamp(glow, 0f, 1f));
    }

    private static bool Corners(float[] positions, uint[] indices, int t, out Vector3 a, out Vector3 b, out Vector3 c)
    {
        a = b = c = default;
        if (t < 0 || t * 3 + 2 >= indices.Length)
            return false;
        int ia = (int)indices[t * 3], ib = (int)indices[t * 3 + 1], ic = (int)indices[t * 3 + 2];
        if (ia * 3 + 2 >= positions.Length || ib * 3 + 2 >= positions.Length || ic * 3 + 2 >= positions.Length)
            return false;
        a = new Vector3(positions[ia * 3], positions[ia * 3 + 1], positions[ia * 3 + 2]);
        b = new Vector3(positions[ib * 3], positions[ib * 3 + 1], positions[ib * 3 + 2]);
        c = new Vector3(positions[ic * 3], positions[ic * 3 + 1], positions[ic * 3 + 2]);
        return true;
    }
}
