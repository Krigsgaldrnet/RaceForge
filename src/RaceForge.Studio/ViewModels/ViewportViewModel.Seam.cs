using System.Numerics;
using CommunityToolkit.Mvvm.Input;
using RaceForge.Studio.Formats;
using RaceForge.Studio.Models;
using RaceForge.Studio.Services;

namespace RaceForge.Studio.ViewModels;

/// <summary>
/// The Swap tab's "Mend the seam": a part swapped onto a body can leave a gap where its edge does not meet the body's.
/// Close the gaps fills them with new triangles that wear the body's skin; by hand, click points on the gap's edge and
/// connect one onto another, add a triangle between three, or delete the triangle under a click. Every step writes a
/// new body (the one on screen is not changed), and Undo opens the one before.
/// </summary>
public sealed partial class ViewportViewModel
{
    /// <summary>A step that rewrites the body asks the view to keep its camera when the new body appears.</summary>
    public event Action? KeepCameraRequested;

    private SeamNet? _seamNet;
    private ModelMesh? _seamNetMesh;
    private string? _seamAddedPath;
    private int _seamAddedCount;
    private readonly List<int> _seamPicks = [];
    private readonly Stack<string> _seamHistory = [];
    private bool _seamPicking, _seamShowGaps = true, _seamDelete;
    private double _seamReach = 0.05;
    private string _seamStatus = "Replace a part first, or open a body that has a gap. Then Close the gaps, or pick points by hand.";
    private IRelayCommand? _seamClose, _seamConnect, _seamTriangle, _seamClear, _seamUndo;
    private ModelMesh? _seamGapMesh, _seamPickMesh;

    public bool SeamPicking
    {
        get => _seamPicking;
        set
        {
            if (!SetProperty(ref _seamPicking, value))
                return;
            if (value)
                StopTools();
            _seamPicking = value;
            OnPropertyChanged(nameof(ToolWantsPointer));
            SeamStatus = value
                ? _seamDelete
                    ? "Click a triangle to delete it. Alt-drag turns the view."
                    : "Click the points along the gap's edge: the first, then the one it goes to. Alt-drag turns the view."
                : SeamStatus;
            RefreshSeamMarks();
        }
    }

    public bool SeamDelete
    {
        get => _seamDelete;
        set
        {
            if (SetProperty(ref _seamDelete, value) && _seamPicking)
                SeamStatus = value ? "Click a triangle to delete it. Alt-drag turns the view." : "Click the points along the gap's edge.";
        }
    }

    public bool SeamShowGaps
    {
        get => _seamShowGaps;
        set
        {
            if (SetProperty(ref _seamShowGaps, value))
                RefreshSeamMarks();
        }
    }

    /// <summary>How far, as a part of the body's height, a gap can be from one side to the other and still be closed.</summary>
    public double SeamReach { get => _seamReach; set => SetProperty(ref _seamReach, Math.Clamp(value, 0.005, 0.2)); }

    public string SeamStatus { get => _seamStatus; private set => SetProperty(ref _seamStatus, value); }

    public const int SwapTabIndex = 8;
    private IRelayCommand? _showSwapTab;

    /// <summary>The toolbar's way to the Swap tab, which sits among the Inspector's tabs.</summary>
    public IRelayCommand ShowSwapTabCommand => _showSwapTab ??= new RelayCommand(() => InspectorTab = SwapTabIndex);

    public IRelayCommand SeamCloseCommand => _seamClose ??= new RelayCommand(() => SeamClose());
    public IRelayCommand SeamConnectCommand => _seamConnect ??= new RelayCommand(() => SeamConnect());
    public IRelayCommand SeamTriangleCommand => _seamTriangle ??= new RelayCommand(() => SeamAddTriangle());
    public IRelayCommand SeamClearCommand => _seamClear ??= new RelayCommand(() =>
    {
        _seamPicks.Clear();
        RefreshSeamMarks();
        SeamStatus = "Points cleared.";
    });
    public IRelayCommand SeamUndoCommand => _seamUndo ??= new RelayCommand(() => SeamUndo());

    /// <summary>The swapped model's added parts are the last submeshes: gaps next to them are the ones to close.</summary>
    private void RememberAddedParts(string modelPath, int count)
    {
        _seamAddedPath = modelPath;
        _seamAddedCount = count;
    }

    private float SeamHeight => _mesh is null ? 1f : Math.Max(1e-4f, _mesh.BoundsMax.Z - _mesh.BoundsMin.Z);

