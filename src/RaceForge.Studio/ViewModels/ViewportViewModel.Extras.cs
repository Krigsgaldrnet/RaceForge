using System.Collections.ObjectModel;
using System.Numerics;
using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using RaceForge.Studio.Formats;
using RaceForge.Studio.Models;
using RaceForge.Studio.Services;

namespace RaceForge.Studio.ViewModels;

/// <summary>An extra model, such as a horn, attached to the body at a point the user clicked.</summary>
public sealed class RaceAsset
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string File { get; set; } = "";
    public bool Placed { get; set; }
    public float[] Position { get; set; } = [0, 0, 0];
    public float[] Normal { get; set; } = [0, 0, 1];
    public int Anchor { get; set; } = -1;
    public int Bone { get; set; } = -1;
    public float Scale { get; set; } = 1;
    public float TurnX { get; set; }
    public float TurnY { get; set; }
    public float TurnZ { get; set; }
    public float Lift { get; set; }
    public bool Align { get; set; } = true;
    public bool Visible { get; set; } = true;
    /// <summary>Added from the Animation tab's effects list.</summary>
    public bool Effect { get; set; }

    public string Label =>
        $"{Id}  {Name}{(Placed ? "" : "  (click the model to place it)")}{(Visible ? "" : "  (hidden)")}{(Bone >= 0 ? $"  bone {Bone}" : "")}";

    public override string ToString() => Label;
}

public sealed record RoleRow(CharacterSlot Slot, string Text, bool Done)
{
    public override string ToString() => Text;
}

public sealed record SoundRow(SoundEvent Event, string Text, bool Done)
{
    public override string ToString() => Text;
}

/// <summary>Attached assets, armor test shapes, the full role and sound lists, and borrowing a skeleton.</summary>
public sealed partial class ViewportViewModel
{
    private Dictionary<int, int> _slotByTexture = new();

    // ---------- armor: test shapes, click to place, the model's own attach points ----------

    private TestShapes.Shape _selectedTestShape = TestShapes.All[0];
    private IRelayCommand? _useTestShape, _useModelAttach;

    public IReadOnlyList<TestShapes.Shape> TestShapeChoices => TestShapes.All;

    public TestShapes.Shape SelectedTestShape
    {
        get => _selectedTestShape;
        set
        {
            if (value is not null)
                SetProperty(ref _selectedTestShape, value);
        }
    }

    public IRelayCommand UseTestShapeCommand => _useTestShape ??= new RelayCommand(UseTestShape);
    public IRelayCommand UseModelAttachCommand => _useModelAttach ??= new RelayCommand(UseModelAttach);

    public bool SlotIsSheath => _selectedSlot.IsSheath;

    private static string DefaultShapeFor(string slotId) => slotId switch
    {
        "head" => "helmet",
        "shoulder" or "shoulder-right" => "shoulder",
        "waist" => "buckle",
        "mainhand" or "ranged" or "sheath-main" or "sheath-hip-left" or "sheath-hip-right" => "sword",
        "offhand" or "sheath-off" or "sheath-shield" => "shield",
        _ => "box"
    };

    private void OnArmorSlotPicked()
    {
        ArmorPicker.SetFolder(GameFolderFor(_selectedSlot.Id));
        var wanted = DefaultShapeFor(_selectedSlot.Id);
        SelectedTestShape = TestShapes.All.First(shape => shape.Id == wanted);
        OnPropertyChanged(nameof(SlotIsSheath));
        OnPropertyChanged(nameof(SlotIsShoulder));
        _placingSecondShoulder = false;
        NotifyArmorFields();
    }

    private void UseTestShape()
    {
        if (_armor is null || _armor.Blocked)
        {
            SlotStatus = _armor?.LastError ?? "Open a project before testing armor. Placements are stored in the project.";
            return;
        }
        var current = _armor.Get(_selectedSlot.Id);
        var scale = current.Scale;
        if (scale == Vector3.One && _mesh is not null)
            scale = new Vector3(MathF.Max(0.01f, _modelSize / 2.2f));
        _armor.Commit(_selectedSlot.Id, current with { ModelPath = _selectedTestShape.Token, Scale = scale });
        if (!_showArmor)
        {
            _showArmor = true;
            OnPropertyChanged(nameof(ShowArmor));
        }
        SlotStatus = $"{_selectedSlot.Label} now shows the test shape \"{_selectedTestShape.Label}\". It is a stand-in for checking the placement and is not a game item. Pick another shape to compare, or load a piece model.";
        SceneChanged?.Invoke();
    }

