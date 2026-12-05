using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using System.Text.Json;

namespace RaceForge.Studio.Formats;

/// <summary>What a brush stamp does and how the paint it leaves is shaded.</summary>
public sealed record BrushSettings(
    byte R,
    byte G,
    byte B,
    float Opacity,
    float Hardness,
    float Metal,
    float Glow,
    bool Erase,
    bool PaintThrough);

/// <summary>
/// The triangles a brush can touch: positions as drawn, texture coordinates, the paint cell of each vertex,
/// and each vertex's left-right place in the rest pose (Y). A negative side paints into the second set of cells,
/// so the two halves of a body that share one texture area keep their own paint.
/// </summary>
/// <summary>
/// An image laid flat on the surface like a sticker (a tattoo, a rune, a scar): Right and Up span it on the plane that
/// touches the model where it was clicked, each half as long as HalfWidth and HalfHeight. Texels further than Depth off
/// that plane are left alone, so it does not print through to the other side of an arm.
/// </summary>
public sealed record ImageDecal(DecodedTexture Image, Vector3 Right, Vector3 Up, float HalfWidth, float HalfHeight, float Depth)
{
    /// <summary>A decal facing out of the surface along <paramref name="normal"/>, upright (model +Z up), turned by <paramref name="degrees"/>, <paramref name="size"/> across its longer side.</summary>
    public static ImageDecal Facing(DecodedTexture image, Vector3 normal, float size, float degrees)
    {
        var n = Vector3.Normalize(normal);
        var up = Vector3.UnitZ - n * Vector3.Dot(Vector3.UnitZ, n);
        up = up.LengthSquared() < 1e-6f ? Vector3.UnitX : Vector3.Normalize(up);
        var right = Vector3.Cross(up, n); // the viewer's right when looking at the surface from outside
        var (sin, cos) = MathF.SinCos(degrees * MathF.PI / 180f);
        var turnedRight = right * cos + up * sin;
        var turnedUp = up * cos - right * sin;
        var half = size * 0.5f;
        var wide = image.Width >= image.Height;
        var halfWidth = wide ? half : half * image.Width / image.Height;
        var halfHeight = wide ? half * image.Height / image.Width : half;
        return new ImageDecal(image, turnedRight, turnedUp, halfWidth, halfHeight, half * 0.6f);
    }

    /// <summary>How far from the click a texel can be and still fall inside the image.</summary>
    public float Reach => MathF.Sqrt(HalfWidth * HalfWidth + HalfHeight * HalfHeight);
}

public readonly record struct PaintGeometry(float[] Positions, float[] Uvs, uint[] Indices, float[] Cells, float[]? Sides = null);

public sealed class PaintLayer
{
    public const string KindSkin = "skin";
    public const string KindArmor = "armor";
    public const string KindCustom = "custom";

    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = KindSkin;
    /// <summary>Armor slot id for an armor layer, or the customization category for a customization layer.</summary>
    public string Target { get; set; } = "";
    public bool Visible { get; set; } = true;
    /// <summary>True when the armor piece drawn here also has a 3D model part placed in the Armor tab.</summary>
    public bool HasModelPart { get; set; }

    internal Dictionary<int, byte[]> Color { get; } = new();
    internal Dictionary<int, byte[]> Material { get; } = new();

    public bool IsEmpty => Color.Count == 0;

    public string KindLabel => Kind switch
    {
        KindArmor => "Armor area",
        KindCustom => "Customization",
        _ => "Skin"
    };

    public string Label =>
        (Target.Length == 0 ? $"{Name}  ·  {KindLabel}" : $"{Name}  ·  {KindLabel}: {Target}")
        + (HasModelPart ? "  + 3D part" : "")
        + (Visible ? "" : "  (hidden)");

    public override string ToString() => Label;
}

/// <summary>
/// Paint drawn on a model in the viewer. Each texture the model names gets one square cell in an atlas,
/// so parts that share texture coordinates but use different files do not paint over each other.
/// The paint is stored in the project. The source model and its textures are not rewritten.
/// </summary>
public sealed class PaintSurface
{
    public const int Columns = 4;
    public const int Rows = 4;
    public const int CellCount = Columns * Rows;
    /// <summary>Cells per body side. Cell c is the left side (rest-pose Y at or above 0), c + BaseCells the right side.</summary>
    public const int BaseCells = CellCount / 2;
    public const int FormatVersion = 2;
    public const int MaxUndo = 24;
    public static IReadOnlyList<int> CellSizes { get; } = [256, 512, 1024];

    private readonly List<PaintLayer> _layers = [];
    private readonly Stack<List<CellSnapshot>> _undo = new();
    private readonly Stack<List<CellSnapshot>> _redo = new();
    private readonly Dictionary<int, CellSnapshot> _strokeBefore = new();
    private readonly Dictionary<int, byte[]> _strokeCoverage = new();
    private PaintLayer? _strokeLayer;
    private bool _strokeChanged;

    public PaintSurface(int cellSize = 512)
    {
        CellSize = CellSizes.Contains(cellSize) ? cellSize : 512;
        Allocate();
    }