    private SeamNet? Net()
    {
        if (_mesh is null)
            return null;
        if (ReferenceEquals(_seamNetMesh, _mesh) && _seamNet is not null)
            return _seamNet;
        var drawn = DrawnTriangles(this);
        var starts = new List<int>();
        foreach (var part in _mesh.Submeshes.Where(part => part.Id == 0))
        {
            for (var i = part.IndexStart; i + 2 < part.IndexStart + part.IndexCount && i + 2 < _mesh.Indices.Length; i += 3)
            {
                if (drawn.Contains(TriangleKey.From(_mesh.Indices[i], _mesh.Indices[i + 1], _mesh.Indices[i + 2])))
                    starts.Add(i);
            }
        }
        _seamNetMesh = _mesh;
        _seamNet = new SeamNet(_mesh.Positions, _mesh.Indices, starts, SeamHeight * 2e-5f);
        _seamPicks.Clear();
        return _seamNet;
    }

    /// <summary>Per vertex, the first submesh that draws it (-1 when none).</summary>
    private int[] VertexSubmesh()
    {
        var owner = new int[_mesh!.Positions.Length / 3];
        Array.Fill(owner, -1);
        foreach (var part in _mesh.Submeshes)
        {
            for (var i = part.IndexStart; i < part.IndexStart + part.IndexCount && i < _mesh.Indices.Length; i++)
            {
                var v = (int)_mesh.Indices[i];
                if (v < owner.Length && (owner[v] < 0 || part.Index < owner[v]))
                    owner[v] = part.Index;
            }
        }
        return owner;
    }

    private int TextureOfSubmesh(int submesh) =>
        submesh >= 0 && submesh < _mesh!.SubmeshMaterials.Count ? Math.Max(0, _mesh.SubmeshMaterials[submesh].TextureIndex) : 0;

    /// <summary>The loops that touch a part added by the last swap; every loop when the body was not swapped here.</summary>
    private Func<int, bool>? FocusLoops(SeamNet net)
    {
        if (_mesh is null || _seamAddedCount <= 0 || !string.Equals(_seamAddedPath, _path, StringComparison.OrdinalIgnoreCase))
            return null;
        var first = _mesh.Submeshes.Count - _seamAddedCount;
        if (first <= 0)
            return null;
        var added = _mesh.Submeshes.Skip(first).Select(part => part.Index).ToHashSet();
        var owner = VertexSubmesh();
        var loops = new HashSet<int>();
        foreach (var v in net.BoundaryVertices)
        {
            if (net.Members[v].Any(member => member < owner.Length && added.Contains(owner[member])))
                loops.Add(net.LoopOf[v]);
        }
        return loops.Contains;
    }

    /// <summary>Fills the gaps between the swapped part and the body (or between any two open rims within reach).</summary>
    public string SeamClose(double? reach = null)
    {
        var net = Net();
        if (net is null)
            return SeamStatus = "Open a body first.";
        if (net.Boundary.Count == 0)
            return SeamStatus = "There is no open edge on this body's skin: nothing to close.";
        var span = (float)(reach ?? _seamReach) * SeamHeight;
        var (made, left) = net.Bridge(span, FocusLoops(net));
        if (made.Count == 0)
            return SeamStatus = $"No gap was found within reach ({span:0.###}). The skin has {net.LoopCount} open rims; raise Reach, or connect points by hand.";
        var owner = VertexSubmesh();
        var tris = made.Select(t => Strip(net, owner, t.A, t.B, t.C)).ToList();
        var said = SeamWrite([], tris, $"Closed the gap with {made.Count} triangles" + (left > 0 ? $"; {left} open edges are left (raise Reach, or connect them by hand)" : "; no open edge is left") + ".");
        return said;
    }

    /// <summary>One new triangle between three vertices, in the texture of the body side and with its colors.</summary>
    private SeamTri Strip(SeamNet net, int[] owner, int a, int b, int c)
    {
        var corners = new[] { net.Members[a][0], net.Members[b][0], net.Members[c][0] };
        var homeCorner = corners.OrderBy(v => owner[v] < 0 ? int.MaxValue : owner[v]).First();
        var texture = TextureOfSubmesh(owner[homeCorner]);
        var home = corners.Where(v => TextureOfSubmesh(owner[v]) == texture).ToList();
        var result = new SeamCorner[3];
        for (var k = 0; k < 3; k++)
        {
            var v = corners[k];
            var uvFrom = home.Contains(v) ? v : home.MinBy(h => Vector3.DistanceSquared(Vertex(h), Vertex(v)));
            result[k] = new SeamCorner(v, null, null, uvFrom);
        }
        return new SeamTri(result, texture);
    }

