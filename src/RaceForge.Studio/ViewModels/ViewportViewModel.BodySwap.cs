using System.Numerics;
using CommunityToolkit.Mvvm.Input;
using RaceForge.Studio.Formats;
using RaceForge.Studio.Services;

namespace RaceForge.Studio.ViewModels;

/// <summary>
/// The Swap tab: a second 3D view shows the model to take a body part from (any race, creature or retail model). A
/// preset picks a region by its bones (Full head, an arm, a foot...) or by its geosets (hair, beard: every style), or
/// triangles are picked by hand on the wireframe. Replace puts that part on the body on screen: the same region of the
/// body is taken out, the new part follows the body's bones, and its open edge is joined to the hole.
/// </summary>
public sealed partial class ViewportViewModel
{
    private ViewportViewModel? _donor;
    private GameModelPickerViewModel? _donorPicker;
    private HashSet<int> _swapSelection = [];
    private BodyRegion? _swapRegion;
    private bool _swapRemoveRegion = true;
    private bool _swapBrush;
    private bool _swapBrushRemove;
    private double _swapBrushSize = 0.05;
    private ModelMesh? _swapHighlight;
    private SkeletonDonor.Suggestion _swapRace = SkeletonDonor.VanillaRaces[0];
    private bool _swapBusy;
    private string _bodySwapStatus = "Pick the race or model to take a body part from. It shows in the view above the presets.";
    private IRelayCommand? _loadSwapRace, _clearSwap, _replaceOnBody, _swapRegionCommand;

    /// <summary>The swap panel's second view, which shows the model parts are taken from.</summary>
    public bool IsDonor { get; }

    public ViewportViewModel Donor
    {
        get
        {
            if (_donor is null)
            {
                _donor = new ViewportViewModel(_session, donor: true);
                _donor.SceneChanged += () => DonorChanged?.Invoke();
            }
            return _donor;
        }
    }

    /// <summary>The donor view should redraw: a new model, its textures, or the selection.</summary>
    public event Action? DonorChanged;

    public static IReadOnlyList<GameFolder> DonorFolders { get; } =
    [
        new("Playable races", "character/"),
        new("Creatures", "creature/"),
        new("Everything", ""),
    ];

    public GameModelPickerViewModel DonorPicker => _donorPicker ??= new(_session, DonorFolders, (local, _) => OpenDonor(local), (local, _) => OpenDonor(local),
        "Use as donor", "Or search the client's models (retail too) and click one: it opens in the view above.") { ShowPreview = false };

    public IReadOnlyList<SkeletonDonor.Suggestion> SwapRaces => SkeletonDonor.VanillaRaces;

    public SkeletonDonor.Suggestion SelectedSwapRace
    {
        get => _swapRace;
        set
        {
            if (value is not null)
                SetProperty(ref _swapRace, value);
        }
    }

    public sealed record RegionChoice(BodyRegion Region, string Label);

    public IReadOnlyList<RegionChoice> SwapRegions { get; } = BodyRegions.All.Select(item => new RegionChoice(item.Region, item.Label)).ToList();

    public IRelayCommand LoadSwapRaceCommand => _loadSwapRace ??= new RelayCommand(() => _ = LoadSwapRaceAsync());
    public IRelayCommand ClearSwapSelectionCommand => _clearSwap ??= new RelayCommand(() => SelectSwapRegion(null));
    public IRelayCommand ReplaceOnBodyCommand => _replaceOnBody ??= new RelayCommand(() => ReplaceOnBody());
    public IRelayCommand SwapRegionCommand => _swapRegionCommand ??= new RelayCommand<RegionChoice>(choice => SelectSwapRegion(choice?.Region));

    /// <summary>Remove the same region from the body before the new part goes on.</summary>
    public bool SwapRemoveRegion { get => _swapRemoveRegion; set => SetProperty(ref _swapRemoveRegion, value); }

    /// <summary>Dragging on the donor view adds triangles under the brush to the selection.</summary>
    public bool SwapBrush { get => _swapBrush; set => SetProperty(ref _swapBrush, value); }

    /// <summary>The brush takes triangles out of the selection instead.</summary>
    public bool SwapBrushRemove { get => _swapBrushRemove; set => SetProperty(ref _swapBrushRemove, value); }

    /// <summary>Brush radius, as a share of the donor's height.</summary>
    public double SwapBrushSize { get => _swapBrushSize; set => SetProperty(ref _swapBrushSize, Math.Clamp(value, 0.005, 0.3)); }