    public int CellSize { get; private set; }
    public int Width => CellSize * Columns;
    public int Height => CellSize * Rows;
    public byte[] Color { get; private set; } = [];
    /// <summary>Red is how metallic the paint is, green is how much it glows. Same size as <see cref="Color"/>.</summary>
    public byte[] Material { get; private set; } = [];
    public bool Smooth { get; set; } = true;
    /// <summary>Goes up on every change, so the viewport knows to upload again.</summary>
    public int Stamp { get; private set; }
    /// <summary>Goes up when the atlas is reallocated or every row changed.</summary>
    public int FullStamp { get; private set; }
    public int DirtyMinY { get; private set; } = int.MaxValue;
    public int DirtyMaxY { get; private set; } = -1;
    public IReadOnlyList<PaintLayer> Layers => _layers;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public bool HasPaint => _layers.Any(layer => !layer.IsEmpty);

    public void ClearDirty()
    {
        DirtyMinY = int.MaxValue;
        DirtyMaxY = -1;
    }

    public PaintLayer AddLayer(string name, string kind, string target)
    {
        var id = 1;
        while (_layers.Any(layer => layer.Id == "layer" + id))
            id++;
        var added = new PaintLayer { Id = "layer" + id, Name = name, Kind = kind, Target = target };
        _layers.Add(added);
        return added;
    }

    public void RemoveLayer(PaintLayer layer)
    {
        if (!_layers.Remove(layer))
            return;
        DropHistory();
        CompositeAll();
    }

    public void CompositeAll()
    {
        Array.Clear(Color);
        Array.Clear(Material);
        for (var cell = 0; cell < CellCount; cell++)
        {
            if (_layers.Any(layer => layer.Visible && layer.Color.ContainsKey(cell)))
                CompositeRect(cell, 0, 0, CellSize - 1, CellSize - 1);
        }
        Stamp++;
        FullStamp++;
    }

    public void BeginStroke(PaintLayer layer)
    {
        _strokeLayer = layer;
        _strokeBefore.Clear();
        _strokeCoverage.Clear();
        _strokeChanged = false;
    }

    /// <summary>Ends the stroke and returns the cells it changed. An empty list means nothing was painted.</summary>
    public IReadOnlyList<int> EndStroke()
    {
        var cells = _strokeChanged ? _strokeBefore.Keys.ToList() : [];
        if (_strokeChanged)
            Push(_strokeBefore.Values.ToList());
        _strokeBefore.Clear();
        _strokeCoverage.Clear();
        _strokeLayer = null;
        _strokeChanged = false;
        return cells;
    }

