using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace RaceForge.Studio.Formats;

public sealed class AnimFrame
{
    public float LiftZ { get; set; }
    public float TurnDegrees { get; set; }
    public List<BoneAdjustment> Bones { get; set; } = [];
}

public sealed class CustomClip
{
    public string? Model { get; set; }
    public int MillisecondsPerFrame { get; set; } = 200;
    public List<AnimFrame> Frames { get; set; } = [];
}

public readonly record struct BodyPose(float[] Positions, float[] Normals);

public readonly record struct FrameBlend(float LiftZ, float TurnDegrees, IReadOnlyList<BoneAdjustment> Bones);

/// <summary>
/// Frames posed in the project. A frame stores a lift on Z, a turn around Z, and bone degrees.
/// Play blends those numbers. The source model is not rewritten.
/// </summary>
public static class CustomAnimation
{
    public const string RelativePath = "Animations/custom-animation.json";
    public const int MaxHoldCopies = 60;

    public static int StepIndex(int current, int count, int step)
    {
        if (count <= 0)
            return -1;
        if (current < 0)
            return step < 0 ? count - 1 : 0;
        var next = current + step;
        if (next < 0)
            return count - 1;
        if (next >= count)
            return 0;
        return next;
    }

    public static bool TrySwap(List<AnimFrame> frames, int index)
    {
        if (index < 0 || index + 1 >= frames.Count)
            return false;
        (frames[index], frames[index + 1]) = (frames[index + 1], frames[index]);
        return true;
    }

    public static int InsertCopies(List<AnimFrame> frames, int index, int copies)
    {
        if (index < 0 || index >= frames.Count || copies < 1 || copies > MaxHoldCopies)
            return 0;
        var source = frames[index];
        var added = new List<AnimFrame>(copies);
        for (var i = 0; i < copies; i++)
        {
            added.Add(new AnimFrame
            {
                LiftZ = source.LiftZ,
                TurnDegrees = source.TurnDegrees,
                Bones = source.Bones.Select(bone => new BoneAdjustment
                {
                    Index = bone.Index,
                    RotationX = bone.RotationX,
                    RotationY = bone.RotationY,
                    RotationZ = bone.RotationZ,
                    TranslationX = bone.TranslationX,
                    TranslationY = bone.TranslationY,
                    TranslationZ = bone.TranslationZ
                }).ToList()
            });
        }
        frames.InsertRange(index + 1, added);
        return copies;
    }

    public static void ReplaceBone(AnimFrame frame, BoneAdjustment bone)
    {
        frame.Bones.RemoveAll(item => item.Index == bone.Index);
        frame.Bones.Add(new BoneAdjustment
        {
            Index = bone.Index,
            RotationX = bone.RotationX,
            RotationY = bone.RotationY,
            RotationZ = bone.RotationZ,
            TranslationX = bone.TranslationX,
            TranslationY = bone.TranslationY,
            TranslationZ = bone.TranslationZ
        });
    }

    public static string FrameLabel(int index, AnimFrame frame)
    {
        var bones = frame.Bones.Count switch
        {
            0 => "",
            1 => "  1 bone",
            _ => $"  {frame.Bones.Count} bones"
        };
        return $"Frame {index + 1}  raise {frame.LiftZ.ToString("0.###", CultureInfo.InvariantCulture)}  turn {frame.TurnDegrees.ToString("0.###", CultureInfo.InvariantCulture)}{bones}";
    }

    public static BodyPose TransformBody(float[] positions, float[] normals, float liftZ, float turnDegrees)
    {
        if (liftZ == 0 && turnDegrees == 0)
            return new BodyPose(positions, normals);
        var radians = turnDegrees * (MathF.PI / 180f);
        var cos = MathF.Cos(radians);
        var sin = MathF.Sin(radians);
        var posed = new float[positions.Length];
        var turned = new float[normals.Length];
        var count = Math.Min(positions.Length, normals.Length) / 3;
        for (var i = 0; i < count; i++)
        {
            var x = positions[i * 3];
            var y = positions[i * 3 + 1];
            var z = positions[i * 3 + 2];
            posed[i * 3] = x * cos - y * sin;
            posed[i * 3 + 1] = x * sin + y * cos;
            posed[i * 3 + 2] = z + liftZ;
            var nx = normals[i * 3];
            var ny = normals[i * 3 + 1];
            turned[i * 3] = nx * cos - ny * sin;
            turned[i * 3 + 1] = nx * sin + ny * cos;
            turned[i * 3 + 2] = normals[i * 3 + 2];
        }
        return new BodyPose(posed, turned);
    }

    public static FrameBlend Blend(AnimFrame from, AnimFrame to, float amount)
    {
        var t = Math.Clamp(amount, 0f, 1f);
        var bones = new List<BoneAdjustment>();
        var indexes = new SortedSet<int>();
        foreach (var bone in from.Bones)
            indexes.Add(bone.Index);
        foreach (var bone in to.Bones)
            indexes.Add(bone.Index);
        foreach (var index in indexes)
        {
            var left = Find(from.Bones, index);
            var right = Find(to.Bones, index);
            bones.Add(new BoneAdjustment
            {
                Index = index,
                RotationX = Lerp(left.RotationX, right.RotationX, t),
                RotationY = Lerp(left.RotationY, right.RotationY, t),
                RotationZ = Lerp(left.RotationZ, right.RotationZ, t),
                TranslationX = Lerp(left.TranslationX, right.TranslationX, t),
                TranslationY = Lerp(left.TranslationY, right.TranslationY, t),
                TranslationZ = Lerp(left.TranslationZ, right.TranslationZ, t)
            });
        }
        return new FrameBlend(
            Lerp(from.LiftZ, to.LiftZ, t),
            Lerp(from.TurnDegrees, to.TurnDegrees, t),
            bones);
    }

