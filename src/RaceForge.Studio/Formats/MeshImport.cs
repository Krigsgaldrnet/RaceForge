using System.Globalization;
using System.Numerics;

namespace RaceForge.Studio.Formats;

public sealed class ImportedMesh
{
    public required float[] Positions { get; init; }
    public required float[] Normals { get; init; }
    public required float[] Uvs { get; init; }
    public required uint[] Indices { get; init; }
    public required string Note { get; init; }
}

/// <summary>
/// Reads a triangle mesh from OBJ or STL. Materials, bones, and animation are not in these files.
/// A face with more than three corners is split into triangles. Nothing is welded.
/// </summary>
public static class MeshImport
{
    public const int MaxVertices = 65535;
    public const int MaxIndices = 65535;

    public static (bool Ok, string Message, ImportedMesh? Mesh) Read(string path)
    {
        if (!File.Exists(path))
            return (false, $"That model is not on disk: {path}", null);
        var extension = Path.GetExtension(path);
        try
        {
            if (extension.Equals(".obj", StringComparison.OrdinalIgnoreCase))
                return ReadObj(path);
            if (extension.Equals(".stl", StringComparison.OrdinalIgnoreCase))
                return ReadStl(path);
        }
        catch (Exception ex)
        {
            return (false, $"Could not read {path}. {ex.Message}", null);
        }
        return (false, "Choose an .obj or .stl. FBX, glTF, and Blender files are not read. Nothing was written.", null);
    }

    public static ModelMesh Preview(string path, ImportedMesh mesh)
    {
        return new ModelMesh
        {
            SourcePath = path,
            SkinPath = path,
            Name = Path.GetFileNameWithoutExtension(path),
            Version = 0,
            Positions = mesh.Positions,
            Normals = mesh.Normals,
            Uvs = mesh.Uvs,
            Indices = mesh.Indices,
            BoundsMin = Bounds(mesh.Positions, out var max),
            BoundsMax = max,
            Sequences = [],
            Bones = [],
            BoneWeights = new byte[mesh.Positions.Length / 3 * 4],
            BoneIndices = new byte[mesh.Positions.Length / 3 * 4],
            Notes =
            [
                mesh.Note,
                "This view is the file on disk. It is not an M2 yet. Use as male body or Use as female body writes the WoW files."
            ],
            Submeshes = [new ModelSubmesh(0, 0, 0, mesh.Indices.Length)]
        };
    }

