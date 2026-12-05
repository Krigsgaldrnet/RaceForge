using System.Numerics;

namespace RaceForge.Studio.Formats;

/// <summary>
/// Carries a rigid piece (a helm, a shoulder) along with the body as it is posed or animated, from the skin alone:
/// three vertices held by the bone under the piece give a frame at rest and a frame as drawn, and the piece moves
/// (and turns) from one to the other. It works the same whatever drives the pose, since it only reads vertex positions.
/// </summary>
public static class RigidFollow
{
    /// <summary>Three well-spread vertices on the bone that holds the vertex nearest <paramref name="spot"/>, or null.</summary>
    public static int[]? Triple(ModelMesh mesh, Vector3 spot)
    {
        var p = mesh.Positions;
        var count = p.Length / 3;
        if (count < 3 || mesh.BoneIndices.Length < count * 4 || mesh.BoneWeights.Length < count * 4)
            return null;
        Vector3 At(int v) => new(p[v * 3], p[v * 3 + 1], p[v * 3 + 2]);
        int Main(int v)
        {
            var best = 0;
            for (var k = 1; k < 4; k++)
                if (mesh.BoneWeights[v * 4 + k] > mesh.BoneWeights[v * 4 + best])
                    best = k;
            return mesh.BoneIndices[v * 4 + best];
        }
        var first = 0;
        var nearest = float.MaxValue;
        for (var v = 0; v < count; v++)
        {
            var d = Vector3.DistanceSquared(At(v), spot);
            if (d < nearest)
                (first, nearest) = (v, d);
        }
        var bone = Main(first);
        // Vertices held only by that bone move rigidly with it; fall back to any it leads when there are too few.
        var held = Enumerable.Range(0, count).Where(v => Main(v) == bone && mesh.BoneWeights[v * 4] + mesh.BoneWeights[v * 4 + 1] + mesh.BoneWeights[v * 4 + 2] + mesh.BoneWeights[v * 4 + 3] > 0).ToList();
        var solid = held.Where(v => Enumerable.Range(0, 4).Max(k => mesh.BoneWeights[v * 4 + k]) >= 250).ToList();
        if (solid.Count >= 3)
            held = solid;
        if (held.Count < 3)
            return null;
        var a = held.OrderBy(v => Vector3.DistanceSquared(At(v), spot)).First();
        var b = held.OrderByDescending(v => Vector3.DistanceSquared(At(v), At(a))).First();
        var line = At(b) - At(a);
        var c = held.OrderByDescending(v => Vector3.Cross(line, At(v) - At(a)).LengthSquared()).First();
        return Vector3.Cross(line, At(c) - At(a)).LengthSquared() < 1e-12f ? null : [a, b, c];
    }

    /// <summary>The move from rest to drawn for the triple's frame (row vectors: rest point × matrix = drawn point).</summary>
    public static Matrix4x4 Follow(float[] rest, float[] drawn, int[] triple)
    {
        if (!Matrix4x4.Invert(Frame(rest, triple), out var fromRest))
            return Matrix4x4.Identity;
        return fromRest * Frame(drawn, triple);
    }

    private static Matrix4x4 Frame(float[] p, int[] t)
    {
        Vector3 At(int v) => new(p[v * 3], p[v * 3 + 1], p[v * 3 + 2]);
        var origin = At(t[0]);
        var x = Vector3.Normalize(At(t[1]) - origin);
        var z = Vector3.Normalize(Vector3.Cross(x, At(t[2]) - origin));
        var y = Vector3.Cross(z, x);
        return new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, origin.X, origin.Y, origin.Z, 1);
    }
}
