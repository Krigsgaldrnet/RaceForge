using System.Buffers.Binary;
using System.Numerics;

namespace RaceForge.Studio.Formats;

public readonly record struct VecKey(uint TimeMs, Vector3 Value);

public readonly record struct QuatKey(uint TimeMs, Quaternion Value);

/// <summary>
/// One translation, rotation, or scale track. Keys are per sequence index.
/// Interpolation 0 holds the previous key. Interpolation 1 blends.
/// Other interpolation values are not sampled.
/// </summary>
public sealed class ScalarTrack<T>
{
    public ushort Interpolation { get; init; }
    public ushort GlobalSequence { get; init; }
    public bool CurveNotSampled { get; init; }
    public bool GlobalSequenceMissing { get; init; }
    public IReadOnlyList<T>[] BySequence { get; init; } = [];

    public bool HasKeys(int sequence) =>
        sequence >= 0 && sequence < BySequence.Length && BySequence[sequence].Count > 0;
}

public sealed class BoneTrackSet
{
    public static BoneTrackSet Empty { get; } = new();

    public ScalarTrack<VecKey> Translation { get; init; } = new();
    public ScalarTrack<QuatKey> Rotation { get; init; } = new();
    public ScalarTrack<VecKey> Scale { get; init; } = new();
}

public sealed record PlaybackDecision(bool Ready, int SequenceIndex, string Message);

public sealed class TrackedPose
{
    public required float[] Positions { get; init; }
    public required float[] Normals { get; init; }
    public required Vector3[] Joints { get; init; }
}

/// <summary>
/// Samples bone tracks stored inside an M2 of version 264 or newer. The 20-byte M2Track
/// record is the same from Wrath through the chunked retail files.
/// Older versions are not read. External .anim files are not read.
/// Hermite and Bezier curves are not sampled. The source file is not rewritten.
/// </summary>
public static class BoneTrackPlayback
{
    public const uint InFileFlag = 32;
    public const uint AliasFlag = 64;
    public const int GlobalSequenceField = 0x14;
    public const int MaxKeys = 100_000;

    public static IReadOnlyList<BoneTrackSet> Read(
        byte[] file,
        int boneCount,
        IReadOnlyList<AnimationSequence> sequences,
        out uint[] globalSequences,
        out string note,
        Func<int, byte[]?>? anims = null)
    {
        globalSequences = ReadGlobals(file);
        var sets = new BoneTrackSet[boneCount];
        if (!TryArray(file, M2Parser.BoneArrayField, out var count, out var offset) || count != boneCount)
        {
            for (var i = 0; i < boneCount; i++)
                sets[i] = BoneTrackSet.Empty;
            note = "The bone array could not be read again, so bone tracks were left empty.";
            return sets;
        }

        var skippedCurve = false;
        var missingGlobal = false;
        for (var i = 0; i < boneCount; i++)
        {
            var at = offset + i * M2Parser.BoneStride;
            sets[i] = new BoneTrackSet
            {
                Translation = ReadVec(file, at + 0x10, sequences, globalSequences, ref skippedCurve, ref missingGlobal, anims),
                Rotation = ReadQuat(file, at + 0x24, sequences, globalSequences, ref skippedCurve, ref missingGlobal, anims),
                Scale = ReadVec(file, at + 0x38, sequences, globalSequences, ref skippedCurve, ref missingGlobal, anims)
            };
        }

        note = "Bone tracks were read. Linear and step keys stored in the M2 can play.";
        if (skippedCurve)
            note += " Hermite and Bezier curves were not sampled.";
        if (missingGlobal)
            note += " A track whose global sequence is not in the file was not sampled.";
        return sets;
    }

