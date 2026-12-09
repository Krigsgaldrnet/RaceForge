using System.Numerics;

namespace RaceForge.Studio.Formats;

/// <summary>One part taken from a model: its own triangles, its skinning on that model's bones, and its texture.</summary>
public sealed class TakenPart
{
    public required string Source { get; init; }
    public required ushort GeosetId { get; init; }
    public required float[] Positions { get; init; }
    public required float[] Normals { get; init; }
    public required float[] Uvs { get; init; }
    /// <summary>Triangles over this part's own vertices (0 based).</summary>
    public required uint[] Indices { get; init; }
    /// <summary>Per vertex, four weights then four bone indices into the donor's bones, as an M2 vertex keeps them.</summary>
    public required byte[] Skinning { get; init; }
    public DecodedTexture? Texture { get; init; }
    public int VertexCount => Positions.Length / 3;
    public string Label => $"{Source} part {GeosetId} ({Indices.Length / 3} triangles)";
}

/// <summary>Donor bone to body bone (Map), and the donor bone whose joint stands for that body joint (Ref).</summary>
public sealed record BoneMatch(int[] Map, int[] Ref);

/// <summary>
/// A part moved as one piece: the donor's anchor joint (its head, shoulder or hip) goes onto the body's, scaled by
/// Scale, so its shape stays exactly as it was. Map sends each donor bone to the body bone that carries it.
/// </summary>
public sealed record RigidPlacement(Vector3 DonorAnchor, Vector3 BodyAnchor, float Scale, int[] Map);

/// <summary>A texture taken from a model, to wear on another body and paint over.</summary>
public sealed record TakenTexture(string Label, DecodedTexture Image);

/// <summary>What Take collected from one donor model: the parts, the donor's skeleton and every texture it showed.</summary>
public sealed class TakenParts
{
    public required string Source { get; init; }
    public required IReadOnlyList<ModelBone> Bones { get; init; }
    /// <summary>The donor's whole mesh in its bind pose, to measure how big each body region is.</summary>
    public required float[] Positions { get; init; }
    public required byte[] BoneWeights { get; init; }
    public required byte[] BoneIndices { get; init; }
    public required IReadOnlyList<TakenPart> Parts { get; init; }
    public IReadOnlyList<TakenTexture> Textures { get; init; } = [];
}

