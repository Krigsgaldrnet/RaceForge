using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;

namespace RaceForge.Studio.Formats;

/// <summary>
/// Writes a model as binary glTF 2.0 (.glb, https://registry.khronos.org/glTF/specs/2.0/glTF-2.0.html), which Blender,
/// Unity, Unreal and most 3D tools import: the shown triangles grouped by texture (each texture embedded as PNG), the
/// skeleton as a joint tree with skin weights, and the sequences whose keys are stored in the model as animations.
/// A joint rests at its bone's pivot; each animation frame stores the joint's local transform from the bone matrices.
/// </summary>
public static class GlbWriter
{
    private const int Float = 5126, UnsignedShort = 5123, UnsignedByte = 5121, UnsignedInt = 5125;
    private const float FramesPerSecond = 15f;
    private const uint LongestMs = 10_000;

    public static (bool Ok, string Message) Write(ModelMesh mesh, uint[] shownIndices, Func<int, DecodedTexture?> textureOf, string path, int maxAnimations = 60)
    {
        var bin = new MemoryStream();
        var bufferViews = new JsonArray();
        var accessors = new JsonArray();

        int View(byte[] bytes, int? target = null)
        {
            while (bin.Length % 4 != 0)
                bin.WriteByte(0);
            var view = new JsonObject { ["buffer"] = 0, ["byteOffset"] = bin.Length, ["byteLength"] = bytes.Length };
            if (target is int t)
                view["target"] = t;
            bin.Write(bytes);
            bufferViews.Add(view);
            return bufferViews.Count - 1;
        }

        int Accessor(byte[] bytes, int componentType, int count, string type, int? target = null, bool normalized = false, float[]? min = null, float[]? max = null)
        {
            var accessor = new JsonObject { ["bufferView"] = View(bytes, target), ["componentType"] = componentType, ["count"] = count, ["type"] = type };
            if (normalized)
                accessor["normalized"] = true;
            if (min is not null)
                accessor["min"] = new JsonArray(min.Select(v => (JsonNode)v).ToArray());
            if (max is not null)
                accessor["max"] = new JsonArray(max.Select(v => (JsonNode)v).ToArray());
            accessors.Add(accessor);
            return accessors.Count - 1;
        }

        static byte[] Floats(IEnumerable<float> values) => values.SelectMany(BitConverter.GetBytes).ToArray();

        var count = mesh.VertexCount;
        var positions = mesh.Positions;
        var min = new float[] { float.MaxValue, float.MaxValue, float.MaxValue };
        var max = new float[] { float.MinValue, float.MinValue, float.MinValue };
        for (var i = 0; i < count; i++)
            for (var c = 0; c < 3; c++)
            {
                min[c] = Math.Min(min[c], positions[i * 3 + c]);
                max[c] = Math.Max(max[c], positions[i * 3 + c]);
            }
        var attributes = new JsonObject
        {
            ["POSITION"] = Accessor(Floats(positions), Float, count, "VEC3", 34962, min: min, max: max),
            ["NORMAL"] = Accessor(Floats(mesh.Normals.Length == positions.Length ? mesh.Normals : new float[positions.Length]), Float, count, "VEC3", 34962)
        };
        if (mesh.Uvs.Length >= count * 2)
            attributes["TEXCOORD_0"] = Accessor(Floats(mesh.Uvs.Take(count * 2)), Float, count, "VEC2", 34962);

        var skinned = mesh.Bones.Count > 0 && mesh.BoneIndices.Length >= count * 4 && mesh.BoneWeights.Length >= count * 4;
        if (skinned)
        {
            var joints = new byte[count * 8];
            var weights = new byte[count * 4];
            for (var v = 0; v < count; v++)
            {
                var sum = 0;
                for (var k = 0; k < 4; k++)
                {
                    var bone = mesh.BoneIndices[v * 4 + k];
                    var weight = bone < mesh.Bones.Count ? mesh.BoneWeights[v * 4 + k] : (byte)0;
                    BitConverter.GetBytes((ushort)(bone < mesh.Bones.Count ? bone : 0)).CopyTo(joints, v * 8 + k * 2);
                    weights[v * 4 + k] = weight;
                    sum += weight;
                }
                if (sum == 0)
                    weights[v * 4] = 255;
                else if (sum != 255)
                    weights[v * 4] = (byte)Math.Clamp(weights[v * 4] + 255 - sum, 0, 255); // glTF wants weights that add up to one
            }
            attributes["JOINTS_0"] = Accessor(joints, UnsignedShort, count, "VEC4", 34962);
            attributes["WEIGHTS_0"] = Accessor(weights, UnsignedByte, count, "VEC4", 34962, normalized: true);
        }

        // ---- triangles that are shown, one primitive per texture
        var shown = new HashSet<(uint, uint, uint)>();
        for (var i = 0; i + 2 < shownIndices.Length; i += 3)
            shown.Add((shownIndices[i], shownIndices[i + 1], shownIndices[i + 2]));
        var byTexture = new Dictionary<int, List<uint>>();
        var twoSided = new HashSet<int>();
        var parts = mesh.Submeshes.Count > 0 ? mesh.Submeshes : [new ModelSubmesh(0, 0, 0, mesh.Indices.Length)];
        for (var p = 0; p < parts.Count; p++)
        {
            var material = p < mesh.SubmeshMaterials.Count ? mesh.SubmeshMaterials[p] : SubmeshMaterial.None;
            if (!byTexture.TryGetValue(material.TextureIndex, out var list))
                byTexture[material.TextureIndex] = list = [];
            if (material.TwoSided)
                twoSided.Add(material.TextureIndex);
            var part = parts[p];
            for (var i = part.IndexStart; i + 2 < part.IndexStart + part.IndexCount && i + 2 < mesh.Indices.Length; i += 3)
            {
                var key = (mesh.Indices[i], mesh.Indices[i + 1], mesh.Indices[i + 2]);
                if (shown.Remove(key))
                    list.AddRange([key.Item1, key.Item2, key.Item3]);
            }
        }
        var images = new JsonArray();
        var textures = new JsonArray();
        var materials = new JsonArray();
        var primitives = new JsonArray();
        foreach (var (textureIndex, indices) in byTexture.Where(pair => pair.Value.Count > 0).OrderBy(pair => pair.Key))
        {
            var materialJson = new JsonObject
            {
                ["name"] = $"texture{textureIndex}",
                ["pbrMetallicRoughness"] = new JsonObject { ["metallicFactor"] = 0, ["roughnessFactor"] = 1 },
                ["alphaMode"] = "MASK",
                ["alphaCutoff"] = 0.5,
                ["doubleSided"] = twoSided.Contains(textureIndex)
            };
            if (textureOf(textureIndex) is { } image)
            {
                images.Add(new JsonObject { ["bufferView"] = View(PngWriter.Encode(image.Width, image.Height, image.Rgba)), ["mimeType"] = "image/png" });
                textures.Add(new JsonObject { ["source"] = images.Count - 1 });
                ((JsonObject)materialJson["pbrMetallicRoughness"]!)["baseColorTexture"] = new JsonObject { ["index"] = textures.Count - 1 };
            }
            materials.Add(materialJson);
            primitives.Add(new JsonObject
            {
                ["attributes"] = attributes.DeepClone(),
                ["indices"] = Accessor(indices.SelectMany(BitConverter.GetBytes).ToArray(), UnsignedInt, indices.Count, "SCALAR", 34963),
                ["material"] = materials.Count - 1
            });
        }
        if (primitives.Count == 0)
            return (false, "No triangles are shown, so no GLB was written.");

        // ---- skeleton: one node per bone, the mesh node last
        var nodes = new JsonArray();
        var rootNodes = new JsonArray();
        Vector3 Pivot(int bone) => bone >= 0 && bone < mesh.Bones.Count ? mesh.Bones[bone].Pivot : Vector3.Zero;
        int Parent(int bone) => mesh.Bones[bone].ParentIndex is var parent && parent >= 0 && parent < mesh.Bones.Count && parent != bone ? parent : -1;
        if (skinned)
        {
            for (var b = 0; b < mesh.Bones.Count; b++)
            {
                var local = Pivot(b) - Pivot(Parent(b));
                nodes.Add(new JsonObject { ["name"] = mesh.Bones[b].KeyName ?? $"bone{b}", ["translation"] = new JsonArray(local.X, local.Y, local.Z) });
            }
            for (var b = 0; b < mesh.Bones.Count; b++)
            {
                var parent = Parent(b);
                if (parent < 0)
                    rootNodes.Add(b);
                else
                {
                    var node = (JsonObject)nodes[parent]!;
                    if (node["children"] is not JsonArray children)
                        node["children"] = children = [];
                    children.Add(b);
                }
            }
        }
        var meshNode = nodes.Count;
        nodes.Add(new JsonObject { ["name"] = mesh.Name, ["mesh"] = 0 });
        rootNodes.Add(meshNode);

        var json = new JsonObject
        {
            ["asset"] = new JsonObject { ["version"] = "2.0", ["generator"] = "RaceForge Studio" },
            ["scene"] = 0,
            ["scenes"] = new JsonArray(new JsonObject { ["nodes"] = rootNodes }),
            ["nodes"] = nodes,
            ["meshes"] = new JsonArray(new JsonObject { ["name"] = mesh.Name, ["primitives"] = primitives }),
            ["materials"] = materials
        };
        if (images.Count > 0)
        {
            json["images"] = images;
            json["textures"] = textures;
            json["samplers"] = new JsonArray(new JsonObject { ["wrapS"] = 10497, ["wrapT"] = 10497 });
            foreach (var texture in textures)
                ((JsonObject)texture!)["sampler"] = 0;
        }

        var animationCount = 0;
        if (skinned)
        {
            ((JsonObject)nodes[meshNode]!)["skin"] = 0;
            var inverse = Enumerable.Range(0, mesh.Bones.Count).Select(b => Matrix4x4.CreateTranslation(-Pivot(b))).ToList();
            json["skins"] = new JsonArray(new JsonObject
            {
                ["joints"] = new JsonArray(Enumerable.Range(0, mesh.Bones.Count).Select(b => (JsonNode)b).ToArray()),
                ["inverseBindMatrices"] = Accessor(Floats(inverse.SelectMany(Columns)), Float, inverse.Count, "MAT4")
            });
            var animations = new JsonArray();
            var seen = new HashSet<ushort>();
            for (var s = 0; s < mesh.Sequences.Count && animations.Count < maxAnimations; s++)
            {
                var sequence = mesh.Sequences[s];
                if (!sequence.KeysInFile || !seen.Add(sequence.Id) || BoneTrackPlayback.WorldsAt(mesh, s, 0) is null)
                    continue;
                if (Animation(mesh, s, Accessor, Floats, Pivot, Parent) is { } animation)
                    animations.Add(animation);
            }
            if (animations.Count > 0)
                json["animations"] = animations;
            animationCount = animations.Count;
        }

        while (bin.Length % 4 != 0)
            bin.WriteByte(0);
        json["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = bin.Length });
        json["bufferViews"] = bufferViews;
        json["accessors"] = accessors;
        var text = Encoding.UTF8.GetBytes(json.ToJsonString());
        var jsonLength = (text.Length + 3) / 4 * 4;
        using (var file = File.Create(path))
        using (var writer = new BinaryWriter(file))
        {
            writer.Write(0x46546C67u); // glTF
            writer.Write(2u);
            writer.Write((uint)(12 + 8 + jsonLength + 8 + bin.Length));
            writer.Write((uint)jsonLength);
            writer.Write(0x4E4F534Au); // JSON
            writer.Write(text);
            for (var i = text.Length; i < jsonLength; i++)
                writer.Write((byte)' ');
            writer.Write((uint)bin.Length);
            writer.Write(0x004E4942u); // BIN
            writer.Write(bin.ToArray());
        }
        var triangles = byTexture.Values.Sum(list => list.Count) / 3;
        return (true, $"Wrote {Path.GetFileName(path)}: {triangles:N0} triangles in {primitives.Count} parts, {images.Count} textures, "
            + (skinned ? $"{mesh.Bones.Count} joints and {animationCount} animations." : "no skeleton."));
    }

    /// <summary>Column-major floats of a row-vector System.Numerics matrix, which is the order glTF stores a column-vector matrix in.</summary>
    private static IEnumerable<float> Columns(Matrix4x4 m) =>
        [m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44];

    private static JsonObject? Animation(ModelMesh mesh, int sequence, Func<byte[], int, int, string, int?, bool, float[]?, float[]?, int> accessor,
        Func<IEnumerable<float>, byte[]> floats, Func<int, Vector3> pivot, Func<int, int> parent)
    {
        var info = mesh.Sequences[sequence];
        var duration = Math.Clamp(info.DurationMs, 1u, LongestMs);
        var frames = Math.Max(2, (int)(duration / 1000f * FramesPerSecond) + 1);
        var bones = mesh.Bones.Count;
        var translations = new Vector3[bones, frames];
        var rotations = new Quaternion[bones, frames];
        var scales = new Vector3[bones, frames];
        var times = new float[frames];
        for (var f = 0; f < frames; f++)
        {
            var ms = (uint)Math.Min(duration, f * 1000f / FramesPerSecond);
            times[f] = ms / 1000f;
            var worlds = BoneTrackPlayback.WorldsAt(mesh, sequence, ms);
            if (worlds is null)
                return null;
            var globals = new Matrix4x4[bones];
            for (var b = 0; b < bones; b++)
                globals[b] = Matrix4x4.CreateTranslation(pivot(b)) * worlds[b];
            for (var b = 0; b < bones; b++)
            {
                var up = parent(b);
                var local = globals[b];
                if (up >= 0 && Matrix4x4.Invert(globals[up], out var inverse))
                    local = globals[b] * inverse;
                else if (up < 0)
                    local = globals[b];
                if (!Matrix4x4.Decompose(local, out var scale, out var rotation, out var translation))
                    (scale, rotation, translation) = (Vector3.One, Quaternion.Identity, local.Translation);
                if (f > 0 && Quaternion.Dot(rotation, rotations[b, f - 1]) < 0)
                    rotation = Quaternion.Negate(rotation); // keep the shortest path between frames
                translations[b, f] = translation;
                rotations[b, f] = Quaternion.Normalize(rotation);
                scales[b, f] = scale;
            }
        }
        var input = accessor(floats(times), Float, frames, "SCALAR", null, false, [times[0]], [times[^1]]);
        var samplers = new JsonArray();
        var channels = new JsonArray();
        void Channel(int bone, string path, IEnumerable<float> values, string type)
        {
            samplers.Add(new JsonObject { ["input"] = input, ["output"] = accessor(floats(values), Float, frames, type, null, false, null, null), ["interpolation"] = "LINEAR" });
            channels.Add(new JsonObject { ["sampler"] = samplers.Count - 1, ["target"] = new JsonObject { ["node"] = bone, ["path"] = path } });
        }
        for (var b = 0; b < bones; b++)
        {
            var rest = pivot(b) - pivot(parent(b));
            var moves = false;
            var turns = false;
            var grows = false;
            for (var f = 0; f < frames; f++)
            {
                moves |= Vector3.DistanceSquared(translations[b, f], rest) > 1e-10f;
                turns |= MathF.Abs(rotations[b, f].W) < 0.99999f;
                grows |= Vector3.DistanceSquared(scales[b, f], Vector3.One) > 1e-8f;
            }
            if (moves)
                Channel(b, "translation", Enumerable.Range(0, frames).SelectMany(f => new[] { translations[b, f].X, translations[b, f].Y, translations[b, f].Z }), "VEC3");
            if (turns)
                Channel(b, "rotation", Enumerable.Range(0, frames).SelectMany(f => new[] { rotations[b, f].X, rotations[b, f].Y, rotations[b, f].Z, rotations[b, f].W }), "VEC4");
            if (grows)
                Channel(b, "scale", Enumerable.Range(0, frames).SelectMany(f => new[] { scales[b, f].X, scales[b, f].Y, scales[b, f].Z }), "VEC3");
        }
        return channels.Count == 0 ? null : new JsonObject { ["name"] = info.Label, ["samplers"] = samplers, ["channels"] = channels };
    }
}