    public static PlaybackDecision Decide(ModelMesh mesh, int sequenceIndex)
    {
        if (mesh.Version < M2Parser.WotlkVersion)
        {
            return new PlaybackDecision(
                false,
                sequenceIndex,
                $"Bone tracks are not read for M2 version {mesh.Version}. Version {M2Parser.WotlkVersion} and newer are sampled. Playback stays stopped so the bind pose is not shown as the animation.");
        }
        if (sequenceIndex < 0 || sequenceIndex >= mesh.Sequences.Count)
            return new PlaybackDecision(false, sequenceIndex, "No sequence is selected.");
        if (mesh.Bones.Count == 0 || mesh.BoneTracks.Count != mesh.Bones.Count)
        {
            return new PlaybackDecision(
                false,
                sequenceIndex,
                "This model has no sampled bone tracks. Playback stays stopped.");
        }

        var resolved = Resolve(mesh, sequenceIndex, out var resolveNote);
        if (resolved < 0)
            return new PlaybackDecision(false, sequenceIndex, resolveNote);
        var sequence = mesh.Sequences[resolved];
        var playable = 0;
        var curves = 0;
        for (var bone = 0; bone < mesh.Bones.Count; bone++)
        {
            var set = mesh.BoneTracks[bone];
            playable += Count(set.Translation, resolved, ref curves);
            playable += Count(set.Rotation, resolved, ref curves);
            playable += Count(set.Scale, resolved, ref curves);
        }
        if ((sequence.Flags & InFileFlag) == 0 && playable == 0)
        {
            return new PlaybackDecision(
                false,
                resolved,
                $"{sequence.MenuLabel}. Those keys are in an external .anim file that is not beside the model. Playback stays stopped so the bind pose is not shown as the animation.");
        }
        if (playable == 0 && curves > 0)
        {
            return new PlaybackDecision(
                false,
                resolved,
                "This sequence uses Hermite or Bezier bone tracks. Those curves are not played, so it stays stopped.");
        }
        if (playable == 0)
        {
            return new PlaybackDecision(
                false,
                resolved,
                "This sequence is marked as stored in the M2, and its bone tracks have no linear or step keys. It stays stopped.");
        }
        var extra = curves > 0 ? " Hermite and Bezier curves on other tracks stay at the bind pose." : "";
        return new PlaybackDecision(true, resolved, $"{sequence.MenuLabel} can play. The mesh will follow the bone tracks stored in the file.{extra}");
    }

    /// <param name="edits">The user's skeleton edits (Skeleton tab), laid on top of the file's tracks: a turn is added
    /// to the bone's own turn and a move shifts the joint, so the animation plays on the edited skeleton.</param>
    public static TrackedPose? At(ModelMesh mesh, int sequenceIndex, uint timeMs, IReadOnlyList<BoneAdjustment>? edits = null)
    {
        var decision = Decide(mesh, sequenceIndex);
        if (!decision.Ready)
            return null;
        var worlds = Worlds(mesh, decision.SequenceIndex, timeMs, edits);
        var positions = new float[mesh.Positions.Length];
        var normals = new float[mesh.Normals.Length];
        var count = mesh.VertexCount;
        for (var vertex = 0; vertex < count; vertex++)
        {
            var bind = new Vector3(mesh.Positions[vertex * 3], mesh.Positions[vertex * 3 + 1], mesh.Positions[vertex * 3 + 2]);
            var normal = new Vector3(mesh.Normals[vertex * 3], mesh.Normals[vertex * 3 + 1], mesh.Normals[vertex * 3 + 2]);
            var positionSum = Vector3.Zero;
            var normalSum = Vector3.Zero;
            float weightSum = 0;
            for (var influence = 0; influence < 4; influence++)
            {
                var weight = mesh.BoneWeights[vertex * 4 + influence];
                if (weight == 0)
                    continue;
                var bone = mesh.BoneIndices[vertex * 4 + influence];
                if (bone >= worlds.Length)
                    continue;
                positionSum += Vector3.Transform(bind, worlds[bone]) * weight;
                normalSum += Vector3.TransformNormal(normal, worlds[bone]) * weight;
                weightSum += weight;
            }
            var posed = weightSum == 0 ? bind : positionSum / weightSum;
            var posedNormal = weightSum == 0 ? normal : Vector3.Normalize(normalSum);
            if (float.IsNaN(posedNormal.X))
                posedNormal = normal;
            positions[vertex * 3] = posed.X;
            positions[vertex * 3 + 1] = posed.Y;
            positions[vertex * 3 + 2] = posed.Z;
            normals[vertex * 3] = posedNormal.X;
            normals[vertex * 3 + 1] = posedNormal.Y;
            normals[vertex * 3 + 2] = posedNormal.Z;
        }
        var joints = new Vector3[mesh.Bones.Count];
        for (var i = 0; i < joints.Length; i++)
            joints[i] = Vector3.Transform(mesh.Bones[i].Pivot, worlds[i]);
        return new TrackedPose { Positions = positions, Normals = normals, Joints = joints };
    }

    /// <summary>Each bone's rest-to-pose matrix at a time of a sequence, or null when that sequence cannot play.</summary>
    public static Matrix4x4[]? WorldsAt(ModelMesh mesh, int sequenceIndex, uint timeMs, IReadOnlyList<BoneAdjustment>? edits = null)
    {
        var decision = Decide(mesh, sequenceIndex);
        return decision.Ready ? Worlds(mesh, decision.SequenceIndex, timeMs, edits) : null;
    }

