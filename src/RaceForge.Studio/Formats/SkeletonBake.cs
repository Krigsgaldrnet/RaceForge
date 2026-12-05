using System.Buffers.Binary;
using System.Numerics;

namespace RaceForge.Studio.Formats;

/// <summary>
/// Writes the Skeleton tab's bone edits into an exported model's animations, the same way the 3D view plays them
/// (<see cref="BoneTrackPlayback.At"/>): every rotation key is turned by the edit first, and every translation key is
/// shifted by the edit's move. A bone with no keys for a sequence gets one key holding just the edit. Keys stored in
/// the model are rewritten there; keys of the other sequences are rewritten in that sequence's .anim data.
/// New arrays are appended, so no existing offset moves. Hermite and Bezier tracks are left as they are.
/// </summary>
public static class SkeletonBake
{
    private const int TranslationTrack = 0x10;
    private const int RotationTrack = 0x24;

    /// <param name="model">The model being written (a copy of <paramref name="source"/> that may have grown).</param>
    /// <param name="source">The original model bytes, where the existing keys are read.</param>
    /// <param name="animFor">The .anim data of a sequence whose keys are not in the model, or null when there is none.</param>
    /// <returns>How many bone tracks were changed, and a note about any left alone.</returns>
    public static (int Tracks, string Note) Apply(
        List<byte> model,
        byte[] source,
        IReadOnlyList<BoneAdjustment> edits,
        IReadOnlyList<AnimationSequence> sequences,
        Func<int, (byte[] Original, List<byte> Target)?> animFor)
    {
        var boneCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(M2Parser.BoneArrayField));
        var boneAt = (int)BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(M2Parser.BoneArrayField + 4));
        var tracks = 0;
        var curves = 0;
        foreach (var edit in edits)
        {
            if (edit.IsBindPose || edit.Index < 0 || edit.Index >= boneCount)
                continue;
            var at = boneAt + edit.Index * M2Parser.BoneStride;
            var shift = SkeletonPose.Shift(edit);
            var turn = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(SkeletonPose.Turn(edit)));
            if (shift != Vector3.Zero)
            {
                if (Rewrite(model, source, at + TranslationTrack, 12, sequences, animFor,
                        (bytes, offset) => Vec(bytes, offset, Vec(bytes, offset) + shift), Write(Vector3.Zero + shift)))
                    tracks++;
                else
                    curves++;
            }
            if (MathF.Abs(turn.W) < 0.999999f)
            {
                // The edit turns first, then the key's own turn: the same order as the view.
                if (Rewrite(model, source, at + RotationTrack, 8, sequences, animFor,
                        (bytes, offset) => Pack(bytes, offset, Quaternion.Concatenate(turn, Unpack(bytes, offset))), Pack(turn)))
                    tracks++;
                else
                    curves++;
            }
        }
        var note = curves > 0 ? $" {curves} bone track(s) use curves and kept their keys without the skeleton edit." : "";
        return (tracks, note);
    }

    /// <summary>Rewrites one track. False when it is a Hermite or Bezier curve and was left alone.</summary>
    private static bool Rewrite(
        List<byte> model,
        byte[] source,
        int track,
        int stride,
        IReadOnlyList<AnimationSequence> sequences,
        Func<int, (byte[] Original, List<byte> Target)?> animFor,
        Action<byte[], int> change,
        byte[] onlyKey)
    {
        var interpolation = BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan(track));
        if (interpolation > 1)
            return false;
        var global = BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan(track + 2));
        var (timeLists, timeAt) = Arr(source, track + 4);
        var (valueLists, valueAt) = Arr(source, track + 12);
        // A global-sequence track keeps its one key list in the model, played under every sequence.
        var lists = global != ushort.MaxValue ? Math.Max(1, timeLists) : sequences.Count;
        var times = new byte[lists * 8];
        var values = new byte[lists * 8];
        for (var s = 0; s < lists; s++)
        {
            var (oldTimes, oldTimesAt) = s < timeLists ? Arr(source, timeAt + s * 8) : (0, 0);
            var (oldValues, oldValuesAt) = s < valueLists ? Arr(source, valueAt + s * 8) : (0, 0);
            var inModel = global != ushort.MaxValue || (sequences[s].Flags & BoneTrackPlayback.InFileFlag) != 0;
            var alias = global == ushort.MaxValue && (sequences[s].Flags & BoneTrackPlayback.AliasFlag) != 0;
            (byte[] Original, List<byte> Target)? anim = inModel ? (source, model) : animFor(s);
            if (alias || anim is null)
            {
                // No keys of its own (an alias plays another sequence) or no .anim data: left as it was.
                Header(times, s * 8, oldTimes, oldTimesAt);
                Header(values, s * 8, oldValues, oldValuesAt);
                continue;
            }
            var (from, to) = anim.Value;
            byte[] keyTimes;
            byte[] keyValues;
            if (oldTimes > 0 && oldTimes == oldValues && oldTimesAt + oldTimes * 4 <= from.Length && oldValuesAt + oldValues * stride <= from.Length)
            {
                keyTimes = from.AsSpan(oldTimesAt, oldTimes * 4).ToArray();
                keyValues = from.AsSpan(oldValuesAt, oldValues * stride).ToArray();
                for (var key = 0; key < oldValues; key++)
                    change(keyValues, key * stride);
            }
            else
            {
                keyTimes = new byte[4];
                keyValues = onlyKey;
            }
            Header(times, s * 8, keyTimes.Length / 4, GameModelExport.Append(to, keyTimes, 4));
            Header(values, s * 8, keyValues.Length / stride, GameModelExport.Append(to, keyValues, 4));
        }
        var newTimes = GameModelExport.Append(model, times);
        var newValues = GameModelExport.Append(model, values);
        Put(model, track + 4, (uint)lists);
        Put(model, track + 8, (uint)newTimes);
        Put(model, track + 12, (uint)lists);
        Put(model, track + 16, (uint)newValues);
        return true;
    }

    private static (int Count, int Offset) Arr(byte[] data, int at) => at + 8 > data.Length
        ? (0, 0)
        : ((int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at)), int.MaxValue),
           (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 4)), int.MaxValue));

    private static void Header(byte[] target, int at, int count, int offset)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(target.AsSpan(at), (uint)count);
        BinaryPrimitives.WriteUInt32LittleEndian(target.AsSpan(at + 4), (uint)offset);
    }

    private static void Put(List<byte> target, int at, uint value)
    {
        for (var i = 0; i < 4; i++)
            target[at + i] = (byte)(value >> (8 * i));
    }

    private static Vector3 Vec(byte[] bytes, int at) => new(
        BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(at)),
        BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(at + 4)),
        BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(at + 8)));

    private static void Vec(byte[] bytes, int at, Vector3 value)
    {
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(at), value.X);
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(at + 4), value.Y);
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(at + 8), value.Z);
    }

    private static byte[] Write(Vector3 value)
    {
        var bytes = new byte[12];
        Vec(bytes, 0, value);
        return bytes;
    }

    // M2CompQuat: four 16-bit numbers; read back the way BoneTrackPlayback reads them.
    private static Quaternion Unpack(byte[] bytes, int at)
    {
        float One(int i) => (BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at + i * 2)) - 32767f) / 32768f;
        var q = new Quaternion(One(0), One(1), One(2), One(3));
        return q.Length() < 1e-5f ? Quaternion.Identity : Quaternion.Normalize(q);
    }

    private static void Pack(byte[] bytes, int at, Quaternion q)
    {
        q = Quaternion.Normalize(q);
        float[] parts = [q.X, q.Y, q.Z, q.W];
        for (var i = 0; i < 4; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(at + i * 2), PackOne(parts[i]));
    }

    private static byte[] Pack(Quaternion q)
    {
        var bytes = new byte[8];
        Pack(bytes, 0, q);
        return bytes;
    }

    /// <summary>The client's 3.3.5 packing: a signed 16-bit value, negative for the upper half of [-1, 1].</summary>
    public static ushort PackOne(float value)
    {
        value = Math.Clamp(value, -1f, 1f);
        var signed = value <= 0
            ? (int)MathF.Round(value * 32767f + 32767f)
            : (int)MathF.Round(value * 32767f - 32768f);
        return unchecked((ushort)(short)Math.Clamp(signed, short.MinValue, short.MaxValue));
    }
}
