using System.Buffers.Binary;
using System.Text;

namespace RaceForge.Studio.Formats;

/// <summary>
/// Fits a body to armor. Gloves, bracers, sleeves, boots, robes and the rest switch the body to an armor shape (a geoset
/// variant, such as a glove with a flared cuff), and the item's texture is painted onto it. This gives an armor variant
/// another variant's shape, usually the bare one, so that armor no longer changes the body's outline: the variant's
/// skin records are made to draw the other variant's triangles. The model file and its bones are not touched; the new
/// skin file goes with a copy of the model.
/// </summary>
public static class GeosetFit
{
    /// <summary>Geoset groups that armor switches: gloves, boots, sleeves, kneepads, chest, pants, tabard, robe, cloak, belt, feet, torso, shoulders, helm, upper arm.</summary>
    public static readonly IReadOnlySet<int> ArmorGroups = new HashSet<int> { 4, 5, 8, 9, 10, 11, 12, 13, 15, 18, 20, 22, 26, 27, 28 };

    private const int SubmeshArrayField = 28;
    private const int SubmeshStride = 48;

    /// <summary>
    /// Copies the model (with its .anim files and the textures beside it) into <paramref name="outDirectory"/> as
    /// <paramref name="stem"/>, and writes its skin with each variant in <paramref name="useShapeOf"/> drawing the other
    /// variant's triangles. Returns the new model's path.
    /// </summary>
    public static (bool Ok, string Message, string? ModelPath) Write(string modelPath, IReadOnlyDictionary<ushort, ushort> useShapeOf, string outDirectory, string stem)
    {
        if (useShapeOf.Count == 0)
            return (false, "No armor shape is changed. Nothing was written.", null);
        var skinPath = M2Parser.SkinPathFor(modelPath, 0);
        if (!File.Exists(skinPath))
            return (false, $"{Path.GetFileName(skinPath)} is not beside the model. Nothing was written.", null);
        var skin = File.ReadAllBytes(skinPath);
        if (skin.Length < 48 || Encoding.ASCII.GetString(skin, 0, 4) != "SKIN")
            return (false, "The skin file is not a 3.3.5 skin (it does not start with SKIN). Use a 3.3.5 body. Nothing was written.", null);
        var count = BinaryPrimitives.ReadInt32LittleEndian(skin.AsSpan(SubmeshArrayField));
        var offset = BinaryPrimitives.ReadInt32LittleEndian(skin.AsSpan(SubmeshArrayField + 4));
        if (count < 0 || offset < 0 || offset + (long)count * SubmeshStride > skin.Length)
            return (false, "The skin file's part list does not fit in the file. Nothing was written.", null);
        ushort Id(int s) => BinaryPrimitives.ReadUInt16LittleEndian(skin.AsSpan(offset + s * SubmeshStride));

        var changed = 0;
        var missing = new List<string>();
        foreach (var (variant, source) in useShapeOf)
        {
            var targets = Enumerable.Range(0, count).Where(s => Id(s) == variant).ToList();
            var sources = Enumerable.Range(0, count).Where(s => Id(s) == source).ToList();
            if (targets.Count == 0 || sources.Count == 0)
            {
                missing.Add($"{variant} from {source}");
                continue;
            }
            for (var i = 0; i < targets.Count; i++)
            {
                var at = offset + targets[i] * SubmeshStride;
                if (i < sources.Count)
                    // Everything but the id: the triangles, vertices, bones and bounds of the other shape.
                    Array.Copy(skin, offset + sources[i] * SubmeshStride + 2, skin, at + 2, SubmeshStride - 2);
                else
                    BinaryPrimitives.WriteUInt16LittleEndian(skin.AsSpan(at + 10), 0); // no triangles left to draw
            }
            changed++;
        }
        if (changed == 0)
            return (false, "None of those shapes is in this model (" + string.Join(", ", missing) + "). Nothing was written.", null);

        Directory.CreateDirectory(outDirectory);
        var sourceStem = Path.GetFileNameWithoutExtension(modelPath);
        var folder = Path.GetDirectoryName(modelPath) ?? "";
        foreach (var file in Directory.EnumerateFiles(folder, sourceStem + "*"))
        {
            var name = Path.GetFileName(file);
            var rest = name[sourceStem.Length..];
            // Only this model's own files (stem.m2, stem00.skin, stem0012-00.anim, stem.txid3.blp...), not a longer name sharing the start.
            if (rest.Length > 0 && rest[0] != '.' && !char.IsAsciiDigit(rest[0]))
                continue;
            File.Copy(file, Path.Combine(outDirectory, stem + rest), overwrite: true);
        }
        File.WriteAllBytes(Path.Combine(outDirectory, stem + "00.skin"), skin);
        var model = Path.Combine(outDirectory, stem + ".m2");
        return (true, $"{changed} armor shape(s) now use another shape" + (missing.Count > 0 ? $"; not in this model: {string.Join(", ", missing)}" : "") + $". The fitted body is {model}.", model);
    }
}
