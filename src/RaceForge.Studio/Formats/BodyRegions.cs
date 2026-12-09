using System.Numerics;

namespace RaceForge.Studio.Formats;

/// <summary>A body region the swap presets pick: by bones (an arm is the shoulder and everything under it) or by geoset (hair, beard).</summary>
public enum BodyRegion
{
    FullHead,
    Head,
    ArmL,
    ArmR,
    LegL,
    LegR,
    Torso,
    HandL,
    HandR,
    FootL,
    FootR,
    Hair,
    Beard
}

/// <summary>
/// Finds a body region on any rigged model. Key bones name the head, shoulders and fingers; legs and feet, which have
/// no key bone, are the two chains that hang to the floor on either side, found by where their joints are. A triangle
/// belongs to a region when two of its corners are carried mostly by the region's bones. Hair and beard are their
/// customization geosets (0xx, and 1xx to 3xx), every choice of them, so the character-creation choices move too.
/// </summary>
public static class BodyRegions
{
    public static IReadOnlyList<(BodyRegion Region, string Label)> All { get; } =
    [
        (BodyRegion.FullHead, "Full head"), (BodyRegion.Head, "Head"), (BodyRegion.Hair, "Hair"), (BodyRegion.Beard, "Beard"),
        (BodyRegion.Torso, "Torso"), (BodyRegion.ArmL, "L arm"), (BodyRegion.ArmR, "R arm"), (BodyRegion.HandL, "L hand"),
        (BodyRegion.HandR, "R hand"), (BodyRegion.LegL, "L leg"), (BodyRegion.LegR, "R leg"), (BodyRegion.FootL, "L foot"),
        (BodyRegion.FootR, "R foot")
    ];

    public static string Label(BodyRegion region) => All.First(item => item.Region == region).Label;

    /// <summary>True for regions whose edge cuts through skin, so the new part is welded to the hole it fills.</summary>
    public static bool CutsSkin(BodyRegion region) => region is not (BodyRegion.Hair or BodyRegion.Beard);

    /// <summary>The bones of a region; empty when this skeleton lacks the bones that mark it.</summary>
    public static HashSet<int> Bones(IReadOnlyList<ModelBone> bones, BodyRegion region, float floor, float height)
    {
        var parts = Parts(bones, floor, height);
        return region switch
        {
            BodyRegion.FullHead or BodyRegion.Head => parts.Head,
            BodyRegion.ArmL => parts.ArmL,
            BodyRegion.ArmR => parts.ArmR,
            BodyRegion.HandL => parts.HandL,
            BodyRegion.HandR => parts.HandR,
            BodyRegion.LegL => parts.LegL,
            BodyRegion.LegR => parts.LegR,
            BodyRegion.FootL => parts.FootL,
            BodyRegion.FootR => parts.FootR,
            BodyRegion.Torso => Enumerable.Range(0, bones.Count)
                .Where(b => !parts.Head.Contains(b) && !parts.ArmL.Contains(b) && !parts.ArmR.Contains(b) && !parts.LegL.Contains(b) && !parts.LegR.Contains(b))
                .ToHashSet(),
            _ => []
        };
    }

