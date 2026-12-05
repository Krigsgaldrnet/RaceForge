using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace RaceForge.Studio.Formats;

public sealed record ModelAttachment(int Id, int Bone, Vector3 Position)
{
    public string Name => M2Extras.AttachmentName(Id);
}

public sealed record ModelEvent(string Identifier, uint Data)
{
    public string Meaning => M2Extras.EventMeaning(Identifier, Data);
}

/// <summary>
/// Reads the attachment points and the timed events stored in an M2 of version 264 or newer.
/// Attachments are 40-byte records listed at 0xF0. Events are 36-byte records listed at 0x100.
/// </summary>
public static class M2Extras
{
    public const int AttachmentField = 0xF0;
    public const int AttachmentStride = 40;
    public const int EventField = 0x100;
    public const int EventStride = 36;

    private static readonly string[] AttachmentNames =
    [
        "Shield", "Right hand", "Left hand", "Right elbow", "Left elbow", "Right shoulder", "Left shoulder",
        "Right knee", "Left knee", "Right hip", "Left hip", "Helm", "Back", "Right shoulder flap", "Left shoulder flap",
        "Chest front", "Chest back", "Breath", "Name plate", "Base", "Head", "Left hand spell", "Right hand spell",
        "Special 1", "Special 2", "Special 3", "Sheath: main hand on back", "Sheath: off hand on back", "Sheath: shield on back",
        "Name plate when mounted", "Sheath: large weapon left", "Sheath: large weapon right", "Sheath: left hip", "Sheath: right hip", "Chest"
    ];

    public static string AttachmentName(int id) => id >= 0 && id < AttachmentNames.Length ? AttachmentNames[id] : $"Attachment {id}";

    /// <summary>The attachment id the game uses for an armor slot of this app, or -1 when there is none.</summary>
    public static int AttachmentFor(string slotId) => slotId switch
    {
        "head" => 11,
        "shoulder" => 6,
        "shoulder-right" => 5,
        "back" => 12,
        "chest" => 34,
        "mainhand" => 1,
        "offhand" => 2,
        "sheath-main" => 26,
        "sheath-off" => 27,
        "sheath-shield" => 28,
        "sheath-hip-left" => 32,
        "sheath-hip-right" => 33,
        _ => -1
    };

