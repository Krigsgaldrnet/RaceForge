using System.Numerics;
using System.Text;

namespace RaceForge.Studio.Formats;

/// <summary>
/// Writes a version 264 MD20 file and a SKIN profile using the same field placement the parser reads.
/// </summary>
public static class M2Fixture
{
    public static void WriteCube(string directory)
    {
        float[] corners =
        [
            -1, -1, -1,
            1, -1, -1,
            1, 1, -1,
            -1, 1, -1,
            -1, -1, 1,
            1, -1, 1,
            1, 1, 1,
            -1, 1, 1
        ];
        var normals = new float[corners.Length];
        for (var i = 0; i < corners.Length; i += 3)
        {
            var n = Vector3.Normalize(new Vector3(corners[i], corners[i + 1], corners[i + 2]));
            normals[i] = n.X;
            normals[i + 1] = n.Y;
            normals[i + 2] = n.Z;
        }
        ushort[] lookup = [0, 1, 2, 3, 4, 5, 6, 7];
        ushort[] triangles =
        [
            4, 5, 6, 4, 6, 7,
            0, 3, 2, 0, 2, 1,
            3, 7, 6, 3, 6, 2,
            0, 1, 5, 0, 5, 4,
            1, 2, 6, 1, 6, 5,
            0, 4, 7, 0, 7, 3
        ];
        Write(directory, "cube", "fixture-cube", corners, normals, lookup, triangles);
    }

    public static void WriteOneSequence(string directory)
    {
        float[] corners =
        [
            -1, -1, -1,
            1, -1, -1,
            1, 1, -1,
            -1, 1, -1,
            -1, -1, 1,
            1, -1, 1,
            1, 1, 1,
            -1, 1, 1
        ];
        var normals = new float[corners.Length];
        for (var i = 0; i < corners.Length; i += 3)
        {
            var n = Vector3.Normalize(new Vector3(corners[i], corners[i + 1], corners[i + 2]));
            normals[i] = n.X;
            normals[i + 1] = n.Y;
            normals[i + 2] = n.Z;
        }
        ushort[] lookup = [0, 1, 2, 3, 4, 5, 6, 7];
        ushort[] triangles =
        [
            4, 5, 6, 4, 6, 7,
            0, 3, 2, 0, 2, 1,
            3, 7, 6, 3, 6, 2,
            0, 1, 5, 0, 5, 4,
            1, 2, 6, 1, 6, 5,
            0, 4, 7, 0, 7, 3
        ];
        Write(directory, "one-sequence", "fixture-one-sequence", corners, normals, lookup, triangles, new SequenceSpec(1, 0, 1000));
    }

    public static void WriteTwoBones(string directory)
    {
        float[] corners =
        [
            -1, -1, -1,
            1, -1, -1,
            1, 1, -1,
            -1, 1, -1,
            -1, -1, 1,
            1, -1, 1,
            1, 1, 1,
            -1, 1, 1
        ];
        var normals = new float[corners.Length];
        for (var i = 0; i < corners.Length; i += 3)
        {
            var n = Vector3.Normalize(new Vector3(corners[i], corners[i + 1], corners[i + 2]));
            normals[i] = n.X;
            normals[i + 1] = n.Y;
            normals[i + 2] = n.Z;
        }
        ushort[] lookup = [0, 1, 2, 3, 4, 5, 6, 7];
        ushort[] triangles =
        [
            4, 5, 6, 4, 6, 7,
            0, 3, 2, 0, 2, 1,
            3, 7, 6, 3, 6, 2,
            0, 1, 5, 0, 5, 4,
            1, 2, 6, 1, 6, 5,
            0, 4, 7, 0, 7, 3
        ];
        Write(directory, "two-bones", "fixture-two-bones", corners, normals, lookup, triangles, parents: [-1, 0]);
    }

