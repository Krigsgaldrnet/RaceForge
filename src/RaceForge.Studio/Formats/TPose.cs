using System.Numerics;

namespace RaceForge.Studio.Formats;

/// <summary>
/// Puts any skeleton's arms straight out to the sides (a T-pose) as bone adjustments: the rig finder picks each
/// upper arm and forearm, the upper arm turns so the elbow sits level and outward (+Y is left, -Y right), and the
/// forearm turns so the hand follows the same line. The source model is not changed.
/// </summary>
public static class TPose
{
    public static List<BoneAdjustment> Arms(ModelMesh mesh)
    {
        var result = new List<BoneAdjustment>();
        if (mesh.Bones.Count == 0)
            return result;
        AutoAnimations.Rig? rig = null;
        foreach (var side in new[] { 1, -1 })
        {
            // The hand's fingers are key bones on most models, so the chain above them is the arm; the rig finder guesses otherwise.
            var chain = FromFingers(mesh, side);
            if (chain is null)
            {
                rig ??= AutoAnimations.FindRig(mesh.Bones, mesh.Positions);
                if (!rig.Bones.TryGetValue(side > 0 ? AutoAnimations.Part.UpperArmL : AutoAnimations.Part.UpperArmR, out var upperBone))
                    continue;
                int? foreBone = rig.Bones.TryGetValue(side > 0 ? AutoAnimations.Part.ForearmL : AutoAnimations.Part.ForearmR, out var found) ? found : null;
                var end = foreBone is int f ? Farthest(mesh, f, mesh.Bones[f].Pivot) : Farthest(mesh, upperBone, mesh.Bones[upperBone].Pivot);
                chain = (upperBone, foreBone, end);
            }
            var (upper, fore, hand) = chain.Value;
            var outward = new Vector3(0, side, 0);
            var shoulder = mesh.Bones[upper].Pivot;
            var elbow = fore is int e ? mesh.Bones[e].Pivot : hand;
            var arm = elbow - shoulder;
            if (arm.LengthSquared() < 1e-8f)
                continue;
            result.Add(Adjustment(upper, Between(Vector3.Normalize(arm), outward)));
            if (fore is not int forearmBone)
                continue;
            var forearm = hand - elbow;
            // The forearm turns first in its own space, then the upper arm's turn carries it: aim it along the upper arm.
            if (forearm.LengthSquared() > 1e-8f)
                result.Add(Adjustment(forearmBone, Between(Vector3.Normalize(forearm), Vector3.Normalize(arm))));
        }
        return result;
    }

    /// <summary>
    /// Upper arm, elbow bone (if any) and wrist point, walking up from the bone that holds that side's thumb or
    /// fingers until the chain reaches the middle of the body. Null when the model has no finger key bones.
    /// </summary>
    private static (int Upper, int? Fore, Vector3 Hand)? FromFingers(ModelMesh mesh, int side)
    {
        var suffix = side > 0 ? "L" : "R";
        var finger = mesh.Bones.FirstOrDefault(bone => bone.KeyName is { } name && name.EndsWith(suffix, StringComparison.Ordinal)
            && (name.StartsWith("Thumb", StringComparison.Ordinal) || name.Contains("Finger", StringComparison.Ordinal)));
        if (finger is null || finger.ParentIndex < 0 || finger.ParentIndex >= mesh.Bones.Count)
            return null;
        var hand = mesh.Bones[finger.ParentIndex];
        var reach = side * hand.Pivot.Y;
        if (reach <= 0)
            return null;
        var path = new List<int> { hand.Index };
        var current = (int)hand.ParentIndex;
        while (current >= 0 && current < mesh.Bones.Count && !path.Contains(current) && side * mesh.Bones[current].Pivot.Y > reach * 0.25f)
        {
            path.Add(current);
            current = mesh.Bones[current].ParentIndex;
        }
        if (path.Count < 2)
            return null;
        var keyed = path.FirstOrDefault(index => mesh.Bones[index].KeyName is "ArmL" or "ArmR" or "ShoulderL" or "ShoulderR", -1);
        var upper = keyed >= 0 ? keyed : path[^1];
        var upperAt = path.IndexOf(upper);
        var wrist = hand.Pivot;
        var length = Vector3.Distance(mesh.Bones[upper].Pivot, wrist);
        // The elbow: of the bones between, the one nearest half way down the arm.
        int? fore = path.Take(upperAt).Skip(1)
            .OrderBy(index => MathF.Abs(Vector3.Distance(mesh.Bones[index].Pivot, mesh.Bones[upper].Pivot) - length * 0.5f))
            .Select(index => (int?)index)
            .FirstOrDefault();
        return (upper, fore, wrist);
    }

    /// <summary>The pivot farthest from <paramref name="from"/> among the bones under <paramref name="bone"/>, or the bone's own pivot.</summary>
    private static Vector3 Farthest(ModelMesh mesh, int bone, Vector3 from)
    {
        var best = mesh.Bones[bone].Pivot;
        var bestDistance = 0f;
        var stack = new Stack<int>([bone]);
        var seen = new HashSet<int>();
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            if (!seen.Add(current))
                continue;
            var distance = Vector3.DistanceSquared(mesh.Bones[current].Pivot, from);
            if (distance > bestDistance)
                (best, bestDistance) = (mesh.Bones[current].Pivot, distance);
            foreach (var child in mesh.Bones.Where(item => item.ParentIndex == current && item.Index != current))
                stack.Push(child.Index);
        }
        return best;
    }

    private static Quaternion Between(Vector3 from, Vector3 to)
    {
        var dot = Math.Clamp(Vector3.Dot(from, to), -1f, 1f);
        var axis = Vector3.Cross(from, to);
        if (axis.LengthSquared() < 1e-10f)
            return dot > 0 ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(MathF.Abs(from.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX, MathF.PI);
        return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.Acos(dot));
    }

    /// <summary>
    /// Degrees for a <see cref="BoneAdjustment"/>, whose turn is Z, then Y, then X (row vectors): as a column matrix
    /// C = Rx·Ry·Rz, so Y = asin(C02), X = atan2(-C12, C22), Z = atan2(-C01, C00).
    /// </summary>
    public static BoneAdjustment Adjustment(int bone, Quaternion turn)
    {
        var m = Matrix4x4.CreateFromQuaternion(turn); // row matrix: C[i][j] = m[j][i]
        var y = MathF.Asin(Math.Clamp(m.M31, -1f, 1f));
        var x = MathF.Atan2(-m.M32, m.M33);
        var z = MathF.Atan2(-m.M21, m.M11);
        const float deg = 180f / MathF.PI;
        return new BoneAdjustment { Index = bone, RotationX = x * deg, RotationY = y * deg, RotationZ = z * deg };
    }
}