/// <summary>
/// Moves parts of one model onto another (a night elf's hair on a gnome, a troll's tusks on a dwarf). The donor's bones
/// are matched to the body's: key bones by their game id (head, jaw, arms, hands...), and other bones (hair, beard,
/// fingers) to the closest bone under the body bone their parent matched, else to that bone itself. Each vertex keeps
/// its own weights on the matched bones, so a taken arm bends with the body's elbow and taken hair follows its head.
/// The part is placed and sized for the body: each region (the head, an arm) is scaled by how big the body's own
/// region is compared with the donor's.
/// </summary>
public static class PartGraft
{
    /// <summary>The submeshes <paramref name="submeshIndices"/> of <paramref name="mesh"/>, each as its own part.</summary>
    public static TakenParts Take(
        ModelMesh mesh,
        IEnumerable<int> submeshIndices,
        Func<ModelSubmesh, DecodedTexture?> textureOf,
        IReadOnlyList<TakenTexture>? textures = null,
        IReadOnlySet<int>? triangles = null)
    {
        var source = Path.GetFileName(mesh.SourcePath);
        var parts = new List<TakenPart>();
        foreach (var index in submeshIndices)
        {
            if (mesh.Submeshes.FirstOrDefault(part => part.Index == index) is not { } submesh || submesh.IndexCount < 3)
                continue;
            var local = new Dictionary<uint, uint>();
            var order = new List<uint>();
            var kept = new List<uint>();
            // Only the chosen triangles, by their first index in mesh.Indices, when a selection is given.
            for (var i = 0; i + 2 < submesh.IndexCount; i += 3)
            {
                if (triangles is not null && !triangles.Contains(submesh.IndexStart + i))
                    continue;
                for (var k = 0; k < 3; k++)
                {
                    var global = mesh.Indices[submesh.IndexStart + i + k];
                    if (!local.TryGetValue(global, out var at))
                    {
                        at = (uint)order.Count;
                        local[global] = at;
                        order.Add(global);
                    }
                    kept.Add(at);
                }
            }
            if (kept.Count == 0)
                continue;
            var indices = kept.ToArray();
            var count = order.Count;
            var positions = new float[count * 3];
            var normals = new float[count * 3];
            var uvs = new float[count * 2];
            var skinning = new byte[count * 8];
            for (var v = 0; v < count; v++)
            {
                var g = (int)order[v];
                Array.Copy(mesh.Positions, g * 3, positions, v * 3, 3);
                if (mesh.Normals.Length >= g * 3 + 3)
                    Array.Copy(mesh.Normals, g * 3, normals, v * 3, 3);
                if (mesh.Uvs.Length >= g * 2 + 2)
                    Array.Copy(mesh.Uvs, g * 2, uvs, v * 2, 2);
                if (mesh.BoneWeights.Length >= g * 4 + 4 && mesh.BoneIndices.Length >= g * 4 + 4)
                {
                    Array.Copy(mesh.BoneWeights, g * 4, skinning, v * 8, 4);
                    Array.Copy(mesh.BoneIndices, g * 4, skinning, v * 8 + 4, 4);
                }
                else
                    skinning[v * 8] = 255;
            }
            parts.Add(new TakenPart
            {
                Source = source,
                GeosetId = submesh.Id,
                Positions = positions,
                Normals = normals,
                Uvs = uvs,
                Indices = indices,
                Skinning = skinning,
                Texture = textureOf(submesh)
            });
        }
        return new TakenParts
        {
            Source = source,
            Bones = mesh.Bones,
            Positions = mesh.Positions,
            BoneWeights = mesh.BoneWeights,
            BoneIndices = mesh.BoneIndices,
            Parts = parts,
            Textures = textures ?? []
        };
    }

    /// <summary>
    /// For each donor bone, the body bone it follows (Map) and the donor bone whose joint stands for that body joint
    /// (Ref): the bone itself when it was matched, else the ancestor that was, so hair keeps its place on the head.
    /// </summary>
    public static BoneMatch MapBones(IReadOnlyList<ModelBone> donor, IReadOnlyList<ModelBone> body)
    {
        var map = new int[donor.Count];
        var refs = new int[donor.Count];
        for (var b = 0; b < refs.Length; b++)
            refs[b] = b;
        if (donor.Count == 0 || body.Count == 0)
            return new BoneMatch(map, refs);
        var byKey = new Dictionary<int, int>();
        foreach (var bone in body)
        {
            if (bone.KeyBoneId >= 0)
                byKey.TryAdd(bone.KeyBoneId, bone.Index);
        }
        var root = body.FirstOrDefault(bone => bone.ParentIndex < 0)?.Index ?? 0;
        var height = Height(body);
        Array.Fill(map, -1);
        int Resolve(int b, int depth)
        {
            if (map[b] >= 0)
                return map[b];
            var bone = donor[b];
            if (bone.KeyBoneId >= 0 && byKey.TryGetValue(bone.KeyBoneId, out var keyed))
                return map[b] = keyed;
            if (bone.ParentIndex < 0 || bone.ParentIndex >= donor.Count || depth > 256)
                return map[b] = root;
            var parent = bone.ParentIndex;
            var anchor = Resolve(parent, depth + 1);
            // A bone the body also has under that anchor (a finger, a jaw part) is used when it sits about where the
            // donor's would land; otherwise the part rides on the anchor itself.
            var expected = body[anchor].Pivot + (bone.Pivot - donor[parent].Pivot);
            var best = anchor;
            var bestDistance = height * 0.04f;
            foreach (var candidate in Descendants(body, anchor))
            {
                var distance = Vector3.Distance(body[candidate].Pivot, expected);
                if (distance < bestDistance)
                {
                    best = candidate;
                    bestDistance = distance;
                }
            }
            if (best == anchor)
                refs[b] = refs[parent];
            return map[b] = best;
        }
        for (var b = 0; b < donor.Count; b++)
            Resolve(b, 0);
        return new BoneMatch(map, refs);
    }

