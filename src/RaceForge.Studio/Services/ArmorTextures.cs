using System.Text.RegularExpressions;
using RaceForge.Studio.Formats;

namespace RaceForge.Studio.Services;

/// <summary>
/// Chest, leg, boot, bracer, glove and belt armor in the client is not a model: it is textures under
/// item/texturecomponents that the game paints into regions of the body's texture. This lists the ones the
/// local client holds and lays them out the way the body's texture coordinates expect.
/// </summary>
public static class ArmorTextures
{
    public sealed record Piece(string Key, int Section, char Gender, ModelName File);

    /// <summary>
    /// Body regions in 1024 by 1024 units, from CharComponentTextureSections layouts 1 and 2: arm upper, arm lower,
    /// hand, torso upper, torso lower, leg upper, leg lower, foot. An HD body's texture is twice as wide, with the
    /// same regions in its left half.
    /// </summary>
    public static readonly (int X, int Y, int W, int H)[] Sections =
    [
        (0, 0, 512, 256), (0, 256, 512, 256), (0, 512, 512, 128),
        (512, 0, 512, 256), (512, 256, 512, 128), (512, 384, 512, 256), (512, 640, 512, 256), (512, 896, 512, 128)
    ];

    private static readonly Dictionary<string, int> FolderSections = new(StringComparer.OrdinalIgnoreCase)
    {
        ["armuppertexture"] = 0, ["armlowertexture"] = 1, ["handtexture"] = 2, ["torsouppertexture"] = 3,
        ["torsolowertexture"] = 4, ["leguppertexture"] = 5, ["leglowertexture"] = 6, ["foottexture"] = 7
    };

    private static readonly string[] KnownWords = ["chest", "robe", "shirt", "tabard", "sleeve", "pant", "pants", "boot", "boots", "glove", "gloves", "bracer", "belt"];
    private static readonly Regex Name = new(@"^(?<key>.+?)_(?:au|al|ha|tu|tl|lu|ll|fo)_(?<g>[mfu])(?:[_.].*)?\.blp$", RegexOptions.IgnoreCase);
    private static readonly object Gate = new();
    private static List<Piece>? _pieces;

    /// <summary>The slots this applies to, with the region a piece for it must have.</summary>
    public static int? MainSection(string slot) => slot switch
    {
        "chest" or "shirt" or "tabard" => 3,
        "legs" => 5,
        "feet" => 7,
        "wrist" => 1,
        "hands" => 2,
        "waist" => 4,
        _ => null
    };

    private static string[] Words(string slot) => slot switch
    {
        "chest" or "shirt" or "tabard" => ["chest", "robe", "shirt", "tabard"],
        "legs" => ["pant", "pants"],
        "feet" => ["boot", "boots"],
        "wrist" => ["bracer"],
        "hands" => ["glove", "gloves"],
        "waist" => ["belt"],
        _ => []
    };

    /// <summary>Reads one name, or null when it is not a body armor texture.</summary>
    public static Piece? Parse(ModelName file)
    {
        var path = file.Path.Replace('\\', '/');
        var parts = path.Split('/');
        if (parts.Length < 4 || !FolderSections.TryGetValue(parts[^2], out var section))
            return null;
        var match = Name.Match(parts[^1]);
        return match.Success ? new Piece(match.Groups["key"].Value.ToLowerInvariant(), section, char.ToLowerInvariant(match.Groups["g"].Value[0]), file) : null;
    }

    /// <summary>Every body armor texture the local client holds. Runs on a worker thread; read once.</summary>
    public static List<Piece> All(StudioSession session)
    {
        lock (Gate)
        {
            if (_pieces is not null)
                return _pieces;
        }
        GameTextures.WaitReady();
        var parsed = GameTextures.Under("item/texturecomponents/").Select(Parse).OfType<Piece>().ToList();
        var present = session.Casc.Present(parsed.Select(piece => piece.File).ToList());
        var list = parsed.Where(piece => present.Contains(piece.File.Id)).ToList();
        lock (Gate)
        {
            // An empty answer is not kept, so it is read again once the client is open.
            if (list.Count > 0)
                _pieces = list;
        }
        return list;
    }