    /// <summary>
    /// One round brush stamp centered on a point of the surface. A texel is painted when the place it
    /// covers on the model is inside the brush, so the stamp crosses texture seams.
    /// </summary>
    public bool StampAt(PaintGeometry geometry, Vector3 center, Vector3 normal, float radius, BrushSettings brush, ImageDecal? decal = null)
    {
        if (decal is not null)
            radius = decal.Reach;
        var layer = _strokeLayer;
        if (layer is null || radius <= 0)
            return false;
        var size = CellSize;
        var positions = geometry.Positions;
        var uvs = geometry.Uvs;
        var indices = geometry.Indices;
        var radiusSquared = radius * radius;
        var hardness = Math.Clamp(brush.Hardness, 0f, 0.999f);
        var opacity = Math.Clamp(brush.Opacity, 0f, 1f);
        var touched = false;
        Span<int> dirty = stackalloc int[CellCount * 4];
        for (var i = 0; i < CellCount; i++)
        {
            dirty[i * 4] = int.MaxValue;
            dirty[i * 4 + 1] = int.MaxValue;
            dirty[i * 4 + 2] = -1;
            dirty[i * 4 + 3] = -1;
        }

        for (var i = 0; i + 2 < indices.Length; i += 3)
        {
            var ia = (int)indices[i];
            var ib = (int)indices[i + 1];
            var ic = (int)indices[i + 2];
            if (ia * 3 + 2 >= positions.Length || ib * 3 + 2 >= positions.Length || ic * 3 + 2 >= positions.Length)
                continue;
            if (ia * 2 + 1 >= uvs.Length || ib * 2 + 1 >= uvs.Length || ic * 2 + 1 >= uvs.Length)
                continue;
            var pa = new Vector3(positions[ia * 3], positions[ia * 3 + 1], positions[ia * 3 + 2]);
            var pb = new Vector3(positions[ib * 3], positions[ib * 3 + 1], positions[ib * 3 + 2]);
            var pc = new Vector3(positions[ic * 3], positions[ic * 3 + 1], positions[ic * 3 + 2]);
            var low = Vector3.Min(pa, Vector3.Min(pb, pc));
            var high = Vector3.Max(pa, Vector3.Max(pb, pc));
            if (center.X < low.X - radius || center.Y < low.Y - radius || center.Z < low.Z - radius
                || center.X > high.X + radius || center.Y > high.Y + radius || center.Z > high.Z + radius)
                continue;
            if (!brush.PaintThrough)
            {
                var face = Vector3.Cross(pb - pa, pc - pa);
                var length = face.Length();
                if (length < 1e-12f || Vector3.Dot(face, normal) < 0.08f * length)
                    continue;
            }

            var baseCell = ia < geometry.Cells.Length ? (int)(geometry.Cells[ia] + 0.5f) : 0;
            if (baseCell < 0 || baseCell >= BaseCells)
                baseCell = 0;
            var sides = geometry.Sides;
            var hasSides = sides is not null && ia < sides.Length && ib < sides.Length && ic < sides.Length;
            float sa = 0, sb = 0, sc = 0;
            if (hasSides)
            {
                sa = sides![ia];
                sb = sides[ib];
                sc = sides[ic];
            }
            var baseU = MathF.Floor(uvs[ia * 2]);
            var baseV = MathF.Floor(uvs[ia * 2 + 1]);
            var ax = (uvs[ia * 2] - baseU) * size;
            var ay = (uvs[ia * 2 + 1] - baseV) * size;
            var bx = (uvs[ib * 2] - baseU) * size;
            var by = (uvs[ib * 2 + 1] - baseV) * size;
            var cx = (uvs[ic * 2] - baseU) * size;
            var cy = (uvs[ic * 2 + 1] - baseV) * size;
            var area = (bx - ax) * (cy - ay) - (cx - ax) * (by - ay);
            if (MathF.Abs(area) < 1e-9f)
                continue;
            var x0 = (int)MathF.Floor(MathF.Min(ax, MathF.Min(bx, cx))) - 1;
            var x1 = (int)MathF.Ceiling(MathF.Max(ax, MathF.Max(bx, cx))) + 1;
            var y0 = (int)MathF.Floor(MathF.Min(ay, MathF.Min(by, cy))) - 1;
            var y1 = (int)MathF.Ceiling(MathF.Max(ay, MathF.Max(by, cy))) + 1;
            if (x1 - x0 > size * 3 || y1 - y0 > size * 3)
                continue;
            var margin = MathF.Min(0.5f, 1.5f / MathF.Max(1f, MathF.Max(x1 - x0, y1 - y0)));
            var inverse = 1f / area;

            for (var y = y0; y <= y1; y++)
            {
                var py = y + 0.5f;
                for (var x = x0; x <= x1; x++)
                {
                    var px = x + 0.5f;
                    var wb = ((px - ax) * (cy - ay) - (cx - ax) * (py - ay)) * inverse;
                    var wc = ((bx - ax) * (py - ay) - (px - ax) * (by - ay)) * inverse;
                    var wa = 1f - wb - wc;
                    if (wa < -margin || wb < -margin || wc < -margin)
                        continue;
                    wa = MathF.Max(wa, 0);
                    wb = MathF.Max(wb, 0);
                    wc = MathF.Max(wc, 0);
                    var sum = wa + wb + wc;
                    if (sum <= 0)
                        continue;
                    var place = (pa * wa + pb * wb + pc * wc) / sum;
                    var distanceSquared = Vector3.DistanceSquared(place, center);
                    if (distanceSquared >= radiusSquared)
                        continue;
                    var cell = baseCell;
                    if (hasSides && (sa * wa + sb * wb + sc * wc) / sum < 0)
                        cell += BaseCells;
                    float coverage;
                    byte r = brush.R, g = brush.G, b = brush.B;
                    if (decal is not null)
                    {
                        // The texel's spot on the image: its offset from the click along the image's right and up.
                        var offset = place - center;
                        if (MathF.Abs(Vector3.Dot(offset, normal)) > decal.Depth)
                            continue;
                        var lx = Vector3.Dot(offset, decal.Right) / decal.HalfWidth;
                        var ly = Vector3.Dot(offset, decal.Up) / decal.HalfHeight;
                        if (lx < -1f || lx > 1f || ly < -1f || ly > 1f)
                            continue;
                        var image = decal.Image;
                        var sx = Math.Clamp((int)((lx + 1f) * 0.5f * image.Width), 0, image.Width - 1);
                        var sy = Math.Clamp((int)((1f - ly) * 0.5f * image.Height), 0, image.Height - 1);
                        var at = (sy * image.Width + sx) * 4;
                        coverage = image.Rgba[at + 3] / 255f;
                        (r, g, b) = (image.Rgba[at], image.Rgba[at + 1], image.Rgba[at + 2]);
                    }
                    else
                    {
                        var t = MathF.Sqrt(distanceSquared) / radius;
                        if (t <= hardness)
                            coverage = 1f;
                        else
                        {
                            var s = 1f - (t - hardness) / (1f - hardness);
                            coverage = s * s * (3f - 2f * s);
                        }
                    }
                    var value = (byte)(coverage * 255f + 0.5f);
                    if (value == 0)
                        continue;
                    var tx = ((x % size) + size) % size;
                    var ty = ((y % size) + size) % size;
                    var index = ty * size + tx;
                    var map = Coverage(layer, cell);
                    if (map[index] >= value)
                        continue;
                    map[index] = value;
                    ApplyTexel(layer, cell, index, value / 255f * opacity, brush, r, g, b);
                    touched = true;
                    var d = cell * 4;
                    if (tx < dirty[d]) dirty[d] = tx;
                    if (ty < dirty[d + 1]) dirty[d + 1] = ty;
                    if (tx > dirty[d + 2]) dirty[d + 2] = tx;
                    if (ty > dirty[d + 3]) dirty[d + 3] = ty;
                }
            }
        }

        if (!touched)
            return false;
        for (var cell = 0; cell < CellCount; cell++)
        {
            var d = cell * 4;
            if (dirty[d + 2] >= 0)
                CompositeRect(cell, dirty[d], dirty[d + 1], dirty[d + 2], dirty[d + 3]);
        }
        _strokeChanged = true;
        Stamp++;
        return true;
    }

