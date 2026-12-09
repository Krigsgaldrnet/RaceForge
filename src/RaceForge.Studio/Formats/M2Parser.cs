using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace RaceForge.Studio.Formats;

public sealed class ModelMesh
{
    public required string SourcePath { get; init; }
    public required string SkinPath { get; init; }
    public required string Name { get; init; }
    public required int Version { get; init; }
    public required float[] Positions { get; init; }
    public required float[] Normals { get; init; }
    public required uint[] Indices { get; init; }
    public required Vector3 BoundsMin { get; init; }
    public required Vector3 BoundsMax { get; init; }
    public required IReadOnlyList<AnimationSequence> Sequences { get; init; }
    public required IReadOnlyList<ModelBone> Bones { get; init; }
    public required float[] Uvs { get; init; }
    public required byte[] BoneWeights { get; init; }
    public required byte[] BoneIndices { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }
    public IReadOnlyList<ModelSubmesh> Submeshes { get; init; } = [];
    public IReadOnlyList<BoneTrackSet> BoneTracks { get; init; } = [];
    public IReadOnlyList<uint> GlobalSequenceMs { get; init; } = [];
    public IReadOnlyList<ModelTexture> Textures { get; init; } = [];
    public IReadOnlyList<SubmeshMaterial> SubmeshMaterials { get; init; } = [];

    public int VertexCount => Positions.Length / 3;
    public int IndexCount => Indices.Length;
}

public sealed record ModelSubmesh(int Index, ushort Id, int IndexStart, int IndexCount);

public sealed record ModelBone(int Index, short ParentIndex, Vector3 Pivot, int KeyBoneId = -1)
{
    public string? KeyName => KeyBoneNames.Name(KeyBoneId);

    public string Label
    {
        get
        {
            var name = KeyName is null ? "" : " " + KeyName;
            return $"{Index}{name} parent {ParentIndex} pivot {Pivot.X:0.###}, {Pivot.Y:0.###}, {Pivot.Z:0.###}";
        }
    }
}

public sealed record ModelLoad(bool Ok, string Message, ModelMesh? Mesh);

/// <summary>
/// Reads bind-pose positions from a version 264 M2 and triangle indices from its first .skin.
/// Field placement follows the published pages cited in docs/viewport.md.
/// </summary>
public static class M2Parser
{
    public const int WotlkVersion = 264;
    public const int VertexStride = 48;
    public const int VertexArrayField = 0x3C;
    public const int SkinProfileCountField = 0x44;
    public const int NameField = 0x08;
    public const int BoundsField = 0xA0;
    public const int SequenceArrayField = 0x1C;
    public const int SequenceStride = 0x40;
    public const int BoneArrayField = 0x2C;
    public const int BoneParentField = 0x08;
    public const int BoneStride = 0x58;
    public const int BonePivotField = 0x4C;
    public const int BoneWeightField = 12;
    public const int BoneIndexField = 16;
    public const int Uv0Field = 0x20;

