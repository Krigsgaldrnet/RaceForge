using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace RaceForge.Studio.Formats;

/// <summary>One extra textured part added to the body: drawn armor, a placed piece, an asset, or 3D lines.</summary>
public sealed class ExportPart
{
    public required float[] Positions { get; init; }
    public required float[] Normals { get; init; }
    public required float[] Uvs { get; init; }
    public required uint[] Indices { get; init; }
    /// <summary>Per vertex, the body vertex whose bone weights it copies, so it moves with that spot.</summary>
    public int[] WeightFrom { get; init; } = [];
    /// <summary>
    /// Per vertex, its own four bone weights then four bone indices into the body's bones (8 bytes, as an M2 vertex
    /// keeps them). Used instead of WeightFrom when set: a part taken from another model keeps its skinning.
    /// </summary>
    public byte[]? Skinning { get; init; }
    /// <summary>Client path of the part's texture, such as Creature\MyRace\MyRace_chest.blp.</summary>
    public required string Texture { get; init; }
    /// <summary>Drawn as added light (spell effects).</summary>
    public bool Glow { get; init; }
    /// <summary>The geoset the part belongs to: 0 always shows; a hair or beard id makes it a character-creation choice.</summary>
    public ushort GeosetId { get; init; }
    /// <summary>
    /// When 0 or more, the part wears this texture record of the body itself (a seam strip wears the skin) and Texture is
    /// left empty; -1 adds Texture as a new record.
    /// </summary>
    public int BodyTexture { get; init; } = -1;
}

/// <summary>
/// Writes a model the 3.3.5a client reads: version 264 MD20 with one skin file, external animations as .anim files,
/// the body's textures named as files, and extra parts appended as their own submeshes and batches.
/// A retail MD21 model is unwrapped; its .anim files are taken out of their AFM2 chunk. Particle emitters and ribbons
/// are left out, because retail records crash this client.
/// </summary>
public static class GameModelExport
{
    private const int SkinHeader = 48;
    private const int SubmeshStride = 48;
    private const int BatchStride = 24;