    /// <summary>The color on screen at a point of the surface: the paint over the texture under it.</summary>
    public (byte R, byte G, byte B)? Sample(PaintGeometry geometry, Vector3 point, Func<int, DecodedTexture?> baseTexture, (byte R, byte G, byte B) plain)
    {
        if (!Locate(geometry, point, out var cell, out var u, out var v))
            return null;
        var color = plain;
        var image = baseTexture(cell % BaseCells);
        if (image is not null && image.Width > 0 && image.Height > 0)
        {
            var bx = Math.Clamp((int)(Wrap(u) * image.Width), 0, image.Width - 1);
            var by = Math.Clamp((int)(Wrap(v) * image.Height), 0, image.Height - 1);
            var at = (by * image.Width + bx) * 4;
            color = (image.Rgba[at], image.Rgba[at + 1], image.Rgba[at + 2]);
        }
        var x = Math.Clamp((int)(Wrap(u) * CellSize), 0, CellSize - 1);
        var y = Math.Clamp((int)(Wrap(v) * CellSize), 0, CellSize - 1);
        var o = AtlasOffset(cell, x, y);
        var alpha = Color[o + 3] / 255f;
        return (
            (byte)(color.R + (Color[o] - color.R) * alpha),
            (byte)(color.G + (Color[o + 1] - color.G) * alpha),
            (byte)(color.B + (Color[o + 2] - color.B) * alpha));
    }

    public static bool Locate(PaintGeometry geometry, Vector3 point, out int cell, out float u, out float v)
    {
        cell = 0;
        u = v = 0;
        var best = float.MaxValue;
        var positions = geometry.Positions;
        var uvs = geometry.Uvs;
        var indices = geometry.Indices;
        for (var i = 0; i + 2 < indices.Length; i += 3)
        {
            var ia = (int)indices[i];
            var ib = (int)indices[i + 1];
            var ic = (int)indices[i + 2];
            if (ia * 3 + 2 >= positions.Length || ib * 3 + 2 >= positions.Length || ic * 3 + 2 >= positions.Length)
                continue;
            if (ia * 2 + 1 >= uvs.Length || ib * 2 + 1 >= uvs.Length || ic * 2 + 1 >= uvs.Length)
                continue;
            var pa = new Vector3(positions[ia * 3], positions[ia * 3 + 1], positions[ia * 3 + 2]);
            var pb = new Vector3(positions[ib * 3], positions[ib * 3 + 1], positions[ib * 3 + 2]);
            var pc = new Vector3(positions[ic * 3], positions[ic * 3 + 1], positions[ic * 3 + 2]);
            var e1 = pb - pa;
            var e2 = pc - pa;
            var n = Vector3.Cross(e1, e2);
            var nn = n.LengthSquared();
            if (nn < 1e-14f)
                continue;
            var w = point - pa;
            var wb = Vector3.Dot(Vector3.Cross(w, e2), n) / nn;
            var wc = Vector3.Dot(Vector3.Cross(e1, w), n) / nn;
            var wa = 1f - wb - wc;
            if (wa < -0.02f || wb < -0.02f || wc < -0.02f)
                continue;
            var plane = MathF.Abs(Vector3.Dot(w, n)) / MathF.Sqrt(nn);
            if (plane >= best)
                continue;
            best = plane;
            cell = ia < geometry.Cells.Length ? Math.Clamp((int)(geometry.Cells[ia] + 0.5f), 0, BaseCells - 1) : 0;
            var sides = geometry.Sides;
            if (sides is not null && ia < sides.Length && ib < sides.Length && ic < sides.Length
                && sides[ia] * wa + sides[ib] * wb + sides[ic] * wc < 0)
                cell += BaseCells;
            u = uvs[ia * 2] * wa + uvs[ib * 2] * wb + uvs[ic * 2] * wc;
            v = uvs[ia * 2 + 1] * wa + uvs[ib * 2 + 1] * wb + uvs[ic * 2 + 1] * wc;
        }
        return best < float.MaxValue;
    }

    public void ClearLayer(PaintLayer layer)
    {
        if (layer.IsEmpty)
            return;
        Push(layer.Color.Keys.Select(cell => Snapshot(layer, cell)).ToList());
        layer.Color.Clear();
        layer.Material.Clear();
        CompositeAll();
    }

    /// <summary>Blurs the layer by one texel. Use it when painted edges look blocky.</summary>
    public void Soften(PaintLayer layer) => Filter(layer, soften: true);

    /// <summary>Pushes half-transparent edge texels toward solid or empty. Use it when painted edges look blurry.</summary>
    public void Crisp(PaintLayer layer) => Filter(layer, soften: false);