    /// <summary>
    /// For each donor bone, how much to scale its vertices so its region fits the body: the body region's size over the
    /// donor's, measured around the key bone that owns the region (the head for hair, a hand for fingers). Regions too
    /// small to measure use the ratio of the two skeletons' heights.
    /// </summary>
    public static float[] RegionScales(TakenParts donor, ModelMesh body, BoneMatch match)
    {
        var map = match.Map;
        var scales = new float[donor.Bones.Count];
        var overall = Height(donor.Bones) > 1e-4f ? Height(body.Bones) / Height(donor.Bones) : 1f;
        if (!float.IsFinite(overall) || overall <= 0)
            overall = 1f;
        var donorRegion = Regions(donor.Bones);
        var bodyRegion = Regions(body.Bones);
        var donorSize = RegionSizes(donor.Bones, donorRegion, donor.Positions, donor.BoneWeights, donor.BoneIndices);
        var bodySize = RegionSizes(body.Bones, bodyRegion, body.Positions, body.BoneWeights, body.BoneIndices);
        for (var b = 0; b < scales.Length; b++)
        {
            var region = donorRegion[b];
            var target = map.Length > region ? bodyRegion[Math.Clamp(map[region], 0, body.Bones.Count - 1)] : -1;
            var scale = overall;
            if (region >= 0 && target >= 0 && donorSize.TryGetValue(region, out var d) && bodySize.TryGetValue(target, out var t) && d > 1e-5f)
                scale = t / d;
            scales[b] = float.IsFinite(scale) ? Math.Clamp(scale, 0.25f, 4f) : overall;
        }
        return scales;
    }

    /// <summary>
    /// The part placed on the body: every vertex moves with its bones from the donor's joints to the matching joints of
    /// the body, scaled per region, then by <paramref name="scale"/> and moved by <paramref name="offset"/>. Its weights
    /// point at the body's bones, merged when two donor bones follow the same body bone.
    /// </summary>
    /// <param name="keepGeoset">Keep the part's geoset id, so a hair style or beard stays a character-creation choice; otherwise it always shows.</param>
    public static ExportPart Fit(TakenPart part, TakenParts donor, ModelMesh body, BoneMatch match, float[] scales, float scale, Vector3 offset, string textureName, bool keepGeoset = false)
    {
        var map = match.Map;
        var count = part.VertexCount;
        var positions = new float[count * 3];
        var skinning = new byte[count * 8];
        var center = Vector3.Zero;
        var placed = new Vector3[count];
        for (var v = 0; v < count; v++)
        {
            var p = new Vector3(part.Positions[v * 3], part.Positions[v * 3 + 1], part.Positions[v * 3 + 2]);
            var sum = Vector3.Zero;
            var total = 0f;
            var merged = new Dictionary<int, int>();
            for (var k = 0; k < 4; k++)
            {
                int weight = part.Skinning[v * 8 + k];
                if (weight == 0)
                    continue;
                int b = part.Skinning[v * 8 + 4 + k];
                if (b >= donor.Bones.Count || b >= map.Length)
                    continue;
                var target = Math.Clamp(map[b], 0, body.Bones.Count - 1);
                var joint = donor.Bones[Math.Clamp(match.Ref[b], 0, donor.Bones.Count - 1)].Pivot;
                var moved = body.Bones[target].Pivot + (p - joint) * scales[b];
                sum += moved * weight;
                total += weight;
                merged[target] = merged.GetValueOrDefault(target) + weight;
            }
            placed[v] = total > 0 ? sum / total : p;
            center += placed[v];
            WriteWeights(skinning, v, merged, body.Bones.Count);
        }
        center /= Math.Max(1, count);
        // The user's size works around the part's own middle, so it grows in place.
        for (var v = 0; v < count; v++)
        {
            var q = center + (placed[v] - center) * scale + offset;
            positions[v * 3] = q.X;
            positions[v * 3 + 1] = q.Y;
            positions[v * 3 + 2] = q.Z;
        }
        return new ExportPart
        {
            Positions = positions,
            Normals = (float[])part.Normals.Clone(),
            Uvs = (float[])part.Uvs.Clone(),
            Indices = (uint[])part.Indices.Clone(),
            Skinning = skinning,
            Texture = textureName,
            GeosetId = keepGeoset ? part.GeosetId : (ushort)0
        };
    }