    private void UseModelAttach()
    {
        if (_mesh is null || string.IsNullOrWhiteSpace(_path))
        {
            SlotStatus = "Load a model first.";
            return;
        }
        var wanted = M2Extras.AttachmentFor(_selectedSlot.Id);
        if (wanted < 0)
        {
            SlotStatus = $"The game has no attach point for {_selectedSlot.Label}. That piece is painted on the body. Use Place on model, or paint it on the Paint tab.";
            return;
        }
        var attachments = M2Extras.Attachments(_path);
        var found = attachments.FirstOrDefault(item => item.Id == wanted);
        if (found is null)
        {
            SlotStatus = attachments.Count == 0
                ? "This model file stores no attach points. Use Place on model and click where the piece should sit."
                : $"This model stores {attachments.Count} attach points and none is \"{M2Extras.AttachmentName(wanted)}\". Use Place on model and click where the piece should sit.";
            return;
        }
        if (!_slotMeshes.ContainsKey(_selectedSlot.Id))
            UseTestShape();
        if (!ReadSlot(out _, out _, out _, out var rx, out var ry, out var rz, out var sx, out var sy, out var sz))
            return;
        WriteSlot(found.Position.X, found.Position.Y, found.Position.Z, rx, ry, rz, sx, sy, sz);
        SlotStatus = $"{_selectedSlot.Label} sits on the model's own \"{found.Name}\" attach point, bone {found.Bone}, at {found.Position.X:0.###}, {found.Position.Y:0.###}, {found.Position.Z:0.###}. The source model was not rewritten.";
    }

    private IRelayCommand<string>? _pickSwatch;

    public IRelayCommand<string> PickSwatchCommand => _pickSwatch ??= new RelayCommand<string>(hex =>
    {
        if (!string.IsNullOrWhiteSpace(hex))
            BrushHex = hex;
    });

    // ---------- attached assets ----------

    private readonly List<RaceAsset> _assets = [];
    private readonly Dictionary<int, ModelMesh> _assetMeshes = new();
    private readonly Dictionary<int, (Vector3 Origin, float Size)> _assetShape = new();
    private readonly Stack<string> _assetUndo = new();
    private RaceAsset? _selectedAsset;
    private string _assetStatus = "Add a model, then click the body where it should sit.";
    private string _assetGamePath = "";
    private DateTime _assetEditTime = DateTime.MinValue;
    private bool _assetLoading;
    private IRelayCommand? _removeAsset, _assetUndoCommand, _mirrorAsset, _addAssetGame;

    public ObservableCollection<RaceAsset> Assets { get; } = [];

    public string AssetStatus { get => _assetStatus; private set => SetProperty(ref _assetStatus, value); }

    public string AssetGamePath { get => _assetGamePath; set => SetProperty(ref _assetGamePath, value ?? ""); }

    public bool HasAsset => _selectedAsset is not null;

    public RaceAsset? SelectedAsset
    {
        get => _selectedAsset;
        set
        {
            if (!SetProperty(ref _selectedAsset, value))
                return;
            NotifyAssetFields();
            SceneChanged?.Invoke();
        }
    }

    public double AssetSize
    {
        get => _selectedAsset is null ? 15 : Math.Round(_selectedAsset.Scale * AssetExtent(_selectedAsset.Id) / _modelSize * 100.0, 1);
        set => EditAsset(asset => asset.Scale = MathF.Max(0.0001f, (float)value / 100f * _modelSize / AssetExtent(asset.Id)));
    }

    public double AssetTurnX { get => _selectedAsset?.TurnX ?? 0; set => EditAsset(asset => asset.TurnX = (float)value); }
    public double AssetTurnY { get => _selectedAsset?.TurnY ?? 0; set => EditAsset(asset => asset.TurnY = (float)value); }
    public double AssetTurnZ { get => _selectedAsset?.TurnZ ?? 0; set => EditAsset(asset => asset.TurnZ = (float)value); }
    public double AssetLift { get => (_selectedAsset?.Lift ?? 0) / _modelSize * 100.0; set => EditAsset(asset => asset.Lift = (float)value / 100f * _modelSize); }
    public bool AssetAlign { get => _selectedAsset?.Align ?? true; set => EditAsset(asset => asset.Align = value); }
    public bool AssetVisible { get => _selectedAsset?.Visible ?? true; set => EditAsset(asset => asset.Visible = value, relist: true); }

    public string AssetSizeLabel => $"{AssetSize:0.#}%";
    public string AssetLiftLabel => $"{Math.Round(AssetLift, 2) + 0.0:0.##}";
    public string AssetTurnXLabel => $"{Math.Round(AssetTurnX) + 0.0:0}°";
    public string AssetTurnYLabel => $"{Math.Round(AssetTurnY) + 0.0:0}°";
    public string AssetTurnZLabel => $"{Math.Round(AssetTurnZ) + 0.0:0}°";

    public IRelayCommand RemoveAssetCommand => _removeAsset ??= new RelayCommand(RemoveAsset);
    public IRelayCommand AssetUndoCommand => _assetUndoCommand ??= new RelayCommand(UndoAsset, () => _assetUndo.Count > 0);
    public IRelayCommand MirrorAssetCommand => _mirrorAsset ??= new RelayCommand(MirrorAsset);
    public IRelayCommand AddAssetFromGameCommand => _addAssetGame ??= new RelayCommand(() => _ = AddAssetFromGameAsync());