    public string BodySwapStatus { get => _bodySwapStatus; private set => SetProperty(ref _bodySwapStatus, value); }

    /// <summary>The selected triangles drawn over the donor, lifted a little off its skin so they show.</summary>
    public ModelMesh? SwapHighlight => _swapHighlight;

    public string SwapSelectionSummary
    {
        get
        {
            if (_swapSelection.Count == 0)
                return "Nothing is selected.";
            var shown = _swapHighlight is null ? 0 : _swapHighlight.Indices.Length / 3;
            var name = _swapRegion is { } region ? BodyRegions.Label(region) : "Hand-picked";
            return $"{name}: {_swapSelection.Count:N0} triangles" + (shown < _swapSelection.Count ? $" ({_swapSelection.Count - shown:N0} of them in choices not shown, such as other hair styles, sleeves or gloves)." : ".")
                + (Donor.Mesh is { } donor && IsRetail(donor) ? " A retail model gives the look on show: choose its hair and face on the Model tab's look choices first if you want others." : "");
        }
    }

    private async Task LoadSwapRaceAsync()
    {
        if (_swapBusy)
            return;
        var ready = ModelFiles.EnsureCasc(_session);
        if (!ready.Ok)
        {
            BodySwapStatus = ready.Message;
            return;
        }
        _swapBusy = true;
        var race = _swapRace;
        BodySwapStatus = $"Fetching {race.ClientPath}.";
        var result = await Task.Run(() => ModelFiles.OpenCasc(_session.Casc, race.ClientPath));
        _swapBusy = false;
        if (result.ModelPath is null)
        {
            BodySwapStatus = $"{race.Label} was not found in this client. {result.Message}";
            return;
        }
        OpenDonor(result.ModelPath);
    }

    /// <summary>Shows a model in the donor view and clears the selection.</summary>
    public string OpenDonor(string path)
    {
        Donor._path = path;
        Donor.Load(path);
        _swapRegion = null;
        _swapSelection = [];
        RefreshSwapHighlight();
        var mesh = Donor.Mesh;
        BodySwapStatus = mesh is null
            ? Donor.Detail
            : mesh.Bones.Count == 0
                ? $"{Path.GetFileName(path)} has no bones, so a part taken from it could not follow the body. Pick another model."
                : $"{Path.GetFileName(path)}: {mesh.IndexCount / 3:N0} triangles, {mesh.Bones.Count} bones. Pick a preset, or turn on Select by hand and drag over the model.";
        DonorChanged?.Invoke();
        return BodySwapStatus;
    }

    /// <summary>Selects a preset region on the donor (null clears the selection).</summary>
    public string SelectSwapRegion(BodyRegion? region)
    {
        _swapRegion = region;
        var mesh = Donor.Mesh;
        _swapSelection = region is { } r && mesh is not null ? BodyRegions.Triangles(mesh, r) : [];
        // A retail model's customization geosets mean nothing to the 3.3.5 client, so only the look on show is taken.
        if (mesh is not null && IsRetail(mesh))
        {
            var drawn = DrawnTriangles(Donor);
            _swapSelection.RemoveWhere(t => !drawn.Contains(TriangleKey.From(mesh.Indices[t], mesh.Indices[t + 1], mesh.Indices[t + 2])));
        }
        RefreshSwapHighlight();
        if (region is { } chosen && mesh is not null && _swapSelection.Count == 0)
            BodySwapStatus = $"This model has no {Lower(BodyRegions.Label(chosen))} to take: "
                + (chosen is BodyRegion.Hair or BodyRegion.Beard ? "it has no such geosets." : "its skeleton lacks the bones that mark it. Select by hand instead.");
        else
            BodySwapStatus = SwapSelectionSummary;
        return BodySwapStatus;
    }

    /// <summary>The brush at a point on the donor (in its model space): adds or removes the triangles within reach.</summary>
    public void BrushDonor(Vector3 point)
    {
        var mesh = Donor.Mesh;
        if (mesh is null)
            return;
        var positions = Donor.DrawPositions ?? mesh.Positions;
        var drawn = DrawnTriangles(Donor);
        var reach = (float)_swapBrushSize * Math.Max(1e-4f, mesh.BoundsMax.Z - mesh.BoundsMin.Z);
        var changed = false;
        for (var i = 0; i + 2 < mesh.Indices.Length; i += 3)
        {
            if (!drawn.Contains(TriangleKey.From(mesh.Indices[i], mesh.Indices[i + 1], mesh.Indices[i + 2])))
                continue;
            var center = (Corner(positions, mesh.Indices[i]) + Corner(positions, mesh.Indices[i + 1]) + Corner(positions, mesh.Indices[i + 2])) / 3f;
            if (Vector3.Distance(center, point) > reach)
                continue;
            changed |= _swapBrushRemove ? _swapSelection.Remove(i) : _swapSelection.Add(i);
        }
        if (!changed)
            return;
        RefreshSwapHighlight();
        BodySwapStatus = SwapSelectionSummary;
    }