    /// <summary>
    /// For a rigidly placed part: each donor bone follows the body bone with the same key bone id, else the body bone
    /// (among <paramref name="allowed"/>) nearest to where that donor joint lands. Works across skeletons of different
    /// make, such as a retail head on a 3.3.5 body.
    /// </summary>
    public static int[] MapNearest(IReadOnlyList<ModelBone> donor, IReadOnlyList<ModelBone> body, Vector3 donorAnchor, Vector3 bodyAnchor, float scale, IReadOnlySet<int> allowed)
    {
        var map = new int[donor.Count];
        var byKey = new Dictionary<int, int>();
        foreach (var bone in body)
        {
            if (bone.KeyBoneId >= 0)
                byKey.TryAdd(bone.KeyBoneId, bone.Index);
        }
        var pool = allowed.Count > 0 ? allowed.Where(b => b >= 0 && b < body.Count).ToList() : Enumerable.Range(0, body.Count).ToList();
        for (var b = 0; b < donor.Count; b++)
        {
            if (donor[b].KeyBoneId >= 0 && byKey.TryGetValue(donor[b].KeyBoneId, out var keyed) && (allowed.Count == 0 || allowed.Contains(keyed)))
            {
                map[b] = keyed;
                continue;
            }
            var landed = bodyAnchor + (donor[b].Pivot - donorAnchor) * scale;
            map[b] = pool.Count == 0 ? 0 : pool.MinBy(candidate => Vector3.DistanceSquared(body[candidate].Pivot, landed));
        }
        return map;
    }

    /// <summary>The part moved as one piece (see <see cref="RigidPlacement"/>), then sized by <paramref name="scale"/> around its middle and moved by <paramref name="offset"/>.</summary>
    public static ExportPart FitRigid(TakenPart part, RigidPlacement place, int bodyBones, float scale, Vector3 offset, string textureName, bool keepGeoset)
    {
        var count = part.VertexCount;
        var placed = new Vector3[count];
        var skinning = new byte[count * 8];
        var center = Vector3.Zero;
        for (var v = 0; v < count; v++)
        {
            var p = new Vector3(part.Positions[v * 3], part.Positions[v * 3 + 1], part.Positions[v * 3 + 2]);
            placed[v] = place.BodyAnchor + (p - place.DonorAnchor) * place.Scale;
            center += placed[v];
            var merged = new Dictionary<int, int>();
            for (var k = 0; k < 4; k++)
            {
                int weight = part.Skinning[v * 8 + k];
                int b = part.Skinning[v * 8 + 4 + k];
                if (weight == 0 || b >= place.Map.Length)
                    continue;
                var target = Math.Clamp(place.Map[b], 0, Math.Max(0, bodyBones - 1));
                merged[target] = merged.GetValueOrDefault(target) + weight;
            }
            WriteWeights(skinning, v, merged, bodyBones);
        }
        center /= Math.Max(1, count);
        var positions = new float[count * 3];
        for (var v = 0; v < count; v++)
        {
            var q = center + (placed[v] - center) * scale + offset;
            positions[v * 3] = q.X;
            positions[v * 3 + 1] = q.Y;
            positions[v * 3 + 2] = q.Z;
        }
        return new ExportPart
        {
            Positions = positions,
            Normals = (float[])part.Normals.Clone(),
            Uvs = (float[])part.Uvs.Clone(),
            Indices = (uint[])part.Indices.Clone(),
            Skinning = skinning,
            Texture = textureName,
            GeosetId = keepGeoset ? part.GeosetId : (ushort)0
        };
    }