    /// <summary>The pieces that fit a slot, by name: ones named for it, and unnamed ones with its main region.</summary>
    public static List<string> Keys(IEnumerable<Piece> pieces, string slot)
    {
        if (MainSection(slot) is not int main)
            return [];
        var words = Words(slot);
        return pieces.GroupBy(piece => piece.Key)
            .Where(group =>
            {
                var last = group.Key[(group.Key.LastIndexOf('_') + 1)..];
                return words.Contains(last) || (!KnownWords.Contains(last) && group.Any(piece => piece.Section == main));
            })
            .Select(group => group.Key)
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// One file per region for a piece, for a body of <paramref name="gender"/> ('m' or 'f'). A chest brings its sleeves.
    /// </summary>
    public static List<Piece> Files(IEnumerable<Piece> pieces, string key, char gender)
    {
        var cut = key.LastIndexOf('_');
        var last = cut < 0 ? "" : key[(cut + 1)..];
        var sleeves = last is "chest" or "robe" or "shirt" ? key[..cut] + "_sleeve" : null;
        return pieces.Where(piece => piece.Key == key || (piece.Key == sleeves && piece.Section <= 1))
            .GroupBy(piece => piece.Section)
            .Select(group => group.OrderBy(piece => piece.Key == key ? 0 : 1)
                .ThenBy(piece => piece.Gender == gender ? 0 : piece.Gender == 'u' ? 1 : 2)
                .ThenBy(piece => piece.File.Path.Length)
                .First())
            .OrderBy(piece => piece.Section)
            .ToList();
    }

    /// <summary>
    /// The pieces laid out like the body's texture, over the plate's own color. <paramref name="wide"/> is an HD body,
    /// whose texture is twice as wide as tall. Made at half the game's size.
    /// </summary>
    public static DecodedTexture Compose(IReadOnlyList<(int Section, DecodedTexture Image)> parts, bool wide, byte r, byte g, byte b)
    {
        var width = wide ? 1024 : 512;
        const int height = 512;
        var rgba = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            rgba[i * 4] = r;
            rgba[i * 4 + 1] = g;
            rgba[i * 4 + 2] = b;
            rgba[i * 4 + 3] = 255;
        }
        foreach (var (section, image) in parts)
            Paste(rgba, width, image, Sections[section], 0.5f, 0, 0, keepHoles: true);
        return new DecodedTexture(width, height, rgba);
    }

    /// <summary>
    /// The pieces painted into a body skin the way the game composes worn armor: each region scaled to the skin's size.
    /// The skin itself is not changed.
    /// </summary>
    public static DecodedTexture ComposeOnto(DecodedTexture skin, IReadOnlyList<(int Section, DecodedTexture Image)> parts)
    {
        var rgba = (byte[])skin.Rgba.Clone();
        var scale = skin.Height / 1024f;
        foreach (var (section, image) in parts)
            if (section >= 0 && section < Sections.Length)
                Paste(rgba, skin.Width, image, Sections[section], scale, 0, 0);
        return new DecodedTexture(skin.Width, skin.Height, rgba);
    }