    public static FrameBlend At(CustomClip clip, float seconds)
    {
        if (clip.Frames.Count == 0)
            return new FrameBlend(0, 0, []);
        if (clip.Frames.Count == 1)
            return new FrameBlend(clip.Frames[0].LiftZ, clip.Frames[0].TurnDegrees, clip.Frames[0].Bones);
        var span = Math.Max(1, clip.MillisecondsPerFrame) / 1000f;
        var max = span * (clip.Frames.Count - 1);
        var time = Math.Clamp(seconds, 0, max);
        var index = Math.Min((int)(time / span), clip.Frames.Count - 2);
        var amount = (time - index * span) / span;
        return Blend(clip.Frames[index], clip.Frames[index + 1], amount);
    }

    public static CustomClip Load(string? projectDirectory, string? modelPath, string? relativePath = null)
    {
        relativePath ??= RelativePath;
        var clip = new CustomClip { Model = modelPath is null ? null : Path.GetFullPath(modelPath) };
        if (string.IsNullOrWhiteSpace(projectDirectory) || modelPath is null)
            return clip;
        var path = Path.Combine(projectDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(path))
            return clip;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (!document.RootElement.TryGetProperty("model", out var model) || model.GetString() != Path.GetFullPath(modelPath))
                return clip;
            if (document.RootElement.TryGetProperty("millisecondsPerFrame", out var ms) && ms.TryGetInt32(out var value) && value > 0)
                clip.MillisecondsPerFrame = value;
            if (!document.RootElement.TryGetProperty("frames", out var frames) || frames.ValueKind != JsonValueKind.Array)
                return clip;
            foreach (var frame in frames.EnumerateArray())
            {
                var item = new AnimFrame
                {
                    LiftZ = ReadFloat(frame, "liftZ"),
                    TurnDegrees = ReadFloat(frame, "turnDegrees")
                };
                if (frame.TryGetProperty("bones", out var bones) && bones.ValueKind == JsonValueKind.Array)
                {
                    foreach (var bone in bones.EnumerateArray())
                    {
                        if (!bone.TryGetProperty("index", out var indexNode) || !indexNode.TryGetInt32(out var index))
                            continue;
                        item.Bones.Add(new BoneAdjustment
                        {
                            Index = index,
                            RotationX = ReadFloat(bone, "rotationX"),
                            RotationY = ReadFloat(bone, "rotationY"),
                            RotationZ = ReadFloat(bone, "rotationZ"),
                            TranslationX = ReadFloat(bone, "translationX"),
                            TranslationY = ReadFloat(bone, "translationY"),
                            TranslationZ = ReadFloat(bone, "translationZ")
                        });
                    }
                }
                clip.Frames.Add(item);
            }
        }
        catch (Exception)
        {
            return new CustomClip { Model = Path.GetFullPath(modelPath) };
        }
        return clip;
    }

    public static string? Save(string? projectDirectory, CustomClip clip, string? relativePath = null)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory) || string.IsNullOrWhiteSpace(clip.Model))
            return null;
        var path = Path.Combine(projectDirectory, (relativePath ?? RelativePath).Replace('/', Path.DirectorySeparatorChar));
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        if (clip.Frames.Count == 0)
        {
            if (File.Exists(path))
                File.Delete(path);
            return path;
        }
        var frames = new List<object>();
        foreach (var frame in clip.Frames)
        {
            frames.Add(new
            {
                liftZ = frame.LiftZ,
                turnDegrees = frame.TurnDegrees,
                bones = frame.Bones.Where(bone => !bone.IsBindPose).Select(bone => new
                {
                    index = bone.Index,
                    rotationX = bone.RotationX,
                    rotationY = bone.RotationY,
                    rotationZ = bone.RotationZ,
                    translationX = bone.TranslationX,
                    translationY = bone.TranslationY,
                    translationZ = bone.TranslationZ
                })
            });
        }
        var json = JsonSerializer.Serialize(new
        {
            model = Path.GetFullPath(clip.Model),
            millisecondsPerFrame = Math.Max(1, clip.MillisecondsPerFrame),
            frames
        }, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
        return path;
    }

    private static BoneAdjustment Find(IReadOnlyList<BoneAdjustment> bones, int index)
    {
        foreach (var bone in bones)
        {
            if (bone.Index == index)
                return bone;
        }
        return new BoneAdjustment { Index = index };
    }

    private static float Lerp(float from, float to, float amount) => from + (to - from) * amount;

    private static float ReadFloat(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var node))
            return 0;
        if (node.ValueKind != JsonValueKind.Number)
            return 0;
        if (node.TryGetSingle(out var value) && float.IsFinite(value))
            return value;
        return node.TryGetDouble(out var wide) && double.IsFinite(wide) ? (float)wide : 0;
    }
}