    private void Filter(PaintLayer layer, bool soften)
    {
        if (layer.IsEmpty)
            return;
        Push(layer.Color.Keys.Select(cell => Snapshot(layer, cell)).ToList());
        var size = CellSize;
        foreach (var cell in layer.Color.Keys.ToList())
        {
            var source = layer.Color[cell];
            var result = new byte[source.Length];
            if (soften)
            {
                for (var y = 0; y < size; y++)
                {
                    for (var x = 0; x < size; x++)
                    {
                        float r = 0, g = 0, b = 0, a = 0;
                        for (var dy = -1; dy <= 1; dy++)
                        {
                            var yy = Math.Clamp(y + dy, 0, size - 1);
                            for (var dx = -1; dx <= 1; dx++)
                            {
                                var xx = Math.Clamp(x + dx, 0, size - 1);
                                var at = (yy * size + xx) * 4;
                                var alpha = source[at + 3] / 255f;
                                var weight = (dx == 0 ? 2f : 1f) * (dy == 0 ? 2f : 1f) / 16f;
                                r += source[at] * alpha * weight;
                                g += source[at + 1] * alpha * weight;
                                b += source[at + 2] * alpha * weight;
                                a += alpha * weight;
                            }
                        }
                        var o = (y * size + x) * 4;
                        if (a > 0.002f)
                        {
                            result[o] = (byte)Math.Clamp(r / a + 0.5f, 0, 255);
                            result[o + 1] = (byte)Math.Clamp(g / a + 0.5f, 0, 255);
                            result[o + 2] = (byte)Math.Clamp(b / a + 0.5f, 0, 255);
                            result[o + 3] = (byte)Math.Clamp(a * 255f + 0.5f, 0, 255);
                        }
                    }
                }
            }
            else
            {
                source.CopyTo(result, 0);
                for (var o = 3; o < result.Length; o += 4)
                {
                    var a = result[o] / 255f;
                    a = Math.Clamp((a - 0.5f) * 2.2f + 0.5f, 0f, 1f);
                    result[o] = (byte)(a * 255f + 0.5f);
                }
            }
            layer.Color[cell] = result;
        }
        CompositeAll();
    }

    /// <summary>Changes how many texels each texture gets. Existing paint is resampled.</summary>
    public void Resize(int cellSize)
    {
        if (!CellSizes.Contains(cellSize) || cellSize == CellSize)
            return;
        var old = CellSize;
        foreach (var layer in _layers)
        {
            foreach (var cell in layer.Color.Keys.ToList())
            {
                layer.Color[cell] = Resample(layer.Color[cell], old, cellSize, 4);
                if (layer.Material.TryGetValue(cell, out var material))
                    layer.Material[cell] = Resample(material, old, cellSize, 2);
            }
        }
        CellSize = cellSize;
        DropHistory();
        Allocate();
        CompositeAll();
    }

    public bool Undo() => Swap(_undo, _redo);

    public bool Redo() => Swap(_redo, _undo);

    /// <summary>
    /// The textures (base cells) where any of the layers has paint. Both body sides of a texture count as one,
    /// because the game draws one texture file on both halves when the model shares that texture area.
    /// </summary>
    public IReadOnlyList<int> PaintedCells(IEnumerable<PaintLayer> layers) =>
        layers.SelectMany(layer => layer.Color.Keys).Select(cell => cell % BaseCells).Distinct().OrderBy(cell => cell).ToList();

