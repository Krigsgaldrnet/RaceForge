using System.Numerics;

namespace RaceForge.Studio.Formats;

/// <summary>
/// Premade animations built from any skeleton. The body parts are found from key bones when the model has them
/// (Head, ArmL, ArmR, Waist, SpineLow) and from where the bones sit otherwise. Each animation is a list of
/// frames in the same form as the custom animation editor, so it can be opened there and changed.
/// Model axes: +X forward, +Y the model's left, +Z up. Rotations are degrees around those axes.
/// </summary>
public static class AutoAnimations
{
    public const string Folder = "Animations/Auto";

    public enum Part { Spine, Chest, Head, UpperArmL, UpperArmR, ForearmL, ForearmR, ThighL, ThighR, ShinL, ShinR }

    public sealed class Rig
    {
        public Dictionary<Part, int> Bones { get; } = new();
        public float Height { get; set; } = 1f;

        public string Describe()
        {
            var found = Bones.Keys.Select(Name).ToList();
            var missing = Enum.GetValues<Part>().Where(part => !Bones.ContainsKey(part)).Select(Name).ToList();
            return missing.Count == 0
                ? "Found every body part: spine, chest, head, both arms and forearms, both thighs and shins."
                : $"Found {string.Join(", ", found)}. Not found: {string.Join(", ", missing)}; those parts stay still.";
        }

        private static string Name(Part part) => part switch
        {
            Part.UpperArmL => "left arm",
            Part.UpperArmR => "right arm",
            Part.ForearmL => "left forearm",
            Part.ForearmR => "right forearm",
            Part.ThighL => "left thigh",
            Part.ThighR => "right thigh",
            Part.ShinL => "left shin",
            Part.ShinR => "right shin",
            _ => part.ToString().ToLowerInvariant()
        };
    }