    /// <summary>
    /// The keys of a sequence kept outside the M2, from the .anim file beside it (name0004-00.anim for id 4,
    /// variation 0). Retail files wrap the data in an AFM2 chunk, whose offsets count from the chunk's data.
    /// </summary>
    public static byte[]? AnimFile(string modelPath, AnimationSequence sequence)
    {
        var file = Path.Combine(Path.GetDirectoryName(modelPath) ?? "",
            $"{Path.GetFileNameWithoutExtension(modelPath)}{sequence.Id:D4}-{sequence.VariationIndex:D2}.anim");
        if (!File.Exists(file))
            return null;
        try
        {
            var bytes = File.ReadAllBytes(file);
            if (bytes.Length >= 8 && Encoding.ASCII.GetString(bytes, 0, 4) == "AFM2")
            {
                var size = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4)), (uint)(bytes.Length - 8));
                return bytes.AsSpan(8, size).ToArray();
            }
            return bytes;
        }
        catch (IOException)
        {
            return null;
        }
    }

    public static ModelLoad Parse(string path)
    {
        byte[] file;
        try
        {
            file = File.ReadAllBytes(path);
        }
        catch (Exception ex)
        {
            return Fail($"Could not read {path}. {ex.Message}");
        }

        if (file.Length < 4)
            return Fail($"{path} is {file.Length} bytes. An M2 header starts with the MD20 magic and a version.");

        var magic = Encoding.ASCII.GetString(file, 0, 4);
        var skinIds = new List<uint>();
        if (magic == "MD21")
        {
            if (file.Length < 8)
                return Fail($"{path} starts with MD21. The chunk header is 8 bytes and this file is {file.Length}.");
            var chunkSize = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(4));
            if (chunkSize < 8 || 8L + chunkSize > file.Length)
                return Fail($"{path} starts with MD21. The MD20 chunk is {chunkSize} bytes and does not fit in the {file.Length}-byte file.");
            var md20 = new byte[chunkSize];
            Buffer.BlockCopy(file, 8, md20, 0, chunkSize);
            ReadSkinIds(file, 8 + chunkSize, skinIds);
            file = md20;
            magic = Encoding.ASCII.GetString(file, 0, 4);
        }
        if (magic != "MD20")
            return Fail($"{path} starts with {Describe(magic)}. This parser reads MD20 and an MD21 chunk whose data starts with MD20. It does not read Warcraft III MDX.");
        if (file.Length < 8)
            return Fail($"{path} is {file.Length} bytes. An MD20 header includes a version at byte 4.");

        var version = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(4));
        if (version >= WotlkVersion && file.Length < SkinProfileCountField + 4)
        {
            return Fail(
                $"{path} is {file.Length} bytes. Version {WotlkVersion} places the vertex array at 0x{VertexArrayField:X2} and the skin-profile count at 0x{SkinProfileCountField:X2}.");
        }

        IReadOnlyList<AnimationSequence> sequences;
        IReadOnlyList<ModelBone> bones;
        var layoutNote = "";
        if (version == WotlkVersion)
        {
            if (!TryReadSequences(file, out sequences, out var sequenceError))
                return Fail($"{path}: {sequenceError}");
            if (!TryReadBones(file, out bones, out var boneError))
                return Fail($"{path}: {boneError}");
        }
        else if (version > WotlkVersion)
        {
            if (!TryReadSequences(file, out sequences, out var sequenceError))
            {
                sequences = [];
                layoutNote = sequenceError;
            }
            if (!TryReadBones(file, out bones, out var boneError))
            {
                bones = [];
                layoutNote = layoutNote.Length == 0 ? boneError : layoutNote + " " + boneError;
            }
            // Retail character models keep their bones in a .skel file (SKID chunk), extracted beside the model.
            if (bones.Count == 0 && SkelBones(path) is { Count: > 0 } skel)
            {
                bones = skel;
                layoutNote = (layoutNote.Length == 0 ? "" : layoutNote + " ") + $"{skel.Count} bones were read from the .skel file beside the model.";
            }
        }
        else
        {
            sequences = [];
            bones = [];
            layoutNote = $"Version {version} is below {WotlkVersion}. Sequence and bone records were not read. Vertices use the 48-byte M2Vertex at 0x{VertexArrayField:X2}.";
        }

        IReadOnlyList<BoneTrackSet> tracks = [];
        uint[] globalSequences = [];
        if (version >= WotlkVersion && bones.Count > 0)
        {
            tracks = BoneTrackPlayback.Read(file, bones.Count, sequences, out globalSequences, out var trackNote, sequence => AnimFile(path, sequences[sequence]));
            if (trackNote.Length > 0)
                layoutNote = layoutNote.Length == 0 ? trackNote : layoutNote + " " + trackNote;
        }

        if (!TryArray(file, VertexArrayField, out var vertexCount, out var vertexOffset, out var arrayError))
            return Fail($"{path}: {arrayError}");
        if (vertexCount == 0)
            return Fail($"{path} is M2 version {version} and has an empty vertex array at 0x{VertexArrayField:X2}.");
        if (vertexOffset > file.Length || vertexCount > (file.Length - vertexOffset) / VertexStride)
        {
            return Fail(
                $"{path} says it has {vertexCount} vertices at offset {vertexOffset}. Each M2Vertex is {VertexStride} bytes, and that range does not fit in the {file.Length}-byte file.");
        }

        var positions = new float[vertexCount * 3];
        var normals = new float[vertexCount * 3];
        var uvs = new float[vertexCount * 2];
        var boneWeights = new byte[vertexCount * 4];
        var boneIndices = new byte[vertexCount * 4];
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        for (var i = 0; i < vertexCount; i++)
        {
            var at = vertexOffset + i * VertexStride;
            var px = ReadF(file, at);
            var py = ReadF(file, at + 4);
            var pz = ReadF(file, at + 8);
            var nx = ReadF(file, at + 20);
            var ny = ReadF(file, at + 24);
            var nz = ReadF(file, at + 28);
            positions[i * 3] = px;
            positions[i * 3 + 1] = py;
            positions[i * 3 + 2] = pz;
            normals[i * 3] = nx;
            normals[i * 3 + 1] = ny;
            normals[i * 3 + 2] = nz;
            uvs[i * 2] = ReadF(file, at + Uv0Field);
            uvs[i * 2 + 1] = ReadF(file, at + Uv0Field + 4);
            Buffer.BlockCopy(file, at + BoneWeightField, boneWeights, i * 4, 4);
            Buffer.BlockCopy(file, at + BoneIndexField, boneIndices, i * 4, 4);
            min = Vector3.Min(min, new Vector3(px, py, pz));
            max = Vector3.Max(max, new Vector3(px, py, pz));
        }

        var name = ReadName(file);
        if (version < WotlkVersion)
        {
            layoutNote = $"Version {version} keeps skin profiles inside the M2. Sequence and bone records were not read. Vertices use the 48-byte M2Vertex at 0x{VertexArrayField:X2}.";
            return FinishEmbedded(path, file, version, name, positions, normals, uvs, boneWeights, boneIndices, min, max, sequences, bones, layoutNote, vertexCount);
        }

        var profiles = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(SkinProfileCountField));
        var skinPath = SkinPathFor(path, 0);
        if (profiles == 0)
        {
            return Fail(
                $"{path} version {version} reports 0 skin profiles at 0x{SkinProfileCountField:X2}. Triangle indices for this version live in a .skin file, so there is nothing to draw. {vertexCount} vertices were read and were not sent to the viewport.");
        }
        if (!File.Exists(skinPath))
        {
            var idNote = skinIds.Count == 0
                ? ""
                : $" SFID lists skin file data id {skinIds[0]}. That id is not a path, so it was not opened.";
            return Fail(
                $"{path} version {version} reports {profiles} skin profile(s). Triangle indices are in a sibling file named like Modelname00.skin. Expected {skinPath}, and that file is not on disk.{idNote} {vertexCount} vertices were read and were not sent to the viewport.");
        }

        byte[] skin;
        try
        {
            skin = File.ReadAllBytes(skinPath);
        }
        catch (Exception ex)
        {
            return Fail($"Could not read {skinPath}. {ex.Message}");
        }

        if (skin.Length < 48)
            return Fail($"{skinPath} is {skin.Length} bytes. A WotLK skin profile header with the SKIN magic is 48 bytes before its arrays.");
        var skinMagic = Encoding.ASCII.GetString(skin, 0, 4);
        if (skinMagic != "SKIN")
            return Fail($"{skinPath} starts with {Describe(skinMagic)}. An external skin profile starts with SKIN.");

        if (!TryArray(skin, 4, out var lookupCount, out var lookupOffset, out var lookupError))
            return Fail($"{skinPath}: {lookupError}");
        if (!TryArray(skin, 12, out var indexCount, out var indexOffset, out var indexError))
            return Fail($"{skinPath}: {indexError}");
        if (!TryArray(skin, 28, out var submeshCount, out var submeshOffset, out var submeshError))
            return Fail($"{skinPath}: {submeshError}");
        if (!TryArray(skin, 36, out var batchCount, out _, out var batchError))
            return Fail($"{skinPath}: {batchError}");

        if (!TryTriangles(skin, lookupCount, lookupOffset, indexCount, indexOffset, vertexCount, skinPath, out var indices, out var triangleError))
            return Fail(triangleError);
        var submeshes = ReadSubmeshes(skin, submeshCount, submeshOffset, indices.Length);
        var materials = M2Materials.Read(file, skin, TextureFiles(path), submeshes.Count);
        var storedParts = materials.Parts.Count(part => part.TextureIndex >= 0 && materials.Textures[part.TextureIndex].FileDataId != 0);

        var notes = new List<string>
        {
            sequences.Count == 0
                ? (layoutNote.Length > 0
                    ? layoutNote + " No idle, walk, or attack sequence was added."
                    : "The sequence array at 0x1C is empty. No idle, walk, or attack sequence was added.")
                : $"{sequences.Count} sequence record(s) were read from the array at 0x1C. External .anim files are not read.",
            bones.Count == 0
                ? (layoutNote.Length > 0
                    ? layoutNote + " No skeleton was added."
                    : "The bone array at 0x2C is empty. No skeleton was added.")
                : $"{bones.Count} bone record(s) were read from the array at 0x2C. The tree shows each bone index and the parent index stored in that record.",
            "The positions are the bind-pose M2Vertex positions.",
            bones.Count == 0
                ? "Each vertex stores four bone weights and four bone indices. This file has no bone records, so there is no pivot to rotate."
                : "Each vertex stores four bone weights and four bone indices. A pose rotates a bone around the pivot at byte 0x4C. The source file is not rewritten.",
            "Materials, particles, lights, cameras, attachments, and collision triangles are not read.",
            profiles > 1
                ? $"Skin profiles 1 through {profiles - 1} were not opened. Only {Path.GetFileName(skinPath)} was used."
                : "Only skin profile 0 was opened.",
            submeshes.Count > 0
                ? $"{submeshes.Count} {(submeshes.Count == 1 ? "submesh was" : "submeshes were")} read. Hide one on the Move tab to drop its triangles from the view. The source skin is not rewritten."
                : submeshCount > 0
                    ? $"The skin lists {submeshCount} submeshes. Their records did not fit the index list, so every triangle is drawn."
                    : "The skin lists no submeshes. Every triangle in the index list is drawn.",
            batchCount > 0
                ? $"The skin lists {batchCount} texture batches. The lowest layer on each submesh picks that part's texture, and {storedParts} of {submeshes.Count} parts name a texture file stored with the model. Extra layers and shadow batches are not applied."
                : "Shadow batches and texture batches are not applied."
        };
        if (layoutNote.Length > 0)
            notes.Insert(0, layoutNote);
        if (file.Length >= BoundsField + 24)
        {
            notes.Add(
                $"Header bounds at 0x{BoundsField:X2} are ({ReadF(file, BoundsField):0.###}, {ReadF(file, BoundsField + 4):0.###}, {ReadF(file, BoundsField + 8):0.###}) to ({ReadF(file, BoundsField + 12):0.###}, {ReadF(file, BoundsField + 16):0.###}, {ReadF(file, BoundsField + 20):0.###}). The camera frames the vertex positions.");
        }

        var mesh = new ModelMesh
        {
            SourcePath = path,
            SkinPath = skinPath,
            Name = name,
            Version = (int)version,
            Positions = positions,
            Normals = normals,
            Uvs = uvs,
            BoneWeights = boneWeights,
            BoneIndices = boneIndices,
            Indices = indices,
            BoundsMin = min,
            BoundsMax = max,
            Sequences = sequences,
            Bones = bones,
            Notes = notes,
            Submeshes = submeshes,
            BoneTracks = tracks,
            GlobalSequenceMs = globalSequences,
            Textures = materials.Textures,
            SubmeshMaterials = materials.Parts
        };
        var message = $"Drew {indexCount / 3} triangles from {Path.GetFileName(path)} (version {version}, {vertexCount} vertices, name {name}) and {Path.GetFileName(skinPath)}. " + string.Join(" ", notes);
        return new ModelLoad(true, message, mesh);
    }

    private const int EmbeddedProfileBytes = 44;

    private static ModelLoad FinishEmbedded(
        string path,
        byte[] file,
        uint version,
        string name,
        float[] positions,
        float[] normals,
        float[] uvs,
        byte[] boneWeights,
        byte[] boneIndices,
        Vector3 min,
        Vector3 max,
        IReadOnlyList<AnimationSequence> sequences,
        IReadOnlyList<ModelBone> bones,
        string layoutNote,
        int vertexCount)
    {
        if (!TryArray(file, SkinProfileCountField, out var profiles, out var profileOffset, out var viewError))
            return Fail($"{path} is M2 version {version}. {viewError} Versions before {WotlkVersion} store skin profiles in an M2Array at 0x{SkinProfileCountField:X2}.");
        if (profiles == 0)
        {
            return Fail(
                $"{path} is M2 version {version} and reports 0 skin profiles at 0x{SkinProfileCountField:X2}. Those profiles are inside the M2, so there is nothing to draw. {vertexCount} vertices were read and were not sent to the viewport.");
        }
        if (profileOffset > file.Length - EmbeddedProfileBytes)
        {
            return Fail(
                $"{path} is M2 version {version}. Skin profile 0 is {EmbeddedProfileBytes} bytes at offset {profileOffset}, and that range does not fit in the {file.Length}-byte file. No .skin file was read.");
        }

        if (!TryArray(file, profileOffset, out var lookupCount, out var lookupOffset, out var lookupError))
            return Fail($"{path} is M2 version {version}. {lookupError}");
        if (!TryArray(file, profileOffset + 8, out var indexCount, out var indexOffset, out var indexError))
            return Fail($"{path} is M2 version {version}. {indexError}");
        var submeshCount = 0;
        var batchCount = 0;
        if (TryArray(file, profileOffset + 24, out var submeshes, out _, out _))
            submeshCount = submeshes;
        if (TryArray(file, profileOffset + 32, out var batches, out _, out _))
            batchCount = batches;
        var skinLabel = $"{path} embedded profile 0";
        if (!TryTriangles(file, lookupCount, lookupOffset, indexCount, indexOffset, vertexCount, skinLabel, out var indices, out var triangleError))
            return Fail($"{path} is M2 version {version}. {triangleError}");

        var notes = NotesFor(sequences, bones, layoutNote, profiles, skinLabel, submeshCount, batchCount, embedded: true);
        var mesh = MeshFrom(path, skinLabel, name, version, positions, normals, uvs, boneWeights, boneIndices, indices, min, max, sequences, bones, notes);
        var message = $"Drew {indices.Length / 3} triangles from {Path.GetFileName(path)} (version {version}, {vertexCount} vertices, name {name}) and embedded profile 0. " + string.Join(" ", notes);
        return new ModelLoad(true, message, mesh);
    }

    private static bool TryTriangles(
        byte[] file,
        int lookupCount,
        int lookupOffset,
        int indexCount,
        int indexOffset,
        int vertexCount,
        string label,
        out uint[] indices,
        out string error)
    {
        indices = [];
        if (lookupCount == 0 || indexCount == 0)
        {
            error = $"{label} has {lookupCount} vertex lookups and {indexCount} indices. There are no triangles to draw.";
            return false;
        }
        if (indexCount % 3 != 0)
        {
            error = $"{label} has {indexCount} indices. The index list is triangles, so the count has to be divisible by 3.";
            return false;
        }
        if (lookupOffset > file.Length || lookupCount > (file.Length - lookupOffset) / 2)
        {
            error = $"{label} vertex lookup ({lookupCount} uint16 at {lookupOffset}) does not fit in the {file.Length}-byte file.";
            return false;
        }
        if (indexOffset > file.Length || indexCount > (file.Length - indexOffset) / 2)
        {
            error = $"{label} index list ({indexCount} uint16 at {indexOffset}) does not fit in the {file.Length}-byte file.";
            return false;
        }

        indices = new uint[indexCount];
        for (var i = 0; i < indexCount; i++)
        {
            var local = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(indexOffset + i * 2));
            if (local >= lookupCount)
            {
                error = $"{label} index {local} is outside the skin vertex lookup of {lookupCount} entries.";
                return false;
            }
            var global = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(lookupOffset + local * 2));
            if (global >= vertexCount)
            {
                error = $"{label} vertex lookup {global} is outside the M2 vertex array of {vertexCount}.";
                return false;
            }
            indices[i] = global;
        }
        error = "";
        return true;
    }

    private static List<string> NotesFor(
        IReadOnlyList<AnimationSequence> sequences,
        IReadOnlyList<ModelBone> bones,
        string layoutNote,
        int profiles,
        string skinPath,
        int submeshCount,
        int batchCount,
        bool embedded)
    {
        var profileNote = embedded
            ? (profiles > 1
                ? $"Skin profiles 1 through {profiles - 1} stay in the M2 and were not opened. Only embedded profile 0 was used."
                : "Only embedded profile 0 was used. No .skin file was read.")
            : (profiles > 1
                ? $"Skin profiles 1 through {profiles - 1} were not opened. Only {Path.GetFileName(skinPath)} was used."
                : "Only skin profile 0 was opened.");
        var notes = new List<string>
        {
            sequences.Count == 0
                ? (layoutNote.Length > 0
                    ? layoutNote + " No idle, walk, or attack sequence was added."
                    : "The sequence array at 0x1C is empty. No idle, walk, or attack sequence was added.")
                : $"{sequences.Count} sequence record(s) were read from the array at 0x1C. External .anim files are not read.",
            bones.Count == 0
                ? (layoutNote.Length > 0
                    ? layoutNote + " No skeleton was added."
                    : "The bone array at 0x2C is empty. No skeleton was added.")
                : $"{bones.Count} bone record(s) were read from the array at 0x2C. The tree shows each bone index and the parent index stored in that record.",
            "The positions are the bind-pose M2Vertex positions.",
            bones.Count == 0
                ? "Each vertex stores four bone weights and four bone indices. This file has no bone records, so there is no pivot to rotate."
                : "Each vertex stores four bone weights and four bone indices. A pose rotates a bone around the pivot at byte 0x4C. The source file is not rewritten.",
            "Materials, particles, lights, cameras, attachments, and collision triangles are not read.",
            profileNote,
            submeshCount > 0
                ? $"The skin lists {submeshCount} submeshes. Geoset filtering is not implemented, so every triangle in the index list is drawn."
                : "The skin lists no submeshes. Every triangle in the index list is drawn.",
            batchCount > 0
                ? $"The skin lists {batchCount} texture batches. Batches and shadow batches are not applied."
                : "Shadow batches and texture batches are not applied."
        };
        if (layoutNote.Length > 0)
            notes.Insert(0, layoutNote);
        return notes;
    }

    private static ModelMesh MeshFrom(
        string path,
        string skinPath,
        string name,
        uint version,
        float[] positions,
        float[] normals,
        float[] uvs,
        byte[] boneWeights,
        byte[] boneIndices,
        uint[] indices,
        Vector3 min,
        Vector3 max,
        IReadOnlyList<AnimationSequence> sequences,
        IReadOnlyList<ModelBone> bones,
        IReadOnlyList<string> notes)
    {
        return new ModelMesh
        {
            SourcePath = path,
            SkinPath = skinPath,
            Name = name,
            Version = (int)version,
            Positions = positions,
            Normals = normals,
            Uvs = uvs,
            BoneWeights = boneWeights,
            BoneIndices = boneIndices,
            Indices = indices,
            BoundsMin = min,
            BoundsMax = max,
            Sequences = sequences,
            Bones = bones,
            Notes = notes
        };
    }

    public static uint[]? IndicesExcept(uint[] indices, IReadOnlyList<ModelSubmesh> parts, IReadOnlyCollection<int> hidden)
    {
        if (hidden.Count == 0 || parts.Count == 0)
            return null;
        var hiddenSet = hidden as HashSet<int> ?? hidden.ToHashSet();
        var total = 0;
        var any = false;
        foreach (var part in parts)
        {
            if (hiddenSet.Contains(part.Index))
            {
                any = true;
                continue;
            }
            total += part.IndexCount;
        }
        if (!any)
            return null;
        var output = new uint[total];
        var at = 0;
        foreach (var part in parts)
        {
            if (hiddenSet.Contains(part.Index))
                continue;
            if ((long)part.IndexStart + part.IndexCount > indices.Length)
                return null;
            Array.Copy(indices, part.IndexStart, output, at, part.IndexCount);
            at += part.IndexCount;
        }
        return output;
    }

    private const int SubmeshStride = 48;

    private static IReadOnlyList<ModelSubmesh> ReadSubmeshes(byte[] skin, int count, int offset, int indexCount)
    {
        if (count <= 0)
            return [];
        if (offset < 0 || (long)offset + (long)count * SubmeshStride > skin.Length)
            return [];
        var list = new List<ModelSubmesh>(count);
        for (var i = 0; i < count; i++)
        {
            var at = offset + i * SubmeshStride;
            var id = BinaryPrimitives.ReadUInt16LittleEndian(skin.AsSpan(at));
            var level = BinaryPrimitives.ReadUInt16LittleEndian(skin.AsSpan(at + 2));
            var start = BinaryPrimitives.ReadUInt16LittleEndian(skin.AsSpan(at + 8)) + (level << 16);
            var length = BinaryPrimitives.ReadUInt16LittleEndian(skin.AsSpan(at + 10));
            if (start < 0 || length < 0 || (long)start + length > indexCount)
                return [];
            list.Add(new ModelSubmesh(i, id, start, length));
        }
        return list;
    }

    public static uint? FirstSkinFileDataId(string path)
    {
        byte[] file;
        try
        {
            file = File.ReadAllBytes(path);
        }
        catch (Exception)
        {
            return null;
        }
        if (file.Length < 8)
            return null;
        var magic = Encoding.ASCII.GetString(file, 0, 4);
        if (magic != "MD21")
            return null;
        var chunkSize = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(4));
        if (chunkSize < 8 || 8L + chunkSize > file.Length)
            return null;
        var ids = new List<uint>();
        ReadSkinIds(file, 8 + chunkSize, ids);
        return ids.Count == 0 ? null : ids[0];
    }

    public readonly record struct StoredTexture(int Slot, uint FileDataId)
    {
        public const int EachPart = -1;

        public override string ToString() => Slot == EachPart ? "Each part uses its own texture" : $"Slot {Slot}, file {FileDataId} on the whole mesh";
    }

    public static uint? FirstTextureFileDataId(string path)
    {
        foreach (var texture in TextureFiles(path))
            return texture.FileDataId;
        return null;
    }

    public static IReadOnlyList<StoredTexture> TextureFiles(string path)
    {
        byte[] file;
        try
        {
            file = File.ReadAllBytes(path);
        }
        catch (Exception)
        {
            return [];
        }
        if (file.Length < 8 || Encoding.ASCII.GetString(file, 0, 4) != "MD21")
            return [];
        var chunkSize = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(4));
        if (chunkSize < 8 || 8L + chunkSize > file.Length)
            return [];
        var cursor = 8 + chunkSize;
        while (cursor + 8 <= file.Length)
        {
            var chunkMagic = Encoding.ASCII.GetString(file, cursor, 4);
            var size = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(cursor + 4));
            if (size < 0 || cursor + 8L + size > file.Length)
                return [];
            if (chunkMagic == "TXID")
            {
                var list = new List<StoredTexture>();
                var slot = 0;
                for (var i = 0; i + 4 <= size; i += 4, slot++)
                {
                    var id = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(cursor + 8 + i));
                    if (id != 0)
                        list.Add(new StoredTexture(slot, id));
                }
                return list;
            }
            cursor += 8 + size;
        }
        return [];
    }

    public static string SkinPathFor(string modelPath, int profile)
    {
        var directory = Path.GetDirectoryName(modelPath) ?? "";
        var name = Path.GetFileNameWithoutExtension(modelPath);
        return Path.Combine(directory, $"{name}{profile:00}.skin");
    }

    private static void ReadSkinIds(byte[] file, int cursor, List<uint> skinIds)
    {
        while (cursor + 8 <= file.Length)
        {
            var chunkMagic = Encoding.ASCII.GetString(file, cursor, 4);
            var chunkSize = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(cursor + 4));
            if (chunkSize < 0 || cursor + 8L + chunkSize > file.Length)
                return;
            if (chunkMagic == "SFID")
            {
                for (var i = 0; i + 4 <= chunkSize; i += 4)
                    skinIds.Add(BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(cursor + 8 + i)));
            }
            cursor += 8 + chunkSize;
        }
    }

    /// <summary>The sequence records alone (no skin file needed), or empty when the header cannot be read.</summary>
    public static IReadOnlyList<AnimationSequence> Sequences(string path)
    {
        var md20 = M2Extras.Md20(path, out _);
        return md20 is not null && md20.Length >= 8 && BinaryPrimitives.ReadUInt32LittleEndian(md20.AsSpan(4)) >= WotlkVersion
            && TryReadSequences(md20, out var sequences, out _) ? sequences : [];
    }

    private static bool TryReadSequences(byte[] file, out IReadOnlyList<AnimationSequence> sequences, out string error)
    {
        sequences = [];
        if (!TryArray(file, SequenceArrayField, out var count, out var offset, out error))
            return false;
        if (count == 0)
            return true;
        if (offset > file.Length || count > (file.Length - offset) / SequenceStride)
        {
            error = $"The sequence array at 0x{SequenceArrayField:X2} has {count} records at offset {offset}. Each Wrath M2Sequence is {SequenceStride} bytes, and that range does not fit in the {file.Length}-byte file.";
            return false;
        }

        var list = new List<AnimationSequence>(count);
        for (var i = 0; i < count; i++)
        {
            var at = offset + i * SequenceStride;
            var id = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(at));
            var variation = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(at + 2));
            var duration = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at + 4));
            var flags = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at + 12));
            var alias = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(at + 62));
            list.Add(new AnimationSequence(i, id, variation, AnimationNames.NameFor(id), duration, flags, alias));
        }
        sequences = list;
        error = "";
        return true;
    }

    /// <summary>
    /// Bones from the .skel file beside a retail model (its SKB1 chunk, whose offsets count from the chunk's start), or
    /// from the parent .skel (.parent.skel) a race shares. Empty when there is none.
    /// </summary>
    public static IReadOnlyList<ModelBone> SkelBones(string modelPath)
    {
        foreach (var skel in new[] { Path.ChangeExtension(modelPath, ".skel"), Path.ChangeExtension(modelPath, ".parent.skel") })
        {
            try
            {
                if (File.Exists(skel) && ChunkData(File.ReadAllBytes(skel), 0, "SKB1") is { } data
                    && TryReadBones(data, out var bones, out _, field: 0) && bones.Count > 0)
                    return bones;
            }
            catch (IOException)
            {
            }
        }
        return [];
    }

    /// <summary>The first uint of a chunk after the MD21 header (SKID gives the .skel file id), or null.</summary>
    public static uint? ChunkId(string modelPath, string magic)
    {
        try
        {
            var file = File.ReadAllBytes(modelPath);
            if (file.Length < 8 || Encoding.ASCII.GetString(file, 0, 4) != "MD21")
                return null;
            var data = ChunkData(file, 8 + BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(4)), magic);
            return data is { Length: >= 4 } ? BinaryPrimitives.ReadUInt32LittleEndian(data) : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>The parent .skel id a .skel names in its SKPD chunk (after 8 reserved bytes), or null.</summary>
    public static uint? SkelParentId(byte[] skel) =>
        ChunkData(skel, 0, "SKPD") is { Length: >= 12 } data ? BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)) : null;

    public static bool SkelHasBones(byte[] skel) => ChunkData(skel, 0, "SKB1") is not null;

    private static byte[]? ChunkData(byte[] file, int cursor, string magic)
    {
        while (cursor >= 0 && cursor + 8 <= file.Length)
        {
            var chunkMagic = Encoding.ASCII.GetString(file, cursor, 4);
            var size = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(cursor + 4));
            if (size < 0 || cursor + 8L + size > file.Length)
                return null;
            if (chunkMagic == magic)
                return file.AsSpan(cursor + 8, size).ToArray();
            cursor += 8 + size;
        }
        return null;
    }

    private static bool TryReadBones(byte[] file, out IReadOnlyList<ModelBone> bones, out string error, int field = BoneArrayField)
    {
        bones = [];
        if (!TryArray(file, field, out var count, out var offset, out error))
            return false;
        if (count == 0)
            return true;
        if (offset > file.Length || count > (file.Length - offset) / BoneStride)
        {
            error = $"The bone array at 0x{field:X2} has {count} records at offset {offset}. Each Wrath M2CompBone is {BoneStride} bytes, and that range does not fit in the {file.Length}-byte file.";
            return false;
        }

        var list = new List<ModelBone>(count);
        for (var i = 0; i < count; i++)
        {
            var at = offset + i * BoneStride;
            var keyBone = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(at));
            var parent = BinaryPrimitives.ReadInt16LittleEndian(file.AsSpan(at + BoneParentField));
            if (parent < -1 || parent >= count)
            {
                error = $"Bone {i} parent {parent} is outside -1 through {count - 1}.";
                return false;
            }
            var pivot = new Vector3(
                ReadF(file, at + BonePivotField),
                ReadF(file, at + BonePivotField + 4),
                ReadF(file, at + BonePivotField + 8));
            if (!float.IsFinite(pivot.X) || !float.IsFinite(pivot.Y) || !float.IsFinite(pivot.Z))
            {
                error = $"Bone {i} pivot is not a finite number.";
                return false;
            }
            list.Add(new ModelBone(i, parent, pivot, keyBone));
        }
        bones = list;
        error = "";
        return true;
    }

    private static string ReadName(byte[] file)
    {
        if (!TryArray(file, NameField, out var count, out var offset, out _))
            return "Unknown";
        if (count == 0)
            return "Unknown";
        if (offset > file.Length || count > file.Length - offset || count > 1024)
            return "Unknown";
        var text = Encoding.ASCII.GetString(file, offset, count).TrimEnd('\0').Trim();
        return text.Length == 0 ? "Unknown" : text;
    }

    private static bool TryArray(byte[] file, int field, out int count, out int offset, out string error)
    {
        count = 0;
        offset = 0;
        if (field < 0 || field + 8 > file.Length)
        {
            error = $"The file is too short to contain an M2Array at 0x{field:X2}.";
            return false;
        }
        var rawCount = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(field));
        var rawOffset = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(field + 4));
        if (rawCount > int.MaxValue || rawOffset > int.MaxValue)
        {
            error = $"The M2Array at 0x{field:X2} does not fit in a 32-bit length.";
            return false;
        }
        count = (int)rawCount;
        offset = (int)rawOffset;
        error = "";
        return true;
    }

    private static float ReadF(byte[] file, int offset) =>
        BinaryPrimitives.ReadSingleLittleEndian(file.AsSpan(offset));

    private static string Describe(string magic)
    {
        var bytes = Encoding.ASCII.GetBytes(magic);
        return $"'{magic}' ({Convert.ToHexString(bytes)})";
    }

    private static ModelLoad Fail(string message) => new(false, message, null);
}