    private static Matrix4x4[] Worlds(ModelMesh mesh, int sequence, uint timeMs, IReadOnlyList<BoneAdjustment>? edits)
    {
        var worlds = new Matrix4x4[mesh.Bones.Count];
        var state = new int[mesh.Bones.Count];
        var byIndex = SkeletonPose.ByIndex(mesh, edits);
        for (var i = 0; i < mesh.Bones.Count; i++)
            Build(mesh, sequence, timeMs, byIndex, worlds, state, i);
        return worlds;
    }

    private static void Build(ModelMesh mesh, int sequence, uint timeMs, BoneAdjustment?[] edits, Matrix4x4[] worlds, int[] state, int index)
    {
        if (state[index] == 2)
            return;
        var local = Local(mesh, sequence, timeMs, index, edits[index]);
        if (state[index] == 1)
        {
            worlds[index] = local;
            state[index] = 2;
            return;
        }
        state[index] = 1;
        var parent = mesh.Bones[index].ParentIndex;
        if (parent >= 0 && parent < mesh.Bones.Count && parent != index)
        {
            Build(mesh, sequence, timeMs, edits, worlds, state, parent);
            worlds[index] = local * worlds[parent];
        }
        else
            worlds[index] = local;
        state[index] = 2;
    }

    private static Matrix4x4 Local(ModelMesh mesh, int sequence, uint timeMs, int index, BoneAdjustment? edit = null)
    {
        var set = mesh.BoneTracks[index];
        var hasTranslation = SampleVec(set.Translation, sequence, timeMs, mesh.GlobalSequenceMs, out var translation);
        var hasRotation = SampleQuat(set.Rotation, sequence, timeMs, mesh.GlobalSequenceMs, out var rotation);
        var hasScale = SampleVec(set.Scale, sequence, timeMs, mesh.GlobalSequenceMs, out var scale);
        if (!hasTranslation && !hasRotation && !hasScale && edit is null)
            return Matrix4x4.Identity;
        if (!hasTranslation)
            translation = Vector3.Zero;
        if (!hasRotation)
            rotation = Quaternion.Identity;
        if (!hasScale)
            scale = Vector3.One;
        var pivot = mesh.Bones[index].Pivot;
        // The edit turns the bone first (as if its rest pose were turned), then the track's turn follows; the edit's
        // move shifts the joint in the parent's space. With no tracks this is exactly SkeletonPose's still pose.
        return Matrix4x4.CreateTranslation(-pivot)
            * SkeletonPose.Turn(edit)
            * Matrix4x4.CreateScale(scale)
            * Matrix4x4.CreateFromQuaternion(rotation)
            * Matrix4x4.CreateTranslation(translation + SkeletonPose.Shift(edit))
            * Matrix4x4.CreateTranslation(pivot);
    }

    private static int Resolve(ModelMesh mesh, int sequenceIndex, out string note)
    {
        var seen = new HashSet<int>();
        var current = sequenceIndex;
        while (true)
        {
            if (!seen.Add(current))
            {
                note = "This sequence aliases itself. Playback stays stopped.";
                return -1;
            }
            var sequence = mesh.Sequences[current];
            if ((sequence.Flags & AliasFlag) == 0)
            {
                note = "";
                return current;
            }
            if (sequence.AliasNext >= mesh.Sequences.Count)
            {
                note = "This sequence is an alias, and the next sequence index is not in the file. Playback stays stopped.";
                return -1;
            }
            current = sequence.AliasNext;
        }
    }

    private static int Count<T>(ScalarTrack<T> track, int sequence, ref int curves)
    {
        if (track.CurveNotSampled)
            curves++;
        return track.HasKeys(sequence) ? 1 : 0;
    }

    private static bool SampleVec(ScalarTrack<VecKey> track, int sequence, uint timeMs, IReadOnlyList<uint> globals, out Vector3 value)
    {
        value = Vector3.Zero;
        if (!track.HasKeys(sequence) || !Time(track.GlobalSequence, timeMs, globals, out var time))
            return false;
        var keys = track.BySequence[sequence];
        if (track.Interpolation == 0 || keys.Count == 1 || time <= keys[0].TimeMs)
        {
            value = keys[IndexAt(keys, time, step: track.Interpolation == 0)].Value;
            return true;
        }
        if (time >= keys[^1].TimeMs)
        {
            value = keys[^1].Value;
            return true;
        }
        var frame = Frame(keys, time);
        var span = keys[frame + 1].TimeMs - keys[frame].TimeMs;
        var alpha = span == 0 ? 0 : (time - keys[frame].TimeMs) / (float)span;
        value = Vector3.Lerp(keys[frame].Value, keys[frame + 1].Value, alpha);
        return true;
    }