    private static (bool Ok, string Message, ImportedMesh? Mesh) ReadObj(string path)
    {
        var positions = new List<float>();
        var normals = new List<float>();
        var uvs = new List<float>();
        var corners = new List<int>();
        var normalIndex = new List<int>();
        var uvIndex = new List<int>();
        var sawMaterial = false;
        var sawFourth = false;
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#')
                continue;
            var parts = line.Split((char[])null!, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
                continue;
            if (parts[0] == "usemtl" || parts[0] == "mtllib")
            {
                sawMaterial = true;
                continue;
            }
            if (parts[0] == "v")
            {
                if (parts.Length < 4 || !Num(parts[1], out var x) || !Num(parts[2], out var y) || !Num(parts[3], out var z))
                    return (false, $"{path} has a position that is not three numbers. Nothing was written.", null);
                if (parts.Length > 4)
                    sawFourth = true;
                if (positions.Count / 3 >= MaxVertices)
                    return TooMany(path, "vertices");
                positions.Add(x);
                positions.Add(y);
                positions.Add(z);
                continue;
            }
            if (parts[0] == "vn")
            {
                if (parts.Length < 4 || !Num(parts[1], out var x) || !Num(parts[2], out var y) || !Num(parts[3], out var z))
                    return (false, $"{path} has a normal that is not three numbers. Nothing was written.", null);
                normals.Add(x);
                normals.Add(y);
                normals.Add(z);
                continue;
            }
            if (parts[0] == "vt")
            {
                if (parts.Length < 3 || !Num(parts[1], out var u) || !Num(parts[2], out var v))
                    return (false, $"{path} has a texture coordinate that is not two numbers. Nothing was written.", null);
                uvs.Add(u);
                uvs.Add(v);
                continue;
            }
            if (parts[0] != "f")
                continue;
            if (parts.Length < 4)
                return (false, $"{path} has a face with fewer than 3 corners. Nothing was written.", null);
            var face = new List<(int Position, int Uv, int Normal)>();
            for (var corner = 1; corner < parts.Length; corner++)
            {
                if (!FaceCorner(parts[corner], positions.Count / 3, uvs.Count / 2, normals.Count / 3, out var parsed))
                    return (false, $"{path} has a face corner '{parts[corner]}' that does not point at a stored position. Nothing was written.", null);
                face.Add(parsed);
            }
            for (var triangle = 1; triangle + 1 < face.Count; triangle++)
            {
                if (corners.Count + 3 > MaxIndices)
                    return TooMany(path, "indices");
                AddCorner(face[0]);
                AddCorner(face[triangle]);
                AddCorner(face[triangle + 1]);
            }
        }

        if (positions.Count < 9 || corners.Count < 3)
            return (false, $"{path} has no triangle. Nothing was written.", null);

        var mesh = Build(positions.ToArray(), corners.ToArray(), uvs.ToArray(), uvIndex.ToArray(), normals.ToArray(), normalIndex.ToArray(), out var builtNote);
        var notes = new List<string> { $"{Path.GetFileName(path)} has {mesh.Positions.Length / 3} vertices and {mesh.Indices.Length / 3} triangles." };
        if (sawFourth)
            notes.Add("A position had a fourth component. It was not used.");
        if (sawMaterial)
            notes.Add("Material names were not read.");
        notes.Add(builtNote);
        notes.Add("Corners were not welded. Texture coordinates were copied as stored. They were not flipped.");
        mesh = new ImportedMesh
        {
            Positions = mesh.Positions,
            Normals = mesh.Normals,
            Uvs = mesh.Uvs,
            Indices = mesh.Indices,
            Note = string.Join(" ", notes)
        };
        return (true, mesh.Note, mesh);

        void AddCorner((int Position, int Uv, int Normal) corner)
        {
            corners.Add(corner.Position);
            uvIndex.Add(corner.Uv);
            normalIndex.Add(corner.Normal);
        }
    }

    private static (bool Ok, string Message, ImportedMesh? Mesh) ReadStl(string path)
    {
        var file = File.ReadAllBytes(path);
        if (file.Length >= 84)
        {
            var count = BitConverter.ToUInt32(file, 80);
            if (count > 0 && file.Length == 84L + count * 50L)
                return ReadBinaryStl(path, file, (int)count);
        }
        var text = System.Text.Encoding.ASCII.GetString(file);
        if (text.Contains("facet", StringComparison.OrdinalIgnoreCase))
            return ReadAsciiStl(path, text);
        return (false, $"{path} is not a binary STL of the expected length, and it has no ASCII facets. Nothing was written.", null);
    }

    private static (bool Ok, string Message, ImportedMesh? Mesh) ReadBinaryStl(string path, byte[] file, int triangles)
    {
        if (triangles > MaxIndices / 3)
            return TooMany(path, "indices");
        var positions = new float[triangles * 9];
        var normals = new float[triangles * 9];
        var indices = new uint[triangles * 3];
        var computed = 0;
        for (var triangle = 0; triangle < triangles; triangle++)
        {
            var at = 84 + triangle * 50;
            var normal = new Vector3(BitConverter.ToSingle(file, at), BitConverter.ToSingle(file, at + 4), BitConverter.ToSingle(file, at + 8));
            var a = ReadVertex(file, at + 12);
            var b = ReadVertex(file, at + 24);
            var c = ReadVertex(file, at + 36);
            if (!float.IsFinite(normal.X) || normal.LengthSquared() < 1e-12f)
            {
                normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
                computed++;
            }
            if (!float.IsFinite(normal.X))
                normal = new Vector3(0, 0, 1);
            var offset = triangle * 9;
            WriteVertex(positions, offset, a);
            WriteVertex(positions, offset + 3, b);
            WriteVertex(positions, offset + 6, c);
            for (var corner = 0; corner < 3; corner++)
            {
                normals[offset + corner * 3] = normal.X;
                normals[offset + corner * 3 + 1] = normal.Y;
                normals[offset + corner * 3 + 2] = normal.Z;
                indices[triangle * 3 + corner] = (uint)(triangle * 3 + corner);
            }
        }
        var note = $"{Path.GetFileName(path)} has {triangles * 3} vertices and {triangles} triangles. STL vertices were not welded. The file has no texture coordinates, so every UV is 0. None were invented.";
        if (computed > 0)
            note += $" {computed} facet normals were computed from the triangle.";
        return Finish(positions, normals, new float[triangles * 6], indices, note);
    }