    public static void WriteTrackedTranslation(string directory)
    {
        Directory.CreateDirectory(directory);
        const int headerLength = 0x130;
        var name = Encoding.ASCII.GetBytes("tracked\0");
        var vertexAt = headerLength + name.Length;
        var sequenceAt = vertexAt + 3 * M2Parser.VertexStride;
        var boneAt = sequenceAt + M2Parser.SequenceStride;
        var dataAt = boneAt + M2Parser.BoneStride;
        var file = new byte[dataAt + 48];
        WriteBytes(file, 0, "MD20"u8);
        WriteU32(file, 4, M2Parser.WotlkVersion);
        WriteU32(file, M2Parser.NameField, (uint)name.Length);
        WriteU32(file, M2Parser.NameField + 4, (uint)headerLength);
        name.CopyTo(file.AsSpan(headerLength));
        WriteU32(file, M2Parser.VertexArrayField, 3);
        WriteU32(file, M2Parser.VertexArrayField + 4, (uint)vertexAt);
        WriteU32(file, M2Parser.SkinProfileCountField, 1);
        WriteU32(file, M2Parser.SequenceArrayField, 1);
        WriteU32(file, M2Parser.SequenceArrayField + 4, (uint)sequenceAt);
        WriteU32(file, M2Parser.BoneArrayField, 1);
        WriteU32(file, M2Parser.BoneArrayField + 4, (uint)boneAt);
        float[] positions = [1, 0, 0, 0, 1, 0, 0, 0, 1];
        for (var i = 0; i < 3; i++)
        {
            var at = vertexAt + i * M2Parser.VertexStride;
            WriteF(file, at, positions[i * 3]);
            WriteF(file, at + 4, positions[i * 3 + 1]);
            WriteF(file, at + 8, positions[i * 3 + 2]);
            file[at + 12] = 255;
            WriteF(file, at + 20, 0);
            WriteF(file, at + 24, 0);
            WriteF(file, at + 28, 1);
        }
        WriteU16(file, sequenceAt, 4);
        WriteU32(file, sequenceAt + 4, 1000);
        WriteU32(file, sequenceAt + 12, BoneTrackPlayback.InFileFlag);
        WriteU32(file, boneAt, 0xFFFF_FFFF);
        WriteU16(file, boneAt + M2Parser.BoneParentField, 0xFFFF);
        WriteU16(file, boneAt + 0x10, 1);
        WriteU16(file, boneAt + 0x12, 0xFFFF);
        WriteU32(file, boneAt + 0x14, 1);
        WriteU32(file, boneAt + 0x18, (uint)dataAt);
        WriteU32(file, boneAt + 0x1C, 1);
        WriteU32(file, boneAt + 0x20, (uint)(dataAt + 8));
        WriteU16(file, boneAt + 0x26, 0xFFFF);
        WriteU16(file, boneAt + 0x3A, 0xFFFF);
        WriteU32(file, dataAt, 2);
        WriteU32(file, dataAt + 4, (uint)(dataAt + 16));
        WriteU32(file, dataAt + 8, 2);
        WriteU32(file, dataAt + 12, (uint)(dataAt + 24));
        WriteU32(file, dataAt + 16, 0);
        WriteU32(file, dataAt + 20, 1000);
        WriteF(file, dataAt + 44, 2);

        ushort[] lookup = [0, 1, 2];
        ushort[] triangles = [0, 1, 2];
        const int skinHeader = 48;
        var skin = new byte[skinHeader + lookup.Length * 2 + triangles.Length * 2];
        WriteBytes(skin, 0, "SKIN"u8);
        WriteU32(skin, 4, (uint)lookup.Length);
        WriteU32(skin, 8, (uint)skinHeader);
        WriteU32(skin, 12, (uint)triangles.Length);
        WriteU32(skin, 16, (uint)(skinHeader + lookup.Length * 2));
        for (var i = 0; i < lookup.Length; i++)
            WriteU16(skin, skinHeader + i * 2, lookup[i]);
        for (var i = 0; i < triangles.Length; i++)
            WriteU16(skin, skinHeader + lookup.Length * 2 + i * 2, triangles[i]);
        File.WriteAllBytes(Path.Combine(directory, "tracked.m2"), file);
        File.WriteAllBytes(Path.Combine(directory, "tracked00.skin"), skin);
    }

    public static void WriteTexturedCube(string directory)
    {
        WriteUvCube(directory, "textured", "fixture-textured");
        BlpImage.WriteChecker(Path.Combine(directory, "textured.blp"));
    }