    private static bool SampleQuat(ScalarTrack<QuatKey> track, int sequence, uint timeMs, IReadOnlyList<uint> globals, out Quaternion value)
    {
        value = Quaternion.Identity;
        if (!track.HasKeys(sequence) || !Time(track.GlobalSequence, timeMs, globals, out var time))
            return false;
        var keys = track.BySequence[sequence];
        if (track.Interpolation == 0 || keys.Count == 1 || time <= keys[0].TimeMs)
        {
            value = keys[IndexAt(keys, time, step: track.Interpolation == 0)].Value;
            return true;
        }
        if (time >= keys[^1].TimeMs)
        {
            value = keys[^1].Value;
            return true;
        }
        var frame = 0;
        for (var i = 0; i < keys.Count - 1; i++)
        {
            if (keys[i + 1].TimeMs > time)
            {
                frame = i;
                break;
            }
        }
        var span = keys[frame + 1].TimeMs - keys[frame].TimeMs;
        var alpha = span == 0 ? 0 : (time - keys[frame].TimeMs) / (float)span;
        value = Slerp(keys[frame].Value, keys[frame + 1].Value, alpha);
        return true;
    }

    private static int IndexAt<T>(IReadOnlyList<T> keys, uint time, bool step) where T : struct
    {
        if (!step)
            return 0;
        var frame = 0;
        if (keys is IReadOnlyList<VecKey> vectors)
        {
            for (var i = 0; i < vectors.Count; i++)
            {
                if (vectors[i].TimeMs > time)
                    break;
                frame = i;
            }
            return frame;
        }
        if (keys is IReadOnlyList<QuatKey> quats)
        {
            for (var i = 0; i < quats.Count; i++)
            {
                if (quats[i].TimeMs > time)
                    break;
                frame = i;
            }
        }
        return frame;
    }

    private static int Frame(IReadOnlyList<VecKey> keys, uint time)
    {
        for (var i = 0; i < keys.Count - 1; i++)
        {
            if (keys[i + 1].TimeMs > time)
                return i;
        }
        return keys.Count - 2;
    }

    private static bool Time(ushort globalSequence, uint animTime, IReadOnlyList<uint> globals, out uint time)
    {
        if (globalSequence == ushort.MaxValue)
        {
            time = animTime;
            return true;
        }
        if (globalSequence >= globals.Count || globals[globalSequence] == 0)
        {
            time = 0;
            return false;
        }
        time = animTime % globals[globalSequence];
        return true;
    }

    private static Quaternion Slerp(Quaternion a, Quaternion b, float amount)
    {
        var dot = a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;
        if (dot < 0)
        {
            b = new Quaternion(-b.X, -b.Y, -b.Z, -b.W);
            dot = -dot;
        }
        if (dot > 0.9995f)
        {
            return Quaternion.Normalize(new Quaternion(
                a.X + (b.X - a.X) * amount,
                a.Y + (b.Y - a.Y) * amount,
                a.Z + (b.Z - a.Z) * amount,
                a.W + (b.W - a.W) * amount));
        }
        var theta = MathF.Acos(Math.Clamp(dot, -1f, 1f));
        var sin = MathF.Sin(theta);
        var left = MathF.Sin((1f - amount) * theta) / sin;
        var right = MathF.Sin(amount * theta) / sin;
        return new Quaternion(
            a.X * left + b.X * right,
            a.Y * left + b.Y * right,
            a.Z * left + b.Z * right,
            a.W * left + b.W * right);
    }