    private static void WriteWeights(byte[] skinning, int v, Dictionary<int, int> merged, int boneCount)
    {
        var top = merged.OrderByDescending(pair => pair.Value).Take(4).ToList();
        if (top.Count == 0)
        {
            skinning[v * 8] = 255;
            return;
        }
        var total = top.Sum(pair => pair.Value);
        var left = 255;
        for (var k = 0; k < top.Count; k++)
        {
            var weight = k == top.Count - 1 ? left : (int)Math.Round(255.0 * top[k].Value / total);
            weight = Math.Clamp(weight, 0, left);
            left -= weight;
            skinning[v * 8 + k] = (byte)weight;
            skinning[v * 8 + 4 + k] = (byte)Math.Clamp(top[k].Key, 0, Math.Min(255, boneCount - 1));
        }
    }

    private static IEnumerable<int> Descendants(IReadOnlyList<ModelBone> bones, int parent)
    {
        var stack = new Stack<int>();
        stack.Push(parent);
        var seen = new HashSet<int> { parent };
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            foreach (var bone in bones)
            {
                if (bone.ParentIndex == current && seen.Add(bone.Index))
                {
                    yield return bone.Index;
                    stack.Push(bone.Index);
                }
            }
        }
    }

    /// <summary>For each bone, the nearest key bone at or above it (its region), or the root when there is none.</summary>
    private static int[] Regions(IReadOnlyList<ModelBone> bones)
    {
        var regions = new int[bones.Count];
        for (var b = 0; b < bones.Count; b++)
        {
            var current = b;
            var steps = 0;
            while (current >= 0 && current < bones.Count && bones[current].KeyBoneId < 0 && bones[current].ParentIndex >= 0 && steps++ < 256)
                current = bones[current].ParentIndex;
            regions[b] = current >= 0 && current < bones.Count ? current : b;
        }
        return regions;
    }

    /// <summary>For each region, the median distance of its vertices from the region's joint.</summary>
    private static Dictionary<int, float> RegionSizes(IReadOnlyList<ModelBone> bones, int[] regions, float[] positions, byte[] weights, byte[] indices)
    {
        var distances = new Dictionary<int, List<float>>();
        var count = Math.Min(positions.Length / 3, Math.Min(weights.Length, indices.Length) / 4);
        for (var v = 0; v < count; v++)
        {
            var best = 0;
            for (var k = 1; k < 4; k++)
            {
                if (weights[v * 4 + k] > weights[v * 4 + best])
                    best = k;
            }
            int bone = indices[v * 4 + best];
            if (bone >= bones.Count)
                continue;
            var region = regions[bone];
            var p = new Vector3(positions[v * 3], positions[v * 3 + 1], positions[v * 3 + 2]);
            if (!distances.TryGetValue(region, out var list))
                distances[region] = list = [];
            list.Add(Vector3.Distance(p, bones[region].Pivot));
        }
        var sizes = new Dictionary<int, float>();
        foreach (var (region, list) in distances)
        {
            if (list.Count < 12)
                continue;
            list.Sort();
            sizes[region] = list[list.Count / 2];
        }
        return sizes;
    }

    private static float Height(IReadOnlyList<ModelBone> bones)
    {
        if (bones.Count == 0)
            return 1f;
        var min = bones.Min(bone => bone.Pivot.Z);
        var max = bones.Max(bone => bone.Pivot.Z);
        return Math.Max(1e-4f, max - min);
    }
}
