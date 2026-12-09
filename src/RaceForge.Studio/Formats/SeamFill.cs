using System.Numerics;

namespace RaceForge.Studio.Formats;

/// <summary>
/// The open edges of a body's skin. Vertices at the same spot count as one (a texture seam splits a vertex in two), so
/// an edge is open only when no triangle goes back along it. Each closed run of open edges is a loop; a swapped-in part
/// leaves one loop on its rim and one on the body's hole, and the gap between them is what Bridge fills.
/// </summary>
public sealed class SeamNet
{
    private readonly float[] _positions;

    public int[] Canon { get; }
    public List<List<int>> Members { get; } = [];
    public List<Vector3> Pos { get; } = [];
    public HashSet<(int A, int B)> Boundary { get; }
    public int[] LoopOf { get; }
    public int LoopCount { get; }

    /// <param name="triangleStarts">First index of each triangle to look at (the skin that shows).</param>
    /// <param name="quantum">Positions closer than this on every axis are one vertex.</param>
    public SeamNet(float[] positions, uint[] indices, IEnumerable<int> triangleStarts, float quantum)
    {
        _positions = positions;
        Canon = new int[positions.Length / 3];
        Array.Fill(Canon, -1);
        var cells = new Dictionary<(long, long, long), int>();
        quantum = MathF.Max(quantum, 1e-7f);
        int Id(uint v)
        {
            if (Canon[v] >= 0)
                return Canon[v];
            var p = Corner(v);
            var key = ((long)MathF.Round(p.X / quantum), (long)MathF.Round(p.Y / quantum), (long)MathF.Round(p.Z / quantum));
            if (!cells.TryGetValue(key, out var id))
            {
                id = Pos.Count;
                cells[key] = id;
                Pos.Add(p);
                Members.Add([]);
            }
            Canon[v] = id;
            Members[id].Add((int)v);
            return id;
        }
        var edges = new HashSet<(int, int)>();
        foreach (var t in triangleStarts)
        {
            if (t + 2 >= indices.Length)
                continue;
            int a = Id(indices[t]), b = Id(indices[t + 1]), c = Id(indices[t + 2]);
            if (a == b || b == c || a == c)
                continue;
            edges.Add((a, b));
            edges.Add((b, c));
            edges.Add((c, a));
        }
        Boundary = edges.Where(edge => !edges.Contains((edge.Item2, edge.Item1))).Select(edge => (edge.Item1, edge.Item2)).ToHashSet();

        var parent = Enumerable.Range(0, Pos.Count).ToArray();
        int Find(int x)
        {
            while (parent[x] != x)
                x = parent[x] = parent[parent[x]];
            return x;
        }
        foreach (var (a, b) in Boundary)
            parent[Find(a)] = Find(b);
        LoopOf = new int[Pos.Count];
        Array.Fill(LoopOf, -1);
        var numbers = new Dictionary<int, int>();
        foreach (var v in Boundary.SelectMany(edge => new[] { edge.A, edge.B }))
        {
            var root = Find(v);
            if (!numbers.TryGetValue(root, out var n))
                numbers[root] = n = numbers.Count;
            LoopOf[v] = n;
        }
        LoopCount = numbers.Count;
    }

    private Vector3 Corner(uint v) => new(_positions[v * 3], _positions[v * 3 + 1], _positions[v * 3 + 2]);

    public IEnumerable<int> BoundaryVertices => Boundary.SelectMany(edge => new[] { edge.A, edge.B }).Distinct();