    /// <summary>
    /// Puts the selected part of the donor on the body on screen. With a preset and Remove on, the same region of the
    /// body is left out and the new part's edge is joined to the hole. Every geoset is kept, so hair styles and the
    /// other character-creation choices of both models still work. The result is a new model in the project.
    /// </summary>
    public string ReplaceOnBody()
    {
        if (_mesh is null || string.IsNullOrWhiteSpace(_path))
            return BodySwapStatus = "Open the body that gets the new part in the main view first.";
        if (_mesh.Bones.Count == 0)
            return BodySwapStatus = "The body on screen has no bones. Borrow a skeleton first (Skeleton tab).";
        if (Donor.Mesh is null)
            return BodySwapStatus = "Pick the model to take a part from first.";
        if (_swapSelection.Count == 0)
            return BodySwapStatus = "Select a part of the donor first: a preset, or Select by hand.";
        if (Donor._partsWaiting)
            return BodySwapStatus = "The donor's textures are still loading from the WoW client. Press Replace again in a moment.";
        var retail = IsRetail(Donor.Mesh);
        var took = Donor.TakeParts(triangles: _swapSelection);
        if (_session.TakenParts is not { Parts.Count: > 0 })
            return BodySwapStatus = took;
        var region = _swapRegion;
        var remove = _swapRemoveRegion && region is { } r ? BodyRegions.Triangles(_mesh, r) : null;
        var rigid = Placement(Donor.Mesh!, _mesh, region, _swapSelection);
        var said = AddTakenParts(true, () => StartCombine(dropHidden: false, remove, keepGeosets: region is not null && !retail,
            weld: remove is { Count: > 0 } && region is { } cut && BodyRegions.CutsSkin(cut), rigid));
        OnPropertyChanged(nameof(TakenSummary));
        OnPropertyChanged(nameof(HasTaken));
        OnPropertyChanged(nameof(CanRefit));
        var removed = remove is null ? "" : $"{remove.Count:N0} triangles of the body's {Lower(BodyRegions.Label(region!.Value))} were taken out. ";
        return BodySwapStatus = removed + said;
    }

    private void RefreshSwapHighlight()
    {
        var mesh = Donor.Mesh;
        if (mesh is null || _swapSelection.Count == 0)
            _swapHighlight = null;
        else
        {
            var positions = Donor.DrawPositions ?? mesh.Positions;
            var normals = Donor.DrawNormals ?? mesh.Normals;
            var drawn = DrawnTriangles(Donor);
            var lift = 0.004f * Math.Max(1e-4f, mesh.BoundsMax.Z - mesh.BoundsMin.Z);
            var lifted = new float[positions.Length];
            for (var i = 0; i < positions.Length; i++)
                lifted[i] = positions[i] + (i < normals.Length ? normals[i] * lift : 0);
            var indices = new List<uint>();
            foreach (var t in _swapSelection.Order())
            {
                if (t + 2 >= mesh.Indices.Length || !drawn.Contains(TriangleKey.From(mesh.Indices[t], mesh.Indices[t + 1], mesh.Indices[t + 2])))
                    continue;
                indices.Add(mesh.Indices[t]);
                indices.Add(mesh.Indices[t + 1]);
                indices.Add(mesh.Indices[t + 2]);
            }
            _swapHighlight = indices.Count == 0 ? null : new ModelMesh
            {
                SourcePath = "",
                SkinPath = "",
                Name = "selection",
                Version = 0,
                Positions = lifted,
                Normals = normals,
                Indices = indices.ToArray(),
                BoundsMin = mesh.BoundsMin,
                BoundsMax = mesh.BoundsMax,
                Sequences = [],
                Bones = [],
                Uvs = [],
                BoneWeights = [],
                BoneIndices = [],
                Notes = []
            };
        }
        OnPropertyChanged(nameof(SwapHighlight));
        OnPropertyChanged(nameof(SwapSelectionSummary));
        DonorChanged?.Invoke();
    }