    /// <summary>
    /// The layers flattened for one cell. With a base image the result is that image with the paint on it,
    /// at the larger of the two sizes. Without one it is the paint alone on a transparent ground.
    /// </summary>
    public DecodedTexture Flatten(IReadOnlyList<PaintLayer> layers, int cell, DecodedTexture? baseImage)
    {
        var size = CellSize;
        var paint = new byte[size * size * 4];
        var baseCell = cell % BaseCells;
        foreach (var layer in layers)
        {
            foreach (var side in new[] { baseCell, baseCell + BaseCells })
            {
                if (!layer.Color.TryGetValue(side, out var source))
                    continue;
                for (var o = 0; o < paint.Length; o += 4)
                    Over(paint, o, source[o], source[o + 1], source[o + 2], source[o + 3] / 255f);
            }
        }
        if (baseImage is null || baseImage.Width <= 0 || baseImage.Height <= 0)
            return new DecodedTexture(size, size, paint);
        var width = Math.Max(baseImage.Width, size);
        var height = Math.Max(baseImage.Height, size);
        var result = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            var by = Math.Min(baseImage.Height - 1, y * baseImage.Height / height);
            var py = Math.Min(size - 1, y * size / height);
            for (var x = 0; x < width; x++)
            {
                var bx = Math.Min(baseImage.Width - 1, x * baseImage.Width / width);
                var px = Math.Min(size - 1, x * size / width);
                var from = (by * baseImage.Width + bx) * 4;
                var over = (py * size + px) * 4;
                var o = (y * width + x) * 4;
                var alpha = paint[over + 3] / 255f;
                result[o] = (byte)(baseImage.Rgba[from] + (paint[over] - baseImage.Rgba[from]) * alpha + 0.5f);
                result[o + 1] = (byte)(baseImage.Rgba[from + 1] + (paint[over + 1] - baseImage.Rgba[from + 1]) * alpha + 0.5f);
                result[o + 2] = (byte)(baseImage.Rgba[from + 2] + (paint[over + 2] - baseImage.Rgba[from + 2]) * alpha + 0.5f);
                result[o + 3] = Math.Max(baseImage.Rgba[from + 3], paint[over + 3]);
            }
        }
        return new DecodedTexture(width, height, result);
    }

    public static string FolderFor(string projectDirectory, string modelPath) =>
        Path.Combine(Path.GetFullPath(projectDirectory), "Paint", Path.GetFileNameWithoutExtension(modelPath));

    /// <summary>Writes the layer list and the cells named. Pass null to write every cell of every layer.</summary>
    public string? Save(string folder, PaintLayer? onlyLayer = null, IReadOnlyCollection<int>? onlyCells = null)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var document = new PaintFile
            {
                Version = FormatVersion,
                CellSize = CellSize,
                Smooth = Smooth,
                Layers = _layers.Select(layer => new PaintLayerEntry
                {
                    Id = layer.Id,
                    Name = layer.Name,
                    Kind = layer.Kind,
                    Target = layer.Target,
                    Visible = layer.Visible,
                    HasModelPart = layer.HasModelPart,
                    Cells = layer.Color.Keys.OrderBy(cell => cell).ToList()
                }).ToList()
            };
            foreach (var layer in _layers)
            {
                if (onlyLayer is not null && !ReferenceEquals(layer, onlyLayer))
                    continue;
                for (var cell = 0; cell < CellCount; cell++)
                {
                    if (onlyCells is not null && !onlyCells.Contains(cell))
                        continue;
                    var colorPath = Path.Combine(folder, $"{layer.Id}.cell{cell}.png");
                    var materialPath = Path.Combine(folder, $"{layer.Id}.cell{cell}.material.png");
                    if (!layer.Color.TryGetValue(cell, out var color))
                    {
                        File.Delete(colorPath);
                        File.Delete(materialPath);
                        continue;
                    }
                    PngWriter.Write(colorPath, CellSize, CellSize, color);
                    if (layer.Material.TryGetValue(cell, out var material) && material.Any(value => value != 0))
                    {
                        var wide = new byte[CellSize * CellSize * 4];
                        for (int i = 0, o = 0; i + 1 < material.Length; i += 2, o += 4)
                        {
                            wide[o] = material[i];
                            wide[o + 1] = material[i + 1];
                            wide[o + 3] = 255;
                        }
                        PngWriter.Write(materialPath, CellSize, CellSize, wide);
                    }
                    else
                        File.Delete(materialPath);
                }
            }
            File.WriteAllText(Path.Combine(folder, "layers.json"), JsonSerializer.Serialize(document, new JsonSerializerOptions { WriteIndented = true }));
            return null;
        }
        catch (Exception ex)
        {
            return $"Could not write the paint into {folder}. {ex.Message}";
        }
    }

    public static PaintSurface Load(string folder, out string? error)
    {
        error = null;
        var listPath = Path.Combine(folder, "layers.json");
        if (!File.Exists(listPath))
            return new PaintSurface();
        try
        {
            var document = JsonSerializer.Deserialize<PaintFile>(File.ReadAllText(listPath));
            if (document?.Layers is null)
                return new PaintSurface();
            var surface = new PaintSurface(document.CellSize) { Smooth = document.Smooth };
            var size = surface.CellSize;
            foreach (var entry in document.Layers)
            {
                var layer = new PaintLayer
                {
                    Id = entry.Id ?? "",
                    Name = entry.Name ?? "Layer",
                    Kind = entry.Kind ?? PaintLayer.KindSkin,
                    Target = entry.Target ?? "",
                    Visible = entry.Visible,
                    HasModelPart = entry.HasModelPart
                };
                if (layer.Id.Length == 0 || surface._layers.Any(item => item.Id == layer.Id))
                    continue;
                foreach (var cell in entry.Cells ?? [])
                {
                    if (cell < 0 || cell >= CellCount)
                        continue;
                    var image = ImageFile.Read(Path.Combine(folder, $"{layer.Id}.cell{cell}.png"));
                    if (!image.Ok || image.Rgba is null || image.Width != size || image.Height != size)
                        continue;
                    layer.Color[cell] = image.Rgba;
                    var materialPath = Path.Combine(folder, $"{layer.Id}.cell{cell}.material.png");
                    if (!File.Exists(materialPath))
                        continue;
                    var material = ImageFile.Read(materialPath);
                    if (!material.Ok || material.Rgba is null || material.Width != size || material.Height != size)
                        continue;
                    var packed = new byte[size * size * 2];
                    for (int i = 0, o = 0; i + 1 < packed.Length; i += 2, o += 4)
                    {
                        packed[i] = material.Rgba[o];
                        packed[i + 1] = material.Rgba[o + 1];
                    }
                    layer.Material[cell] = packed;
                }
                if (document.Version < 2)
                {
                    // Paint saved before each side had its own cells covered both halves, so it is kept on both.
                    foreach (var cell in layer.Color.Keys.Where(cell => cell < BaseCells).ToList())
                    {
                        layer.Color[cell + BaseCells] = (byte[])layer.Color[cell].Clone();
                        if (layer.Material.TryGetValue(cell, out var material))
                            layer.Material[cell + BaseCells] = (byte[])material.Clone();
                    }
                }
                surface._layers.Add(layer);
            }
            surface.CompositeAll();
            return surface;
        }
        catch (Exception ex)
        {
            error = $"Could not read the paint in {folder}. {ex.Message}";
            return new PaintSurface();
        }
    }

    private void Allocate()
    {
        Color = new byte[Width * Height * 4];
        Material = new byte[Width * Height * 4];
        FullStamp++;
        Stamp++;
    }

    private static float Wrap(float value) => value - MathF.Floor(value);

    private int AtlasOffset(int cell, int x, int y) =>
        (((cell / Columns) * CellSize + y) * Width + (cell % Columns) * CellSize + x) * 4;

    private byte[] Coverage(PaintLayer layer, int cell)
    {
        if (_strokeCoverage.TryGetValue(cell, out var map))
            return map;
        map = new byte[CellSize * CellSize];
        _strokeCoverage[cell] = map;
        _strokeBefore[cell] = Snapshot(layer, cell);
        if (!layer.Color.ContainsKey(cell))
            layer.Color[cell] = new byte[CellSize * CellSize * 4];
        if (!layer.Material.ContainsKey(cell))
            layer.Material[cell] = new byte[CellSize * CellSize * 2];
        return map;
    }

    private void ApplyTexel(PaintLayer layer, int cell, int index, float amount, BrushSettings brush, byte red, byte green, byte blue)
    {
        var before = _strokeBefore[cell];
        var color = layer.Color[cell];
        var material = layer.Material[cell];
        var o = index * 4;
        var m = index * 2;
        float sr = 0, sg = 0, sb = 0, sa = 0, sMetal = 0, sGlow = 0;
        if (before.Color is not null)
        {
            sr = before.Color[o];
            sg = before.Color[o + 1];
            sb = before.Color[o + 2];
            sa = before.Color[o + 3] / 255f;
        }
        if (before.Material is not null)
        {
            sMetal = before.Material[m];
            sGlow = before.Material[m + 1];
        }
        if (brush.Erase)
        {
            color[o] = (byte)sr;
            color[o + 1] = (byte)sg;
            color[o + 2] = (byte)sb;
            color[o + 3] = (byte)(sa * (1f - amount) * 255f + 0.5f);
            material[m] = (byte)sMetal;
            material[m + 1] = (byte)sGlow;
            return;
        }
        var outA = amount + sa * (1f - amount);
        if (outA <= 0.0001f)
            return;
        var keep = sa * (1f - amount);
        color[o] = (byte)Math.Clamp((red * amount + sr * keep) / outA + 0.5f, 0, 255);
        color[o + 1] = (byte)Math.Clamp((green * amount + sg * keep) / outA + 0.5f, 0, 255);
        color[o + 2] = (byte)Math.Clamp((blue * amount + sb * keep) / outA + 0.5f, 0, 255);
        color[o + 3] = (byte)Math.Clamp(outA * 255f + 0.5f, 0, 255);
        var share = amount / outA;
        material[m] = (byte)Math.Clamp(sMetal + (brush.Metal * 255f - sMetal) * share + 0.5f, 0, 255);
        material[m + 1] = (byte)Math.Clamp(sGlow + (brush.Glow * 255f - sGlow) * share + 0.5f, 0, 255);
    }

    private void CompositeRect(int cell, int x0, int y0, int x1, int y1)
    {
        var size = CellSize;
        var row = (cell / Columns) * size;
        for (var y = y0; y <= y1; y++)
        {
            for (var x = x0; x <= x1; x++)
            {
                var o = AtlasOffset(cell, x, y);
                Color[o] = Color[o + 1] = Color[o + 2] = Color[o + 3] = 0;
                float metal = 0, glow = 0;
                var index = y * size + x;
                foreach (var layer in _layers)
                {
                    if (!layer.Visible || !layer.Color.TryGetValue(cell, out var source))
                        continue;
                    var alpha = source[index * 4 + 3] / 255f;
                    if (alpha <= 0)
                        continue;
                    Over(Color, o, source[index * 4], source[index * 4 + 1], source[index * 4 + 2], alpha);
                    if (layer.Material.TryGetValue(cell, out var material))
                    {
                        metal += (material[index * 2] - metal) * alpha;
                        glow += (material[index * 2 + 1] - glow) * alpha;
                    }
                    else
                    {
                        metal *= 1f - alpha;
                        glow *= 1f - alpha;
                    }
                }
                Material[o] = (byte)(metal + 0.5f);
                Material[o + 1] = (byte)(glow + 0.5f);
                Material[o + 2] = 0;
                Material[o + 3] = 255;
            }
        }
        DirtyMinY = Math.Min(DirtyMinY, row + y0);
        DirtyMaxY = Math.Max(DirtyMaxY, row + y1);
    }

    private static void Over(byte[] target, int o, byte r, byte g, byte b, float alpha)
    {
        if (alpha <= 0)
            return;
        var under = target[o + 3] / 255f;
        var outA = alpha + under * (1f - alpha);
        if (outA <= 0.0001f)
            return;
        var keep = under * (1f - alpha);
        target[o] = (byte)Math.Clamp((r * alpha + target[o] * keep) / outA + 0.5f, 0, 255);
        target[o + 1] = (byte)Math.Clamp((g * alpha + target[o + 1] * keep) / outA + 0.5f, 0, 255);
        target[o + 2] = (byte)Math.Clamp((b * alpha + target[o + 2] * keep) / outA + 0.5f, 0, 255);
        target[o + 3] = (byte)Math.Clamp(outA * 255f + 0.5f, 0, 255);
    }

    private static byte[] Resample(byte[] source, int from, int to, int channels)
    {
        var result = new byte[to * to * channels];
        for (var y = 0; y < to; y++)
        {
            var sy = Math.Min(from - 1, y * from / to);
            for (var x = 0; x < to; x++)
            {
                var sx = Math.Min(from - 1, x * from / to);
                Array.Copy(source, (sy * from + sx) * channels, result, (y * to + x) * channels, channels);
            }
        }
        return result;
    }

    private static CellSnapshot Snapshot(PaintLayer layer, int cell) => new(
        layer,
        cell,
        layer.Color.TryGetValue(cell, out var color) ? (byte[])color.Clone() : null,
        layer.Material.TryGetValue(cell, out var material) ? (byte[])material.Clone() : null);

    private void Push(List<CellSnapshot> entry)
    {
        if (entry.Count == 0)
            return;
        _undo.Push(entry);
        _redo.Clear();
        if (_undo.Count <= MaxUndo)
            return;
        var kept = _undo.Take(MaxUndo).Reverse().ToList();
        _undo.Clear();
        foreach (var item in kept)
            _undo.Push(item);
    }

    private bool Swap(Stack<List<CellSnapshot>> from, Stack<List<CellSnapshot>> to)
    {
        if (from.Count == 0)
            return false;
        var entry = from.Pop();
        var reverse = new List<CellSnapshot>(entry.Count);
        foreach (var snapshot in entry)
        {
            if (!_layers.Contains(snapshot.Layer))
                continue;
            reverse.Add(Snapshot(snapshot.Layer, snapshot.Cell));
            if (snapshot.Color is null)
                snapshot.Layer.Color.Remove(snapshot.Cell);
            else
                snapshot.Layer.Color[snapshot.Cell] = snapshot.Color;
            if (snapshot.Material is null)
                snapshot.Layer.Material.Remove(snapshot.Cell);
            else
                snapshot.Layer.Material[snapshot.Cell] = snapshot.Material;
        }
        to.Push(reverse);
        CompositeAll();
        return true;
    }

    /// <summary>The cells the most recent undo or redo touched, so they can be written back to the project.</summary>
    public IReadOnlyList<(PaintLayer Layer, int Cell)> LastSwapCells(bool afterUndo)
    {
        var stack = afterUndo ? _redo : _undo;
        return stack.Count == 0 ? [] : stack.Peek().Select(item => (item.Layer, item.Cell)).ToList();
    }

    private void DropHistory()
    {
        _undo.Clear();
        _redo.Clear();
    }

    private sealed record CellSnapshot(PaintLayer Layer, int Cell, byte[]? Color, byte[]? Material);

    private sealed class PaintFile
    {
        public int Version { get; set; } = 1;
        public int CellSize { get; set; } = 512;
        public bool Smooth { get; set; } = true;
        public List<PaintLayerEntry>? Layers { get; set; }
    }

    private sealed class PaintLayerEntry
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public string? Kind { get; set; }
        public string? Target { get; set; }
        public bool Visible { get; set; } = true;
        public bool HasModelPart { get; set; }
        public List<int>? Cells { get; set; }
    }
}