    private float AssetExtent(int id) => _assetShape.TryGetValue(id, out var shape) ? MathF.Max(1e-5f, shape.Size) : 1f;

    private string? AssetStorePath()
    {
        var project = _session.Projects.DirectoryPath;
        if (string.IsNullOrWhiteSpace(project) || string.IsNullOrWhiteSpace(_path))
            return null;
        return Path.Combine(project, "Assets", "Attached", Path.GetFileNameWithoutExtension(_path) + ".json");
    }

    private void NotifyAssetFields()
    {
        OnPropertyChanged(nameof(HasAsset));
        OnPropertyChanged(nameof(AssetSize));
        OnPropertyChanged(nameof(AssetTurnX));
        OnPropertyChanged(nameof(AssetTurnY));
        OnPropertyChanged(nameof(AssetTurnZ));
        OnPropertyChanged(nameof(AssetLift));
        OnPropertyChanged(nameof(AssetAlign));
        OnPropertyChanged(nameof(AssetVisible));
        NotifyAssetLabels();
    }

    private void NotifyAssetLabels()
    {
        OnPropertyChanged(nameof(AssetSizeLabel));
        OnPropertyChanged(nameof(AssetLiftLabel));
        OnPropertyChanged(nameof(AssetTurnXLabel));
        OnPropertyChanged(nameof(AssetTurnYLabel));
        OnPropertyChanged(nameof(AssetTurnZLabel));
    }

    private void EditAsset(Action<RaceAsset> change, bool relist = false)
    {
        if (_selectedAsset is null || _assetLoading)
            return;
        var now = DateTime.UtcNow;
        if ((now - _assetEditTime).TotalSeconds > 1.2)
            RememberAssets();
        _assetEditTime = now;
        change(_selectedAsset);
        SaveAssets();
        NotifyAssetLabels();
        if (relist)
            RefreshAssetList();
        SceneChanged?.Invoke();
    }

    private void RememberAssets()
    {
        _assetUndo.Push(JsonSerializer.Serialize(_assets));
        AssetUndoCommand.NotifyCanExecuteChanged();
    }

    private void UndoAsset()
    {
        if (_assetUndo.Count == 0)
            return;
        var restored = JsonSerializer.Deserialize<List<RaceAsset>>(_assetUndo.Pop()) ?? [];
        _assets.Clear();
        _assets.AddRange(restored);
        LoadAssetMeshes();
        SaveAssets();
        RefreshAssetList();
        AssetUndoCommand.NotifyCanExecuteChanged();
        AssetStatus = "Undid the last asset change.";
        SceneChanged?.Invoke();
    }

    private void SaveAssets()
    {
        var store = AssetStorePath();
        if (store is null)
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(store)!);
            File.WriteAllText(store, JsonSerializer.Serialize(_assets, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            AssetStatus = $"The asset list was not saved. {ex.Message}";
        }
    }

    private void RefreshAssetList()
    {
        var selected = _selectedAsset?.Id;
        _assetLoading = true;
        Assets.Clear();
        foreach (var asset in _assets)
            Assets.Add(asset);
        _selectedAsset = null;
        _assetLoading = false;
        SelectedAsset = _assets.FirstOrDefault(asset => asset.Id == selected) ?? _assets.LastOrDefault();
        NotifyAssetFields();
        RefreshEffectList();
    }

    /// <summary>Loads the assets stored for the open model. Called when the model or the project changes.</summary>
    private void LoadAssets()
    {
        _assets.Clear();
        _assetUndo.Clear();
        var store = AssetStorePath();
        if (store is not null && File.Exists(store))
        {
            try
            {
                _assets.AddRange(JsonSerializer.Deserialize<List<RaceAsset>>(File.ReadAllText(store)) ?? []);
            }
            catch (Exception ex)
            {
                AssetStatus = $"Could not read {store}. {ex.Message} The file was not changed.";
            }
        }
        LoadAssetMeshes();
        RefreshAssetList();
        AssetUndoCommand.NotifyCanExecuteChanged();
        if (_assets.Count > 0)
            AssetStatus = $"Loaded {_assets.Count} attached {(_assets.Count == 1 ? "asset" : "assets")} from the project.";
    }

    private string ResolveAssetFile(string file)
    {
        if (Path.IsPathRooted(file))
            return file;
        var project = _session.Projects.DirectoryPath ?? "";
        return Path.Combine(project, file.Replace('/', Path.DirectorySeparatorChar));
    }

    private void LoadAssetMeshes()
    {
        _assetMeshes.Clear();
        _assetShape.Clear();
        foreach (var asset in _assets)
        {
            var (mesh, _) = ReadAssetMesh(ResolveAssetFile(asset.File));
            if (mesh is null)
                continue;
            _assetMeshes[asset.Id] = mesh;
            _assetShape[asset.Id] = ShapeOf(mesh);
        }
    }

