using System.Buffers.Binary;

namespace RaceForge.Studio.Formats;

/// <summary>
/// One M2Texture record. Type 0 is a file named by the model: by FileDataId in TXID (retail), or by Name in the record itself
/// (3.3.5a and other MPQ clients). Other types are filled in by the game from a database row.
/// </summary>
public sealed record ModelTexture(int Index, uint Type, uint Flags, uint FileDataId, string Name = "")
{
    public bool WrapX => (Flags & 1) != 0;
    public bool WrapY => (Flags & 2) != 0;
}

/// <summary>The texture and blend mode the first batch of a submesh asks for. TextureIndex is -1 when no batch names one.</summary>
public sealed record SubmeshMaterial(int TextureIndex, int BlendMode, bool TwoSided)
{
    public static readonly SubmeshMaterial None = new(-1, 0, false);
}

/// <summary>
/// Reads which texture each submesh uses: skin batch, then the texture lookup at 0x80,
/// then the M2Texture record at 0x50, then the file data id in TXID.
/// </summary>
public static class M2Materials
{
    public const int MaxPartTextures = 10;
    public const int TextureArrayField = 0x50;
    public const int MaterialArrayField = 0x70;
    public const int TextureLookupField = 0x80;
    public const int SkinBatchField = 36;
    public const int BatchStride = 24;
    public const int TextureStride = 16;
    public const int MaterialStride = 4;

    public static (IReadOnlyList<ModelTexture> Textures, IReadOnlyList<SubmeshMaterial> Parts) Read(
        byte[] md20,
        byte[] skin,
        IReadOnlyList<M2Parser.StoredTexture> stored,
        int submeshCount)
    {
        var textures = ReadTextures(md20, stored);
        if (submeshCount <= 0 || !Array(skin, SkinBatchField, BatchStride, out var batchCount, out var batchOffset))
            return (textures, []);
        Array(md20, TextureLookupField, 2, out var lookupCount, out var lookupOffset);
        Array(md20, MaterialArrayField, MaterialStride, out var materialCount, out var materialOffset);

        var parts = new SubmeshMaterial[submeshCount];
        var layer = new int[submeshCount];
        System.Array.Fill(parts, SubmeshMaterial.None);
        System.Array.Fill(layer, int.MaxValue);
        for (var i = 0; i < batchCount; i++)
        {
            var at = batchOffset + i * BatchStride;
            int section = BinaryPrimitives.ReadUInt16LittleEndian(skin.AsSpan(at + 4));
            int material = BinaryPrimitives.ReadUInt16LittleEndian(skin.AsSpan(at + 10));
            int materialLayer = BinaryPrimitives.ReadUInt16LittleEndian(skin.AsSpan(at + 12));
            int combo = BinaryPrimitives.ReadUInt16LittleEndian(skin.AsSpan(at + 16));
            if (section >= submeshCount || materialLayer >= layer[section])
                continue;
            var texture = -1;
            if (combo < lookupCount)
            {
                int index = BinaryPrimitives.ReadUInt16LittleEndian(md20.AsSpan(lookupOffset + combo * 2));
                if (index < textures.Count)
                    texture = index;
            }
            var blend = 0;
            var twoSided = false;
            if (material < materialCount)
            {
                var flags = BinaryPrimitives.ReadUInt16LittleEndian(md20.AsSpan(materialOffset + material * MaterialStride));
                blend = BinaryPrimitives.ReadUInt16LittleEndian(md20.AsSpan(materialOffset + material * MaterialStride + 2));
                twoSided = (flags & 0x04) != 0;
            }
            parts[section] = new SubmeshMaterial(texture, blend, twoSided);
            layer[section] = materialLayer;
        }
        return (textures, parts);
    }

    private static IReadOnlyList<ModelTexture> ReadTextures(byte[] md20, IReadOnlyList<M2Parser.StoredTexture> stored)
    {
        if (!Array(md20, TextureArrayField, TextureStride, out var count, out var offset))
            return [];
        var list = new List<ModelTexture>(count);
        for (var i = 0; i < count; i++)
        {
            var at = offset + i * TextureStride;
            var type = BinaryPrimitives.ReadUInt32LittleEndian(md20.AsSpan(at));
            var flags = BinaryPrimitives.ReadUInt32LittleEndian(md20.AsSpan(at + 4));
            uint id = 0;
            foreach (var file in stored)
            {
                if (file.Slot == i)
                {
                    id = file.FileDataId;
                    break;
                }
            }
            list.Add(new ModelTexture(i, type, flags, id, FileName(md20, at + 8)));
        }
        return list;
    }

    /// <summary>The name in an M2Array of chars, without its closing zero. Empty when there is none.</summary>
    private static string FileName(byte[] md20, int field) =>
        Array(md20, field, 1, out var count, out var offset) ? System.Text.Encoding.ASCII.GetString(md20, offset, count).TrimEnd('\0') : "";

    private static bool Array(byte[] file, int field, int stride, out int count, out int offset)
    {
        count = 0;
        offset = 0;
        if (field < 0 || field + 8 > file.Length)
            return false;
        var n = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(field));
        var o = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(field + 4));
        if (n == 0 || n > 65536 || o > file.Length || (long)o + (long)n * stride > file.Length)
            return false;
        count = (int)n;
        offset = (int)o;
        return true;
    }

    /// <summary>
    /// Two floats per vertex for the viewport: the texture slot (or -1 for plain shading) and 1 when
    /// the part cuts out pixels below half alpha. Slots index the list of texture indices returned.
    /// </summary>
    public static float[] VertexSlots(ModelMesh mesh, IReadOnlyDictionary<int, int> slotByTexture)
    {
        var slots = new float[mesh.VertexCount * 2];
        for (var i = 0; i < slots.Length; i += 2)
            slots[i] = -1f;
        var indices = mesh.Indices;
        foreach (var part in mesh.Submeshes)
        {
            if (part.Index >= mesh.SubmeshMaterials.Count)
                continue;
            var material = mesh.SubmeshMaterials[part.Index];
            var texture = material.TextureIndex;
            // WotLK bodies name the body skin on every batch. Hair and facial-hair geosets still sample the hair texture in the game.
            if (part.Id != 0 && part.Id / 100 is 0 or 1 or 2 or 3)
            {
                var hair = -1;
                for (var i = 0; i < mesh.Textures.Count; i++)
                {
                    if (mesh.Textures[i].Type == 6)
                    {
                        hair = mesh.Textures[i].Index;
                        break;
                    }
                }
                if (hair >= 0)
                    texture = hair;
            }
            var slot = slotByTexture.TryGetValue(texture, out var found) ? found : -1;
            var key = material.BlendMode >= 1 ? 1f : 0f;
            var end = Math.Min(indices.Length, part.IndexStart + part.IndexCount);
            for (var k = part.IndexStart; k < end; k++)
            {
                var vertex = (int)indices[k] * 2;
                if (vertex + 1 >= slots.Length)
                    continue;
                slots[vertex] = slot;
                slots[vertex + 1] = key;
            }
        }
        return slots;
    }
}