    /// <summary>
    /// The triangles of <paramref name="mesh"/> in a region, as their first index in mesh.Indices. Every geoset counts
    /// (all customization choices), except Head, which leaves out hair, beard and ears so the body's own stay.
    /// </summary>
    public static HashSet<int> Triangles(ModelMesh mesh, BodyRegion region)
    {
        var result = new HashSet<int>();
        var floor = mesh.BoundsMin.Z;
        var height = Math.Max(1e-4f, mesh.BoundsMax.Z - mesh.BoundsMin.Z);
        if (region is BodyRegion.Hair or BodyRegion.Beard)
        {
            foreach (var submesh in mesh.Submeshes)
            {
                var group = submesh.Id / 100;
                var take = region == BodyRegion.Hair ? group == 0 && submesh.Id != 0 : group is 1 or 2 or 3;
                if (take)
                    AddSubmesh(mesh, submesh, result);
            }
            return result;
        }
        var bones = Bones(mesh.Bones, region, floor, height);
        if (bones.Count == 0)
            return result;
        var dominant = Dominant(mesh);
        foreach (var submesh in mesh.Submeshes)
        {
            if (region == BodyRegion.Head && IsHeadChoice(submesh.Id))
                continue;
            var end = Math.Min(mesh.Indices.Length, submesh.IndexStart + submesh.IndexCount);
            for (var i = submesh.IndexStart; i + 2 < end; i += 3)
            {
                var inside = 0;
                for (var k = 0; k < 3; k++)
                {
                    var v = (int)mesh.Indices[i + k];
                    if (v < dominant.Length && bones.Contains(dominant[v]))
                        inside++;
                }
                if (inside >= 2)
                    result.Add(i);
            }
        }
        if (region == BodyRegion.FullHead)
        {
            result.UnionWith(Triangles(mesh, BodyRegion.Hair));
            result.UnionWith(Triangles(mesh, BodyRegion.Beard));
        }
        return result;
    }

    /// <summary>
    /// The joint a region hangs from, where a swapped-in part is anchored: the head for head, hair and beard, the
    /// shoulder for an arm, the hand, the hip for a leg, the ankle for a foot, the waist (else the root) for the torso.
    /// </summary>
    public static int? Root(IReadOnlyList<ModelBone> bones, BodyRegion region, float floor, float height)
    {
        if (region is BodyRegion.Torso)
            return (bones.FirstOrDefault(bone => bone.KeyBoneId == 5) ?? bones.FirstOrDefault(bone => bone.KeyBoneId == 4) ?? bones.FirstOrDefault(bone => bone.ParentIndex < 0))?.Index;
        var set = Bones(bones, region is BodyRegion.Hair or BodyRegion.Beard ? BodyRegion.Head : region, floor, height);
        // The one bone of the set whose parent is outside it.
        return set.Count == 0 ? null : set.Where(b => !set.Contains(bones[b].ParentIndex)).Cast<int?>().FirstOrDefault();
    }

    /// <summary>The region measured to size a swapped part: the head for anything on it (hair styles vary too much).</summary>
    public static BodyRegion Measure(BodyRegion region) => region is BodyRegion.Hair or BodyRegion.Beard or BodyRegion.FullHead ? BodyRegion.Head : region;

    /// <summary>The median distance of the triangles' corners from <paramref name="anchor"/>, or null when there are too few.</summary>
    public static float? Spread(ModelMesh mesh, IEnumerable<int> triangles, Vector3 anchor)
    {
        var distances = new List<float>();
        foreach (var t in triangles)
        {
            for (var k = 0; k < 3 && t + k < mesh.Indices.Length; k++)
            {
                var v = (int)mesh.Indices[t + k];
                if (v * 3 + 2 < mesh.Positions.Length)
                    distances.Add(Vector3.Distance(new Vector3(mesh.Positions[v * 3], mesh.Positions[v * 3 + 1], mesh.Positions[v * 3 + 2]), anchor));
            }
        }
        if (distances.Count < 12)
            return null;
        distances.Sort();
        return distances[distances.Count / 2];
    }

    /// <summary>Hair (0xx but 0), facial hair (1xx to 3xx) and ears (7xx): the head's customization choices, which sit on top of the skin.</summary>
    public static bool IsHeadChoice(ushort geoset)
    {
        var group = geoset / 100;
        return (group == 0 && geoset != 0) || group is 1 or 2 or 3 or 7;
    }

    /// <summary>The geoset id of the submesh holding a triangle, by its first index.</summary>
    public static ModelSubmesh? SubmeshOf(ModelMesh mesh, int triangle) =>
        mesh.Submeshes.FirstOrDefault(part => triangle >= part.IndexStart && triangle < part.IndexStart + part.IndexCount);