    private static (ModelMesh? Mesh, string Message) ReadAssetMesh(string file)
    {
        if (!File.Exists(file))
            return (null, $"The file is not on disk: {file}");
        var extension = Path.GetExtension(file);
        if (extension.Equals(".obj", StringComparison.OrdinalIgnoreCase) || extension.Equals(".stl", StringComparison.OrdinalIgnoreCase))
        {
            var read = MeshImport.Read(file);
            return read.Mesh is null ? (null, read.Message) : (MeshImport.Preview(file, read.Mesh), read.Message);
        }
        var parsed = M2Parser.Parse(file);
        return (parsed.Mesh, parsed.Message);
    }

    private static (Vector3 Origin, float Size) ShapeOf(ModelMesh mesh)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (var i = 0; i + 2 < mesh.Positions.Length; i += 3)
        {
            var p = new Vector3(mesh.Positions[i], mesh.Positions[i + 1], mesh.Positions[i + 2]);
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        var size = MathF.Max(1e-5f, Vector3.Distance(min, max));
        // An M2 item is modelled around its own attach point, so its origin is kept.
        // An OBJ or STL can sit anywhere, so its base centre becomes the point that touches the body.
        var isModel = Path.GetExtension(mesh.SourcePath).Equals(".m2", StringComparison.OrdinalIgnoreCase);
        var origin = isModel ? Vector3.Zero : new Vector3((min.X + max.X) * 0.5f, (min.Y + max.Y) * 0.5f, min.Z);
        return (origin, size);
    }

    /// <summary>Adds a model file as an attached asset and turns on click-to-place.</summary>
    public void AddAssetFile(string path)
    {
        if (_mesh is null || string.IsNullOrWhiteSpace(_path))
        {
            AssetStatus = "Load the race body first, then add an asset to it.";
            return;
        }
        var (mesh, message) = ReadAssetMesh(path);
        if (mesh is null)
        {
            AssetStatus = $"That file could not be used as an asset. {message}";
            return;
        }
        var id = _assets.Count == 0 ? 1 : _assets.Max(asset => asset.Id) + 1;
        var stored = path;
        var kept = "No project is open, so it is on screen only and is read from where it is.";
        var project = _session.Projects.DirectoryPath;
        if (!string.IsNullOrWhiteSpace(project))
        {
            try
            {
                var folder = Path.Combine(project, "Assets", "Attached", $"{id}-{SafeName(Path.GetFileNameWithoutExtension(path))}");
                Directory.CreateDirectory(folder);
                var source = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
                var stem = Path.GetFileNameWithoutExtension(path);
                var copied = 0;
                foreach (var file in Directory.EnumerateFiles(source, stem + "*"))
                {
                    var extension = Path.GetExtension(file).ToLowerInvariant();
                    if (extension is not (".m2" or ".skin" or ".blp" or ".obj" or ".stl" or ".mtl" or ".png"))
                        continue;
                    File.Copy(file, Path.Combine(folder, Path.GetFileName(file)), overwrite: true);
                    copied++;
                }
                stored = Rel(project, Path.Combine(folder, Path.GetFileName(path)));
                kept = $"{copied} {(copied == 1 ? "file was" : "files were")} copied into the project's Assets folder.";
            }
            catch (Exception ex)
            {
                kept = $"It could not be copied into the project, so it is read from where it is. {ex.Message}";
            }
        }
        RememberAssets();
        var shape = ShapeOf(mesh);
        var asset = new RaceAsset
        {
            Id = id,
            Name = Path.GetFileNameWithoutExtension(path),
            File = stored,
            Scale = 0.15f * _modelSize / shape.Size
        };
        _assets.Add(asset);
        _assetMeshes[id] = mesh;
        _assetShape[id] = shape;
        SaveAssets();
        RefreshAssetList();
        SelectedAsset = asset;
        ToolPlaceAsset = true;
        AssetStatus = $"Added {asset.Name}, {mesh.IndexCount / 3} triangles. {kept} Now click the body where it should sit.";
    }

    private async Task AddAssetFromGameAsync()
    {
        var typed = _assetGamePath.Trim().Trim('"');
        if (typed.Length == 0)
        {
            AssetStatus = "Type the game path of a model first, as the Models panel shows it, or paste the full path of a file on disk.";
            return;
        }
        if (Path.IsPathRooted(typed))
        {
            if (File.Exists(typed))
                AddAssetFile(typed);
            else
                AssetStatus = $"The file is not on disk: {typed}";
            return;
        }
        var name = typed.Replace('\\', '/');
        if (!_session.Casc.CanExtract)
        {
            AssetStatus = "The WoW client is not open yet. Use Open WoW client in the Models panel, or choose a file from disk instead.";
            return;
        }
        AssetStatus = $"Fetching {name} from the game files.";
        var result = await Task.Run(() => ModelFiles.OpenCasc(_session.Casc, name));
        if (result.ModelPath is null)
        {
            AssetStatus = $"That model was not found in the game files. {result.Message}";
            return;
        }
        AddAssetFile(result.ModelPath);
    }