    /// <summary>Finds the body parts in a skeleton. Works on WoW models and on skeletons drawn in this app.</summary>
    public static Rig FindRig(IReadOnlyList<ModelBone> bones, float[] positions)
    {
        var rig = new Rig();
        if (bones.Count == 0)
            return rig;
        var low = float.MaxValue;
        var high = float.MinValue;
        for (var i = 2; i < positions.Length; i += 3)
        {
            low = MathF.Min(low, positions[i]);
            high = MathF.Max(high, positions[i]);
        }
        if (high <= low)
        {
            low = bones.Min(bone => bone.Pivot.Z);
            high = bones.Max(bone => bone.Pivot.Z);
        }
        var height = MathF.Max(1e-3f, high - low);
        rig.Height = height;
        float Up(ModelBone bone) => (bone.Pivot.Z - low) / height;
        float Side(ModelBone bone) => bone.Pivot.Y / height;

        var children = new List<int>[bones.Count];
        for (var i = 0; i < bones.Count; i++)
            children[i] = [];
        foreach (var bone in bones)
        {
            if (bone.ParentIndex >= 0 && bone.ParentIndex < bones.Count && bone.ParentIndex != bone.Index)
                children[bone.ParentIndex].Add(bone.Index);
        }
        IEnumerable<int> Below(int index)
        {
            var stack = new Stack<int>(children[index]);
            var seen = new HashSet<int>();
            while (stack.Count > 0)
            {
                var next = stack.Pop();
                if (!seen.Add(next))
                    continue;
                yield return next;
                foreach (var child in children[next])
                    stack.Push(child);
            }
        }
        ModelBone? Key(string name) => bones.FirstOrDefault(bone => bone.KeyName == name);

        void FromKey(Part part, string name, bool parent = false)
        {
            if (Key(name) is not { } bone)
                return;
            var index = parent ? bone.ParentIndex : bone.Index;
            if (index >= 0 && index < bones.Count)
                rig.Bones[part] = index;
        }
        FromKey(Part.Chest, "Chest");
        FromKey(Part.ForearmL, "ForearmL");
        FromKey(Part.ForearmR, "ForearmR");
        if (Key("Head") is { } head)
            rig.Bones[Part.Head] = head.Index;
        if (Key("SpineLow") is { } spine)
            rig.Bones[Part.Spine] = spine.Index;
        else if (Key("Waist") is { } waist)
            rig.Bones[Part.Spine] = waist.Index;

        // Geometry: a bone near the middle line at a height share, preferring ones with bones below them.
        int? Middle(float lowShare, float highShare, float target)
        {
            return bones.Where(bone => MathF.Abs(Side(bone)) < 0.06f && Up(bone) >= lowShare && Up(bone) <= highShare)
                .OrderBy(bone => MathF.Abs(Up(bone) - target))
                .Select(bone => (int?)bone.Index)
                .FirstOrDefault();
        }
        if (!rig.Bones.ContainsKey(Part.Head) && Middle(0.8f, 1f, 0.9f) is int headGuess)
            rig.Bones[Part.Head] = headGuess;
        if (!rig.Bones.ContainsKey(Part.Spine) && Middle(0.45f, 0.65f, 0.55f) is int spineGuess)
            rig.Bones[Part.Spine] = spineGuess;
        if (Middle(0.62f, 0.8f, 0.7f) is int chest && chest != rig.Bones.GetValueOrDefault(Part.Spine, -1) && chest != rig.Bones.GetValueOrDefault(Part.Head, -1))
            rig.Bones.TryAdd(Part.Chest, chest);

        foreach (var side in new[] { 1, -1 })
        {
            // Arm: the key bone if present, else the bone at shoulder height furthest from the middle line
            // that still has a chain of bones hanging below it.
            var armKey = Key(side > 0 ? "ArmL" : "ArmR") ?? Key(side > 0 ? "ShoulderL" : "ShoulderR");
            var arm = armKey ?? bones.Where(bone => side * Side(bone) > 0.06f && Up(bone) > 0.55f && Up(bone) < 0.9f
                    && Below(bone.Index).Any(child => Up(bones[child]) < Up(bone) - 0.12f || side * Side(bones[child]) > side * Side(bone) + 0.12f))
                .OrderBy(bone => side * Side(bone))
                .FirstOrDefault();
            if (arm is not null)
            {
                rig.Bones.TryAdd(side > 0 ? Part.UpperArmL : Part.UpperArmR, arm.Index);
                // Forearm: the bone below it nearest to a third of the way down the arm's chain (the elbow).
                var chain = Below(arm.Index).Select(index => bones[index]).ToList();
                if (chain.Count > 0)
                {
                    var far = chain.Max(bone => Vector3.Distance(bone.Pivot, arm.Pivot));
                    var elbow = chain.Where(bone => Vector3.Distance(bone.Pivot, arm.Pivot) > far * 0.25f)
                        .OrderBy(bone => MathF.Abs(Vector3.Distance(bone.Pivot, arm.Pivot) - far * 0.45f))
                        .FirstOrDefault();
                    if (elbow is not null)
                        rig.Bones.TryAdd(side > 0 ? Part.ForearmL : Part.ForearmR, elbow.Index);
                }
            }

            // Thigh: the highest bone on that side, below the waist, with bones reaching near the ground.
            var thigh = bones.Where(bone => side * Side(bone) > 0.015f && Up(bone) > 0.25f && Up(bone) < 0.62f
                    && Below(bone.Index).Any(child => Up(bones[child]) < 0.15f))
                .OrderByDescending(Up)
                .FirstOrDefault();
            if (rig.Bones.ContainsKey(side > 0 ? Part.ThighL : Part.ThighR))
                continue;
            if (thigh is not null)
            {
                rig.Bones[side > 0 ? Part.ThighL : Part.ThighR] = thigh.Index;
                var knee = Below(thigh.Index).Select(index => bones[index])
                    .Where(bone => Up(bone) < Up(thigh) - 0.08f && Up(bone) > 0.12f)
                    // Twist helpers sit on the knee too but drive nothing, so a bone with a chain below wins.
                    .OrderBy(bone => children[bone.Index].Count == 0 ? 1 : 0)
                    .ThenBy(bone => MathF.Abs(Up(bone) - Up(thigh) * 0.52f))
                    .FirstOrDefault();
                if (knee is not null)
                    rig.Bones.TryAdd(side > 0 ? Part.ShinL : Part.ShinR, knee.Index);
            }
        }
        return rig;
    }