    private Vector3 Vertex(int v) => new(_mesh!.Positions[v * 3], _mesh.Positions[v * 3 + 1], _mesh.Positions[v * 3 + 2]);

    /// <summary>Selects the point nearest a click (model space); a fourth pick starts over.</summary>
    public void SeamPickAt(Vector3 point)
    {
        var net = Net();
        if (net is null || _mesh is null)
            return;
        if (_seamDelete)
        {
            SeamDeleteAt(point);
            return;
        }
        var nearest = net.Nearest(point, SeamHeight * 0.03f);
        if (nearest < 0)
            return;
        if (_seamPicks.Count >= 3)
            _seamPicks.Clear();
        if (!_seamPicks.Contains(nearest))
            _seamPicks.Add(nearest);
        RefreshSeamMarks();
        SeamStatus = _seamPicks.Count switch
        {
            1 => "1 point picked. Pick a second to Connect the first onto it, or a second and third for Add triangle.",
            2 => "2 points picked. Connect puts the first exactly onto the second (no gap between them); a third makes a triangle.",
            _ => "3 points picked. Add triangle joins them."
        };
    }

    /// <summary>Moves the first picked point onto the second: every triangle that used it now meets the second.</summary>
    public string SeamConnect()
    {
        var net = Net();
        if (net is null || _mesh is null)
            return SeamStatus = "Open a body first.";
        if (_seamPicks.Count < 2)
            return SeamStatus = "Pick two points first: the one to move, then the one it goes onto.";
        var from = _seamPicks[0];
        var to = _seamPicks[1];
        var skinFrom = net.Members[to][0];
        var moved = new List<int>();
        var tris = new List<SeamTri>();
        var owner = VertexSubmesh();
        for (var i = 0; i + 2 < _mesh.Indices.Length; i += 3)
        {
            var corners = new[] { (int)_mesh.Indices[i], (int)_mesh.Indices[i + 1], (int)_mesh.Indices[i + 2] };
            if (!corners.Any(v => net.Canon[v] == from))
                continue;
            moved.Add(i);
            tris.Add(new SeamTri(corners.Select(v => net.Canon[v] == from ? new SeamCorner(v, skinFrom, net.Pos[to], v) : new SeamCorner(v, null, null, v)).ToArray(),
                TextureOfSubmesh(owner[corners[0]])));
        }
        if (tris.Count == 0)
            return SeamStatus = "The first point is not on a triangle that shows.";
        return SeamWrite(moved, tris, $"Moved a point onto another; {tris.Count} triangles now meet there.");
    }

    /// <summary>A triangle between the three picked points.</summary>
    public string SeamAddTriangle()
    {
        var net = Net();
        if (net is null || _mesh is null)
            return SeamStatus = "Open a body first.";
        if (_seamPicks.Count < 3)
            return SeamStatus = "Pick three points first.";
        var owner = VertexSubmesh();
        var tri = Strip(net, owner, _seamPicks[0], _seamPicks[1], _seamPicks[2]);
        // Face outward: the way the points' own normals lean.
        var p = tri.Corners.Select(corner => Vertex(corner.Vertex)).ToArray();
        var normal = Vector3.Cross(p[1] - p[0], p[2] - p[0]);
        var lean = tri.Corners.Select(corner => NormalOf(corner.Vertex)).Aggregate(Vector3.Zero, (sum, n) => sum + n);
        if (Vector3.Dot(normal, lean) < 0)
            tri = tri with { Corners = [tri.Corners[0], tri.Corners[2], tri.Corners[1]] };
        return SeamWrite([], [tri], "Added a triangle.");
    }

    private Vector3 NormalOf(int v) => v * 3 + 2 < _mesh!.Normals.Length ? new Vector3(_mesh.Normals[v * 3], _mesh.Normals[v * 3 + 1], _mesh.Normals[v * 3 + 2]) : Vector3.UnitZ;