    private void PlaceAssetAt(Vector3 point, Vector3 normal)
    {
        if (_selectedAsset is null || _mesh is null)
        {
            AssetStatus = "Select an asset in the list first.";
            return;
        }
        RememberAssets();
        var asset = _selectedAsset;
        var drawn = _drawPositions ?? _mesh.Positions;
        var anchor = -1;
        var best = float.MaxValue;
        for (var i = 0; i + 2 < drawn.Length; i += 3)
        {
            var dx = drawn[i] - point.X;
            var dy = drawn[i + 1] - point.Y;
            var dz = drawn[i + 2] - point.Z;
            var d = dx * dx + dy * dy + dz * dz;
            if (d < best)
            {
                best = d;
                anchor = i / 3;
            }
        }
        var rest = point;
        if (anchor >= 0 && !ReferenceEquals(drawn, _mesh.Positions))
        {
            rest -= new Vector3(
                drawn[anchor * 3] - _mesh.Positions[anchor * 3],
                drawn[anchor * 3 + 1] - _mesh.Positions[anchor * 3 + 1],
                drawn[anchor * 3 + 2] - _mesh.Positions[anchor * 3 + 2]);
        }
        asset.Position = [rest.X, rest.Y, rest.Z];
        asset.Normal = [normal.X, normal.Y, normal.Z];
        asset.Anchor = anchor;
        asset.Bone = -1;
        if (anchor >= 0 && _mesh.Bones.Count > 0)
        {
            var heaviest = 0;
            for (var k = 1; k < 4; k++)
            {
                if (_mesh.BoneWeights[anchor * 4 + k] > _mesh.BoneWeights[anchor * 4 + heaviest])
                    heaviest = k;
            }
            asset.Bone = _mesh.BoneIndices[anchor * 4 + heaviest];
        }
        asset.Placed = true;
        asset.Visible = true;
        SaveAssets();
        RefreshAssetList();
        SetTool(ViewTool.PlaceAsset, false);
        var bone = asset.Bone >= 0
            ? $" The nearest skin there follows bone {asset.Bone}{(_mesh.Bones.FirstOrDefault(item => item.Index == asset.Bone)?.KeyName is { } key ? " " + key : "")}, and that is recorded with it."
            : "";
        AssetStatus = $"{asset.Name} sits at {rest.X:0.###}, {rest.Y:0.###}, {rest.Z:0.###}.{bone} Adjust size, turn, and lift below, or use Move it and click again. The body file was not rewritten.";
        SceneChanged?.Invoke();
    }

    private void RemoveAsset()
    {
        if (_selectedAsset is null)
        {
            AssetStatus = "Select an asset in the list first.";
            return;
        }
        RememberAssets();
        var gone = _selectedAsset;
        _assets.Remove(gone);
        _assetMeshes.Remove(gone.Id);
        SaveAssets();
        RefreshAssetList();
        AssetStatus = $"Removed {gone.Name} from this body. Its copied files stay in the project's Assets folder. Undo brings it back.";
        SceneChanged?.Invoke();
    }

    private void MirrorAsset()
    {
        if (_selectedAsset is null || !_selectedAsset.Placed)
        {
            AssetStatus = "Place an asset first, then mirror it to the other side.";
            return;
        }
        RememberAssets();
        var from = _selectedAsset;
        var id = _assets.Max(asset => asset.Id) + 1;
        var twin = new RaceAsset
        {
            Id = id,
            Name = from.Name + " (other side)",
            File = from.File,
            Placed = true,
            Position = [from.Position[0], -from.Position[1], from.Position[2]],
            Normal = [from.Normal[0], -from.Normal[1], from.Normal[2]],
            Anchor = -1,
            Bone = from.Bone,
            Scale = from.Scale,
            TurnX = -from.TurnX,
            TurnY = from.TurnY,
            TurnZ = -from.TurnZ,
            Lift = from.Lift,
            Align = from.Align,
            Visible = true
        };
        if (_mesh is not null)
        {
            var best = float.MaxValue;
            for (var i = 0; i + 2 < _mesh.Positions.Length; i += 3)
            {
                var dx = _mesh.Positions[i] - twin.Position[0];
                var dy = _mesh.Positions[i + 1] - twin.Position[1];
                var dz = _mesh.Positions[i + 2] - twin.Position[2];
                var d = dx * dx + dy * dy + dz * dz;
                if (d < best)
                {
                    best = d;
                    twin.Anchor = i / 3;
                }
            }
        }
        _assets.Add(twin);
        if (_assetMeshes.TryGetValue(from.Id, out var mesh))
        {
            _assetMeshes[id] = mesh;
            _assetShape[id] = _assetShape[from.Id];
        }
        SaveAssets();
        RefreshAssetList();
        SelectedAsset = twin;
        AssetStatus = $"Placed a second {from.Name} at the same spot on the other side of the body. The shape itself is not flipped, so turn it if it curves the wrong way.";
        SceneChanged?.Invoke();
    }