    /// <summary>
    /// Snaps the open edge of a placed part onto the edge of the hole it fills, and gives those corners the body's own
    /// skinning there, so the seam closes and stays closed when the body moves. Only corners within
    /// <paramref name="reach"/> of the hole's edge move. Returns how many corners were snapped.
    /// </summary>
    public static int Weld(ExportPart part, ModelMesh body, IReadOnlySet<TriangleKey> erased, float reach)
    {
        // Corners at the same spot (split for texture seams) count as one, so only the real open edge is found.
        var cell = Math.Max(reach * 0.02f, 1e-5f);
        (int, int, int) Key(Vector3 p) => ((int)MathF.Round(p.X / cell), (int)MathF.Round(p.Y / cell), (int)MathF.Round(p.Z / cell));
        static Vector3 At(float[] positions, int v) => new(positions[v * 3], positions[v * 3 + 1], positions[v * 3 + 2]);

        // The hole's edge: edges shared by an erased skin triangle and a kept one.
        var kept = new HashSet<((int, int, int), (int, int, int))>();
        var removed = new HashSet<((int, int, int), (int, int, int))>();
        var bodyAt = new Dictionary<(int, int, int), int>();
        foreach (var submesh in body.Submeshes.Where(part => part.Id == 0))
        {
            var end = Math.Min(body.Indices.Length, submesh.IndexStart + submesh.IndexCount);
            for (var i = submesh.IndexStart; i + 2 < end; i += 3)
            {
                uint a = body.Indices[i], b = body.Indices[i + 1], c = body.Indices[i + 2];
                var target = erased.Contains(TriangleKey.From(a, b, c)) ? removed : kept;
                var keys = new[] { a, b, c }.Select(v =>
                {
                    var key = Key(At(body.Positions, (int)v));
                    bodyAt.TryAdd(key, (int)v);
                    return key;
                }).ToArray();
                for (var k = 0; k < 3; k++)
                    target.Add(Edge(keys[k], keys[(k + 1) % 3]));
            }
        }
        var rim = new List<int>();
        foreach (var edge in removed.Where(kept.Contains))
        {
            rim.Add(bodyAt[edge.Item1]);
            rim.Add(bodyAt[edge.Item2]);
        }
        rim = rim.Distinct().ToList();
        if (rim.Count == 0)
            return 0;

        // The part's open edge: edges only one of its triangles uses.
        var uses = new Dictionary<((int, int, int), (int, int, int)), int>();
        var partKeys = new (int, int, int)[part.Positions.Length / 3];
        for (var v = 0; v < partKeys.Length; v++)
            partKeys[v] = Key(At(part.Positions, v));
        for (var i = 0; i + 2 < part.Indices.Length; i += 3)
        {
            for (var k = 0; k < 3; k++)
            {
                var edge = Edge(partKeys[part.Indices[i + k]], partKeys[part.Indices[i + (k + 1) % 3]]);
                uses[edge] = uses.GetValueOrDefault(edge) + 1;
            }
        }
        var open = uses.Where(pair => pair.Value == 1).SelectMany(pair => new[] { pair.Key.Item1, pair.Key.Item2 }).ToHashSet();
        var snapped = 0;
        for (var v = 0; v < partKeys.Length; v++)
        {
            if (!open.Contains(partKeys[v]))
                continue;
            var p = At(part.Positions, v);
            var best = -1;
            var bestDistance = reach;
            foreach (var r in rim)
            {
                var distance = Vector3.Distance(p, At(body.Positions, r));
                if (distance < bestDistance)
                {
                    best = r;
                    bestDistance = distance;
                }
            }
            if (best < 0)
                continue;
            var q = At(body.Positions, best);
            part.Positions[v * 3] = q.X;
            part.Positions[v * 3 + 1] = q.Y;
            part.Positions[v * 3 + 2] = q.Z;
            if (part.Skinning is { } skinning && body.BoneWeights.Length >= best * 4 + 4 && body.BoneIndices.Length >= best * 4 + 4)
            {
                Array.Copy(body.BoneWeights, best * 4, skinning, v * 8, 4);
                Array.Copy(body.BoneIndices, best * 4, skinning, v * 8 + 4, 4);
            }
            snapped++;
        }
        return snapped;
    }