    private static uint[] ReadGlobals(byte[] file)
    {
        if (!TryArray(file, GlobalSequenceField, out var count, out var offset))
            return [];
        if (count == 0)
            return [];
        if (count > 4096 || offset > file.Length || count > (file.Length - offset) / 4)
            return [];
        var values = new uint[count];
        for (var i = 0; i < count; i++)
        {
            var raw = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(offset + i * 4));
            values[i] = raw > 0 ? (uint)raw : 0;
        }
        return values;
    }

    private static ScalarTrack<VecKey> ReadVec(
        byte[] file,
        int track,
        IReadOnlyList<AnimationSequence> sequences,
        uint[] globals,
        ref bool skippedCurve,
        ref bool missingGlobal,
        Func<int, byte[]?>? anims)
    {
        return Read(file, track, sequences, globals, 12, ref skippedCurve, ref missingGlobal, ReadVecKey, anims);
    }

    private static ScalarTrack<QuatKey> ReadQuat(
        byte[] file,
        int track,
        IReadOnlyList<AnimationSequence> sequences,
        uint[] globals,
        ref bool skippedCurve,
        ref bool missingGlobal,
        Func<int, byte[]?>? anims)
    {
        return Read(file, track, sequences, globals, 8, ref skippedCurve, ref missingGlobal, ReadQuatKey, anims);
    }

    private static ScalarTrack<T> Read<T>(
        byte[] file,
        int track,
        IReadOnlyList<AnimationSequence> sequences,
        uint[] globals,
        int valueStride,
        ref bool skippedCurve,
        ref bool missingGlobal,
        Func<byte[], int, uint, T> readKey,
        Func<int, byte[]?>? anims = null)
    {
        var empty = new IReadOnlyList<T>[sequences.Count];
        for (var i = 0; i < empty.Length; i++)
            empty[i] = [];
        if (track < 0 || track + 20 > file.Length)
            return new ScalarTrack<T> { BySequence = empty };
        var interpolation = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(track));
        var global = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(track + 2));
        if (interpolation > 1)
        {
            skippedCurve = true;
            return new ScalarTrack<T>
            {
                Interpolation = interpolation,
                GlobalSequence = global,
                CurveNotSampled = true,
                BySequence = empty
            };
        }
        if (global != ushort.MaxValue && (global >= globals.Length || globals[global] == 0))
        {
            missingGlobal = true;
            return new ScalarTrack<T>
            {
                Interpolation = interpolation,
                GlobalSequence = global,
                GlobalSequenceMissing = true,
                BySequence = empty
            };
        }
        if (!TryArray(file, track + 4, out var timeLists, out var timeOffset)
            || !TryArray(file, track + 12, out var valueLists, out var valueOffset))
            return new ScalarTrack<T> { Interpolation = interpolation, GlobalSequence = global, BySequence = empty };
        if (timeLists > 8192 || valueLists > 8192)
        {
            skippedCurve = true;
            return new ScalarTrack<T>
            {
                Interpolation = interpolation,
                GlobalSequence = global,
                CurveNotSampled = true,
                BySequence = empty
            };
        }

        for (var sequence = 0; sequence < sequences.Count; sequence++)
        {
            // Keys of a sequence not stored in the M2 sit in its .anim file; the array headers stay in the M2.
            var data = (sequences[sequence].Flags & InFileFlag) != 0 ? file : anims?.Invoke(sequence);
            if (data is null)
                continue;
            if (sequence >= timeLists || sequence >= valueLists)
                continue;
            if (!TryArray(file, timeOffset + sequence * 8, out var keyCount, out var keyTimes))
                continue;
            if (!TryArray(file, valueOffset + sequence * 8, out var valueCount, out var keyValues))
                continue;
            if (keyCount == 0 || keyCount != valueCount || keyCount > MaxKeys)
                continue;
            if (keyTimes > data.Length || keyCount > (data.Length - keyTimes) / 4)
                continue;
            if (keyValues > data.Length || keyCount > (data.Length - keyValues) / valueStride)
                continue;
            var keys = new T[keyCount];
            for (var key = 0; key < keyCount; key++)
            {
                var time = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(keyTimes + key * 4));
                keys[key] = readKey(data, keyValues + key * valueStride, time);
            }
            empty[sequence] = keys;
        }
        return new ScalarTrack<T>
        {
            Interpolation = interpolation,
            GlobalSequence = global,
            BySequence = empty
        };
    }

    private static VecKey ReadVecKey(byte[] file, int offset, uint time) =>
        new(time, new Vector3(ReadF(file, offset), ReadF(file, offset + 4), ReadF(file, offset + 8)));

    private static QuatKey ReadQuatKey(byte[] file, int offset, uint time)
    {
        var x = Unpack(file, offset);
        var y = Unpack(file, offset + 2);
        var z = Unpack(file, offset + 4);
        var w = Unpack(file, offset + 6);
        var quat = new Quaternion(x, y, z, w);
        var length = quat.Length();
        return new QuatKey(time, length < 0.00001f ? Quaternion.Identity : Quaternion.Normalize(quat));
    }

    private static float Unpack(byte[] file, int offset)
    {
        var raw = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(offset));
        return (raw - 32767f) / 32768f;
    }

    private static float ReadF(byte[] file, int offset) =>
        BinaryPrimitives.ReadSingleLittleEndian(file.AsSpan(offset));

    private static bool TryArray(byte[] file, int field, out int count, out int offset)
    {
        count = 0;
        offset = 0;
        if (field < 0 || field + 8 > file.Length)
            return false;
        var rawCount = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(field));
        var rawOffset = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(field + 4));
        if (rawCount > int.MaxValue || rawOffset > int.MaxValue)
            return false;
        count = (int)rawCount;
        offset = (int)rawOffset;
        return true;
    }
}