    public static (bool Ok, string Message, List<string> Files) Write(
        string modelPath,
        Func<uint, byte[]?> fileData,
        IReadOnlyDictionary<int, string> textureNames,
        IReadOnlySet<TriangleKey>? erased,
        IReadOnlyList<ExportPart> parts,
        string outDirectory,
        string stem,
        IReadOnlyDictionary<int, uint>? kinds = null,
        IReadOnlyList<BoneAdjustment>? boneEdits = null)
    {
        var written = new List<string>();
        var md20 = M2Extras.Md20(modelPath, out var tail);
        if (md20 is null)
            return (false, "The model is not an MD20 or MD21 file. Nothing was written.", written);
        var chunks = Chunks(tail);
        if (chunks.ContainsKey("SKID"))
            return (false, "This model keeps its bones in a separate .skel file, which the 3.3.5 client cannot read. Use an older (SD) body. Nothing was written.", written);
        var skinPath = M2Parser.SkinPathFor(modelPath, 0);
        if (!File.Exists(skinPath))
            return (false, $"{Path.GetFileName(skinPath)} is not beside the model. Nothing was written.", written);
        var skin = File.ReadAllBytes(skinPath);
        if (skin.Length < SkinHeader || Encoding.ASCII.GetString(skin, 0, 4) != "SKIN")
            return (false, "The skin file does not start with SKIN. Nothing was written.", written);

        var m = new List<byte>(md20);
        U32(m, 4, M2Parser.WotlkVersion);
        U32(m, 0x44, 1);
        // Retail particle and ribbon records crash this client.
        Arr(m, 0x120, 0, 0);
        Arr(m, 0x128, 0, 0);

        // ---- vertices
        var (vertexCount, vertexAt) = ReadArr(md20, M2Parser.VertexArrayField);
        var extraVertices = parts.Sum(part => part.Positions.Length / 3);
        if (vertexCount + extraVertices > 65535)
            return (false, $"The body and its added parts have {vertexCount + extraVertices} vertices. The 3.3.5 skin indexes them with 16 bits. Remove some drawn armor or assets. Nothing was written.", written);
        var vertices = new byte[(vertexCount + extraVertices) * M2Parser.VertexStride];
        Buffer.BlockCopy(md20, vertexAt, vertices, 0, vertexCount * M2Parser.VertexStride);
        var cursor = vertexCount;
        foreach (var part in parts)
        {
            for (var v = 0; v < part.Positions.Length / 3; v++, cursor++)
            {
                var at = cursor * M2Parser.VertexStride;
                F(vertices, at, part.Positions[v * 3]);
                F(vertices, at + 4, part.Positions[v * 3 + 1]);
                F(vertices, at + 8, part.Positions[v * 3 + 2]);
                if (part.Skinning is { } skinning && skinning.Length >= (v + 1) * 8)
                    Buffer.BlockCopy(skinning, v * 8, vertices, at + M2Parser.BoneWeightField, 8);
                else
                {
                    var from = Math.Clamp(v < part.WeightFrom.Length ? part.WeightFrom[v] : 0, 0, Math.Max(0, vertexCount - 1));
                    Buffer.BlockCopy(md20, vertexAt + from * M2Parser.VertexStride + M2Parser.BoneWeightField, vertices, at + M2Parser.BoneWeightField, 8);
                }
                F(vertices, at + 20, part.Normals[v * 3]);
                F(vertices, at + 24, part.Normals[v * 3 + 1]);
                F(vertices, at + 28, part.Normals[v * 3 + 2]);
                F(vertices, at + M2Parser.Uv0Field, part.Uvs.Length > v * 2 + 1 ? part.Uvs[v * 2] : 0f);
                F(vertices, at + M2Parser.Uv0Field + 4, part.Uvs.Length > v * 2 + 1 ? part.Uvs[v * 2 + 1] : 0f);
            }
        }
        Arr(m, M2Parser.VertexArrayField, vertexCount + extraVertices, Append(m, vertices));

        // ---- textures: the body's are named as files; each part adds one
        var (textureCount, textureAt) = ReadArr(md20, M2Materials.TextureArrayField);
        var partTextures = parts.Where(part => part.BodyTexture < 0).Select(part => part.Texture).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var records = new List<(uint Type, uint Flags, string Name)>();
        for (var i = 0; i < textureCount; i++)
        {
            var at = textureAt + i * M2Materials.TextureStride;
            var type = BinaryPrimitives.ReadUInt32LittleEndian(md20.AsSpan(at));
            var flags = BinaryPrimitives.ReadUInt32LittleEndian(md20.AsSpan(at + 4));
            var (length, nameAt) = ReadArr(md20, at + 8);
            var name = length > 1 && nameAt + length <= md20.Length ? Encoding.ASCII.GetString(md20, nameAt, length - 1) : "";
            if (textureNames.TryGetValue(i, out var given))
                records.Add((0, flags, given));
            else if (kinds is not null && kinds.TryGetValue(i, out var kind))
                records.Add((kind, flags, "")); // a texture the client fills in, such as the body skin
            else
                records.Add((type, flags, name));
        }
        foreach (var name in partTextures)
            records.Add((0, 3, name));
        var textureBlock = new byte[records.Count * M2Materials.TextureStride];
        var nameOffsets = new List<(int Length, int Offset)>();
        foreach (var record in records)
        {
            if (record.Name.Length == 0)
            {
                nameOffsets.Add((0, 0));
                continue;
            }
            var bytes = Encoding.ASCII.GetBytes(record.Name + "\0");
            nameOffsets.Add((bytes.Length, Append(m, bytes)));
        }
        for (var i = 0; i < records.Count; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(textureBlock.AsSpan(i * 16), records[i].Type);
            BinaryPrimitives.WriteUInt32LittleEndian(textureBlock.AsSpan(i * 16 + 4), records[i].Flags);
            BinaryPrimitives.WriteUInt32LittleEndian(textureBlock.AsSpan(i * 16 + 8), (uint)nameOffsets[i].Length);
            BinaryPrimitives.WriteUInt32LittleEndian(textureBlock.AsSpan(i * 16 + 12), (uint)nameOffsets[i].Offset);
        }
        Arr(m, M2Materials.TextureArrayField, records.Count, Append(m, textureBlock));

        // ---- texture lookup, materials, bone lookup
        var textureLookup = U16s(md20, M2Materials.TextureLookupField);
        var lookupOf = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < partTextures.Count; i++)
        {
            lookupOf[partTextures[i]] = textureLookup.Count;
            textureLookup.Add((ushort)(textureCount + i));
        }
        var bodyLookup = new Dictionary<int, int>();
        foreach (var index in parts.Where(part => part.BodyTexture >= 0).Select(part => part.BodyTexture).Distinct())
        {
            bodyLookup[index] = textureLookup.Count;
            textureLookup.Add((ushort)Math.Min(index, textureCount - 1));
        }
        Arr(m, M2Materials.TextureLookupField, textureLookup.Count, Append(m, U16Bytes(textureLookup)));
        var (materialCount, materialAt) = ReadArr(md20, M2Materials.MaterialArrayField);
        var materials = new byte[(materialCount + 2) * 4];
        Buffer.BlockCopy(md20, materialAt, materials, 0, materialCount * 4);
        // An opaque two-sided material, then an unlit, depth-write-off additive one for glowing effects.
        BinaryPrimitives.WriteUInt16LittleEndian(materials.AsSpan(materialCount * 4), 0x04);
        BinaryPrimitives.WriteUInt16LittleEndian(materials.AsSpan(materialCount * 4 + 2), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(materials.AsSpan(materialCount * 4 + 4), 0x01 | 0x04 | 0x10);
        BinaryPrimitives.WriteUInt16LittleEndian(materials.AsSpan(materialCount * 4 + 6), 4);
        Arr(m, M2Materials.MaterialArrayField, materialCount + 2, Append(m, materials));
        var boneLookup = U16s(md20, 0x78);

        // ---- skin
        var lookup = U16s(skin, 4);
        var skinIndices = U16s(skin, 12);
        var (propertyCount, propertyAt) = ReadArr(skin, 20);
        var properties = new List<byte>(skin.AsSpan(propertyAt, Math.Min(propertyCount * 4, skin.Length - propertyAt)).ToArray());
        while (properties.Count < lookup.Count * 4)
            properties.Add(0);
        var (submeshCount, submeshAt) = ReadArr(skin, 28);
        var (batchCount, batchAt) = ReadArr(skin, 36);
        var boneCountMax = BinaryPrimitives.ReadUInt32LittleEndian(skin.AsSpan(44));
        var submeshes = new List<byte[]>();
        var indices = new List<ushort>();
        var removed = 0;
        for (var s = 0; s < submeshCount; s++)
        {
            var record = skin.AsSpan(submeshAt + s * SubmeshStride, SubmeshStride).ToArray();
            var start = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(8)) | (BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(2)) << 16);
            var count = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(10));
            var newStart = indices.Count;
            for (var t = start; t + 2 < start + count && t + 2 < skinIndices.Count; t += 3)
            {
                var a = skinIndices[t];
                var b = skinIndices[t + 1];
                var c = skinIndices[t + 2];
                // Triangles erased in the editor (hidden skin) stay out of the game too.
                if (erased is { Count: > 0 } && a < lookup.Count && b < lookup.Count && c < lookup.Count
                    && erased.Contains(TriangleKey.From(lookup[a], lookup[b], lookup[c])))
                {
                    removed++;
                    continue;
                }
                indices.Add(a);
                indices.Add(b);
                indices.Add(c);
            }
            SetStart(record, newStart, indices.Count - newStart);
            submeshes.Add(record);
        }
        var batches = new List<byte[]>();
        for (var b = 0; b < batchCount; b++)
            batches.Add(skin.AsSpan(batchAt + b * BatchStride, BatchStride).ToArray());
        var reference = batches.Count > 0 ? batches[0] : new byte[BatchStride];

        var nextVertex = vertexCount;
        foreach (var part in parts)
        {
            var count = part.Positions.Length / 3;
            var vertexStart = lookup.Count;
            var combos = new List<ushort>();
            var influences = 1;
            for (var v = 0; v < count; v++)
            {
                var global = nextVertex + v;
                lookup.Add((ushort)global);
                var at = global * M2Parser.VertexStride;
                var used = 0;
                for (var k = 0; k < 4; k++)
                {
                    var weight = vertices[at + M2Parser.BoneWeightField + k];
                    var bone = vertices[at + M2Parser.BoneIndexField + k];
                    if (weight == 0)
                    {
                        properties.Add(0);
                        continue;
                    }
                    used++;
                    var local = combos.IndexOf(bone);
                    if (local < 0)
                    {
                        combos.Add(bone);
                        local = combos.Count - 1;
                    }
                    properties.Add((byte)local);
                }
                influences = Math.Max(influences, used);
            }
            if (combos.Count == 0)
                combos.Add(0);
            var indexStart = indices.Count;
            foreach (var index in part.Indices)
                indices.Add((ushort)(vertexStart + index));
            if (indices.Count > 0x7FFFF)
                return (false, "The body and its added parts have too many triangles for one 3.3.5 skin. Nothing was written.", written);
            var center = Vector3.Zero;
            for (var v = 0; v < count; v++)
                center += new Vector3(part.Positions[v * 3], part.Positions[v * 3 + 1], part.Positions[v * 3 + 2]);
            center /= Math.Max(1, count);
            var radius = 0f;
            for (var v = 0; v < count; v++)
                radius = MathF.Max(radius, Vector3.Distance(center, new Vector3(part.Positions[v * 3], part.Positions[v * 3 + 1], part.Positions[v * 3 + 2])));
            var submesh = new byte[SubmeshStride];
            BinaryPrimitives.WriteUInt16LittleEndian(submesh.AsSpan(0), part.GeosetId);
            BinaryPrimitives.WriteUInt16LittleEndian(submesh.AsSpan(4), (ushort)vertexStart);
            BinaryPrimitives.WriteUInt16LittleEndian(submesh.AsSpan(6), (ushort)count);
            SetStart(submesh, indexStart, part.Indices.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(submesh.AsSpan(12), (ushort)combos.Count);
            BinaryPrimitives.WriteUInt16LittleEndian(submesh.AsSpan(14), (ushort)boneLookup.Count);
            BinaryPrimitives.WriteUInt16LittleEndian(submesh.AsSpan(16), (ushort)influences);
            BinaryPrimitives.WriteUInt16LittleEndian(submesh.AsSpan(18), combos[0]);
            F(submesh, 20, center.X);
            F(submesh, 24, center.Y);
            F(submesh, 28, center.Z);
            F(submesh, 32, center.X);
            F(submesh, 36, center.Y);
            F(submesh, 40, center.Z);
            F(submesh, 44, radius);
            boneLookup.AddRange(combos);
            boneCountMax = Math.Max(boneCountMax, (uint)combos.Count);
            var batch = (byte[])reference.Clone();
            batch[0] = 16;
            batch[1] = 0;
            BinaryPrimitives.WriteUInt16LittleEndian(batch.AsSpan(2), 0);
            BinaryPrimitives.WriteUInt16LittleEndian(batch.AsSpan(4), (ushort)submeshes.Count);
            BinaryPrimitives.WriteUInt16LittleEndian(batch.AsSpan(6), (ushort)submeshes.Count);
            BinaryPrimitives.WriteInt16LittleEndian(batch.AsSpan(8), -1);
            BinaryPrimitives.WriteUInt16LittleEndian(batch.AsSpan(10), (ushort)(materialCount + (part.Glow ? 1 : 0)));
            BinaryPrimitives.WriteUInt16LittleEndian(batch.AsSpan(12), 0);
            BinaryPrimitives.WriteUInt16LittleEndian(batch.AsSpan(14), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(batch.AsSpan(16), (ushort)(part.BodyTexture >= 0 ? bodyLookup[part.BodyTexture] : lookupOf[part.Texture]));
            BinaryPrimitives.WriteUInt16LittleEndian(batch.AsSpan(18), 0);
            submeshes.Add(submesh);
            batches.Add(batch);
            nextVertex += count;
        }
        Arr(m, 0x78, boneLookup.Count, Append(m, U16Bytes(boneLookup)));

        var skinOut = new List<byte>(new byte[SkinHeader]);
        "SKIN"u8.ToArray().CopyTo(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(skinOut));
        Arr(skinOut, 4, lookup.Count, Append(skinOut, U16Bytes(lookup), 4));
        Arr(skinOut, 12, indices.Count, Append(skinOut, U16Bytes(indices), 4));
        Arr(skinOut, 20, lookup.Count, Append(skinOut, properties.Take(lookup.Count * 4).ToArray(), 4));
        Arr(skinOut, 28, submeshes.Count, Append(skinOut, submeshes.SelectMany(item => item).ToArray(), 4));
        Arr(skinOut, 36, batches.Count, Append(skinOut, batches.SelectMany(item => item).ToArray(), 4));
        U32(skinOut, 44, boneCountMax);

        // ---- external animations, read first so skeleton edits can be written into them
        var animFiles = new List<(string Name, List<byte> Data, byte[] Original, ushort Id, ushort Sub)>();
        var missingAnims = 0;
        if (chunks.TryGetValue("AFID", out var afid))
        {
            for (var at = 0; at + 8 <= afid.Length; at += 8)
            {
                var animId = BinaryPrimitives.ReadUInt16LittleEndian(afid.AsSpan(at));
                var subId = BinaryPrimitives.ReadUInt16LittleEndian(afid.AsSpan(at + 2));
                var id = BinaryPrimitives.ReadUInt32LittleEndian(afid.AsSpan(at + 4));
                if (id == 0)
                    continue;
                var data = fileData(id);
                var raw = data is null ? null : AnimData(data);
                if (raw is null)
                {
                    missingAnims++;
                    continue;
                }
                animFiles.Add(($"{stem}{animId:D4}-{subId:D2}.anim", [.. raw], raw, animId, subId));
            }
        }
        else
        {
            // A 3.3.5 model already names its .anim files after itself (name0004-00.anim): copied under the new name.
            var folder = Path.GetDirectoryName(modelPath) ?? "";
            var source = Path.GetFileNameWithoutExtension(modelPath);
            foreach (var file in Directory.EnumerateFiles(folder, source + "*.anim"))
            {
                var suffix = Path.GetFileName(file)[source.Length..];
                var raw = File.ReadAllBytes(file);
                ushort.TryParse(suffix.AsSpan(0, Math.Min(4, suffix.Length)), out var animId);
                ushort.TryParse(suffix.Length >= 7 ? suffix.AsSpan(5, 2) : "", out var subId);
                animFiles.Add((stem + suffix, [.. raw], raw, animId, subId));
            }
        }

        // ---- skeleton edits from the Skeleton tab, written into every animation
        var baked = "";
        if (boneEdits is { Count: > 0 } && boneEdits.Any(edit => !edit.IsBindPose))
        {
            var sequences = M2Parser.Parse(modelPath).Mesh?.Sequences ?? [];
            var (changed, note) = SkeletonBake.Apply(m, md20, boneEdits, sequences, index =>
            {
                var sequence = sequences[index];
                var file = animFiles.FindIndex(item => item.Id == sequence.Id && item.Sub == sequence.VariationIndex);
                return file < 0 ? null : (animFiles[file].Original, animFiles[file].Data);
            });
            if (changed > 0)
                baked = $", skeleton edits written into {changed} bone track(s){note}";
        }

        // ---- bounds, then write
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (var v = 0; v < vertexCount + extraVertices; v++)
        {
            var p = new Vector3(BitConverter.ToSingle(vertices, v * 48), BitConverter.ToSingle(vertices, v * 48 + 4), BitConverter.ToSingle(vertices, v * 48 + 8));
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        var bounds = m.ToArray();
        F(bounds, M2Parser.BoundsField, min.X);
        F(bounds, M2Parser.BoundsField + 4, min.Y);
        F(bounds, M2Parser.BoundsField + 8, min.Z);
        F(bounds, M2Parser.BoundsField + 12, max.X);
        F(bounds, M2Parser.BoundsField + 16, max.Y);
        F(bounds, M2Parser.BoundsField + 20, max.Z);
        F(bounds, M2Parser.BoundsField + 24, Vector3.Distance((min + max) * 0.5f, max));

        Directory.CreateDirectory(outDirectory);
        var outModel = Path.Combine(outDirectory, stem + ".m2");
        var outSkin = M2Parser.SkinPathFor(outModel, 0);
        File.WriteAllBytes(outModel, bounds);
        File.WriteAllBytes(outSkin, skinOut.ToArray());
        written.Add(outModel);
        written.Add(outSkin);

        foreach (var anim in animFiles)
        {
            var file = Path.Combine(outDirectory, anim.Name);
            File.WriteAllBytes(file, anim.Data.ToArray());
            written.Add(file);
        }
        var anims = animFiles.Count;

        var check = M2Parser.Parse(outModel);
        if (check.Mesh is null || check.Mesh.VertexCount != vertexCount + extraVertices)
            return (false, $"The written model did not read back. {check.Message}", written);
        var message = $"{Path.GetFileName(outModel)}: version 264, {vertexCount + extraVertices:N0} vertices ({extraVertices:N0} added in {parts.Count} parts), {records.Count} textures, {anims} .anim files"
            + (missingAnims > 0 ? $" ({missingAnims} animation files were not in the client and are left out)" : "")
            + (removed > 0 ? $", {removed} hidden triangles left out" : "") + baked + ".";
        return (true, message, written);
    }

    /// <summary>The raw animation data the 3.3.5 client expects: a retail file's AFM2 chunk, or the file itself.</summary>
    public static byte[]? AnimData(byte[] file)
    {
        if (file.Length < 8)
            return file;
        var magic = Encoding.ASCII.GetString(file, 0, 4);
        if (magic is not ("AFM2" or "AFSA" or "AFSB"))
            return file;
        foreach (var (name, data) in Chunks(file))
        {
            if (name == "AFM2")
                return data;
        }
        return null;
    }

    private static Dictionary<string, byte[]> Chunks(byte[] data)
    {
        var chunks = new Dictionary<string, byte[]>();
        var cursor = 0;
        while (cursor + 8 <= data.Length)
        {
            var magic = Encoding.ASCII.GetString(data, cursor, 4);
            var size = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(cursor + 4));
            if (size < 0 || cursor + 8L + size > data.Length)
                break;
            chunks.TryAdd(magic, data.AsSpan(cursor + 8, size).ToArray());
            cursor += 8 + size;
        }
        return chunks;
    }

    private static void SetStart(byte[] submesh, int start, int count)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(submesh.AsSpan(2), (ushort)(start >> 16));
        BinaryPrimitives.WriteUInt16LittleEndian(submesh.AsSpan(8), (ushort)(start & 0xFFFF));
        BinaryPrimitives.WriteUInt16LittleEndian(submesh.AsSpan(10), (ushort)count);
    }

    private static (int Count, int Offset) ReadArr(byte[] data, int field) =>
        field + 8 > data.Length ? (0, 0) : ((int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(field)), (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(field + 4)));

    private static List<ushort> U16s(byte[] data, int field)
    {
        var (count, offset) = ReadArr(data, field);
        var list = new List<ushort>(count);
        for (var i = 0; i < count && offset + i * 2 + 2 <= data.Length; i++)
            list.Add(BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset + i * 2)));
        return list;
    }

    private static byte[] U16Bytes(List<ushort> values)
    {
        var bytes = new byte[values.Count * 2];
        for (var i = 0; i < values.Count; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(i * 2), values[i]);
        return bytes;
    }

    /// <summary>Adds bytes at the end, aligned, and returns where they start.</summary>
    internal static int Append(List<byte> target, byte[] data, int align = 16)
    {
        while (target.Count % align != 0)
            target.Add(0);
        var at = target.Count;
        target.AddRange(data);
        return at;
    }

    private static void Arr(List<byte> target, int field, int count, int offset)
    {
        U32(target, field, (uint)count);
        U32(target, field + 4, (uint)(count == 0 ? 0 : offset));
    }

    private static void U32(List<byte> target, int at, uint value)
    {
        target[at] = (byte)value;
        target[at + 1] = (byte)(value >> 8);
        target[at + 2] = (byte)(value >> 16);
        target[at + 3] = (byte)(value >> 24);
    }

    private static void F(byte[] target, int at, float value) => BinaryPrimitives.WriteSingleLittleEndian(target.AsSpan(at), value);
}