    /// <summary>Where an asset sits on the body as drawn now, in model space, and the way its spot faces.</summary>
    private Vector3 AssetPoint(RaceAsset asset, out Vector3 normal)
    {
        normal = new Vector3(asset.Normal[0], asset.Normal[1], asset.Normal[2]);
        normal = normal.LengthSquared() < 1e-8f ? Vector3.UnitZ : Vector3.Normalize(normal);
        var position = new Vector3(asset.Position[0], asset.Position[1], asset.Position[2]);
        if (_mesh is null)
            return position;
        var drawn = _drawPositions ?? _mesh.Positions;
        var a = asset.Anchor;
        if (a >= 0 && a * 3 + 2 < drawn.Length && a * 3 + 2 < _mesh.Positions.Length && !ReferenceEquals(drawn, _mesh.Positions))
        {
            position += new Vector3(
                drawn[a * 3] - _mesh.Positions[a * 3],
                drawn[a * 3 + 1] - _mesh.Positions[a * 3 + 1],
                drawn[a * 3 + 2] - _mesh.Positions[a * 3 + 2]);
        }
        return position + normal * asset.Lift;
    }

    private void AddAssetDraws(List<SlotDraw> draws, MeshEdit character)
    {
        if (_mesh is null)
            return;
        foreach (var asset in _assets)
        {
            if (!asset.Placed || !asset.Visible || !_assetMeshes.TryGetValue(asset.Id, out var mesh))
                continue;
            var shape = _assetShape[asset.Id];
            var position = AssetPoint(asset, out var normal);
            var align = Matrix4x4.Identity;
            if (asset.Align)
            {
                var dot = Vector3.Dot(Vector3.UnitZ, normal);
                if (dot < -0.9999f)
                    align = Matrix4x4.CreateRotationX(MathF.PI);
                else if (dot < 0.9999f)
                {
                    var axis = Vector3.Normalize(Vector3.Cross(Vector3.UnitZ, normal));
                    align = Matrix4x4.CreateFromAxisAngle(axis, MathF.Acos(Math.Clamp(dot, -1f, 1f)));
                }
            }
            const float rad = MathF.PI / 180f;
            var world = Matrix4x4.CreateTranslation(-shape.Origin)
                * Matrix4x4.CreateScale(asset.Scale)
                * Matrix4x4.CreateRotationX(asset.TurnX * rad)
                * Matrix4x4.CreateRotationY(asset.TurnY * rad)
                * Matrix4x4.CreateRotationZ(asset.TurnZ * rad)
                * align
                * Matrix4x4.CreateTranslation(position)
                * character.DrawMatrix();
            draws.Add(new SlotDraw("asset:" + asset.Id, mesh, world, PieceTexture(mesh.SourcePath), asset.Effect));
        }
    }

    // ---------- animation roles ----------

    private RoleRow? _selectedRoleRow;
    private bool _rolesMissingOnly;
    private string _roleSummary = "";
    private IRelayCommand? _assignAllRoles, _clearRole, _showRole;

    public ObservableCollection<RoleRow> RoleRows { get; } = [];

    public string RoleSummary { get => _roleSummary; private set => SetProperty(ref _roleSummary, value); }

    public bool RolesMissingOnly
    {
        get => _rolesMissingOnly;
        set
        {
            if (SetProperty(ref _rolesMissingOnly, value))
                RefreshRoles();
        }
    }

    public RoleRow? SelectedRoleRow
    {
        get => _selectedRoleRow;
        set
        {
            if (!SetProperty(ref _selectedRoleRow, value) || value is null)
                return;
            SelectedCharacterSlot = value.Slot;
        }
    }

    public IRelayCommand AssignAllRolesCommand => _assignAllRoles ??= new RelayCommand(AssignAllRoles);
    public IRelayCommand ClearRoleCommand => _clearRole ??= new RelayCommand(ClearRole);
    public IRelayCommand ShowRoleCommand => _showRole ??= new RelayCommand(ShowRole);

    private void RefreshRoles()
    {
        var selected = _selectedRoleRow?.Slot.Id ?? _selectedCharacterSlot.Id;
        var sequences = _mesh?.Sequences ?? [];
        var present = sequences.Select(sequence => sequence.Id).ToHashSet();
        RoleRows.Clear();
        var assignedCount = 0;
        var available = 0;
        foreach (var slot in CharacterSlot.All)
        {
            var assigned = _sequences is { Blocked: false } ? _sequences.Get(slot.Id) : null;
            var has = present.Contains(slot.AnimationId);
            if (has)
                available++;
            string text;
            var done = false;
            if (assigned is { } id)
            {
                done = present.Contains(id);
                assignedCount++;
                var name = AnimationNames.NameFor(id) ?? "unnamed";
                text = done
                    ? $"✓  {slot.Name}  →  {id} {name}"
                    : $"!  {slot.Name}  →  {id} {name}, which this model does not have";
            }
            else
                text = has ? $"○  {slot.Name}  ·  not assigned, this model has {slot.AnimationId}" : $"–  {slot.Name}  ·  not assigned";
            if (_rolesMissingOnly && done)
                continue;
            RoleRows.Add(new RoleRow(slot, text, done));
        }
        _selectedRoleRow = null;
        SelectedRoleRow = RoleRows.FirstOrDefault(row => row.Slot.Id == selected);
        OnPropertyChanged(nameof(SelectedRoleRow));
        RoleSummary = _mesh is null
            ? "Load a model to see which roles it can fill."
            : $"{assignedCount} of {CharacterSlot.All.Count} roles are assigned. This model has a sequence with the matching id for {available} of them. Stand, Walk, and AttackUnarmed are the three a race needs. The rest are optional.";
    }