    /// <summary>
    /// Where the part goes as one piece: the donor region's joint onto the body's (a preset's own joint; for a hand-picked
    /// part, the nearest key bone above it that both skeletons have), sized by how big that region is on each model.
    /// Null when the joints cannot be found, so the part follows bone by bone instead.
    /// </summary>
    private static RigidPlacement? Placement(ModelMesh donor, ModelMesh body, BodyRegion? region, IReadOnlySet<int> selection)
    {
        float Floor(ModelMesh m) => m.BoundsMin.Z;
        float Height(ModelMesh m) => Math.Max(1e-4f, m.BoundsMax.Z - m.BoundsMin.Z);
        int? donorRoot, bodyRoot;
        if (region is { } r)
        {
            donorRoot = BodyRegions.Root(donor.Bones, r, Floor(donor), Height(donor));
            bodyRoot = BodyRegions.Root(body.Bones, r, Floor(body), Height(body));
        }
        else
        {
            var keys = body.Bones.Where(bone => bone.KeyBoneId >= 0).Select(bone => bone.KeyBoneId).ToHashSet();
            var counts = new Dictionary<int, int>();
            foreach (var t in selection)
            {
                for (var k = 0; k < 3; k++)
                {
                    var v = (int)donor.Indices[t + k];
                    if (v * 4 + 3 >= donor.BoneWeights.Length)
                        continue;
                    var best = 0;
                    for (var j = 1; j < 4; j++)
                    {
                        if (donor.BoneWeights[v * 4 + j] > donor.BoneWeights[v * 4 + best])
                            best = j;
                    }
                    int bone = donor.BoneIndices[v * 4 + best];
                    counts[bone] = counts.GetValueOrDefault(bone) + 1;
                }
            }
            donorRoot = null;
            if (counts.Count > 0)
            {
                var steps = 0;
                for (var b = counts.MaxBy(pair => pair.Value).Key; b >= 0 && b < donor.Bones.Count && steps++ < 512; b = donor.Bones[b].ParentIndex)
                {
                    if (keys.Contains(donor.Bones[b].KeyBoneId))
                    {
                        donorRoot = b;
                        break;
                    }
                }
            }
            bodyRoot = donorRoot is int d ? body.Bones.FirstOrDefault(bone => bone.KeyBoneId == donor.Bones[d].KeyBoneId)?.Index : null;
        }
        if (donorRoot is not int dr || bodyRoot is not int br)
            return null;
        var donorAnchor = donor.Bones[dr].Pivot;
        var bodyAnchor = body.Bones[br].Pivot;
        var scale = Height(body) / Height(donor);
        if (region is { } measured
            && BodyRegions.Spread(donor, BodyRegions.Triangles(donor, BodyRegions.Measure(measured)), donorAnchor) is { } ds
            && BodyRegions.Spread(body, BodyRegions.Triangles(body, BodyRegions.Measure(measured)), bodyAnchor) is { } bs && ds > 1e-5f)
            scale = bs / ds;
        scale = Math.Clamp(float.IsFinite(scale) ? scale : 1f, 0.25f, 4f);
        var allowed = region is { } a
            ? BodyRegions.Bones(body.Bones, a is BodyRegion.Hair or BodyRegion.Beard ? BodyRegion.Head : a, Floor(body), Height(body))
            : BodyRegions.Subtree(body.Bones, br);
        return new RigidPlacement(donorAnchor, bodyAnchor, scale, PartGraft.MapNearest(donor.Bones, body.Bones, donorAnchor, bodyAnchor, scale, allowed));
    }

    /// <summary>"Full head" reads "full head" mid-sentence; "L arm" stays as it is.</summary>
    private static string Lower(string label) => label.Length > 1 && label[1] == ' ' ? label : label.ToLowerInvariant();

    /// <summary>A model newer than 3.3.5's version 264 (retail, Classic): its geoset ids follow other rules.</summary>
    private static bool IsRetail(ModelMesh mesh) => mesh.Version > 264;

    private static HashSet<TriangleKey> DrawnTriangles(ViewportViewModel view)
    {
        var indices = view.DrawIndices ?? view.Mesh?.Indices ?? [];
        var set = new HashSet<TriangleKey>();
        for (var i = 0; i + 2 < indices.Length; i += 3)
            set.Add(TriangleKey.From(indices[i], indices[i + 1], indices[i + 2]));
        return set;
    }

    private static Vector3 Corner(float[] positions, uint index) =>
        (int)index * 3 + 2 < positions.Length ? new Vector3(positions[index * 3], positions[index * 3 + 1], positions[index * 3 + 2]) : Vector3.Zero;
}
