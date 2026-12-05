using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace RaceForge.Studio.Formats;

public sealed class BoneAdjustment
{
    public int Index { get; init; }
    public float RotationX { get; init; }
    public float RotationY { get; init; }
    public float RotationZ { get; init; }
    public float TranslationX { get; init; }
    public float TranslationY { get; init; }
    public float TranslationZ { get; init; }

    public bool IsBindPose =>
        RotationX == 0 && RotationY == 0 && RotationZ == 0
        && TranslationX == 0 && TranslationY == 0 && TranslationZ == 0;
}

public sealed record SkinnedMesh(float[] Positions, float[] Normals);

/// <summary>
/// Poses the bones already stored in a version 264 M2. Rotations are degrees around that bone's pivot.
/// A bone with no stored adjustment stays in the bind pose. The source file is not rewritten.
/// </summary>
public static class SkeletonPose
{
    public const string RelativePath = "Animations/skeleton-pose.json";

    public static SkinnedMesh Skin(ModelMesh mesh, IReadOnlyList<BoneAdjustment> adjustments)
    {
        if (mesh.Bones.Count == 0 || adjustments.Count == 0 || adjustments.All(item => item.IsBindPose))
            return new SkinnedMesh(mesh.Positions, mesh.Normals);

        var world = Worlds(mesh, adjustments);

        var positions = new float[mesh.Positions.Length];
        var normals = new float[mesh.Normals.Length];
        var count = mesh.VertexCount;
        for (var vertex = 0; vertex < count; vertex++)
        {
            var bind = new Vector3(
                mesh.Positions[vertex * 3],
                mesh.Positions[vertex * 3 + 1],
                mesh.Positions[vertex * 3 + 2]);
            var normal = new Vector3(
                mesh.Normals[vertex * 3],
                mesh.Normals[vertex * 3 + 1],
                mesh.Normals[vertex * 3 + 2]);
            var positionSum = Vector3.Zero;
            var normalSum = Vector3.Zero;
            float weightSum = 0;
            for (var influence = 0; influence < 4; influence++)
            {
                var weight = mesh.BoneWeights[vertex * 4 + influence];
                if (weight == 0)
                    continue;
                var bone = mesh.BoneIndices[vertex * 4 + influence];
                if (bone >= mesh.Bones.Count)
                    continue;
                positionSum += Vector3.Transform(bind, world[bone]) * weight;
                normalSum += Vector3.TransformNormal(normal, world[bone]) * weight;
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
        return new SkinnedMesh(positions, normals);
    }

    public static IReadOnlyList<BoneAdjustment> Load(string? projectDirectory, string? modelPath)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory) || string.IsNullOrWhiteSpace(modelPath))
            return [];
        var path = Path.Combine(projectDirectory, RelativePath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(path))
            return [];
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (!document.RootElement.TryGetProperty("model", out var model) || model.GetString() != Path.GetFullPath(modelPath))
                return [];
            if (!document.RootElement.TryGetProperty("bones", out var bones) || bones.ValueKind != JsonValueKind.Array)
                return [];
            var list = new List<BoneAdjustment>();
            foreach (var bone in bones.EnumerateArray())
            {
                if (!bone.TryGetProperty("index", out var indexNode) || !indexNode.TryGetInt32(out var index))
                    continue;
                list.Add(new BoneAdjustment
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
            return list;
        }
        catch (Exception)
        {
            return [];
        }
    }

    public static string Save(string projectDirectory, string modelPath, IReadOnlyList<BoneAdjustment> adjustments)
    {
        var path = Path.Combine(projectDirectory, RelativePath.Replace('/', Path.DirectorySeparatorChar));
        var kept = adjustments.Where(item => !item.IsBindPose).ToArray();
        if (kept.Length == 0)
        {
            if (File.Exists(path))
                File.Delete(path);
            return path;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bones = kept.Select(item => new
        {
            index = item.Index,
            rotationX = item.RotationX,
            rotationY = item.RotationY,
            rotationZ = item.RotationZ,
            translationX = item.TranslationX,
            translationY = item.TranslationY,
            translationZ = item.TranslationZ
        });
        var json = JsonSerializer.Serialize(new { model = Path.GetFullPath(modelPath), bones }, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
        return path;
    }

    public static Matrix4x4[] Worlds(ModelMesh mesh, IReadOnlyList<BoneAdjustment> adjustments)
    {
        var world = new Matrix4x4[mesh.Bones.Count];
        if (mesh.Bones.Count == 0)
            return world;
        var byIndex = ByIndex(mesh, adjustments);
        var state = new int[mesh.Bones.Count];
        for (var i = 0; i < mesh.Bones.Count; i++)
            Build(mesh, byIndex, world, state, i);
        return world;
    }

    private static void Build(ModelMesh mesh, BoneAdjustment?[] adjustments, Matrix4x4[] world, int[] state, int index)
    {
        if (state[index] == 2)
            return;
        var local = Local(mesh.Bones[index], adjustments[index]);
        if (state[index] == 1)
        {
            world[index] = local;
            state[index] = 2;
            return;
        }
        state[index] = 1;
        var parent = mesh.Bones[index].ParentIndex;
        if (parent >= 0 && parent < mesh.Bones.Count && parent != index)
        {
            Build(mesh, adjustments, world, state, parent);
            // Row vectors: the bone's own move first, then its parent's, the same order the M2 player uses.
            world[index] = local * world[parent];
        }
        else
            world[index] = local;
        state[index] = 2;
    }

    private static Matrix4x4 Local(ModelBone bone, BoneAdjustment? adjustment)
    {
        // Turn around the bone's pivot, then shift it by its translation.
        return Matrix4x4.CreateTranslation(-bone.Pivot)
            * Turn(adjustment)
            * Matrix4x4.CreateTranslation(bone.Pivot + Shift(adjustment));
    }

    /// <summary>An edit's turn (Z, then Y, then X, row vectors), identity for none.</summary>
    public static Matrix4x4 Turn(BoneAdjustment? adjustment) => adjustment is null
        ? Matrix4x4.Identity
        : Matrix4x4.CreateRotationZ(Radians(adjustment.RotationZ))
            * Matrix4x4.CreateRotationY(Radians(adjustment.RotationY))
            * Matrix4x4.CreateRotationX(Radians(adjustment.RotationX));

    /// <summary>An edit's move of the joint, in its parent's space.</summary>
    public static Vector3 Shift(BoneAdjustment? adjustment) => adjustment is null
        ? Vector3.Zero
        : new Vector3(adjustment.TranslationX, adjustment.TranslationY, adjustment.TranslationZ);

    /// <summary>A bone's edits by index, null where it has none.</summary>
    public static BoneAdjustment?[] ByIndex(ModelMesh mesh, IReadOnlyList<BoneAdjustment>? adjustments)
    {
        var byIndex = new BoneAdjustment?[mesh.Bones.Count];
        foreach (var adjustment in adjustments ?? [])
        {
            if (adjustment.Index >= 0 && adjustment.Index < mesh.Bones.Count)
                byIndex[adjustment.Index] = adjustment;
        }
        return byIndex;
    }

    private static float Radians(float degrees) => degrees * (MathF.PI / 180f);

    private static float ReadFloat(JsonElement bone, string name)
    {
        if (!bone.TryGetProperty(name, out var value))
            return 0;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetSingle(out var number))
            return number;
        if (value.ValueKind == JsonValueKind.String
            && float.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
            return parsed;
        return 0;
    }
}