    /// <summary>Only the regions the pieces use, on a dark ground, for the picker's preview.</summary>
    public static DecodedTexture Sheet(IReadOnlyList<(int Section, DecodedTexture Image)> parts)
    {
        var x0 = parts.Min(part => Sections[part.Section].X);
        var y0 = parts.Min(part => Sections[part.Section].Y);
        var x1 = parts.Max(part => Sections[part.Section].X + Sections[part.Section].W);
        var y1 = parts.Max(part => Sections[part.Section].Y + Sections[part.Section].H);
        var width = (x1 - x0) / 2;
        var height = (y1 - y0) / 2;
        var rgba = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            rgba[i * 4] = 18;
            rgba[i * 4 + 1] = 22;
            rgba[i * 4 + 2] = 30;
            rgba[i * 4 + 3] = 255;
        }
        foreach (var (section, image) in parts)
            Paste(rgba, width, image, Sections[section], 0.5f, x0 / 2, y0 / 2);
        return new DecodedTexture(width, height, rgba);
    }

    /// <param name="keepHoles">
    /// Copy the piece's own alpha too, so the see-through parts of an armor texture (gaps meant to show skin) stay
    /// see-through on a drawn plate; the colour under them is still the plate colour, for anything that ignores alpha.
    /// </param>
    private static void Paste(byte[] rgba, int width, DecodedTexture image, (int X, int Y, int W, int H) rect, float scale, int offsetX, int offsetY, bool keepHoles = false)
    {
        var left = (int)(rect.X * scale) - offsetX;
        var topY = (int)(rect.Y * scale) - offsetY;
        var w = (int)(rect.W * scale);
        var h = (int)(rect.H * scale);
        var height = rgba.Length / 4 / width;
        for (var y = 0; y < h; y++)
        {
            var sy = Math.Min(image.Height - 1, y * image.Height / h);
            for (var x = 0; x < w; x++)
            {
                var px = left + x;
                var py = topY + y;
                if (px < 0 || py < 0 || px >= width || py >= height)
                    continue;
                var sx = Math.Min(image.Width - 1, x * image.Width / w);
                var from = (sy * image.Width + sx) * 4;
                var to = (py * width + px) * 4;
                var a = image.Rgba[from + 3] / 255f;
                for (var c = 0; c < 3; c++)
                    rgba[to + c] = (byte)(image.Rgba[from + c] * a + rgba[to + c] * (1 - a));
                if (keepHoles)
                    rgba[to + 3] = image.Rgba[from + 3];
            }
        }
    }

    /// <summary>The area the sections fill in the composed texture, in its 0 to 1 coordinates.</summary>
    public static (float U0, float V0, float U1, float V1) Area(IEnumerable<int> sections, bool wide)
    {
        var width = wide ? 2048f : 1024f;
        var list = sections.Where(section => section >= 0 && section < Sections.Length).Select(section => Sections[section]).ToList();
        if (list.Count == 0)
            return (0, 0, 1, 1);
        return (list.Min(r => r.X) / width, list.Min(r => r.Y) / 1024f, list.Max(r => r.X + r.W) / width, list.Max(r => r.Y + r.H) / 1024f);
    }

    /// <summary>The body's texture coordinates moved, sized, and fitted the way the plate asks, around <paramref name="area"/>.</summary>
    public static float[] MapUvs(DrawnArmor armor, float[] uvs, (float U0, float V0, float U1, float V1) area)
    {
        var cu = (area.U0 + area.U1) * 0.5f;
        var cv = (area.V0 + area.V1) * 0.5f;
        var size = MathF.Max(0.05f, armor.TexSize);
        var mapped = new float[uvs.Length];
        // shortcut: turns in texture-coordinate space, so a non-square body texture skews a little at odd angles; use the texture's aspect if that shows.
        var (sin, cos) = MathF.SinCos(-armor.TexTurn * MathF.PI / 180f);
        for (var i = 0; i + 1 < uvs.Length; i += 2)
        {
            var u = uvs[i] * armor.FitScaleU + armor.FitOffsetU;
            var v = uvs[i + 1] * armor.FitScaleV + armor.FitOffsetV;
            var du = (u - cu) / size;
            var dv = (v - cv) / size;
            mapped[i] = du * cos - dv * sin + cu - armor.TexShiftU * (area.U1 - area.U0);
            mapped[i + 1] = du * sin + dv * cos + cv - armor.TexShiftV * (area.V1 - area.V0);
        }
        return mapped;
    }

    /// <summary>
    /// Sets the plate's fit so the texture coordinates of its triangles span <paramref name="area"/>, for bodies whose
    /// texture is not laid out like a playable race's. False when the triangles have no spread.
    /// </summary>
    public static bool Fit(DrawnArmor armor, float[] uvs, uint[] indices, (float U0, float V0, float U1, float V1) area)
    {
        float u0 = float.MaxValue, v0 = float.MaxValue, u1 = float.MinValue, v1 = float.MinValue;
        foreach (var t in armor.Triangles)
        {
            for (var corner = 0; corner < 3 && t * 3 + corner < indices.Length; corner++)
            {
                var vertex = (int)indices[t * 3 + corner];
                if (vertex * 2 + 1 >= uvs.Length)
                    continue;
                u0 = MathF.Min(u0, uvs[vertex * 2]);
                u1 = MathF.Max(u1, uvs[vertex * 2]);
                v0 = MathF.Min(v0, uvs[vertex * 2 + 1]);
                v1 = MathF.Max(v1, uvs[vertex * 2 + 1]);
            }
        }
        if (u1 - u0 < 1e-5f || v1 - v0 < 1e-5f)
            return false;
        armor.FitScaleU = (area.U1 - area.U0) / (u1 - u0);
        armor.FitScaleV = (area.V1 - area.V0) / (v1 - v0);
        armor.FitOffsetU = area.U0 - u0 * armor.FitScaleU;
        armor.FitOffsetV = area.V0 - v0 * armor.FitScaleV;
        armor.TexSize = 1f;
        armor.TexShiftU = armor.TexShiftV = armor.TexTurn = 0f;
        return true;
    }

    /// <summary>Takes a piece's file out of the client and decodes it; null when it cannot be read.</summary>
    public static (string? CachePath, DecodedTexture? Image) Load(StudioSession session, Piece piece)
    {
        var extracted = session.Casc.ExtractFileData(piece.File.Id, piece.File.Path);
        if (!extracted.Ok || extracted.CachePath is null)
            return (null, null);
        return (extracted.CachePath, BlpImage.Decode(extracted.CachePath).Image);
    }
}