    private static ((int, int, int), (int, int, int)) Edge((int, int, int) a, (int, int, int) b) =>
        a.CompareTo(b) <= 0 ? (a, b) : (b, a);

    private static void AddSubmesh(ModelMesh mesh, ModelSubmesh submesh, HashSet<int> result)
    {
        var end = Math.Min(mesh.Indices.Length, submesh.IndexStart + submesh.IndexCount);
        for (var i = submesh.IndexStart; i + 2 < end; i += 3)
            result.Add(i);
    }

    /// <summary>For each vertex, the bone that carries most of it.</summary>
    private static int[] Dominant(ModelMesh mesh)
    {
        var count = Math.Min(mesh.Positions.Length / 3, Math.Min(mesh.BoneWeights.Length, mesh.BoneIndices.Length) / 4);
        var result = new int[count];
        for (var v = 0; v < count; v++)
        {
            var best = 0;
            for (var k = 1; k < 4; k++)
            {
                if (mesh.BoneWeights[v * 4 + k] > mesh.BoneWeights[v * 4 + best])
                    best = k;
            }
            result[v] = mesh.BoneIndices[v * 4 + best];
        }
        return result;
    }

    private sealed record Found(HashSet<int> Head, HashSet<int> ArmL, HashSet<int> ArmR, HashSet<int> HandL, HashSet<int> HandR,
        HashSet<int> LegL, HashSet<int> LegR, HashSet<int> FootL, HashSet<int> FootR);

    private static Found Parts(IReadOnlyList<ModelBone> bones, float floor, float height)
    {
        int? Key(int id) => bones.FirstOrDefault(bone => bone.KeyBoneId == id)?.Index;
        var head = Key(6) is int h ? Subtree(bones, h) : [];
        var armL = Arm(bones, Key(2), Key(0));
        var armR = Arm(bones, Key(3), Key(1));
        var handL = Hand(bones, [13, 14, 15, 16, 17]);
        var handR = Hand(bones, [8, 9, 10, 11, 12]);

        // Which way is the body's left: the left shoulder's side, else +Y (M2 models face +X with +Y on their left).
        var center = bones.Count == 0 ? 0f : bones.Average(bone => bone.Pivot.Y);
        var shoulderL = Key(2) ?? Key(0);
        var leftSign = shoulderL is int s && MathF.Abs(bones[s].Pivot.Y - center) > 1e-4f ? MathF.Sign(bones[s].Pivot.Y - center) : 1f;

        var upper = new HashSet<int>(head);
        upper.UnionWith(armL);
        upper.UnionWith(armR);
        var lowest = LowestBelow(bones);
        var side = height * 0.02f;
        int? Thigh(float sign)
        {
            int? best = null;
            for (var b = 0; b < bones.Count; b++)
            {
                if (upper.Contains(b))
                    continue;
                var pivot = bones[b].Pivot;
                if (pivot.Z < floor + height * 0.25f || lowest[b] > floor + height * 0.2f)
                    continue;
                if ((pivot.Y - center) * sign < side)
                    continue;
                // The whole chain stays on that side (a tail or a robe flap in the middle does not).
                if (Subtree(bones, b).Any(d => (bones[d].Pivot.Y - center) * sign < -side * 0.5f))
                    continue;
                if (best is null || pivot.Z > bones[best.Value].Pivot.Z)
                    best = b;
            }
            return best;
        }
        // The foot hangs from the ankle: down the leg's main chain (always the child reaching lowest), the first joint
        // in the bottom fifth of the body, else the third joint (hip, knee, ankle) for hooves and digitigrade legs.
        HashSet<int> Foot(int? thigh)
        {
            if (thigh is not int start)
                return [];
            var chain = new List<int> { start };
            for (var steps = 0; steps < 64; steps++)
            {
                var last = chain[^1];
                var next = bones.Where(bone => bone.ParentIndex == last).OrderBy(bone => lowest[bone.Index]).FirstOrDefault();
                if (next is null)
                    break;
                chain.Add(next.Index);
            }
            var ankle = chain.Skip(1).Cast<int?>().FirstOrDefault(b => bones[b!.Value].Pivot.Z <= floor + height * 0.2f)
                ?? (chain.Count > 2 ? chain[2] : null);
            return ankle is int a ? Subtree(bones, a) : [];
        }
        var thighL = Thigh(leftSign);
        var thighR = Thigh(-leftSign);
        var legL = thighL is int tl ? Subtree(bones, tl) : [];
        var legR = thighR is int tr ? Subtree(bones, tr) : [];
        return new Found(head, armL, armR, handL, handR, legL, legR, Foot(thighL), Foot(thighR));
    }