    /// <summary>Deletes the triangle nearest a point on the surface.</summary>
    public string SeamDeleteAt(Vector3 point)
    {
        if (_mesh is null)
            return SeamStatus = "Open a body first.";
        var drawn = DrawnTriangles(this);
        var best = -1;
        var bestDistance = float.MaxValue;
        for (var i = 0; i + 2 < _mesh.Indices.Length; i += 3)
        {
            if (!drawn.Contains(TriangleKey.From(_mesh.Indices[i], _mesh.Indices[i + 1], _mesh.Indices[i + 2])))
                continue;
            var near = SeamNet.ClosestOnTriangle(point, Vertex((int)_mesh.Indices[i]), Vertex((int)_mesh.Indices[i + 1]), Vertex((int)_mesh.Indices[i + 2]));
            var d = Vector3.DistanceSquared(near, point);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = i;
            }
        }
        if (best < 0)
            return SeamStatus = "No triangle is near that point.";
        return SeamWrite([best], [], "Deleted a triangle.");
    }

    /// <summary>Writes a new body without <paramref name="erase"/> (first indices) and with <paramref name="add"/>, and opens it.</summary>
    private string SeamWrite(IReadOnlyList<int> erase, IReadOnlyList<SeamTri> add, string said)
    {
        if (_mesh is null || string.IsNullOrWhiteSpace(_path))
            return SeamStatus = "Open a body first.";
        if (_mesh.Version != 264)
            return SeamStatus = "Only a 3.3.5 body (version 264) can be mended. Swap or Skeleton make one first.";
        var parts = new List<ExportPart>();
        foreach (var group in add.GroupBy(tri => tri.Texture))
        {
            var list = group.ToList();
            var count = list.Count * 3;
            var positions = new float[count * 3];
            var normals = new float[count * 3];
            var uvs = new float[count * 2];
            var skinning = new byte[count * 8];
            var indices = new uint[count];
            var at = 0;
            foreach (var tri in list)
            {
                foreach (var corner in tri.Corners)
                {
                    var p = corner.Position ?? Vertex(corner.Vertex);
                    positions[at * 3] = p.X;
                    positions[at * 3 + 1] = p.Y;
                    positions[at * 3 + 2] = p.Z;
                    var n = NormalOf(corner.Vertex);
                    normals[at * 3] = n.X;
                    normals[at * 3 + 1] = n.Y;
                    normals[at * 3 + 2] = n.Z;
                    var uv = corner.UvFrom ?? corner.Vertex;
                    uvs[at * 2] = _mesh.Uvs.Length > uv * 2 + 1 ? _mesh.Uvs[uv * 2] : 0;
                    uvs[at * 2 + 1] = _mesh.Uvs.Length > uv * 2 + 1 ? _mesh.Uvs[uv * 2 + 1] : 0;
                    var skin = corner.Skin ?? corner.Vertex;
                    for (var k = 0; k < 4; k++)
                    {
                        skinning[at * 8 + k] = _mesh.BoneWeights.Length > skin * 4 + k ? _mesh.BoneWeights[skin * 4 + k] : (byte)0;
                        skinning[at * 8 + 4 + k] = _mesh.BoneIndices.Length > skin * 4 + k ? _mesh.BoneIndices[skin * 4 + k] : (byte)0;
                    }
                    indices[at] = (uint)at;
                    at++;
                }
            }
            parts.Add(new ExportPart { Positions = positions, Normals = normals, Uvs = uvs, Indices = indices, Skinning = skinning, Texture = "", BodyTexture = group.Key, GeosetId = 0 });
        }
        try
        {
            var combine = StartCombine(dropHidden: false, erase, keepGeosets: true);
            if (combine is null)
                return SeamStatus = SwapStatus;
            var written = GameModelExport.Write(combine.BasePath, FileData, combine.Names, combine.Erased, parts, combine.OutDirectory, combine.Stem, combine.Kinds);
            if (!written.Ok)
                return SeamStatus = written.Message;
            var model = Path.Combine(combine.OutDirectory, combine.Stem + ".m2");
            _seamHistory.Push(_path);
            // The seam strips are submeshes after the added parts; the same loops stay the ones to look at.
            if (string.Equals(_seamAddedPath, _path, StringComparison.OrdinalIgnoreCase))
                RememberAddedParts(model, _seamAddedCount + parts.Count);
            _seamPicks.Clear();
            KeepCameraRequested?.Invoke();
            _session.Selection.Select(new SelectionState { Kind = SelectionKind.Path, Title = Path.GetFileName(model), FullPath = model });
            _session.Log.Info(said + " " + model);
            return SeamStatus = said + $" The new body is {model}; Undo opens the one before.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return SeamStatus = "The body could not be written. " + ex.Message;
        }
    }

    /// <summary>Opens the body from before the last step.</summary>
    public string SeamUndo()
    {
        if (_seamHistory.Count == 0)
            return SeamStatus = "Nothing to undo.";
        var previous = _seamHistory.Pop();
        KeepCameraRequested?.Invoke();
        _session.Selection.Select(new SelectionState { Kind = SelectionKind.Path, Title = Path.GetFileName(previous), FullPath = previous });
        return SeamStatus = "Opened the body from before: " + previous;
    }

    /// <summary>The gaps: how many open rims, and where, for the AI tools and the status line.</summary>
    public string SeamDescribe()
    {
        var net = Net();
        if (net is null)
            return "Open a body first.";
        var focus = FocusLoops(net);
        var lines = net.BoundaryVertices.GroupBy(v => net.LoopOf[v])
            .Select(group =>
            {
                var points = group.Select(v => net.Pos[v]).ToList();
                var center = points.Aggregate(Vector3.Zero, (sum, p) => sum + p) / points.Count;
                var near = focus?.Invoke(group.Key) == true ? " (at an added part)" : "";
                return $"rim {group.Key}: {points.Count} points around {center.X:0.###}, {center.Y:0.###}, {center.Z:0.###}{near}";
            }).ToList();
        return lines.Count == 0 ? "No open rims: the skin is closed." : string.Join("\n", lines);
    }

    /// <summary>Picks the points nearest model-space spots, for the AI tools.</summary>
    public string SeamPickPoints(IReadOnlyList<Vector3> points)
    {
        var net = Net();
        if (net is null)
            return "Open a body first.";
        _seamPicks.Clear();
        foreach (var point in points.Take(3))
        {
            var nearest = net.Nearest(point, SeamHeight * 0.03f);
            if (nearest >= 0 && !_seamPicks.Contains(nearest))
                _seamPicks.Add(nearest);
        }
        RefreshSeamMarks();
        return SeamStatus = $"{_seamPicks.Count} point(s) picked.";
    }

    private void RefreshSeamMarks()
    {
        var net = _seamPicking || _seamShowGaps ? Net() : null;
        var size = SeamHeight * 0.004f;
        _seamGapMesh = net is null || !_seamShowGaps || net.Boundary.Count == 0 ? null : Diamonds(net.BoundaryVertices.Select(v => net.Pos[v]).ToList(), size, "gaps");
        _seamPickMesh = net is null || _seamPicks.Count == 0 ? null : Diamonds(_seamPicks.Select(v => net.Pos[v]).ToList(), size * 2.5f, "picks");
        OnPropertyChanged(nameof(SlotDraws));
        SceneChanged?.Invoke();
    }

    private IEnumerable<SlotDraw> SeamDraws()
    {
        if (_seamGapMesh is not null)
            yield return new SlotDraw("seam:gaps", _seamGapMesh, ModelMatrix);
        if (_seamPickMesh is not null)
            yield return new SlotDraw("seam:picks", _seamPickMesh, ModelMatrix, null, true);
    }

    private static ModelMesh Diamonds(IReadOnlyList<Vector3> centers, float size, string name)
    {
        var positions = new List<float>();
        var indices = new List<uint>();
        var corners = new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ };
        uint[] faces = [0, 2, 4, 2, 1, 4, 1, 3, 4, 3, 0, 4, 2, 0, 5, 1, 2, 5, 3, 1, 5, 0, 3, 5];
        foreach (var center in centers)
        {
            var start = (uint)(positions.Count / 3);
            foreach (var corner in corners)
            {
                var p = center + corner * size;
                positions.AddRange([p.X, p.Y, p.Z]);
            }
            indices.AddRange(faces.Select(f => start + f));
        }
        var normals = new float[positions.Count];
        for (var i = 0; i < normals.Length; i += 3)
            normals[i + 2] = 1;
        return new ModelMesh
        {
            SourcePath = "",
            SkinPath = "",
            Name = name,
            Version = 0,
            Positions = positions.ToArray(),
            Normals = normals,
            Indices = indices.ToArray(),
            BoundsMin = Vector3.Zero,
            BoundsMax = Vector3.One,
            Sequences = [],
            Bones = [],
            Uvs = [],
            BoneWeights = [],
            BoneIndices = [],
            Notes = []
        };
    }
}

/// <summary>One corner of a seam triangle: the body vertex whose normal it takes, optionally another vertex's bone weights and colors, or a spot.</summary>
public sealed record SeamCorner(int Vertex, int? Skin, Vector3? Position, int? UvFrom);

/// <summary>A new triangle and the body texture it wears.</summary>
public sealed record SeamTri(SeamCorner[] Corners, int Texture);