    private static (bool Ok, string Message, ImportedMesh? Mesh) ReadAsciiStl(string path, string text)
    {
        var positions = new List<float>();
        var normals = new List<float>();
        var indices = new List<uint>();
        Vector3 normal = Vector3.UnitZ;
        var face = new List<Vector3>();
        var computed = 0;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            var parts = line.Split((char[])null!, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
                continue;
            if (parts[0].Equals("facet", StringComparison.OrdinalIgnoreCase) && parts.Length >= 5
                && Num(parts[2], out var nx) && Num(parts[3], out var ny) && Num(parts[4], out var nz))
            {
                normal = new Vector3(nx, ny, nz);
                face.Clear();
                continue;
            }
            if (parts[0].Equals("vertex", StringComparison.OrdinalIgnoreCase))
            {
                if (parts.Length < 4 || !Num(parts[1], out var x) || !Num(parts[2], out var y) || !Num(parts[3], out var z))
                    return (false, $"{path} has an ASCII vertex that is not three numbers. Nothing was written.", null);
                face.Add(new Vector3(x, y, z));
                continue;
            }
            if (!parts[0].Equals("endfacet", StringComparison.OrdinalIgnoreCase))
                continue;
            if (face.Count < 3)
                return (false, $"{path} has a facet with fewer than 3 vertices. Nothing was written.", null);
            if (indices.Count + (face.Count - 2) * 3 > MaxIndices)
                return TooMany(path, "indices");
            var facetNormal = normal;
            if (!float.IsFinite(facetNormal.X) || facetNormal.LengthSquared() < 1e-12f)
            {
                facetNormal = Vector3.Normalize(Vector3.Cross(face[1] - face[0], face[2] - face[0]));
                computed++;
            }
            if (!float.IsFinite(facetNormal.X))
                facetNormal = Vector3.UnitZ;
            for (var triangle = 1; triangle + 1 < face.Count; triangle++)
            {
                Add(face[0]);
                Add(face[triangle]);
                Add(face[triangle + 1]);
            }
            face.Clear();

            void Add(Vector3 vertex)
            {
                indices.Add((uint)(positions.Count / 3));
                positions.Add(vertex.X);
                positions.Add(vertex.Y);
                positions.Add(vertex.Z);
                normals.Add(facetNormal.X);
                normals.Add(facetNormal.Y);
                normals.Add(facetNormal.Z);
            }
        }
        if (indices.Count < 3)
            return (false, $"{path} has no ASCII triangle. Nothing was written.", null);
        var note = $"{Path.GetFileName(path)} has {positions.Count / 3} vertices and {indices.Count / 3} triangles. STL vertices were not welded. The file has no texture coordinates, so every UV is 0. None were invented.";
        if (computed > 0)
            note += $" {computed} facet normals were computed from the triangle.";
        return Finish(positions.ToArray(), normals.ToArray(), new float[positions.Count / 3 * 2], indices.ToArray(), note);
    }

    private static (bool Ok, string Message, ImportedMesh? Mesh) Finish(float[] positions, float[] normals, float[] uvs, uint[] indices, string note)
    {
        var mesh = new ImportedMesh
        {
            Positions = positions,
            Normals = normals,
            Uvs = uvs,
            Indices = indices,
            Note = note
        };
        return (true, note, mesh);
    }