    public static byte[]? Md20(string path, out byte[] tail)
    {
        tail = [];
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
        if (magic == "MD20")
            return file;
        if (magic != "MD21")
            return null;
        var size = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(4));
        if (size < 8 || 8L + size > file.Length)
            return null;
        var md20 = new byte[size];
        Buffer.BlockCopy(file, 8, md20, 0, size);
        tail = new byte[file.Length - 8 - size];
        Buffer.BlockCopy(file, 8 + size, tail, 0, tail.Length);
        return Encoding.ASCII.GetString(md20, 0, 4) == "MD20" ? md20 : null;
    }

    public static IReadOnlyList<ModelAttachment> Attachments(string path)
    {
        var file = Md20(path, out _);
        var list = new List<ModelAttachment>();
        if (file is null || !Array(file, AttachmentField, AttachmentStride, out var count, out var offset))
            return list;
        for (var i = 0; i < count; i++)
        {
            var at = offset + i * AttachmentStride;
            var position = new Vector3(
                BinaryPrimitives.ReadSingleLittleEndian(file.AsSpan(at + 8)),
                BinaryPrimitives.ReadSingleLittleEndian(file.AsSpan(at + 12)),
                BinaryPrimitives.ReadSingleLittleEndian(file.AsSpan(at + 16)));
            if (!float.IsFinite(position.X) || !float.IsFinite(position.Y) || !float.IsFinite(position.Z))
                continue;
            list.Add(new ModelAttachment(
                (int)BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at)),
                BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(at + 4)),
                position));
        }
        return list;
    }

    public static IReadOnlyList<ModelEvent> Events(string path)
    {
        var file = Md20(path, out _);
        var list = new List<ModelEvent>();
        if (file is null || !Array(file, EventField, EventStride, out var count, out var offset))
            return list;
        for (var i = 0; i < count; i++)
        {
            var at = offset + i * EventStride;
            var name = Encoding.ASCII.GetString(file, at, 4);
            if (name.Any(character => character < 32 || character > 126))
                continue;
            list.Add(new ModelEvent(name, BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at + 4))));
        }
        return list;
    }

    public static bool IsSoundEvent(string identifier) =>
        identifier is "$DSL" or "$DSO" or "$SND" or "$CSD" or "$SMD" or "$SMG" or "$SCD" or "$FSD" or "$CSS" or "$DTH" or "$FDX"
        || identifier.StartsWith("$GO", StringComparison.Ordinal)
        || identifier.StartsWith("$FD", StringComparison.Ordinal);

    public static string EventMeaning(string identifier, uint data) => identifier switch
    {
        "$FSD" => "footstep",
        "$DSL" => $"looping sound entry {data}",
        "$DSO" or "$SND" or "$CSD" or "$SMD" or "$SMG" or "$SCD" => $"plays sound entry {data}",
        "$CSS" => "weapon swoosh",
        "$DTH" => "death thud",
        "$HIT" => "hit reaction",
        "$SHL" or "$SHR" => "sheath or draw a weapon",
        "$BWR" => "bow release",
        "$FDX" => "fidget sound",
        _ when identifier.StartsWith("$FD", StringComparison.Ordinal) => "fidget sound",
        _ when identifier.StartsWith("$GO", StringComparison.Ordinal) => $"object sound {data}",
        _ => "event"
    };

    /// <summary>One sentence about which sounds the model file itself carries.</summary>
    public static string DescribeSounds(string path)
    {
        var events = Events(path);
        var sounds = events.Where(item => IsSoundEvent(item.Identifier)).ToList();
        if (events.Count == 0)
            return "This model file lists no timed events, so it carries no sound cues of its own.";
        if (sounds.Count == 0)
            return $"This model file lists {events.Count} timed events and none of them is a sound cue.";
        var groups = sounds
            .GroupBy(item => item.Identifier + " " + item.Meaning)
            .Select(group => group.Count() == 1 ? group.Key : $"{group.Key} x{group.Count()}")
            .Take(8);
        return $"This model file has {sounds.Count} sound cues among {events.Count} timed events: {string.Join(", ", groups)}.";
    }

    private static bool Array(byte[] file, int field, int stride, out int count, out int offset)
    {
        count = 0;
        offset = 0;
        if (file.Length < 8 || BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(4)) < M2Parser.WotlkVersion)
            return false;
        if (field + 8 > file.Length)
            return false;
        var n = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(field));
        var o = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(field + 4));
        if (n == 0 || n > 4096 || o > file.Length || (long)o + (long)n * stride > file.Length)
            return false;
        count = (int)n;
        offset = (int)o;
        return true;
    }
}

/// <summary>
/// Puts a body mesh onto another model's skeleton. The donor file is copied whole, so its bones and the
/// animation keys stored in it come along, and only the vertex list and the skin file are replaced.
/// Each body vertex takes the bone weights of the nearest donor vertex.
/// </summary>
public static class SkeletonDonor
{
    public sealed record Suggestion(string Label, string ClientPath)
    {
        public override string ToString() => Label;
    }

    public static IReadOnlyList<Suggestion> VanillaRaces { get; } = Build();

    private static List<Suggestion> Build()
    {
        (string Label, string Folder)[] races =
        [
            ("Human", "human"), ("Orc", "orc"), ("Dwarf", "dwarf"), ("Night Elf", "nightelf"),
            ("Undead", "scourge"), ("Tauren", "tauren"), ("Gnome", "gnome"), ("Troll", "troll")
        ];
        var list = new List<Suggestion>();
        foreach (var (label, folder) in races)
        {
            list.Add(new Suggestion($"{label} male", $"character/{folder}/male/{folder}male.m2"));
            list.Add(new Suggestion($"{label} female", $"character/{folder}/female/{folder}female.m2"));
        }
        return list;
    }