    public static void WriteDxtCube(string directory)
    {
        WriteUvCube(directory, "dxt", "fixture-dxt");
        BlpImage.WriteDxt1(Path.Combine(directory, "dxt.blp"));
    }

    private static void WriteUvCube(string directory, string fileStem, string modelName)
    {
        float[] corners =
        [
            -1, -1, -1,
            1, -1, -1,
            1, 1, -1,
            -1, 1, -1,
            -1, -1, 1,
            1, -1, 1,
            1, 1, 1,
            -1, 1, 1
        ];
        var normals = new float[corners.Length];
        var uvs = new float[corners.Length / 3 * 2];
        for (var i = 0; i < corners.Length; i += 3)
        {
            var n = Vector3.Normalize(new Vector3(corners[i], corners[i + 1], corners[i + 2]));
            normals[i] = n.X;
            normals[i + 1] = n.Y;
            normals[i + 2] = n.Z;
            var vertex = i / 3;
            uvs[vertex * 2] = (corners[i] + 1f) * 0.5f;
            uvs[vertex * 2 + 1] = (corners[i + 1] + 1f) * 0.5f;
        }
        ushort[] lookup = [0, 1, 2, 3, 4, 5, 6, 7];
        ushort[] triangles =
        [
            4, 5, 6, 4, 6, 7,
            0, 3, 2, 0, 2, 1,
            3, 7, 6, 3, 6, 2,
            0, 1, 5, 0, 5, 4,
            1, 2, 6, 1, 6, 5,
            0, 4, 7, 0, 7, 3
        ];
        Write(directory, fileStem, modelName, corners, normals, lookup, triangles, textureCoordinates: uvs);
    }

    public static void WriteLookupProbe(string directory)
    {
        float[] positions = [1, 0, 0, 0, 1, 0, 0, 0, 1];
        float[] normals = [1, 0, 0, 0, 1, 0, 0, 0, 1];
        ushort[] lookup = [2, 0, 1];
        ushort[] triangles = [0, 1, 2];
        Write(directory, "lookup-probe", "fixture-probe", positions, normals, lookup, triangles);
    }

    public readonly record struct SequenceSpec(ushort Id, ushort VariationIndex, uint Duration);