    /// <summary>One pose: degrees per part (around X, Y, Z), and the whole body's lift (share of height) and turn.</summary>
    private sealed record Pose(float Lift = 0, float Turn = 0, params (Part Part, float X, float Y, float Z)[] Parts);

    private sealed record Recipe(string Name, string Role, int Milliseconds, Pose[] Poses);

    // Sign helpers. Hanging limbs swing forward with negative Y; the spine and head bend forward with positive Y.
    // A left arm lifts out to the side with positive X, a right arm with negative X.
    private static (Part, float, float, float) Fwd(Part part, float degrees) => (part, 0, -degrees, 0);
    private static (Part, float, float, float) Bend(Part part, float degrees) => (part, 0, degrees, 0);
    private static (Part, float, float, float) Out(Part part, float degrees) =>
        part is Part.UpperArmL or Part.ForearmL or Part.ThighL or Part.ShinL ? (part, degrees, 0, 0) : (part, -degrees, 0, 0);
    private static (Part, float, float, float) Twist(Part part, float degrees) => (part, 0, 0, degrees);
    private static (Part, float, float, float) Arm(Part part, float forward, float outward, float twist = 0)
    {
        var left = part is Part.UpperArmL or Part.ForearmL;
        return (part, left ? outward : -outward, -forward, twist);
    }

    private static readonly Pose Rest = new();