    private static ImportedMesh Build(
        float[] source,
        int[] corners,
        float[] sourceUv,
        int[] uvCorners,
        float[] sourceNormal,
        int[] normalCorners,
        out string note)
    {
        var count = corners.Length;
        var positions = new float[count * 3];
        var normals = new float[count * 3];
        var uvs = new float[count * 2];
        var indices = new uint[count];
        var hadUv = sourceUv.Length >= 2;
        var hadNormal = false;
        var computed = 0;
        for (var i = 0; i < count; i++)
        {
            var sourceIndex = corners[i];
            positions[i * 3] = source[sourceIndex * 3];
            positions[i * 3 + 1] = source[sourceIndex * 3 + 1];
            positions[i * 3 + 2] = source[sourceIndex * 3 + 2];
            indices[i] = (uint)i;
            var uvAt = uvCorners[i];
            if (uvAt >= 0 && (uvAt + 1) * 2 <= sourceUv.Length)
            {
                uvs[i * 2] = sourceUv[uvAt * 2];
                uvs[i * 2 + 1] = sourceUv[uvAt * 2 + 1];
            }
            var normalAt = normalCorners[i];
            if (normalAt >= 0 && (normalAt + 1) * 3 <= sourceNormal.Length)
            {
                normals[i * 3] = sourceNormal[normalAt * 3];
                normals[i * 3 + 1] = sourceNormal[normalAt * 3 + 1];
                normals[i * 3 + 2] = sourceNormal[normalAt * 3 + 2];
                hadNormal = true;
            }
        }
        if (!hadNormal)
        {
            var accumulated = new Vector3[count];
            for (var triangle = 0; triangle + 2 < count; triangle += 3)
            {
                var a = At(positions, triangle);
                var b = At(positions, triangle + 1);
                var c = At(positions, triangle + 2);
                var face = Vector3.Cross(b - a, c - a);
                accumulated[triangle] += face;
                accumulated[triangle + 1] += face;
                accumulated[triangle + 2] += face;
            }
            for (var i = 0; i < count; i++)
            {
                var normal = accumulated[i];
                if (normal.LengthSquared() < 1e-12f)
                {
                    normal = Vector3.UnitZ;
                    computed++;
                }
                else
                    normal = Vector3.Normalize(normal);
                normals[i * 3] = normal.X;
                normals[i * 3 + 1] = normal.Y;
                normals[i * 3 + 2] = normal.Z;
            }
        }
        note = hadUv
            ? "Texture coordinates from the file were kept."
            : "The file has no texture coordinates, so every UV is 0. None were invented.";
        if (!hadNormal)
            note += " Normals were computed from the faces.";
        if (computed > 0)
            note += $" {computed} vertices had no face normal, so their normal is 0, 0, 1.";
        return new ImportedMesh
        {
            Positions = positions,
            Normals = normals,
            Uvs = uvs,
            Indices = indices,
            Note = note
        };
    }

    private static bool FaceCorner(string text, int positionCount, int uvCount, int normalCount, out (int Position, int Uv, int Normal) corner)
    {
        corner = default;
        var bits = text.Split('/');
        if (bits.Length is < 1 or > 3 || !Index(bits[0], positionCount, out var position))
            return false;
        var uv = -1;
        var normal = -1;
        if (bits.Length > 1 && bits[1].Length > 0 && !Index(bits[1], uvCount, out uv))
            return false;
        if (bits.Length > 2 && bits[2].Length > 0 && !Index(bits[2], normalCount, out normal))
            return false;
        corner = (position, uv, normal);
        return true;
    }

    private static bool Index(string text, int count, out int index)
    {
        index = -1;
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var raw) || raw == 0)
            return false;
        var resolved = raw > 0 ? raw - 1 : count + raw;
        if (resolved < 0 || resolved >= count)
            return false;
        index = resolved;
        return true;
    }

    private static bool Num(string text, out float value) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);

    private static Vector3 ReadVertex(byte[] file, int offset) =>
        new(BitConverter.ToSingle(file, offset), BitConverter.ToSingle(file, offset + 4), BitConverter.ToSingle(file, offset + 8));

    private static void WriteVertex(float[] target, int offset, Vector3 value)
    {
        target[offset] = value.X;
        target[offset + 1] = value.Y;
        target[offset + 2] = value.Z;
    }

    private static Vector3 At(float[] positions, int index) =>
        new(positions[index * 3], positions[index * 3 + 1], positions[index * 3 + 2]);

    private static Vector3 Bounds(float[] positions, out Vector3 max)
    {
        var min = new Vector3(float.PositiveInfinity);
        max = new Vector3(float.NegativeInfinity);
        for (var i = 0; i < positions.Length; i += 3)
        {
            var point = new Vector3(positions[i], positions[i + 1], positions[i + 2]);
            min = Vector3.Min(min, point);
            max = Vector3.Max(max, point);
        }
        return min;
    }

    private static (bool Ok, string Message, ImportedMesh? Mesh) TooMany(string path, string what) =>
        (false, $"{path} has more than {MaxIndices} {what}. One WotLK skin stores that count in 16 bits, so nothing was written.", null);
}
