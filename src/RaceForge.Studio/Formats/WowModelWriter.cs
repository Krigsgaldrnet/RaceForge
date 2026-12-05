using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace RaceForge.Studio.Formats;

public readonly record struct WrittenBone(short Parent, Vector3 Pivot, int KeyBoneId);

/// <summary>
/// Writes a version 264 MD20 file and one SKIN profile from a mesh and bones the user already supplied.
/// No animation, material, or texture file id is written.
/// </summary>
public static class WowModelWriter
{
    public static (bool Ok, string Message, string? ModelPath) Write(
        string directory,
        string fileStem,
        string modelName,
        float[] positions,
        float[] normals,
        float[] uvs,
        uint[] indices,
        IReadOnlyList<WrittenBone> bones)
    {
        var vertexCount = positions.Length / 3;
        if (positions.Length % 3 != 0 || normals.Length != positions.Length || uvs.Length != vertexCount * 2)
            return (false, "The mesh positions, normals, and texture coordinates do not match. Nothing was written.", null);
        if (vertexCount == 0 || vertexCount > MeshImport.MaxVertices)
            return (false, $"The mesh has {vertexCount} vertices. One WotLK vertex index is 16 bits, so nothing was written.", null);
        if (indices.Length < 3 || indices.Length > MeshImport.MaxIndices || indices.Length % 3 != 0)
            return (false, $"The mesh has {indices.Length} indices. One WotLK skin submesh stores that count in 16 bits, so nothing was written.", null);
        if (bones.Count is < 1 or > 255)
            return (false, $"A vertex bone index is one byte. {bones.Count} bones cannot be written. Nothing was written.", null);
        for (var i = 0; i < bones.Count; i++)
        {
            if (bones[i].Parent < -1 || bones[i].Parent >= bones.Count)
                return (false, $"Bone {i} parent {bones[i].Parent} is outside the bone list. Nothing was written.", null);
        }
        foreach (var index in indices)
        {
            if (index >= vertexCount)
                return (false, "A triangle points past the last vertex. Nothing was written.", null);
        }

        Directory.CreateDirectory(directory);
        var stem = Sanitize(fileStem);
        var name = Sanitize(modelName);
        if (name.Length == 0)
            name = stem.Length == 0 ? "model" : stem;
        var modelPath = Path.Combine(directory, stem + ".m2");
        var skinPath = M2Parser.SkinPathFor(modelPath, 0);
        var weights = new byte[vertexCount * 4];
        var boneIndex = new byte[vertexCount * 4];
        for (var vertex = 0; vertex < vertexCount; vertex++)
        {
            var point = new Vector3(positions[vertex * 3], positions[vertex * 3 + 1], positions[vertex * 3 + 2]);
            var nearest = 0;
            var best = float.MaxValue;
            for (var bone = 0; bone < bones.Count; bone++)
            {
                var distance = Vector3.DistanceSquared(point, bones[bone].Pivot);
                if (distance < best)
                {
                    best = distance;
                    nearest = bone;
                }
            }
            weights[vertex * 4] = 255;
            boneIndex[vertex * 4] = (byte)nearest;
        }

        var nameBytes = Encoding.ASCII.GetBytes(name + "\0");
        const int headerLength = 0x130;
        var vertexOffset = headerLength + nameBytes.Length;
        var boneOffset = vertexOffset + vertexCount * M2Parser.VertexStride;
        var header = new byte[headerLength];
        WriteBytes(header, 0, "MD20"u8);
        WriteU32(header, 4, M2Parser.WotlkVersion);
        WriteU32(header, M2Parser.NameField, (uint)nameBytes.Length);
        WriteU32(header, M2Parser.NameField + 4, (uint)headerLength);
        WriteU32(header, M2Parser.VertexArrayField, (uint)vertexCount);
        WriteU32(header, M2Parser.VertexArrayField + 4, (uint)vertexOffset);
        WriteU32(header, M2Parser.SkinProfileCountField, 1);
        WriteU32(header, M2Parser.BoneArrayField, (uint)bones.Count);
        WriteU32(header, M2Parser.BoneArrayField + 4, (uint)boneOffset);
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        for (var vertex = 0; vertex < vertexCount; vertex++)
        {
            var point = new Vector3(positions[vertex * 3], positions[vertex * 3 + 1], positions[vertex * 3 + 2]);
            min = Vector3.Min(min, point);
            max = Vector3.Max(max, point);
        }
        WriteF(header, M2Parser.BoundsField, min.X);
        WriteF(header, M2Parser.BoundsField + 4, min.Y);
        WriteF(header, M2Parser.BoundsField + 8, min.Z);
        WriteF(header, M2Parser.BoundsField + 12, max.X);
        WriteF(header, M2Parser.BoundsField + 16, max.Y);
        WriteF(header, M2Parser.BoundsField + 20, max.Z);
        var center = (min + max) * 0.5f;
        WriteF(header, 0xBC, Vector3.Distance(center, max));

        using var model = new MemoryStream();
        model.Write(header);
        model.Write(nameBytes);
        for (var vertex = 0; vertex < vertexCount; vertex++)
        {
            WriteF(model, positions[vertex * 3]);
            WriteF(model, positions[vertex * 3 + 1]);
            WriteF(model, positions[vertex * 3 + 2]);
            model.WriteByte(weights[vertex * 4]);
            model.WriteByte(0);
            model.WriteByte(0);
            model.WriteByte(0);
            model.WriteByte(boneIndex[vertex * 4]);
            model.WriteByte(0);
            model.WriteByte(0);
            model.WriteByte(0);
            WriteF(model, normals[vertex * 3]);
            WriteF(model, normals[vertex * 3 + 1]);
            WriteF(model, normals[vertex * 3 + 2]);
            WriteF(model, uvs[vertex * 2]);
            WriteF(model, uvs[vertex * 2 + 1]);
            WriteF(model, 0);
            WriteF(model, 0);
        }
        foreach (var bone in bones)
        {
            var record = new byte[M2Parser.BoneStride];
            WriteU32(record, 0, unchecked((uint)bone.KeyBoneId));
            WriteU16(record, M2Parser.BoneParentField, unchecked((ushort)bone.Parent));
            WriteU16(record, 0x12, 0xFFFF);
            WriteU16(record, 0x26, 0xFFFF);
            WriteU16(record, 0x3A, 0xFFFF);
            WriteF(record, M2Parser.BonePivotField, bone.Pivot.X);
            WriteF(record, M2Parser.BonePivotField + 4, bone.Pivot.Y);
            WriteF(record, M2Parser.BonePivotField + 8, bone.Pivot.Z);
            model.Write(record);
        }

        var lookup = new ushort[vertexCount];
        for (var vertex = 0; vertex < vertexCount; vertex++)
            lookup[vertex] = (ushort)vertex;
        const int skinHeader = 48;
        var lookupOffset = skinHeader;
        var indexOffset = skinHeader + lookup.Length * 2;
        var submeshOffset = indexOffset + indices.Length * 2;
        var skin = new byte[submeshOffset + 48];
        WriteBytes(skin, 0, "SKIN"u8);
        WriteU32(skin, 4, (uint)lookup.Length);
        WriteU32(skin, 8, (uint)lookupOffset);
        WriteU32(skin, 12, (uint)indices.Length);
        WriteU32(skin, 16, (uint)indexOffset);
        WriteU32(skin, 28, 1);
        WriteU32(skin, 32, (uint)submeshOffset);
        for (var vertex = 0; vertex < lookup.Length; vertex++)
            WriteU16(skin, lookupOffset + vertex * 2, lookup[vertex]);
        for (var index = 0; index < indices.Length; index++)
            WriteU16(skin, indexOffset + index * 2, (ushort)indices[index]);
        WriteU16(skin, submeshOffset + 4, 0);
        WriteU16(skin, submeshOffset + 6, (ushort)vertexCount);
        WriteU16(skin, submeshOffset + 8, 0);
        WriteU16(skin, submeshOffset + 10, (ushort)indices.Length);

        File.WriteAllBytes(modelPath, model.ToArray());
        File.WriteAllBytes(skinPath, skin);
        var parsed = M2Parser.Parse(modelPath);
        if (parsed.Mesh is null || parsed.Mesh.VertexCount != vertexCount || parsed.Mesh.Bones.Count != bones.Count || parsed.Mesh.Indices.Length != indices.Length)
        {
            if (File.Exists(modelPath))
                File.Delete(modelPath);
            if (File.Exists(skinPath))
                File.Delete(skinPath);
            return (false, parsed.Message + " The written files were deleted.", null);
        }
        var message =
            $"Wrote {Path.GetFileName(modelPath)} and {Path.GetFileName(skinPath)}. Version 264. {bones.Count} bones. Each vertex is weighted 255 to the nearest bone and 0 to the others. No animation sequence, material, or texture file id was written. The WoW client still needs those before it can show this model. The source file was not rewritten.";
        return (true, message, modelPath);
    }