    private static IReadOnlyList<Recipe> Recipes { get; } =
    [
        new("Stand", "Stand", 700, [Rest, new(0.003f, 0, Bend(Part.Chest, -2), Out(Part.UpperArmL, 3), Out(Part.UpperArmR, 3)), Rest]),
        new("Walk", "Walk", 260, [
            new(0, 0, Fwd(Part.ThighL, 25), Fwd(Part.ThighR, -20), Fwd(Part.ShinR, -25), Fwd(Part.UpperArmL, -20), Fwd(Part.UpperArmR, 20)),
            new(0.01f, 0, Fwd(Part.ThighL, 5), Fwd(Part.ThighR, 0), Fwd(Part.ShinL, -10)),
            new(0, 0, Fwd(Part.ThighL, -20), Fwd(Part.ShinL, -25), Fwd(Part.ThighR, 25), Fwd(Part.UpperArmL, 20), Fwd(Part.UpperArmR, -20)),
            new(0.01f, 0, Fwd(Part.ThighR, 5), Fwd(Part.ShinR, -10)),
            new(0, 0, Fwd(Part.ThighL, 25), Fwd(Part.ThighR, -20), Fwd(Part.ShinR, -25), Fwd(Part.UpperArmL, -20), Fwd(Part.UpperArmR, 20))]),
        new("Run", "Run", 170, [
            new(0, 0, Bend(Part.Spine, 12), Fwd(Part.ThighL, 45), Fwd(Part.ShinL, -20), Fwd(Part.ThighR, -30), Fwd(Part.ShinR, -70), Fwd(Part.UpperArmL, -40), Fwd(Part.ForearmL, 60), Fwd(Part.UpperArmR, 40), Fwd(Part.ForearmR, 70)),
            new(0.04f, 0, Bend(Part.Spine, 12), Fwd(Part.ThighL, 10), Fwd(Part.ShinL, -50), Fwd(Part.ThighR, 10), Fwd(Part.ShinR, -50), Fwd(Part.ForearmL, 70), Fwd(Part.ForearmR, 70)),
            new(0, 0, Bend(Part.Spine, 12), Fwd(Part.ThighR, 45), Fwd(Part.ShinR, -20), Fwd(Part.ThighL, -30), Fwd(Part.ShinL, -70), Fwd(Part.UpperArmR, -40), Fwd(Part.ForearmR, 60), Fwd(Part.UpperArmL, 40), Fwd(Part.ForearmL, 70)),
            new(0.04f, 0, Bend(Part.Spine, 12), Fwd(Part.ThighL, 10), Fwd(Part.ShinL, -50), Fwd(Part.ThighR, 10), Fwd(Part.ShinR, -50), Fwd(Part.ForearmL, 70), Fwd(Part.ForearmR, 70)),
            new(0, 0, Bend(Part.Spine, 12), Fwd(Part.ThighL, 45), Fwd(Part.ShinL, -20), Fwd(Part.ThighR, -30), Fwd(Part.ShinR, -70), Fwd(Part.UpperArmL, -40), Fwd(Part.ForearmL, 60), Fwd(Part.UpperArmR, 40), Fwd(Part.ForearmR, 70))]),
        new("Jump", "Jump", 180, [
            Rest,
            new(-0.06f, 0, Bend(Part.Spine, 20), Fwd(Part.ThighL, 45), Fwd(Part.ShinL, -80), Fwd(Part.ThighR, 45), Fwd(Part.ShinR, -80), Fwd(Part.UpperArmL, -30), Fwd(Part.UpperArmR, -30)),
            new(0.25f, 0, Bend(Part.Spine, -5), Fwd(Part.ThighL, 10), Fwd(Part.ShinL, -20), Fwd(Part.ThighR, 30), Fwd(Part.ShinR, -50), Arm(Part.UpperArmL, 60, 30), Arm(Part.UpperArmR, 60, 30)),
            new(0.18f, 0, Fwd(Part.ThighL, 30), Fwd(Part.ShinL, -40), Fwd(Part.ThighR, 35), Fwd(Part.ShinR, -45), Arm(Part.UpperArmL, 20, 40), Arm(Part.UpperArmR, 20, 40)),
            new(-0.05f, 0, Bend(Part.Spine, 15), Fwd(Part.ThighL, 40), Fwd(Part.ShinL, -70), Fwd(Part.ThighR, 40), Fwd(Part.ShinR, -70)),
            Rest]),
        new("Attack one-handed", "Attack1H", 150, [
            Rest,
            new(0, -20, Twist(Part.Chest, -25), Arm(Part.UpperArmR, 40, 70), Fwd(Part.ForearmR, 70)),
            new(0, 25, Bend(Part.Spine, 10), Twist(Part.Chest, 30), Arm(Part.UpperArmR, 70, 10), Fwd(Part.ForearmR, 10), Fwd(Part.ThighR, -15), Fwd(Part.ThighL, 20)),
            new(0, 10, Twist(Part.Chest, 10), Arm(Part.UpperArmR, 40, 15), Fwd(Part.ForearmR, 30)),
            Rest]),
        new("Attack two-handed", "Attack2H", 170, [
            Rest,
            new(0, -15, Bend(Part.Spine, -12), Arm(Part.UpperArmR, 160, 10), Arm(Part.UpperArmL, 150, 10), Fwd(Part.ForearmR, 40), Fwd(Part.ForearmL, 40)),
            new(-0.02f, 5, Bend(Part.Spine, 30), Arm(Part.UpperArmR, 70, 0), Arm(Part.UpperArmL, 70, 0), Fwd(Part.ThighL, 30), Fwd(Part.ShinL, -30), Fwd(Part.ThighR, -20)),
            new(-0.02f, 5, Bend(Part.Spine, 32), Arm(Part.UpperArmR, 50, 0), Arm(Part.UpperArmL, 50, 0), Fwd(Part.ThighL, 30), Fwd(Part.ShinL, -30), Fwd(Part.ThighR, -20)),
            Rest]),
        new("Attack two-handed sweep", "Attack2HL", 170, [
            Rest,
            new(0, -40, Twist(Part.Chest, -40), Arm(Part.UpperArmR, 70, 60), Arm(Part.UpperArmL, 60, 20)),
            new(0, 40, Bend(Part.Spine, 10), Twist(Part.Chest, 45), Arm(Part.UpperArmR, 60, -10), Arm(Part.UpperArmL, 70, -20), Fwd(Part.ThighL, 20), Fwd(Part.ThighR, -10)),
            new(0, 15, Twist(Part.Chest, 15), Arm(Part.UpperArmR, 50, 10), Arm(Part.UpperArmL, 50, 10)),
            Rest]),
        new("Punch", "AttackUnarmed", 130, [
            Rest,
            new(0, -15, Twist(Part.Chest, -20), Arm(Part.UpperArmR, 30, 10), Fwd(Part.ForearmR, 100)),
            new(0, 15, Bend(Part.Spine, 8), Twist(Part.Chest, 25), Arm(Part.UpperArmR, 90, 5), Fwd(Part.ForearmR, 0), Fwd(Part.ThighL, 15)),
            new(0, 0, Arm(Part.UpperArmR, 40, 10), Fwd(Part.ForearmR, 70)),
            Rest]),
        new("Kick", "Kick", 150, [
            Rest,
            new(0, 0, Bend(Part.Spine, -10), Fwd(Part.ThighR, 50), Fwd(Part.ShinR, -90), Out(Part.UpperArmL, 30), Out(Part.UpperArmR, 30)),
            new(0, 0, Bend(Part.Spine, -15), Fwd(Part.ThighR, 85), Fwd(Part.ShinR, -5), Out(Part.UpperArmL, 40), Out(Part.UpperArmR, 40)),
            new(0, 0, Fwd(Part.ThighR, 30), Fwd(Part.ShinR, -40)),
            Rest]),
        new("Ready one-handed", "Ready1H", 400, [
            new(-0.03f, 0, Bend(Part.Spine, 10), Fwd(Part.ThighL, 25), Fwd(Part.ShinL, -30), Fwd(Part.ThighR, -10), Fwd(Part.ShinR, -20), Arm(Part.UpperArmR, 40, 20), Fwd(Part.ForearmR, 50), Arm(Part.UpperArmL, 30, 25), Fwd(Part.ForearmL, 40)),
            new(-0.035f, 0, Bend(Part.Spine, 12), Fwd(Part.ThighL, 27), Fwd(Part.ShinL, -33), Fwd(Part.ThighR, -10), Fwd(Part.ShinR, -22), Arm(Part.UpperArmR, 42, 20), Fwd(Part.ForearmR, 52), Arm(Part.UpperArmL, 32, 25), Fwd(Part.ForearmL, 42)),
            new(-0.03f, 0, Bend(Part.Spine, 10), Fwd(Part.ThighL, 25), Fwd(Part.ShinL, -30), Fwd(Part.ThighR, -10), Fwd(Part.ShinR, -20), Arm(Part.UpperArmR, 40, 20), Fwd(Part.ForearmR, 50), Arm(Part.UpperArmL, 30, 25), Fwd(Part.ForearmL, 40))]),
        new("Ready two-handed", "Ready2H", 400, [
            new(-0.04f, -15, Bend(Part.Spine, 12), Twist(Part.Chest, 15), Fwd(Part.ThighL, 30), Fwd(Part.ShinL, -35), Fwd(Part.ThighR, -15), Fwd(Part.ShinR, -25), Arm(Part.UpperArmR, 50, 0), Arm(Part.UpperArmL, 50, 0), Fwd(Part.ForearmR, 40), Fwd(Part.ForearmL, 40)),
            new(-0.045f, -15, Bend(Part.Spine, 14), Twist(Part.Chest, 15), Fwd(Part.ThighL, 32), Fwd(Part.ShinL, -38), Fwd(Part.ThighR, -15), Fwd(Part.ShinR, -27), Arm(Part.UpperArmR, 52, 0), Arm(Part.UpperArmL, 52, 0), Fwd(Part.ForearmR, 42), Fwd(Part.ForearmL, 42)),
            new(-0.04f, -15, Bend(Part.Spine, 12), Twist(Part.Chest, 15), Fwd(Part.ThighL, 30), Fwd(Part.ShinL, -35), Fwd(Part.ThighR, -15), Fwd(Part.ShinR, -25), Arm(Part.UpperArmR, 50, 0), Arm(Part.UpperArmL, 50, 0), Fwd(Part.ForearmR, 40), Fwd(Part.ForearmL, 40))]),
        new("Cast at a target", "SpellCastDirected", 200, [
            Rest,
            new(0, 0, Bend(Part.Spine, -8), Arm(Part.UpperArmR, 40, 20), Fwd(Part.ForearmR, 80), Arm(Part.UpperArmL, 40, 20), Fwd(Part.ForearmL, 80)),
            new(0, 0, Bend(Part.Spine, 10), Arm(Part.UpperArmR, 90, 5), Fwd(Part.ForearmR, 5), Arm(Part.UpperArmL, 85, 10), Fwd(Part.ForearmL, 10)),
            new(0, 0, Bend(Part.Spine, 8), Arm(Part.UpperArmR, 85, 5), Arm(Part.UpperArmL, 80, 10)),
            Rest]),
        new("Cast all around", "SpellCastOmni", 220, [
            Rest,
            new(-0.02f, 0, Bend(Part.Spine, 15), Arm(Part.UpperArmL, 30, 10), Arm(Part.UpperArmR, 30, 10), Fwd(Part.ForearmL, 60), Fwd(Part.ForearmR, 60)),
            new(0.02f, 0, Bend(Part.Spine, -15), Bend(Part.Head, -20), Out(Part.UpperArmL, 140), Out(Part.UpperArmR, 140)),
            new(0.02f, 0, Bend(Part.Spine, -15), Bend(Part.Head, -20), Out(Part.UpperArmL, 145), Out(Part.UpperArmR, 145)),
            Rest]),
        new("Parry", "ParryUnarmed", 140, [
            Rest,
            new(-0.02f, -20, Bend(Part.Spine, -8), Twist(Part.Chest, -20), Arm(Part.UpperArmR, 70, 30), Fwd(Part.ForearmR, 80), Fwd(Part.ThighR, -15)),
            new(-0.02f, -15, Twist(Part.Chest, -15), Arm(Part.UpperArmR, 65, 30), Fwd(Part.ForearmR, 75)),
            Rest]),
        new("Shield block", "ShieldBlock", 140, [
            Rest,
            new(-0.03f, 15, Bend(Part.Spine, 10), Arm(Part.UpperArmL, 80, 20), Fwd(Part.ForearmL, 70), Fwd(Part.ThighL, 25), Fwd(Part.ShinL, -25)),
            new(-0.03f, 15, Bend(Part.Spine, 12), Arm(Part.UpperArmL, 80, 20), Fwd(Part.ForearmL, 72), Fwd(Part.ThighL, 25), Fwd(Part.ShinL, -25)),
            Rest]),
        new("Dodge", "Dodge", 150, [
            Rest,
            new(-0.04f, 0, (Part.Spine, 25, 0, 0), Out(Part.UpperArmR, 35), Out(Part.ThighL, 20), Fwd(Part.ShinL, -30)),
            new(-0.04f, 0, (Part.Spine, 22, 0, 0), Out(Part.UpperArmR, 30), Out(Part.ThighL, 18), Fwd(Part.ShinL, -25)),
            Rest]),
        new("Hit", "Wound", 120, [
            Rest,
            new(0, 0, Bend(Part.Spine, -18), Bend(Part.Head, -20), Fwd(Part.UpperArmL, -25), Fwd(Part.UpperArmR, -25), Fwd(Part.ThighR, -10)),
            new(0, 0, Bend(Part.Spine, -8), Bend(Part.Head, -8)),
            Rest]),
        new("Death", "Death", 260, [
            Rest,
            new(-0.05f, 0, Bend(Part.Spine, -20), Bend(Part.Head, -25), Out(Part.UpperArmL, 40), Out(Part.UpperArmR, 40), Fwd(Part.ThighL, 20), Fwd(Part.ShinL, -50), Fwd(Part.ThighR, 20), Fwd(Part.ShinR, -50)),
            new(-0.3f, 0, Bend(Part.Spine, -50), Bend(Part.Head, -30), Out(Part.UpperArmL, 70), Out(Part.UpperArmR, 70), Fwd(Part.ThighL, 60), Fwd(Part.ShinL, -100), Fwd(Part.ThighR, 50), Fwd(Part.ShinR, -90)),
            new(-0.45f, 0, Bend(Part.Spine, -80), Bend(Part.Head, -20), Out(Part.UpperArmL, 80), Out(Part.UpperArmR, 75), Fwd(Part.ThighL, 80), Fwd(Part.ShinL, -20), Fwd(Part.ThighR, 75), Fwd(Part.ShinR, -15))]),
        new("Roar", "BattleRoar", 220, [
            Rest,
            new(-0.02f, 0, Bend(Part.Spine, 20), Bend(Part.Head, 20), Arm(Part.UpperArmL, 10, 20), Arm(Part.UpperArmR, 10, 20)),
            new(0, 0, Bend(Part.Spine, -20), Bend(Part.Head, -35), Out(Part.UpperArmL, 70), Out(Part.UpperArmR, 70), Fwd(Part.ForearmL, 60), Fwd(Part.ForearmR, 60)),
            new(0, 0, Bend(Part.Spine, -22), Bend(Part.Head, -38), Out(Part.UpperArmL, 75), Out(Part.UpperArmR, 75), Fwd(Part.ForearmL, 65), Fwd(Part.ForearmR, 65)),
            Rest]),
        new("Laugh", "EmoteLaugh", 160, [
            Rest,
            new(0, 0, Bend(Part.Spine, -15), Bend(Part.Head, -20), Fwd(Part.UpperArmL, 15), Fwd(Part.ForearmL, 60)),
            new(0.01f, 0, Bend(Part.Spine, 10), Bend(Part.Head, 5), Fwd(Part.UpperArmL, 15), Fwd(Part.ForearmL, 70)),
            new(0, 0, Bend(Part.Spine, -15), Bend(Part.Head, -20), Fwd(Part.UpperArmL, 15), Fwd(Part.ForearmL, 60)),
            new(0.01f, 0, Bend(Part.Spine, 10), Bend(Part.Head, 5), Fwd(Part.UpperArmL, 15), Fwd(Part.ForearmL, 70)),
            Rest]),
        new("Cheer", "EmoteCheer", 200, [
            Rest,
            new(0.03f, 0, Bend(Part.Head, -15), Arm(Part.UpperArmL, 150, 30), Arm(Part.UpperArmR, 150, 30)),
            new(0.06f, 0, Bend(Part.Head, -20), Arm(Part.UpperArmL, 165, 25), Arm(Part.UpperArmR, 165, 25)),
            new(0.03f, 0, Bend(Part.Head, -15), Arm(Part.UpperArmL, 150, 30), Arm(Part.UpperArmR, 150, 30)),
            Rest]),
        new("Dance", "EmoteDance", 220, [
            new(0, -20, Twist(Part.Chest, 20), Out(Part.UpperArmL, 60), Fwd(Part.ForearmL, 80), Out(Part.UpperArmR, 30), Fwd(Part.ThighL, 30), Fwd(Part.ShinL, -50)),
            new(0.03f, 0, Out(Part.UpperArmL, 90), Out(Part.UpperArmR, 90)),
            new(0, 20, Twist(Part.Chest, -20), Out(Part.UpperArmR, 60), Fwd(Part.ForearmR, 80), Out(Part.UpperArmL, 30), Fwd(Part.ThighR, 30), Fwd(Part.ShinR, -50)),
            new(0.03f, 0, Out(Part.UpperArmL, 90), Out(Part.UpperArmR, 90)),
            new(0, -20, Twist(Part.Chest, 20), Out(Part.UpperArmL, 60), Fwd(Part.ForearmL, 80), Out(Part.UpperArmR, 30), Fwd(Part.ThighL, 30), Fwd(Part.ShinL, -50))]),
        new("Wave", "EmoteWave", 180, [
            Rest,
            new(0, 0, Arm(Part.UpperArmR, 30, 100), Fwd(Part.ForearmR, 60)),
            new(0, 0, Arm(Part.UpperArmR, 30, 100), Fwd(Part.ForearmR, 60), (Part.ForearmR, -25, -60, 0)),
            new(0, 0, Arm(Part.UpperArmR, 30, 100), Fwd(Part.ForearmR, 60)),
            new(0, 0, Arm(Part.UpperArmR, 30, 100), Fwd(Part.ForearmR, 60), (Part.ForearmR, -25, -60, 0)),
            Rest]),
        new("Bow", "EmoteBow", 300, [
            Rest,
            new(0, 0, Bend(Part.Spine, 45), Bend(Part.Head, 15), Fwd(Part.UpperArmL, 10), Fwd(Part.UpperArmR, 10)),
            new(0, 0, Bend(Part.Spine, 47), Bend(Part.Head, 18), Fwd(Part.UpperArmL, 10), Fwd(Part.UpperArmR, 10)),
            Rest]),
        new("Point", "EmotePoint", 220, [
            Rest,
            new(0, 0, Arm(Part.UpperArmR, 90, 10), Fwd(Part.ForearmR, 0), Bend(Part.Head, 5)),
            new(0, 0, Arm(Part.UpperArmR, 92, 10), Fwd(Part.ForearmR, 0), Bend(Part.Head, 5)),
            Rest]),
        new("Kneel", "Kneel", 300, [
            Rest,
            new(-0.15f, 0, Bend(Part.Spine, 10), Fwd(Part.ThighL, 80), Fwd(Part.ShinL, -80), Fwd(Part.ThighR, 0), Fwd(Part.ShinR, -90)),
            new(-0.2f, 0, Bend(Part.Spine, 15), Bend(Part.Head, 15), Fwd(Part.ThighL, 85), Fwd(Part.ShinL, -85), Fwd(Part.ThighR, -5), Fwd(Part.ShinR, -95))]),
        new("Sit down", "SitGround", 300, [
            Rest,
            new(-0.25f, 0, Bend(Part.Spine, 10), Fwd(Part.ThighL, 70), Fwd(Part.ShinL, -100), Fwd(Part.ThighR, 70), Fwd(Part.ShinR, -100)),
            new(-0.38f, 0, Bend(Part.Spine, -5), Fwd(Part.ThighL, 85), Fwd(Part.ShinL, -20), Fwd(Part.ThighR, 85), Fwd(Part.ShinR, -25), Fwd(Part.UpperArmL, -30), Fwd(Part.UpperArmR, -30))]),
        new("Sheath weapon", "Sheath", 200, [
            Rest,
            new(0, 0, Twist(Part.Chest, 15), Arm(Part.UpperArmR, 150, 40), Fwd(Part.ForearmR, 90)),
            new(0, 0, Twist(Part.Chest, 10), Arm(Part.UpperArmR, 165, 30), Fwd(Part.ForearmR, 120)),
            Rest]),
        new("Swim", "Swim", 300, [
            new(0, 0, Bend(Part.Spine, 70), Out(Part.UpperArmL, 60), Out(Part.UpperArmR, 60), Fwd(Part.ThighL, -10), Fwd(Part.ThighR, 15)),
            new(0, 0, Bend(Part.Spine, 70), Arm(Part.UpperArmL, 150, 30), Arm(Part.UpperArmR, 150, 30), Fwd(Part.ThighL, 15), Fwd(Part.ThighR, -10)),
            new(0, 0, Bend(Part.Spine, 70), Out(Part.UpperArmL, 60), Out(Part.UpperArmR, 60), Fwd(Part.ThighL, -10), Fwd(Part.ThighR, 15))])
    ];