    private void AssignAllRoles()
    {
        if (_sequences is null || _sequences.Blocked)
        {
            SequenceStatus = _sequences?.LastError ?? "Open a project to store sequence assignments.";
            return;
        }
        if (_mesh is null || _mesh.Sequences.Count == 0)
        {
            SequenceStatus = "This model has no sequences to assign.";
            return;
        }
        var present = _mesh.Sequences.Select(sequence => sequence.Id).ToHashSet();
        var pairs = CharacterSlot.All
            .Where(slot => present.Contains(slot.AnimationId))
            .Select(slot => (slot.Id, slot.AnimationId))
            .ToList();
        var changed = _sequences.AssignMany(pairs);
        SequenceStatus = changed == 0
            ? $"Every role this model can fill was already assigned ({pairs.Count} roles)."
            : $"Assigned {changed} roles from this model's own sequences, each to the sequence with the matching animation id. {CharacterSlot.All.Count - pairs.Count} roles have no matching sequence here and were left alone. One Undo reverts all of it.";
    }

    private void ClearRole()
    {
        if (_sequences is null || !_sequences.Clear(_selectedCharacterSlot.Id))
            SequenceStatus = $"{_selectedCharacterSlot.Name} has no assignment to clear.";
    }

    private void ShowRole()
    {
        if (_mesh is null)
            return;
        var id = _sequences?.Get(_selectedCharacterSlot.Id) ?? _selectedCharacterSlot.AnimationId;
        var sequence = _mesh.Sequences.FirstOrDefault(item => item.Id == id);
        if (sequence is null)
        {
            SequenceStatus = $"This model has no sequence with animation id {id} for {_selectedCharacterSlot.Name}.";
            return;
        }
        SequenceFilter = "";
        SelectedSequence = sequence;
        if (!SequencePlaying && TogglePlayCommand.CanExecute(null))
            TogglePlayCommand.Execute(null);
    }

    // ---------- sounds ----------

    private SoundRow? _selectedSoundRow;
    private string _soundModelReport = "";
    private IRelayCommand? _clearSound, _checkModelSounds;

    public ObservableCollection<SoundRow> SoundRows { get; } = [];

    public string SoundModelReport { get => _soundModelReport; private set => SetProperty(ref _soundModelReport, value); }

    public SoundRow? SelectedSoundRow
    {
        get => _selectedSoundRow;
        set
        {
            if (!SetProperty(ref _selectedSoundRow, value) || value is null)
                return;
            SelectedSoundEvent = value.Event;
        }
    }

    public IRelayCommand ClearSoundCommand => _clearSound ??= new RelayCommand(() =>
    {
        if (_sounds is null || !_sounds.Clear(_selectedSoundEvent.Id))
            SoundStatus = $"{_selectedSoundEvent.Name} has no sound to clear.";
    });

    public IRelayCommand CheckModelSoundsCommand => _checkModelSounds ??= new RelayCommand(CheckModelSounds);

    private void RefreshSoundRows()
    {
        var selected = _selectedSoundEvent.Id;
        SoundRows.Clear();
        foreach (var item in SoundEvent.All)
        {
            var assignment = _sounds is { Blocked: false } ? _sounds.Get(item.Id) : null;
            var path = assignment is null ? null : _sounds!.Resolve(item.Id);
            var done = path is not null && File.Exists(path);
            var text = assignment is null
                ? $"–  {item.Name}  ·  no sound"
                : done
                    ? $"✓  {item.Name}  →  {Path.GetFileName(assignment.File)}"
                    : $"!  {item.Name}  →  {Path.GetFileName(assignment.File)}, which is not on disk";
            SoundRows.Add(new SoundRow(item, text, done));
        }
        _selectedSoundRow = SoundRows.FirstOrDefault(row => row.Event.Id == selected);
        OnPropertyChanged(nameof(SelectedSoundRow));
    }

    private void CheckModelSounds()
    {
        if (_mesh is null || string.IsNullOrWhiteSpace(_path))
        {
            SoundModelReport = "Load a model first.";
            return;
        }
        var extension = Path.GetExtension(_path);
        if (!extension.Equals(".m2", StringComparison.OrdinalIgnoreCase))
        {
            SoundModelReport = "An OBJ or STL file carries no sounds at all. Every event below needs a file from you.";
            return;
        }
        var missing = SoundEvent.All.Count(item => _sounds?.Get(item.Id) is null);
        SoundModelReport = M2Extras.DescribeSounds(_path)
            + " A model file only stores cues that point at sound entries in the game's database. The voice sounds themselves, such as taking damage, laughing, or roaring, are never inside a model file. The game looks them up by race."
            + $" In this project, {SoundEvent.All.Count - missing} of {SoundEvent.All.Count} events have a file and {missing} are still empty.";
    }