    public static void Write(string directory, string fileStem, string modelName, float[] positions, float[] normals, ushort[] lookup, ushort[] triangles, SequenceSpec? sequence = null, short[]? parents = null, float[]? textureCoordinates = null)
    {
        if (positions.Length != normals.Length || positions.Length % 3 != 0)
            throw new ArgumentException("Positions and normals must be matching XYZ triples.");
        if (textureCoordinates is not null && textureCoordinates.Length != positions.Length / 3 * 2)
            throw new ArgumentException("Texture coordinates must be one UV pair per vertex.");
        Directory.CreateDirectory(directory);
        var vertexCount = positions.Length / 3;
        var nameBytes = Encoding.ASCII.GetBytes(modelName + "\0");
        const int headerLength = 0x130;
        var vertexOffset = headerLength + nameBytes.Length;
        var sequenceOffset = vertexOffset + vertexCount * M2Parser.VertexStride;
        var boneOffset = sequenceOffset + (sequence is null ? 0 : M2Parser.SequenceStride);
        var header = new byte[headerLength];
        WriteBytes(header, 0, "MD20"u8);
        WriteU32(header, 4, M2Parser.WotlkVersion);
        WriteU32(header, M2Parser.NameField, (uint)nameBytes.Length);
        WriteU32(header, M2Parser.NameField + 4, (uint)headerLength);
        WriteU32(header, M2Parser.VertexArrayField, (uint)vertexCount);
        WriteU32(header, M2Parser.VertexArrayField + 4, (uint)vertexOffset);
        WriteU32(header, M2Parser.SkinProfileCountField, 1);
        if (sequence is not null)
        {
            WriteU32(header, M2Parser.SequenceArrayField, 1);
            WriteU32(header, M2Parser.SequenceArrayField + 4, (uint)sequenceOffset);
        }
        if (parents is { Length: > 0 })
        {
            WriteU32(header, M2Parser.BoneArrayField, (uint)parents.Length);
            WriteU32(header, M2Parser.BoneArrayField + 4, (uint)boneOffset);
        }
        WriteF(header, M2Parser.BoundsField, -1);
        WriteF(header, M2Parser.BoundsField + 4, -1);
        WriteF(header, M2Parser.BoundsField + 8, -1);
        WriteF(header, M2Parser.BoundsField + 12, 1);
        WriteF(header, M2Parser.BoundsField + 16, 1);
        WriteF(header, M2Parser.BoundsField + 20, 1);
        WriteF(header, 0xBC, 1.732f);

        using var model = new MemoryStream();
        model.Write(header);
        model.Write(nameBytes);
        for (var i = 0; i < vertexCount; i++)
        {
            WriteF(model, positions[i * 3]);
            WriteF(model, positions[i * 3 + 1]);
            WriteF(model, positions[i * 3 + 2]);
            model.WriteByte(255);
            model.WriteByte(0);
            model.WriteByte(0);
            model.WriteByte(0);
            model.WriteByte(0);
            model.WriteByte(0);
            model.WriteByte(0);
            model.WriteByte(0);
            WriteF(model, normals[i * 3]);
            WriteF(model, normals[i * 3 + 1]);
            WriteF(model, normals[i * 3 + 2]);
            if (textureCoordinates is null)
            {
                WriteF(model, 0);
                WriteF(model, 0);
                WriteF(model, 0);
                WriteF(model, 0);
            }
            else
            {
                WriteF(model, textureCoordinates[i * 2]);
                WriteF(model, textureCoordinates[i * 2 + 1]);
                WriteF(model, 0);
                WriteF(model, 0);
            }
        }
        if (sequence is SequenceSpec written)
        {
            var record = new byte[M2Parser.SequenceStride];
            WriteU16(record, 0x00, written.Id);
            WriteU16(record, 0x02, written.VariationIndex);
            WriteU32(record, 0x04, written.Duration);
            WriteU16(record, 0x10, 32767);
            WriteU16(record, 0x3C, 0xFFFF);
            model.Write(record);
        }
        if (parents is { Length: > 0 })
        {
            foreach (var parent in parents)
            {
                var record = new byte[M2Parser.BoneStride];
                WriteU32(record, 0x00, 0xFFFF_FFFF);
                WriteU16(record, M2Parser.BoneParentField, unchecked((ushort)parent));
                model.Write(record);
            }
        }

        const int skinHeader = 48;
        var lookupOffset = skinHeader;
        var indexOffset = skinHeader + lookup.Length * 2;
        var skin = new byte[skinHeader + lookup.Length * 2 + triangles.Length * 2];
        WriteBytes(skin, 0, "SKIN"u8);
        WriteU32(skin, 4, (uint)lookup.Length);
        WriteU32(skin, 8, (uint)lookupOffset);
        WriteU32(skin, 12, (uint)triangles.Length);
        WriteU32(skin, 16, (uint)indexOffset);
        for (var i = 0; i < lookup.Length; i++)
            WriteU16(skin, lookupOffset + i * 2, lookup[i]);
        for (var i = 0; i < triangles.Length; i++)
            WriteU16(skin, indexOffset + i * 2, triangles[i]);

        File.WriteAllBytes(Path.Combine(directory, fileStem + ".m2"), model.ToArray());
        File.WriteAllBytes(Path.Combine(directory, fileStem + "00.skin"), skin);
    }

    private static void WriteBytes(byte[] target, int offset, ReadOnlySpan<byte> value) => value.CopyTo(target.AsSpan(offset));

    private static void WriteU32(byte[] target, int offset, uint value) =>
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(target.AsSpan(offset), value);

    private static void WriteU16(byte[] target, int offset, ushort value) =>
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(target.AsSpan(offset), value);

    private static void WriteF(byte[] target, int offset, float value) =>
        System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(target.AsSpan(offset), value);

    private static void WriteF(Stream stream, float value)
    {
        Span<byte> bytes = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(bytes, value);
        stream.Write(bytes);
    }
}