    public static IReadOnlyList<string> Names => Recipes.Select(recipe => recipe.Name).ToList();

    /// <summary>The animation role (from the Animation tab's list) each premade animation fits.</summary>
    public static string RoleFor(string name) => Recipes.FirstOrDefault(recipe => recipe.Name == name)?.Role ?? "";

    /// <summary>Builds every premade animation for this rig.</summary>
    public static Dictionary<string, CustomClip> Build(Rig rig, string modelPath)
    {
        var clips = new Dictionary<string, CustomClip>();
        foreach (var recipe in Recipes)
        {
            var clip = new CustomClip { Model = Path.GetFullPath(modelPath), MillisecondsPerFrame = recipe.Milliseconds };
            foreach (var pose in recipe.Poses)
            {
                var frame = new AnimFrame { LiftZ = pose.Lift * rig.Height, TurnDegrees = pose.Turn };
                foreach (var group in pose.Parts.GroupBy(item => item.Part))
                {
                    if (!rig.Bones.TryGetValue(group.Key, out var bone))
                        continue;
                    frame.Bones.Add(new BoneAdjustment
                    {
                        Index = bone,
                        RotationX = group.Sum(item => item.X),
                        RotationY = group.Sum(item => item.Y),
                        RotationZ = group.Sum(item => item.Z)
                    });
                }
                clip.Frames.Add(frame);
            }
            clips[recipe.Name] = clip;
        }
        return clips;
    }

    public static string RelativePathFor(string modelPath, string name) =>
        $"{Folder}/{Path.GetFileNameWithoutExtension(modelPath)}/{string.Concat(name.Select(c => char.IsLetterOrDigit(c) ? c : '-'))}.json";
}