/// <summary>Writes an 8-bit RGBA PNG with no interlace, which is the kind <see cref="ImageFile"/> reads back.</summary>
public static class PngWriter
{
    public static void Write(string path, int width, int height, byte[] rgba) => File.WriteAllBytes(path, Encode(width, height, rgba));

    public static byte[] Encode(int width, int height, byte[] rgba)
    {
        using var raw = new MemoryStream();
        using (var zlib = new ZLibStream(raw, CompressionLevel.Fastest, leaveOpen: true))
        {
            var stride = width * 4;
            for (var y = 0; y < height; y++)
            {
                zlib.WriteByte(0);
                zlib.Write(rgba, y * stride, stride);
            }
        }
        using var file = new MemoryStream();
        file.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;
        header[9] = 6;
        Chunk(file, "IHDR", header);
        Chunk(file, "IDAT", raw.ToArray());
        Chunk(file, "IEND", []);
        return file.ToArray();
    }

    private static void Chunk(Stream stream, string type, byte[] data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        stream.Write(length);
        var tag = System.Text.Encoding.ASCII.GetBytes(type);
        stream.Write(tag);
        stream.Write(data);
        var crc = Crc(tag, data);
        BinaryPrimitives.WriteUInt32BigEndian(length, crc);
        stream.Write(length);
    }

    private static readonly uint[] Table = BuildTable();

    private static uint[] BuildTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    private static uint Crc(byte[] tag, byte[] data)
    {
        var c = 0xFFFFFFFFu;
        foreach (var value in tag)
            c = Table[(c ^ value) & 0xFF] ^ (c >> 8);
        foreach (var value in data)
            c = Table[(c ^ value) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }
}