    // ---------- borrow a skeleton ----------

    private SkeletonDonor.Suggestion _selectedDonor = SkeletonDonor.VanillaRaces[0];
    private bool _donorFit = true;
    private bool _donorAssignRoles = true;
    private bool _donorBusy;
    private string _donorStatus = "Pick a race whose skeleton fits your body best, or choose any .m2 file. A new model file is written. The file you have open is not changed.";
    private IRelayCommand? _borrowSuggested;

    public IReadOnlyList<SkeletonDonor.Suggestion> DonorChoices => SkeletonDonor.VanillaRaces;

    public SkeletonDonor.Suggestion SelectedDonor
    {
        get => _selectedDonor;
        set
        {
            if (value is not null)
                SetProperty(ref _selectedDonor, value);
        }
    }

    public bool DonorFit { get => _donorFit; set => SetProperty(ref _donorFit, value); }
    public bool DonorAssignRoles { get => _donorAssignRoles; set => SetProperty(ref _donorAssignRoles, value); }
    public string DonorStatus { get => _donorStatus; private set => SetProperty(ref _donorStatus, value); }

    public IRelayCommand BorrowSuggestedCommand => _borrowSuggested ??= new RelayCommand(() => _ = BorrowSuggestedAsync());

    private async Task BorrowSuggestedAsync()
    {
        if (_donorBusy)
            return;
        if (_mesh is null)
        {
            DonorStatus = "Load the body you want to rig first.";
            return;
        }
        if (!_session.Casc.CanExtract)
        {
            DonorStatus = "The WoW client is not open yet, so the race models cannot be fetched. Use Open WoW client in the Models panel, or use Choose a model file with an .m2 you already have.";
            return;
        }
        _donorBusy = true;
        var donor = _selectedDonor;
        DonorStatus = $"Fetching {donor.ClientPath} from the game files.";
        var result = await Task.Run(() => ModelFiles.OpenCasc(_session.Casc, donor.ClientPath));
        _donorBusy = false;
        if (result.ModelPath is null)
        {
            DonorStatus = $"{donor.Label} was not found in this client. {result.Message} Use Choose a model file with an .m2 you already have.";
            return;
        }
        BorrowSkeletonFrom(result.ModelPath);
    }

    /// <summary>Writes a new model: the open body on the skeleton of the model at <paramref name="donorPath"/>.</summary>
    public void BorrowSkeletonFrom(string donorPath)
    {
        if (_mesh is null || string.IsNullOrWhiteSpace(_path))
        {
            DonorStatus = "Load the body you want to rig first.";
            return;
        }
        if (string.Equals(Path.GetFullPath(donorPath), Path.GetFullPath(_path), StringComparison.OrdinalIgnoreCase))
        {
            DonorStatus = "That is the model you have open. Choose a different model to take the skeleton from.";
            return;
        }
        var project = _session.Projects.DirectoryPath;
        var directory = string.IsNullOrWhiteSpace(project)
            ? Path.Combine(Path.GetDirectoryName(_path) ?? "", "rigged")
            : Path.Combine(project, "Models", "Rigged");
        var stem = SafeName(Path.GetFileNameWithoutExtension(_path) + "_on_" + Path.GetFileNameWithoutExtension(donorPath));
        var result = SkeletonDonor.Write(donorPath, _mesh.Positions, _mesh.Normals, _mesh.Uvs, _drawIndices ?? _mesh.Indices, directory, stem, _donorFit);
        if (!result.Ok || result.ModelPath is null)
        {
            DonorStatus = result.Message;
            return;
        }
        _session.Log.Info(result.Message);
        _session.Selection.Select(new SelectionState
        {
            Kind = SelectionKind.Path,
            Title = Path.GetFileName(result.ModelPath),
            FullPath = result.ModelPath
        });
        var roles = "";
        if (_donorAssignRoles && _mesh is not null && _sequences is { Blocked: false })
        {
            // The viewport may still hold the old body here, so the roles are read from the file that was just written.
            var written = M2Parser.Parse(result.ModelPath).Mesh;
            var present = (written?.Sequences ?? []).Select(sequence => sequence.Id).ToHashSet();
            var pairs = CharacterSlot.All.Where(slot => present.Contains(slot.AnimationId)).Select(slot => (slot.Id, slot.AnimationId)).ToList();
            var changed = _sequences.AssignMany(pairs);
            roles = $" {pairs.Count} of {CharacterSlot.All.Count} animation roles are filled from the donor's sequences ({changed} changed). Change any of them on the Animation tab, where Undo reverts all of it.";
            RefreshRoles();
        }
        else if (_donorAssignRoles)
            roles = " No project is open, so the animation roles were not assigned.";
        DonorStatus = result.Message + roles + " The new model is now open. Play a sequence to check it.";
    }
}