    /// <summary>The boundary vertex nearest <paramref name="point"/> (or any vertex when none is within <paramref name="reach"/>).</summary>
    public int Nearest(Vector3 point, float reach)
    {
        var best = -1;
        var bestDistance = float.MaxValue;
        foreach (var v in BoundaryVertices)
        {
            var d = Vector3.DistanceSquared(Pos[v], point);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = v;
            }
        }
        if (best >= 0 && bestDistance <= reach * reach)
            return best;
        for (var v = 0; v < Pos.Count; v++)
        {
            var d = Vector3.DistanceSquared(Pos[v], point);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = v;
            }
        }
        return best;
    }

    /// <summary>
    /// Fills the gaps between different loops with triangles, advancing from the shortest span: an open edge a to b takes
    /// the vertex c of another loop (within <paramref name="reach"/>) that makes the shortest triangle, until the loops
    /// have zipped together. <paramref name="focus"/>, when given, limits it to gaps that touch a loop it accepts.
    /// Returns the triangles by canonical vertex, wound against the open edge, and how many open edges are left.
    /// </summary>
    public (List<(int A, int B, int C)> Triangles, int Left) Bridge(float reach, Func<int, bool>? focus = null, int limit = 6000)
    {
        var open = new HashSet<(int, int)>(Boundary);
        var made = new List<(int, int, int)>();
        var seen = new HashSet<(int, int, int)>();
        var reach2 = reach * reach;
        for (var step = 0; step < limit && open.Count > 0; step++)
        {
            var vertices = open.SelectMany(edge => new[] { edge.Item1, edge.Item2 }).Distinct().ToList();
            (int A, int B, int C)? best = null;
            var bestScore = float.MaxValue;
            foreach (var (a, b) in open)
            {
                int la = LoopOf[a], lb = LoopOf[b];
                var mid = (Pos[a] + Pos[b]) * 0.5f;
                foreach (var c in vertices)
                {
                    if (c == a || c == b)
                        continue;
                    var lc = LoopOf[c];
                    if (lc == la && lc == lb)
                        continue;
                    if (focus is not null && !(focus(la) || focus(lb) || focus(lc)))
                        continue;
                    if (Vector3.DistanceSquared(Pos[c], mid) > reach2)
                        continue;
                    var score = Vector3.DistanceSquared(Pos[c], Pos[a]) + Vector3.DistanceSquared(Pos[c], Pos[b]);
                    if (score >= bestScore)
                        continue;
                    var key = Sorted(a, b, c);
                    if (seen.Contains(key))
                        continue;
                    best = (b, a, c);
                    bestScore = score;
                }
            }
            if (best is not { } t)
                break;
            seen.Add(Sorted(t.A, t.B, t.C));
            made.Add(t);
            Toggle(open, t.A, t.B);
            Toggle(open, t.B, t.C);
            Toggle(open, t.C, t.A);
        }
        return (made, open.Count);
    }

    private static (int, int, int) Sorted(int a, int b, int c)
    {
        var l = new[] { a, b, c };
        Array.Sort(l);
        return (l[0], l[1], l[2]);
    }

    /// <summary>A triangle's directed edge cancels the open edge that goes the other way, else it becomes open itself.</summary>
    private static void Toggle(HashSet<(int, int)> open, int a, int b)
    {
        if (!open.Remove((b, a)))
            open.Add((a, b));
    }

    /// <summary>The point of triangle abc nearest p.</summary>
    public static Vector3 ClosestOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        var ab = b - a;
        var ac = c - a;
        var ap = p - a;
        float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
        if (d1 <= 0 && d2 <= 0)
            return a;
        var bp = p - b;
        float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
        if (d3 >= 0 && d4 <= d3)
            return b;
        var vc = d1 * d4 - d3 * d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0)
            return a + ab * (d1 / (d1 - d3));
        var cp = p - c;
        float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
        if (d6 >= 0 && d5 <= d6)
            return c;
        var vb = d5 * d2 - d1 * d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0)
            return a + ac * (d2 / (d2 - d6));
        var va = d3 * d6 - d5 * d4;
        if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0)
            return b + (c - b) * ((d4 - d3) / ((d4 - d3) + (d5 - d6)));
        var denominator = 1f / (va + vb + vc);
        return a + ab * (vb * denominator) + ac * (vc * denominator);
    }
}