    /// <summary>The arm is the shoulder key bone and all under it; when both shoulder and arm key bones exist, the higher of the two.</summary>
    private static HashSet<int> Arm(IReadOnlyList<ModelBone> bones, int? shoulder, int? arm)
    {
        if (shoulder is int s && arm is int a)
            return IsAncestor(bones, a, s) ? Subtree(bones, a) : Subtree(bones, s);
        return (shoulder ?? arm) is int root ? Subtree(bones, root) : [];
    }

    /// <summary>The hand is the bone all the fingers of that side hang from, and everything under it.</summary>
    private static HashSet<int> Hand(IReadOnlyList<ModelBone> bones, int[] fingerKeys)
    {
        var fingers = bones.Where(bone => fingerKeys.Contains(bone.KeyBoneId)).Select(bone => bone.Index).ToList();
        if (fingers.Count == 0)
            return [];
        var common = Ancestors(bones, fingers[0]).ToList();
        foreach (var finger in fingers.Skip(1))
        {
            var chain = Ancestors(bones, finger).ToHashSet();
            common = common.Where(chain.Contains).ToList();
        }
        // One finger alone (a mitten): its parent is the hand.
        var hand = fingers.Count == 1 ? bones[fingers[0]].ParentIndex : common.FirstOrDefault(-1);
        return hand >= 0 ? Subtree(bones, hand) : [];
    }

    /// <summary>A bone then its parent, grandparent... up to the root.</summary>
    private static IEnumerable<int> Ancestors(IReadOnlyList<ModelBone> bones, int bone)
    {
        var steps = 0;
        for (var current = bone; current >= 0 && current < bones.Count && steps++ < 512; current = bones[current].ParentIndex)
            yield return current;
    }

    private static bool IsAncestor(IReadOnlyList<ModelBone> bones, int ancestor, int bone) =>
        Ancestors(bones, bone).Skip(1).Contains(ancestor);

    public static HashSet<int> Subtree(IReadOnlyList<ModelBone> bones, int root)
    {
        var result = new HashSet<int> { root };
        var grew = true;
        while (grew)
        {
            grew = false;
            foreach (var bone in bones)
            {
                if (bone.ParentIndex >= 0 && result.Contains(bone.ParentIndex) && result.Add(bone.Index))
                    grew = true;
            }
        }
        return result;
    }

    /// <summary>For each bone, the lowest joint height at or under it.</summary>
    private static float[] LowestBelow(IReadOnlyList<ModelBone> bones)
    {
        var lowest = bones.Select(bone => bone.Pivot.Z).ToArray();
        // Children usually come after parents, so this settles in one or two passes.
        for (var changed = true; changed;)
        {
            changed = false;
            for (var b = bones.Count - 1; b >= 0; b--)
            {
                var parent = bones[b].ParentIndex;
                if (parent >= 0 && parent < bones.Count && lowest[b] < lowest[parent])
                {
                    lowest[parent] = lowest[b];
                    changed = true;
                }
            }
        }
        return lowest;
    }
}