    public static List<WrittenBone>? FromMarks(IReadOnlyList<SkeletonMark> marks, float[] positions, out string note)
    {
        if (marks.Count == 0)
        {
            var center = Vector3.Zero;
            var count = positions.Length / 3;
            for (var i = 0; i < count; i++)
                center += new Vector3(positions[i * 3], positions[i * 3 + 1], positions[i * 3 + 2]);
            if (count > 0)
                center /= count;
            note = "No skeleton points were stored for this file, so one bone was written at the center of the positions. It has no key-bone name. Add points, parent them, and use the body button again to replace this file.";
            return [new WrittenBone(-1, center, -1)];
        }
        if (marks.Count > 255)
        {
            note = $"{marks.Count} skeleton points were stored. A vertex bone index is one byte, so the M2 was not written.";
            return null;
        }

        var indexOf = new Dictionary<int, int>();
        for (var i = 0; i < marks.Count; i++)
        {
            if (!indexOf.TryAdd(marks[i].Id, i))
            {
                note = $"Two skeleton points use id {marks[i].Id}. The M2 was not written.";
                return null;
            }
        }

        var bones = new List<WrittenBone>(marks.Count);
        var usedKeys = new HashSet<int>();
        var notes = new List<string>();
        for (var i = 0; i < marks.Count; i++)
        {
            var mark = marks[i];
            short parent = -1;
            if (mark.ParentId >= 0)
            {
                if (!indexOf.TryGetValue(mark.ParentId, out var parentIndex))
                {
                    note = $"{mark.Name} parents point {mark.ParentId}, and that point is not in the list. The M2 was not written.";
                    return null;
                }
                if (parentIndex >= i)
                {
                    note = $"{mark.Name} parents a later point. Parent it to an earlier point. The M2 was not written.";
                    return null;
                }
                parent = (short)parentIndex;
            }
            var key = -1;
            var named = KeyBoneNames.IdFor(mark.Name);
            if (named is int id)
            {
                if (usedKeys.Add(id))
                    key = id;
                else
                    notes.Add($"{mark.Name} was already used on an earlier point, so this point has no key-bone id.");
            }
            bones.Add(new WrittenBone(parent, mark.Position, key));
        }
        note = notes.Count == 0
            ? $"{marks.Count} skeleton points were written as bones."
            : string.Join(" ", notes);
        return bones;
    }

    private static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(character => character is >= (char)32 and < (char)127 && !invalid.Contains(character) ? character : '-').ToArray()).Trim('-', ' ', '.');
        return cleaned;
    }

    private static void WriteBytes(byte[] target, int offset, ReadOnlySpan<byte> value) => value.CopyTo(target.AsSpan(offset));

    private static void WriteU32(byte[] target, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(target.AsSpan(offset), value);

    private static void WriteU16(byte[] target, int offset, ushort value) =>
        BinaryPrimitives.WriteUInt16LittleEndian(target.AsSpan(offset), value);

    private static void WriteF(byte[] target, int offset, float value) =>
        BinaryPrimitives.WriteSingleLittleEndian(target.AsSpan(offset), value);

    private static void WriteF(Stream stream, float value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteSingleLittleEndian(bytes, value);
        stream.Write(bytes);
    }
}