    public static (bool Ok, string Message, string? ModelPath) Write(
        string donorPath,
        float[] bodyPositions,
        float[] bodyNormals,
        float[] bodyUvs,
        uint[] bodyIndices,
        string directory,
        string stem,
        bool fitBody)
    {
        var donor = M2Parser.Parse(donorPath);
        if (donor.Mesh is null)
            return (false, $"The donor could not be read. {donor.Message}", null);
        if (donor.Mesh.Version < M2Parser.WotlkVersion || donor.Mesh.Bones.Count == 0)
            return (false, "The donor has no bone records this build can read, so there is no skeleton to take. Nothing was written.", null);
        var md20 = M2Extras.Md20(donorPath, out var tail);
        if (md20 is null)
            return (false, "The donor is not an MD20 or MD21 file. Nothing was written.", null);
        var count = bodyPositions.Length / 3;
        if (count == 0 || bodyPositions.Length % 3 != 0 || bodyNormals.Length != bodyPositions.Length)
            return (false, "The body has no vertices, or its normals do not match. Nothing was written.", null);
        if (count > MeshImport.MaxVertices)
            return (false, $"The body has {count} vertices. A skin file indexes vertices with 16 bits, so nothing was written.", null);
        if (bodyIndices.Length < 3 || bodyIndices.Length % 3 != 0 || bodyIndices.Any(index => index >= count))
            return (false, "The body's triangles do not fit its vertices. Nothing was written.", null);
        if (bodyIndices.Length > MeshImport.MaxIndices)
            return (false, $"The body has {bodyIndices.Length} indices. One skin part counts them with 16 bits, so nothing was written.", null);

        var positions = (float[])bodyPositions.Clone();
        var fitNote = "The body was left at its own size and place.";
        if (fitBody)
        {
            Bounds(positions, out var bodyMin, out var bodyMax);
            Bounds(donor.Mesh.Positions, out var donorMin, out var donorMax);
            var bodyHeight = bodyMax.Z - bodyMin.Z;
            var donorHeight = donorMax.Z - donorMin.Z;
            if (bodyHeight > 1e-5f && donorHeight > 1e-5f)
            {
                var scale = donorHeight / bodyHeight;
                var bodyCenter = (bodyMin + bodyMax) * 0.5f;
                var donorCenter = (donorMin + donorMax) * 0.5f;
                for (var i = 0; i < positions.Length; i += 3)
                {
                    positions[i] = (positions[i] - bodyCenter.X) * scale + donorCenter.X;
                    positions[i + 1] = (positions[i + 1] - bodyCenter.Y) * scale + donorCenter.Y;
                    positions[i + 2] = (positions[i + 2] - bodyMin.Z) * scale + donorMin.Z;
                }
                fitNote = $"The body was scaled by {scale:0.###} and moved so it stands where the donor stands, feet at the same height. The bones and their keys were not changed.";
            }
        }

        // Weights: each body vertex copies the nearest donor vertex.
        var donorPositions = donor.Mesh.Positions;
        var donorCount = donor.Mesh.VertexCount;
        var weights = new byte[count * 4];
        var bones = new byte[count * 4];
        for (var v = 0; v < count; v++)
        {
            var x = positions[v * 3];
            var y = positions[v * 3 + 1];
            var z = positions[v * 3 + 2];
            var best = float.MaxValue;
            var nearest = 0;
            for (var d = 0; d < donorCount; d++)
            {
                var dx = donorPositions[d * 3] - x;
                var dy = donorPositions[d * 3 + 1] - y;
                var dz = donorPositions[d * 3 + 2] - z;
                var distance = dx * dx + dy * dy + dz * dz;
                if (distance < best)
                {
                    best = distance;
                    nearest = d;
                }
            }
            Buffer.BlockCopy(donor.Mesh.BoneWeights, nearest * 4, weights, v * 4, 4);
            Buffer.BlockCopy(donor.Mesh.BoneIndices, nearest * 4, bones, v * 4, 4);
            if (weights[v * 4] == 0 && weights[v * 4 + 1] == 0 && weights[v * 4 + 2] == 0 && weights[v * 4 + 3] == 0)
                weights[v * 4] = 255;
        }

        var vertexOffset = (md20.Length + 15) & ~15;
        var model = new byte[vertexOffset + count * M2Parser.VertexStride];
        Buffer.BlockCopy(md20, 0, model, 0, md20.Length);
        for (var v = 0; v < count; v++)
        {
            var at = vertexOffset + v * M2Parser.VertexStride;
            WriteF(model, at, positions[v * 3]);
            WriteF(model, at + 4, positions[v * 3 + 1]);
            WriteF(model, at + 8, positions[v * 3 + 2]);
            Buffer.BlockCopy(weights, v * 4, model, at + M2Parser.BoneWeightField, 4);
            Buffer.BlockCopy(bones, v * 4, model, at + M2Parser.BoneIndexField, 4);
            WriteF(model, at + 20, bodyNormals[v * 3]);
            WriteF(model, at + 24, bodyNormals[v * 3 + 1]);
            WriteF(model, at + 28, bodyNormals[v * 3 + 2]);
            if (v * 2 + 1 < bodyUvs.Length)
            {
                WriteF(model, at + M2Parser.Uv0Field, bodyUvs[v * 2]);
                WriteF(model, at + M2Parser.Uv0Field + 4, bodyUvs[v * 2 + 1]);
            }
        }
        BinaryPrimitives.WriteUInt32LittleEndian(model.AsSpan(M2Parser.VertexArrayField), (uint)count);
        BinaryPrimitives.WriteUInt32LittleEndian(model.AsSpan(M2Parser.VertexArrayField + 4), (uint)vertexOffset);
        if (BinaryPrimitives.ReadUInt32LittleEndian(model.AsSpan(M2Parser.SkinProfileCountField)) == 0)
            BinaryPrimitives.WriteUInt32LittleEndian(model.AsSpan(M2Parser.SkinProfileCountField), 1);
        Bounds(positions, out var min, out var max);
        if (M2Parser.BoundsField + 28 <= md20.Length)
        {
            WriteF(model, M2Parser.BoundsField, min.X);
            WriteF(model, M2Parser.BoundsField + 4, min.Y);
            WriteF(model, M2Parser.BoundsField + 8, min.Z);
            WriteF(model, M2Parser.BoundsField + 12, max.X);
            WriteF(model, M2Parser.BoundsField + 16, max.Y);
            WriteF(model, M2Parser.BoundsField + 20, max.Z);
            WriteF(model, M2Parser.BoundsField + 24, Vector3.Distance((min + max) * 0.5f, max));
        }

        const int skinHeader = 48;
        var indexOffset = skinHeader + count * 2;
        var submeshOffset = indexOffset + bodyIndices.Length * 2;
        var skin = new byte[submeshOffset + 48];
        "SKIN"u8.CopyTo(skin);
        BinaryPrimitives.WriteUInt32LittleEndian(skin.AsSpan(4), (uint)count);
        BinaryPrimitives.WriteUInt32LittleEndian(skin.AsSpan(8), skinHeader);
        BinaryPrimitives.WriteUInt32LittleEndian(skin.AsSpan(12), (uint)bodyIndices.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(skin.AsSpan(16), (uint)indexOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(skin.AsSpan(28), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(skin.AsSpan(32), (uint)submeshOffset);
        for (var v = 0; v < count; v++)
            BinaryPrimitives.WriteUInt16LittleEndian(skin.AsSpan(skinHeader + v * 2), (ushort)v);
        for (var i = 0; i < bodyIndices.Length; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(skin.AsSpan(indexOffset + i * 2), (ushort)bodyIndices[i]);
        BinaryPrimitives.WriteUInt16LittleEndian(skin.AsSpan(submeshOffset + 6), (ushort)count);
        BinaryPrimitives.WriteUInt16LittleEndian(skin.AsSpan(submeshOffset + 10), (ushort)bodyIndices.Length);

        string modelPath;
        string skinPath;
        try
        {
            Directory.CreateDirectory(directory);
            modelPath = Path.Combine(directory, stem + ".m2");
            skinPath = M2Parser.SkinPathFor(modelPath, 0);
            using (var output = File.Create(modelPath))
            {
                if (tail.Length > 0 || Encoding.ASCII.GetString(File.ReadAllBytes(donorPath), 0, 4) == "MD21")
                {
                    output.Write("MD21"u8);
                    Span<byte> size = stackalloc byte[4];
                    BinaryPrimitives.WriteInt32LittleEndian(size, model.Length);
                    output.Write(size);
                    output.Write(model);
                    WriteTail(output, tail);
                }
                else
                    output.Write(model);
            }
            File.WriteAllBytes(skinPath, skin);
        }
        catch (Exception ex)
        {
            return (false, $"The files could not be written into {directory}. {ex.Message}", null);
        }

        var check = M2Parser.Parse(modelPath);
        if (check.Mesh is null || check.Mesh.VertexCount != count || check.Mesh.Bones.Count != donor.Mesh.Bones.Count || check.Mesh.Indices.Length != bodyIndices.Length)
        {
            File.Delete(modelPath);
            File.Delete(skinPath);
            return (false, $"The written model did not read back as expected, so it was deleted. {check.Message}", null);
        }
        var inFile = check.Mesh.Sequences.Count(sequence => sequence.KeysInFile);
        var outside = check.Mesh.Sequences.Count - inFile;
        var message =
            $"Wrote {Path.GetFileName(modelPath)} and {Path.GetFileName(skinPath)}: your body on the skeleton of {Path.GetFileName(donorPath)}. "
            + $"{check.Mesh.Bones.Count} bones and {check.Mesh.Sequences.Count} sequences came with it. {inFile} of them keep their keys in the file and can play here"
            + (outside > 0 ? $", and {outside} keep theirs in external .anim files this build does not read. " : ". ")
            + fitNote
            + " Each body vertex copies the bone weights of the nearest donor vertex, so check the pose and fix what looks wrong with the bone tools on the Animation tab."
            + $" The file keeps the donor's version {check.Mesh.Version} and its materials, which name the donor's textures. The donor file was not changed.";
        return (true, message, modelPath);
    }

    /// <summary>Copies the chunks after MD21, leaving out the skin file ids, which name the donor's skin and not the one just written.</summary>
    private static void WriteTail(Stream output, byte[] tail)
    {
        var cursor = 0;
        while (cursor + 8 <= tail.Length)
        {
            var magic = Encoding.ASCII.GetString(tail, cursor, 4);
            var size = BinaryPrimitives.ReadInt32LittleEndian(tail.AsSpan(cursor + 4));
            if (size < 0 || cursor + 8L + size > tail.Length)
                break;
            if (magic != "SFID")
                output.Write(tail, cursor, 8 + size);
            cursor += 8 + size;
        }
    }

    private static void Bounds(float[] positions, out Vector3 min, out Vector3 max)
    {
        min = new Vector3(float.MaxValue);
        max = new Vector3(float.MinValue);
        for (var i = 0; i + 2 < positions.Length; i += 3)
        {
            var p = new Vector3(positions[i], positions[i + 1], positions[i + 2]);
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
    }

    private static void WriteF(byte[] target, int offset, float value) =>
        BinaryPrimitives.WriteSingleLittleEndian(target.AsSpan(offset), value);
}
