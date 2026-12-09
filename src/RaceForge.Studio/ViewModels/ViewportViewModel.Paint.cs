using System.Collections.ObjectModel;
using System.Numerics;
using System.Text.Json;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using RaceForge.Studio.Formats;

namespace RaceForge.Studio.ViewModels;

public enum ViewTool
{
    None,
    Paint,
    Erase,
    PickColor,
    Line3D,
    Spike3D,
    PlacePiece,
    PlaceAsset,
    StampImage
}

/// <summary>Painting on the model, drawing in 3D, and the pointer tools that share the 3D view.</summary>
public sealed partial class ViewportViewModel
{
    public const string FinishMatte = "Matte";
    public const string FinishMetallic = "Metallic";
    public const string FinishGlowing = "Glowing";

    private PaintSurface _paint = new();
    private float[]? _paintCells;
    private float[]? _paintSides;
    private string? _paintFolder;
    private float _modelSize = 1f;
    private ViewTool _tool;
    private bool _showPaint = true;
    private PaintLayer? _selectedPaintLayer;
    private Color _brushColor = Color.FromRgb(196, 58, 48);
    private string _brushHex = "#C43A30";
    private double _brushSize = 8;
    private double _brushOpacity = 100;
    private double _brushHardness = 70;
    private string _brushFinish = FinishMatte;
    private double _finishStrength = 80;
    private bool _mirrorPaint;
    private bool _paintThrough;
    private string _paintStatus = "Load a model, pick a tool, and drag on the model. Hold Alt and drag to turn the view while a tool is on.";
    private string _newLayerKind = "Skin variation";
    private string _newLayerTarget = "";
    private string _newLayerName = "";
    private string _variationName = "Variation 1";
    private Vector3 _lastStamp;
    private Vector3 _lastNormal = Vector3.UnitZ;
    private bool _stroking;
    private readonly List<Stroke3D> _strokes = [];
    private Stroke3D? _liveStroke;
    private Stroke3D? _liveMirror;
    private Stroke3D? _selectedStroke;
    private double _lineLift = 40;
    private bool _pointyStart;
    private bool _pointyEnd = true;
    private double _tipLength = 35;
    private double _spikeLength = 12;
    private double _lineSides = 10;
    private readonly Stack<string> _paintOps = new();
    private readonly Stack<string> _paintRedoOps = new();
    private readonly Stack<string> _strokeUndo = new();
    private readonly Stack<string> _strokeRedo = new();
    private float[] _extraVertices = [];
    private uint[] _extraIndices = [];
    private int _extraStamp;
    private int _extraBuiltPose = -1;
    private bool _extraDirty = true;
    private IRelayCommand? _addPaintLayer, _removePaintLayer, _toggleLayer, _clearLayer, _soften, _crisp, _paintUndo, _paintRedo,
        _saveVariation, _deleteStroke, _clearStrokes, _restyleStroke, _exportStrokes, _layerSkin, _layerArmor, _layerCustom;

    public event Action? PaintChanged;
    public event Action<bool, Vector3, Vector3, float>? BrushRingChanged;

    public PaintSurface Paint => _paint;
    public float[]? PaintCells => _paintCells;
    /// <summary>Rest-pose left-right place (Y) of each vertex, so each body side paints on its own.</summary>
    public float[]? PaintSides => _paintSides;
    public ObservableCollection<PaintLayer> PaintLayers { get; } = [];
    public ObservableCollection<Stroke3D> Strokes { get; } = [];
    public IReadOnlyList<string> FinishChoices { get; } = [FinishMatte, FinishMetallic, FinishGlowing];
    public IReadOnlyList<string> LayerKindChoices { get; } = ["Skin variation", "Armor area", "Customization"];
    public IReadOnlyList<int> PaintDetailChoices => PaintSurface.CellSizes;

    public static IReadOnlyList<string> ArmorAreaChoices { get; } =
        ["Chest", "Shirt", "Tabard", "Wrist (bracers)", "Hands (gloves)", "Waist (belt)", "Legs", "Feet (boots)", "Shoulder", "Head", "Back (cloak)"];

    public static IReadOnlyList<string> CustomizationChoices { get; } =
        ["Eye color", "Hair color", "Hair style", "Skin color", "Face", "Facial hair", "Markings", "Tattoos", "Horns", "Ears", "Jewelry", "Other"];

    public IReadOnlyList<string> NewLayerTargetChoices => _newLayerKind switch
    {
        "Armor area" => ArmorAreaChoices,
        "Customization" => CustomizationChoices,
        _ => []
    };

    public bool NewLayerHasTarget => NewLayerTargetChoices.Count > 0;

    public string NewLayerKind
    {
        get => _newLayerKind;
        set
        {
            if (!SetProperty(ref _newLayerKind, value ?? "Skin variation"))
                return;
            OnPropertyChanged(nameof(NewLayerTargetChoices));
            OnPropertyChanged(nameof(NewLayerHasTarget));
            NewLayerTarget = NewLayerTargetChoices.Count > 0 ? NewLayerTargetChoices[0] : "";
        }
    }

    public string NewLayerTarget { get => _newLayerTarget; set => SetProperty(ref _newLayerTarget, value ?? ""); }
    public string NewLayerName { get => _newLayerName; set => SetProperty(ref _newLayerName, value ?? ""); }
    public string VariationName { get => _variationName; set => SetProperty(ref _variationName, value ?? ""); }
    public string PaintStatus { get => _paintStatus; private set => SetProperty(ref _paintStatus, value); }

    public PaintLayer? SelectedPaintLayer
    {
        get => _selectedPaintLayer;
        set
        {
            if (!SetProperty(ref _selectedPaintLayer, value))
                return;
            OnPropertyChanged(nameof(LayerIsArmor));
            OnPropertyChanged(nameof(LayerHasModelPart));
            OnPropertyChanged(nameof(LayerHint));
        }
    }

    public bool LayerIsArmor => _selectedPaintLayer?.Kind == PaintLayer.KindArmor;

    public bool LayerHasModelPart
    {
        get => _selectedPaintLayer?.HasModelPart ?? false;
        set
        {
            if (_selectedPaintLayer is null || _selectedPaintLayer.HasModelPart == value)
                return;
            _selectedPaintLayer.HasModelPart = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(LayerHint));
            SavePaintList();
        }
    }

    public string LayerHint => _selectedPaintLayer switch
    {
        null => "Add a layer, or just start painting and a skin layer is made for you.",
        { Kind: PaintLayer.KindArmor, HasModelPart: true } layer =>
            $"This marks where {layer.Target} sits on the body, and it is flagged as having a 3D part, like a belt buckle. Place that part on the same slot in the Armor tab. The exported list records both.",
        { Kind: PaintLayer.KindArmor } layer =>
            $"Paint where {layer.Target} covers the body. It is saved as its own see-through image, so the body skin under it is untouched.",
        { Kind: PaintLayer.KindCustom } layer =>
            $"Paint one {layer.Target} choice. It is saved as its own see-through image and listed as a customization option. The game still needs its customization rows, which this build does not write.",
        _ => "Paint a skin. Save as skin variation writes the model's textures with this paint on them."
    };

    public Color BrushColor
    {
        get => _brushColor;
        set
        {
            var solid = Color.FromRgb(value.R, value.G, value.B);
            if (!SetProperty(ref _brushColor, solid))
                return;
            _brushHex = $"#{solid.R:X2}{solid.G:X2}{solid.B:X2}";
            OnPropertyChanged(nameof(BrushHex));
            OnPropertyChanged(nameof(BrushBrush));
        }
    }

    public IBrush BrushBrush => new SolidColorBrush(_brushColor);

    public string BrushHex
    {
        get => _brushHex;
        set
        {
            var text = (value ?? "").Trim();
            if (!SetProperty(ref _brushHex, text))
                return;
            if (Color.TryParse(text.StartsWith('#') ? text : "#" + text, out var parsed))
                BrushColor = parsed;
        }
    }

    public double BrushSize
    {
        get => _brushSize;
        set
        {
            if (SetProperty(ref _brushSize, Math.Clamp(value, 0.1, 100)))
                OnPropertyChanged(nameof(BrushSizeLabel));
        }
    }

    public double BrushOpacity { get => _brushOpacity; set { if (SetProperty(ref _brushOpacity, Math.Clamp(value, 1, 100))) OnPropertyChanged(nameof(BrushOpacityLabel)); } }
    public double BrushHardness { get => _brushHardness; set { if (SetProperty(ref _brushHardness, Math.Clamp(value, 0, 100))) OnPropertyChanged(nameof(BrushHardnessLabel)); } }
    public double FinishStrength { get => _finishStrength; set { if (SetProperty(ref _finishStrength, Math.Clamp(value, 0, 100))) OnPropertyChanged(nameof(FinishStrengthLabel)); } }
    public double LineLift { get => _lineLift; set { if (SetProperty(ref _lineLift, Math.Clamp(value, 0, 300))) OnPropertyChanged(nameof(LineLiftLabel)); } }
    public double TipLength { get => _tipLength; set { if (SetProperty(ref _tipLength, Math.Clamp(value, 5, 100))) OnPropertyChanged(nameof(TipLengthLabel)); } }
    public double SpikeLength { get => _spikeLength; set { if (SetProperty(ref _spikeLength, Math.Clamp(value, 1, 100))) OnPropertyChanged(nameof(SpikeLengthLabel)); } }
    public double LineSides { get => _lineSides; set { if (SetProperty(ref _lineSides, Math.Clamp(Math.Round(value), 3, 24))) OnPropertyChanged(nameof(LineSidesLabel)); } }
    public bool PointyStart { get => _pointyStart; set => SetProperty(ref _pointyStart, value); }
    public bool PointyEnd { get => _pointyEnd; set => SetProperty(ref _pointyEnd, value); }
    public bool MirrorPaint { get => _mirrorPaint; set => SetProperty(ref _mirrorPaint, value); }
    public bool PaintThrough { get => _paintThrough; set => SetProperty(ref _paintThrough, value); }

    public string BrushSizeLabel => $"{_brushSize:0.##}";
    public string BrushOpacityLabel => $"{_brushOpacity:0}%";
    public string BrushHardnessLabel => $"{_brushHardness:0}%";
    public string FinishStrengthLabel => $"{_finishStrength:0}%";
    public string LineLiftLabel => $"{_lineLift:0}%";
    public string TipLengthLabel => $"{_tipLength:0}%";
    public string SpikeLengthLabel => $"{_spikeLength:0}";
    public string LineSidesLabel => $"{_lineSides:0}";

    public string BrushFinish
    {
        get => _brushFinish;
        set
        {
            if (!SetProperty(ref _brushFinish, value ?? FinishMatte))
                return;
            OnPropertyChanged(nameof(FinishHasStrength));
            OnPropertyChanged(nameof(FinishHint));
        }
    }

    public bool FinishHasStrength => _brushFinish != FinishMatte;

    public string FinishHint => _brushFinish switch
    {
        FinishMetallic => "Metallic paint picks up a highlight and reflects the light around it. Intensity sets how strong that is.",
        FinishGlowing => "Glowing paint ignores shadow and adds light of its own. Intensity sets how bright it is.",
        _ => "Matte paint takes light like the rest of the skin."
    };

    public bool ShowPaint
    {
        get => _showPaint;
        set
        {
            if (SetProperty(ref _showPaint, value))
                PaintChanged?.Invoke();
        }
    }

    public int PaintDetail
    {
        get => _paint.CellSize;
        set
        {
            if (value == _paint.CellSize || !PaintSurface.CellSizes.Contains(value))
                return;
            _paint.Resize(value);
            _paintOps.Clear();
            _paintRedoOps.Clear();
            OnPropertyChanged();
            NotifyPaintHistory();
            var error = _paintFolder is null ? null : _paint.Save(_paintFolder);
            PaintStatus = error ?? $"Each texture now holds {value} by {value} paint texels. A higher number is sharper and uses more memory. Paint undo history was cleared.";
            PaintChanged?.Invoke();
        }
    }

    public bool PaintSmooth
    {
        get => _paint.Smooth;
        set
        {
            if (_paint.Smooth == value)
                return;
            _paint.Smooth = value;
            OnPropertyChanged();
            SavePaintList();
            PaintStatus = value
                ? "Smooth is on. Paint texels are blended, which hides blockiness."
                : "Smooth is off. Each paint texel is drawn as a hard square, which is how a low detail setting really looks.";
            PaintChanged?.Invoke();
        }
    }

    public bool ToolPaint { get => _tool == ViewTool.Paint; set => SetTool(ViewTool.Paint, value); }
    public bool ToolErase { get => _tool == ViewTool.Erase; set => SetTool(ViewTool.Erase, value); }
    public bool ToolPick { get => _tool == ViewTool.PickColor; set => SetTool(ViewTool.PickColor, value); }
    public bool ToolLine { get => _tool == ViewTool.Line3D; set => SetTool(ViewTool.Line3D, value); }
    public bool ToolSpike { get => _tool == ViewTool.Spike3D; set => SetTool(ViewTool.Spike3D, value); }
    public bool ToolPlacePiece
    {
        get => _tool == ViewTool.PlacePiece;
        set
        {
            SetTool(ViewTool.PlacePiece, value);
        }
    }
    public bool ToolPlaceAsset { get => _tool == ViewTool.PlaceAsset; set => SetTool(ViewTool.PlaceAsset, value); }

    public bool ToolWantsPointer => _tool != ViewTool.None || _drawOnModel || _eraseOnModel || _seamPicking;

    public bool ToolShowsBrush => _tool is ViewTool.Paint or ViewTool.Erase or ViewTool.Line3D or ViewTool.Spike3D || _drawOnModel || _eraseOnModel;

    public string ToolHint => _tool switch
    {
        ViewTool.Paint => "Paint is on. Drag on the model. Alt-drag turns the view.",
        ViewTool.Erase => "Eraser is on. Drag to remove paint from the selected layer.",
        ViewTool.PickColor => "Click the model to take that exact color.",
        ViewTool.Line3D => "3D line is on. Drag along the surface. Hold Shift to pull it out into the air.",
        ViewTool.Spike3D => "Spike is on. Click where it should grow.",
        ViewTool.PlacePiece => "Click the model where this armor piece should sit.",
        ViewTool.PlaceAsset => "Click the model where this asset should sit.",
        ViewTool.StampImage => "Click the model where the image goes. Each click stamps it once on the selected layer.",
        _ => _drawOnModel ? (_armorEraser ? "Draw armor is removing plate. Drag on the model." : "Draw armor is on. Drag on the body to cover it. [ and ] change the brush.") : _eraseOnModel ? "Hide skin is on. Drag on the model." : ""
    };

    public bool HasToolHint => ToolHint.Length > 0;

    public float BrushRadius => MathF.Max(0.0005f, _modelSize * (float)_brushSize / 400f);

    public IRelayCommand AddPaintLayerCommand => _addPaintLayer ??= new RelayCommand(() => AddPaintLayer(_newLayerKind, _newLayerTarget, _newLayerName));
    public IRelayCommand AddSkinLayerCommand => _layerSkin ??= new RelayCommand(() => AddPaintLayer("Skin variation", "", ""));
    public IRelayCommand AddArmorLayerCommand => _layerArmor ??= new RelayCommand(() => AddPaintLayer("Armor area", NewLayerKind == "Armor area" ? _newLayerTarget : ArmorAreaChoices[0], ""));
    public IRelayCommand AddCustomLayerCommand => _layerCustom ??= new RelayCommand(() => AddPaintLayer("Customization", NewLayerKind == "Customization" ? _newLayerTarget : CustomizationChoices[0], ""));
    public IRelayCommand RemovePaintLayerCommand => _removePaintLayer ??= new RelayCommand(RemovePaintLayer);
    public IRelayCommand ToggleLayerCommand => _toggleLayer ??= new RelayCommand(ToggleLayer);
    public IRelayCommand ClearLayerCommand => _clearLayer ??= new RelayCommand(ClearLayer);
    public IRelayCommand SoftenLayerCommand => _soften ??= new RelayCommand(() => FilterLayer(true));
    public IRelayCommand CrispLayerCommand => _crisp ??= new RelayCommand(() => FilterLayer(false));
    public IRelayCommand PaintUndoCommand => _paintUndo ??= new RelayCommand(PaintUndo, () => _paintOps.Count > 0);
    public IRelayCommand PaintRedoCommand => _paintRedo ??= new RelayCommand(PaintRedo, () => _paintRedoOps.Count > 0);
    public IRelayCommand SaveVariationCommand => _saveVariation ??= new RelayCommand(SaveVariation);
    public IRelayCommand DeleteStrokeCommand => _deleteStroke ??= new RelayCommand(DeleteStroke);
    public IRelayCommand ClearStrokesCommand => _clearStrokes ??= new RelayCommand(ClearStrokes);
    public IRelayCommand RestyleStrokeCommand => _restyleStroke ??= new RelayCommand(RestyleStroke);
    public IRelayCommand ExportStrokesCommand => _exportStrokes ??= new RelayCommand(ExportStrokes);

    public Stroke3D? SelectedStroke { get => _selectedStroke; set => SetProperty(ref _selectedStroke, value); }

    /// <summary>The triangles of every 3D line and spike, rebuilt when the shapes or the pose change.</summary>
    public (float[] Vertices, uint[] Indices, int Stamp) Extras
    {
        get
        {
            if (_extraDirty || _extraBuiltPose != _poseStamp)
            {
                var all = new List<Stroke3D>(_strokes);
                if (_liveStroke is not null)
                    all.Add(_liveStroke);
                if (_liveMirror is not null)
                    all.Add(_liveMirror);
                (_extraVertices, _extraIndices) = StrokeMesh.Build(all, _mesh?.Positions, _drawPositions ?? _mesh?.Positions);
                var armorVertices = new List<float>(_extraVertices);
                var armorIndices = new List<uint>(_extraIndices);
                AppendDrawnArmor(armorVertices, armorIndices);
                if (armorIndices.Count != _extraIndices.Length)
                {
                    _extraVertices = armorVertices.ToArray();
                    _extraIndices = armorIndices.ToArray();
                }
                _extraDirty = false;
                _extraBuiltPose = _poseStamp;
                _extraStamp++;
            }
            return (_extraVertices, _extraIndices, _extraStamp);
        }
    }

    private void SetTool(ViewTool tool, bool on)
    {
        var next = on ? tool : _tool == tool ? ViewTool.None : _tool;
        if (next == _tool)
            return;
        if (_stroking)
            PointerUp();
        _tool = next;
        if (next != ViewTool.None)
        {
            if (_drawOnModel)
            {
                _drawOnModel = false;
                OnPropertyChanged(nameof(DrawOnModel));
            }
            if (_eraseOnModel)
            {
                _eraseOnModel = false;
                OnPropertyChanged(nameof(EraseOnModel));
            }
        }
        NotifyTools();
        if (!ToolShowsBrush)
            BrushRingChanged?.Invoke(false, Vector3.Zero, Vector3.UnitZ, 0);
    }

    /// <summary>Called when one of the older armor patch tools turns on, so only one tool owns the pointer.</summary>
    private void ClearViewTool()
    {
        if (_tool == ViewTool.None)
        {
            NotifyToolHint();
            return;
        }
        _tool = ViewTool.None;
        NotifyTools();
        BrushRingChanged?.Invoke(false, Vector3.Zero, Vector3.UnitZ, 0);
    }

    /// <summary>Turns every pointer tool off, so dragging turns the view again.</summary>
    public void StopTools()
    {
        if (_stroking)
            PointerUp();
        if (_drawOnModel)
            DrawOnModel = false;
        if (_eraseOnModel)
            EraseOnModel = false;
        if (_seamPicking)
            SeamPicking = false;
        ClearViewTool();
    }

    private void NotifyTools()
    {
        OnPropertyChanged(nameof(ToolPaint));
        OnPropertyChanged(nameof(ToolErase));
        OnPropertyChanged(nameof(ToolPick));
        OnPropertyChanged(nameof(ToolLine));
        OnPropertyChanged(nameof(ToolSpike));
        OnPropertyChanged(nameof(ToolPlacePiece));
        OnPropertyChanged(nameof(ToolPlaceAsset));
        OnPropertyChanged(nameof(ToolStampImage));
        NotifyToolHint();
    }

    private void NotifyToolHint()
    {
        OnPropertyChanged(nameof(ToolWantsPointer));
        OnPropertyChanged(nameof(ToolShowsBrush));
        OnPropertyChanged(nameof(ToolHint));
        OnPropertyChanged(nameof(HasToolHint));
    }

    private PaintGeometry? Geometry()
    {
        if (_mesh is null || _paintCells is null)
            return null;
        return new PaintGeometry(_drawPositions ?? _mesh.Positions, _mesh.Uvs, _drawIndices ?? _mesh.Indices, _paintCells, _paintSides);
    }

    private BrushSettings Brush(bool erase)
    {
        var strength = (float)(_finishStrength / 100.0);
        return new BrushSettings(
            _brushColor.R,
            _brushColor.G,
            _brushColor.B,
            (float)(_brushOpacity / 100.0),
            (float)(_brushHardness / 100.0),
            _brushFinish == FinishMetallic ? strength : 0f,
            _brushFinish == FinishGlowing ? strength : 0f,
            erase,
            _paintThrough);
    }

    public void PointerHover(bool hit, Vector3 point, Vector3 normal)
    {
        if (!ToolShowsBrush)
            return;
        var radius = _tool == ViewTool.Spike3D ? BrushRadius : BrushRadius;
        BrushRingChanged?.Invoke(hit, point + normal * (radius * 0.05f), normal, radius);
    }

    public void PointerDown(bool hit, Vector3 point, Vector3 normal, float distance, float viewHeight)
    {
        if (_seamPicking)
        {
            if (hit)
                SeamPickAt(point);
            return;
        }
        if (_drawOnModel || _eraseOnModel)
        {
            if (hit)
                StrokeAt(point, normal, distance, viewHeight);
            else
                StrokeMissed();
            _stroking = true;
            PointerHover(hit, point, normal);
            return;
        }
        if (!hit || _mesh is null)
        {
            PaintStatus = "The pointer missed the model.";
            return;
        }
        switch (_tool)
        {
            case ViewTool.Paint:
            case ViewTool.Erase:
                BeginPaintStroke(point, normal);
                break;
            case ViewTool.PickColor:
                PickColorAt(point);
                break;
            case ViewTool.Line3D:
                BeginLine(point, normal);
                break;
            case ViewTool.Spike3D:
                AddSpike(point, normal);
                break;
            case ViewTool.PlacePiece:
                PlacePieceAt(point);
                break;
            case ViewTool.PlaceAsset:
                PlaceAssetAt(point, normal);
                break;
            case ViewTool.StampImage:
                StampImageAt(point, normal);
                break;
        }
    }

    public void PointerDrag(bool hit, Vector3 point, Vector3 normal, float distance, float viewHeight)
    {
        if (!_stroking)
            return;
        if (_drawOnModel || _eraseOnModel)
        {
            if (hit)
                StrokeAt(point, normal, distance, viewHeight);
            PointerHover(hit, point, normal);
            return;
        }
        if (!hit)
            return;
        if (_tool is ViewTool.Paint or ViewTool.Erase)
            ContinuePaintStroke(point, normal);
        else if (_tool == ViewTool.Line3D)
            ContinueLine(point, normal);
        PointerHover(true, point, normal);
    }

    public void PointerUp()
    {
        if (!_stroking)
            return;
        _stroking = false;
        if (_drawOnModel || _eraseOnModel)
        {
            EndStroke();
            return;
        }
        if (_tool is ViewTool.Paint or ViewTool.Erase)
            EndPaintStroke();
        else if (_tool == ViewTool.Line3D)
            EndLine();
    }

    private void BeginPaintStroke(Vector3 point, Vector3 normal)
    {
        var geometry = Geometry();
        if (geometry is null)
            return;
        if (_selectedPaintLayer is null)
        {
            if (_tool == ViewTool.Erase)
            {
                PaintStatus = "There is no layer to erase from yet.";
                return;
            }
            AddPaintLayer("Skin variation", "", "");
        }
        var layer = _selectedPaintLayer!;
        if (!layer.Visible)
        {
            layer.Visible = true;
            _paint.CompositeAll();
            RefreshLayerList();
        }
        _paint.BeginStroke(layer);
        _stroking = true;
        _lastStamp = point;
        _lastNormal = normal;
        StampBoth(geometry.Value, point, normal);
        PaintChanged?.Invoke();
    }

    private void ContinuePaintStroke(Vector3 point, Vector3 normal)
    {
        var geometry = Geometry();
        if (geometry is null)
            return;
        var radius = BrushRadius;
        var spacing = MathF.Max(radius * 0.3f, 0.0002f);
        var distance = Vector3.Distance(point, _lastStamp);
        if (distance < spacing)
            return;
        var steps = Math.Min(200, (int)(distance / spacing));
        var from = _lastStamp;
        var fromNormal = _lastNormal;
        for (var i = 1; i <= steps; i++)
        {
            var t = i / (float)steps;
            StampBoth(geometry.Value, Vector3.Lerp(from, point, t), Vector3.Normalize(Vector3.Lerp(fromNormal, normal, t)));
        }
        _lastStamp = point;
        _lastNormal = normal;
        PaintChanged?.Invoke();
    }

    private void StampBoth(PaintGeometry geometry, Vector3 point, Vector3 normal)
    {
        var brush = Brush(_tool == ViewTool.Erase);
        _paint.StampAt(geometry, point, normal, BrushRadius, brush);
        if (_mirrorPaint)
            _paint.StampAt(geometry, Mirror(point), Mirror(normal), BrushRadius, brush);
    }

    private static Vector3 Mirror(Vector3 value) => new(value.X, -value.Y, value.Z);

    private void EndPaintStroke()
    {
        var layer = _selectedPaintLayer;
        var cells = _paint.EndStroke();
        if (cells.Count == 0 || layer is null)
        {
            PaintStatus = "The brush did not reach any texture. Parts with no texture coordinates cannot hold paint.";
            return;
        }
        _paintOps.Push("paint");
        _paintRedoOps.Clear();
        NotifyPaintHistory();
        RefreshLayerList();
        var saved = SavePaintCells(layer, cells);
        PaintStatus = _tool == ViewTool.Erase
            ? $"Erased from {layer.Name}. {saved}"
            : $"Painted on {layer.Name}. {saved} The source model and its textures were not rewritten.";
        PaintChanged?.Invoke();
    }

    private string SavePaintCells(PaintLayer layer, IReadOnlyCollection<int> cells)
    {
        if (_paintFolder is null)
            return "It is on screen only, because no project is open.";
        var error = _paint.Save(_paintFolder, layer, cells);
        return error ?? "Stored in the project.";
    }

    private void SavePaintList()
    {
        if (_paintFolder is null)
            return;
        var error = _paint.Save(_paintFolder, null, Array.Empty<int>());
        if (error is not null)
            PaintStatus = error;
    }

    private void PickColorAt(Vector3 point)
    {
        var geometry = Geometry();
        if (geometry is null)
            return;
        var sampled = _paint.Sample(geometry.Value, point, BaseForCell, (143, 163, 199));
        if (sampled is null)
        {
            PaintStatus = "No color was found under the pointer.";
            return;
        }
        BrushColor = Color.FromRgb(sampled.Value.R, sampled.Value.G, sampled.Value.B);
        PaintStatus = $"Took {_brushHex} from the model. It is the texture color at that spot, before lighting. Paint is selected again.";
        SetTool(ViewTool.Paint, true);
    }

    private DecodedTexture? BaseForCell(int cell)
    {
        if (cell > 0 && _slotByTexture.TryGetValue(cell - 1, out var slot) && slot < _partTextures.Count)
            return _partTextures[slot].Image;
        return _texture;
    }

    private void AddPaintLayer(string kindLabel, string target, string name)
    {
        var kind = kindLabel switch
        {
            "Armor area" => PaintLayer.KindArmor,
            "Customization" => PaintLayer.KindCustom,
            _ => PaintLayer.KindSkin
        };
        if (kind != PaintLayer.KindSkin && string.IsNullOrWhiteSpace(target))
            target = kind == PaintLayer.KindArmor ? ArmorAreaChoices[0] : CustomizationChoices[0];
        if (kind == PaintLayer.KindSkin)
            target = "";
        name = name.Trim();
        if (name.Length == 0)
        {
            var stem = kind switch
            {
                PaintLayer.KindArmor => target,
                PaintLayer.KindCustom => target,
                _ => "Skin"
            };
            var number = 1;
            while (_paint.Layers.Any(layer => layer.Name == $"{stem} {number}"))
                number++;
            name = $"{stem} {number}";
        }
        var added = _paint.AddLayer(name, kind, target);
        RefreshLayerList();
        SelectedPaintLayer = added;
        NewLayerName = "";
        SavePaintList();
        PaintStatus = $"Added {added.Label}. New paint goes on the selected layer.";
    }

    private void RemovePaintLayer()
    {
        if (_selectedPaintLayer is null)
        {
            PaintStatus = "Select a layer first.";
            return;
        }
        var removed = _selectedPaintLayer;
        _paint.RemoveLayer(removed);
        _paintOps.Clear();
        _paintRedoOps.Clear();
        NotifyPaintHistory();
        if (_paintFolder is not null)
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(_paintFolder, removed.Id + ".cell*.png"))
                    File.Delete(file);
            }
            catch (Exception)
            {
            }
        }
        _selectedPaintLayer = null;
        RefreshLayerList();
        SelectedPaintLayer = _paint.Layers.LastOrDefault();
        SavePaintList();
        PaintStatus = $"Removed {removed.Name} and its paint. Paint undo history was cleared.";
        PaintChanged?.Invoke();
    }

    private void ToggleLayer()
    {
        if (_selectedPaintLayer is null)
            return;
        _selectedPaintLayer.Visible = !_selectedPaintLayer.Visible;
        _paint.CompositeAll();
        RefreshLayerList();
        SavePaintList();
        PaintStatus = _selectedPaintLayer.Visible ? $"{_selectedPaintLayer.Name} is shown." : $"{_selectedPaintLayer.Name} is hidden. It is kept in the project.";
        PaintChanged?.Invoke();
    }

    private void ClearLayer()
    {
        var layer = _selectedPaintLayer;
        if (layer is null || layer.IsEmpty)
        {
            PaintStatus = "That layer has no paint.";
            return;
        }
        _paint.ClearLayer(layer);
        _paintOps.Push("paint");
        _paintRedoOps.Clear();
        NotifyPaintHistory();
        if (_paintFolder is not null)
            _paint.Save(_paintFolder, layer);
        PaintStatus = $"Cleared {layer.Name}. Undo brings it back.";
        PaintChanged?.Invoke();
    }

    private void FilterLayer(bool soften)
    {
        var layer = _selectedPaintLayer;
        if (layer is null || layer.IsEmpty)
        {
            PaintStatus = "Select a layer with paint on it first.";
            return;
        }
        if (soften)
            _paint.Soften(layer);
        else
            _paint.Crisp(layer);
        _paintOps.Push("paint");
        _paintRedoOps.Clear();
        NotifyPaintHistory();
        if (_paintFolder is not null)
            _paint.Save(_paintFolder, layer);
        PaintStatus = soften
            ? $"Softened {layer.Name} by one texel. Press it again for more, or Undo."
            : $"Sharpened the edges of {layer.Name}. Press it again for more, or Undo.";
        PaintChanged?.Invoke();
    }

    public void PaintUndo() => PaintStep(_paintOps, _paintRedoOps, true);

    public void PaintRedo() => PaintStep(_paintRedoOps, _paintOps, false);

    private void PaintStep(Stack<string> from, Stack<string> to, bool undo)
    {
        if (from.Count == 0)
            return;
        var kind = from.Pop();
        to.Push(kind);
        if (kind == "armor")
            StepArmor(undo);
        else if (kind == "paint")
        {
            if (undo)
                _paint.Undo();
            else
                _paint.Redo();
            if (_paintFolder is not null)
            {
                foreach (var group in _paint.LastSwapCells(undo).GroupBy(item => item.Layer))
                    _paint.Save(_paintFolder, group.Key, group.Select(item => item.Cell).ToList());
            }
            RefreshLayerList();
            PaintChanged?.Invoke();
        }
        else
        {
            var source = undo ? _strokeUndo : _strokeRedo;
            var target = undo ? _strokeRedo : _strokeUndo;
            if (source.Count > 0)
            {
                target.Push(JsonSerializer.Serialize(_strokes));
                RestoreStrokes(source.Pop());
            }
        }
        NotifyPaintHistory();
        var what = kind == "paint" ? "paint step" : kind == "armor" ? "drawn armor step" : "3D drawing step";
        PaintStatus = (undo ? $"Undid the last {what}." : $"Redid that {what}.")
            + $" {_strokes.Count} 3D {(_strokes.Count == 1 ? "shape is" : "shapes are")} on the model. {from.Count} more {(from.Count == 1 ? "step" : "steps")} can be {(undo ? "undone" : "redone")}.";
    }

    private void NotifyPaintHistory()
    {
        PaintUndoCommand.NotifyCanExecuteChanged();
        PaintRedoCommand.NotifyCanExecuteChanged();
    }

    private void RefreshLayerList()
    {
        var selected = _selectedPaintLayer;
        PaintLayers.Clear();
        foreach (var layer in _paint.Layers)
            PaintLayers.Add(layer);
        _selectedPaintLayer = null;
        SelectedPaintLayer = selected is not null && _paint.Layers.Contains(selected) ? selected : null;
    }

    /// <summary>Loads the paint and the 3D shapes stored for the open model. Called when the model or the project changes.</summary>
    private void LoadPaint()
    {
        if (_stroking)
            PointerUp();
        _paintOps.Clear();
        _paintRedoOps.Clear();
        _strokeUndo.Clear();
        _strokeRedo.Clear();
        _strokes.Clear();
        _liveStroke = _liveMirror = null;
        _paintCells = null;
        _paintSides = null;
        _paintFolder = null;
        _modelSize = 1f;
        string? error = null;
        if (_mesh is null || string.IsNullOrWhiteSpace(_path))
            _paint = new PaintSurface();
        else
        {
            _paintCells = PaintCellsFor(_mesh);
            _paintSides = new float[_mesh.VertexCount];
            for (var v = 0; v < _paintSides.Length && v * 3 + 1 < _mesh.Positions.Length; v++)
                _paintSides[v] = _mesh.Positions[v * 3 + 1];
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            for (var i = 0; i + 2 < _mesh.Positions.Length; i += 3)
            {
                var p = new Vector3(_mesh.Positions[i], _mesh.Positions[i + 1], _mesh.Positions[i + 2]);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            if (_mesh.Positions.Length >= 3)
                _modelSize = MathF.Max(0.01f, Vector3.Distance(min, max));
            var project = _session.Projects.DirectoryPath;
            if (!string.IsNullOrWhiteSpace(project))
            {
                _paintFolder = PaintSurface.FolderFor(project, _path);
                _paint = PaintSurface.Load(_paintFolder, out error);
                _strokes.AddRange(StrokeMesh.Load(project, _path));
            }
            else
                _paint = new PaintSurface();
        }
        _selectedPaintLayer = null;
        RefreshLayerList();
        SelectedPaintLayer = _paint.Layers.LastOrDefault();
        RefreshStrokeList();
        LoadDrawnArmor();
        _extraDirty = true;
        OnPropertyChanged(nameof(Paint));
        OnPropertyChanged(nameof(PaintDetail));
        OnPropertyChanged(nameof(PaintSmooth));
        NotifyPaintHistory();
        if (error is not null)
            PaintStatus = error;
        else if (_mesh is not null)
        {
            PaintStatus = _paintFolder is null
                ? "No project is open, so paint stays on screen and is not saved. Open or create a project to keep it."
                : _paint.HasPaint || _strokes.Count > 0
                    ? $"Loaded {_paint.Layers.Count} paint {(_paint.Layers.Count == 1 ? "layer" : "layers")} and {_strokes.Count} 3D {(_strokes.Count == 1 ? "shape" : "shapes")} from the project."
                    : "Pick Paint and drag on the model. Paint is stored in the project, and the source model is not rewritten.";
        }
        PaintChanged?.Invoke();
    }

    /// <summary>One number per vertex: which atlas cell that vertex paints into. Cell 0 is for parts that name no texture.</summary>
    public static float[] PaintCellsFor(ModelMesh mesh)
    {
        var cells = new float[mesh.VertexCount];
        foreach (var part in mesh.Submeshes)
        {
            if (part.Index >= mesh.SubmeshMaterials.Count)
                continue;
            var texture = mesh.SubmeshMaterials[part.Index].TextureIndex;
            var cell = texture < 0 ? 0 : Math.Min(texture, PaintSurface.BaseCells - 2) + 1;
            var end = Math.Min(mesh.Indices.Length, part.IndexStart + part.IndexCount);
            for (var k = part.IndexStart; k < end; k++)
            {
                var vertex = (int)mesh.Indices[k];
                if (vertex < cells.Length)
                    cells[vertex] = cell;
            }
        }
        return cells;
    }

    private void SaveVariation()
    {
        var project = _session.Projects.DirectoryPath;
        if (_mesh is null || string.IsNullOrWhiteSpace(_path))
        {
            PaintStatus = "Load a model first.";
            return;
        }
        if (string.IsNullOrWhiteSpace(project))
        {
            PaintStatus = "Open or create a project first. A skin variation is written into the project folder.";
            return;
        }
        var visible = _paint.Layers.Where(layer => layer.Visible && !layer.IsEmpty).ToList();
        if (visible.Count == 0 && _strokes.Count == 0)
        {
            PaintStatus = "There is no visible paint to save. Paint something, or show a layer.";
            return;
        }
        var name = SafeName(_variationName);
        if (name.Length == 0)
            name = "Variation 1";
        var stem = Path.GetFileNameWithoutExtension(_path);
        var written = new List<string>();
        var notes = new List<string>();
        var manifest = new VariationManifest { Name = name, Model = _path, CellSize = _paint.CellSize };
        try
        {
            var skins = visible.Where(layer => layer.Kind == PaintLayer.KindSkin).ToList();
            if (skins.Count > 0)
            {
                var folder = Path.Combine(project, "Skins", name);
                Directory.CreateDirectory(folder);
                foreach (var cell in _paint.PaintedCells(skins))
                {
                    var baseImage = BaseForCell(cell);
                    var flat = _paint.Flatten(skins, cell, baseImage);
                    var file = Path.Combine(folder, $"{stem}.{CellName(cell)}.png");
                    PngWriter.Write(file, flat.Width, flat.Height, flat.Rgba);
                    var blp = Path.ChangeExtension(file, ".blp");
                    BlpImage.WriteFromRgba(blp, flat.Width, flat.Height, flat.Rgba);
                    written.Add(Path.GetFileName(file));
                    manifest.Files.Add(new VariationFile { Kind = "skin", Texture = cell - 1, Png = Rel(project, file), Blp = Rel(project, blp), OnBaseTexture = baseImage is not null });
                    if (baseImage is null)
                        notes.Add($"{Path.GetFileName(file)} is the paint alone, because that part's own texture is not loaded.");
                }
            }
            foreach (var layer in visible.Where(layer => layer.Kind != PaintLayer.KindSkin))
            {
                var root = layer.Kind == PaintLayer.KindArmor ? "Armor" : "Customization";
                var folder = layer.Kind == PaintLayer.KindArmor
                    ? Path.Combine(project, root, "Areas", SafeName(layer.Target))
                    : Path.Combine(project, root, SafeName(layer.Target));
                Directory.CreateDirectory(folder);
                foreach (var cell in _paint.PaintedCells([layer]))
                {
                    var flat = _paint.Flatten([layer], cell, null);
                    var file = Path.Combine(folder, $"{SafeName(layer.Name)}.{CellName(cell)}.png");
                    PngWriter.Write(file, flat.Width, flat.Height, flat.Rgba);
                    written.Add(Path.GetFileName(file));
                    manifest.Files.Add(new VariationFile
                    {
                        Kind = layer.Kind,
                        Target = layer.Target,
                        Option = layer.Name,
                        Texture = cell - 1,
                        Png = Rel(project, file),
                        HasModelPart = layer.HasModelPart
                    });
                }
            }
            if (_strokes.Count > 0)
            {
                var folder = Path.Combine(project, "Skins", name);
                Directory.CreateDirectory(folder);
                var built = StrokeMesh.Build(_strokes, null, null);
                var file = Path.Combine(folder, $"{stem}.drawn-3d.obj");
                StrokeMesh.WriteObj(file, built.Vertices, built.Indices);
                written.Add(Path.GetFileName(file));
                manifest.Files.Add(new VariationFile { Kind = "3d", Png = Rel(project, file) });
            }
            var list = Path.Combine(project, "Skins", name);
            Directory.CreateDirectory(list);
            File.WriteAllText(Path.Combine(list, "variation.json"), JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            PaintStatus = $"The variation was not fully written. {ex.Message}";
            return;
        }
        _session.Projects.IndexAssets();
        var summary = $"Saved \"{name}\": {written.Count} {(written.Count == 1 ? "file" : "files")} ({string.Join(", ", written.Take(6))}{(written.Count > 6 ? ", and more" : "")}). Skin files are the model's texture with the paint on it, as PNG and as a 256-color BLP. Armor areas and customization options are see-through PNG overlays. Skins/{name}/variation.json lists them.";
        if (notes.Count > 0)
            summary += " " + string.Join(" ", notes);
        summary += " Metallic and glow are a viewer finish and are not stored in those images. The game's own skin and customization rows are not written by this build.";
        PaintStatus = summary;
        _session.Log.Info(summary);
    }

    private static string CellName(int cell) => cell == 0 ? "plain" : "tex" + (cell - 1);

    private static string Rel(string root, string file) => Path.GetRelativePath(root, file).Replace('\\', '/');

    private static string SafeName(string? name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string((name ?? "").Select(character => invalid.Contains(character) ? '-' : character).ToArray()).Trim(' ', '.');
    }

    private Stroke3D NewStroke(string shape)
    {
        var strength = (float)(_finishStrength / 100.0);
        return new Stroke3D
        {
            Id = _strokes.Count == 0 ? 1 : _strokes.Max(item => item.Id) + 1,
            Shape = shape,
            Radius = BrushRadius,
            Lift = (float)(_lineLift / 100.0),
            PointyStart = _pointyStart,
            PointyEnd = _pointyEnd,
            TipLength = (float)(_tipLength / 100.0),
            Length = _modelSize * (float)_spikeLength / 100f,
            Sides = (int)_lineSides,
            R = _brushColor.R,
            G = _brushColor.G,
            B = _brushColor.B,
            Opacity = (float)(_brushOpacity / 100.0),
            Metal = _brushFinish == FinishMetallic ? strength : 0f,
            Glow = _brushFinish == FinishGlowing ? strength : 0f
        };
    }

    private void AddPoint(Stroke3D stroke, Vector3 point, Vector3 normal)
    {
        var anchor = -1;
        var rest = point;
        if (_mesh is not null)
        {
            var drawn = _drawPositions ?? _mesh.Positions;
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
            if (anchor >= 0 && !ReferenceEquals(drawn, _mesh.Positions) && anchor * 3 + 2 < _mesh.Positions.Length)
            {
                rest -= new Vector3(
                    drawn[anchor * 3] - _mesh.Positions[anchor * 3],
                    drawn[anchor * 3 + 1] - _mesh.Positions[anchor * 3 + 1],
                    drawn[anchor * 3 + 2] - _mesh.Positions[anchor * 3 + 2]);
            }
        }
        stroke.Points.AddRange([rest.X, rest.Y, rest.Z, normal.X, normal.Y, normal.Z]);
        stroke.Anchors.Add(anchor);
    }

    private void BeginLine(Vector3 point, Vector3 normal)
    {
        _liveStroke = NewStroke(Stroke3D.ShapeLine);
        AddPoint(_liveStroke, point, normal);
        _liveMirror = null;
        if (_mirrorPaint)
        {
            _liveMirror = NewStroke(Stroke3D.ShapeLine);
            _liveMirror.Id = _liveStroke.Id + 1;
            AddPoint(_liveMirror, Mirror(point), Mirror(normal));
        }
        _lastStamp = point;
        _stroking = true;
        _extraDirty = true;
        PaintChanged?.Invoke();
    }

    private void ContinueLine(Vector3 point, Vector3 normal)
    {
        if (_liveStroke is null)
            return;
        if (Vector3.Distance(point, _lastStamp) < MathF.Max(BrushRadius * 0.7f, _modelSize * 0.004f))
            return;
        AddPoint(_liveStroke, point, normal);
        if (_liveMirror is not null)
            AddPoint(_liveMirror, Mirror(point), Mirror(normal));
        _lastStamp = point;
        _extraDirty = true;
        PaintChanged?.Invoke();
    }

    /// <summary>
    /// Shift-drag on a 3D line: the next point is where the pointer's ray meets a plane facing the camera through
    /// the last point, so the line leaves the body and grows outward. It still follows the nearest body vertex in poses.
    /// </summary>
    public void PointerDragFree(Vector3 origin, Vector3 direction)
    {
        if (!_stroking || _tool != ViewTool.Line3D || _liveStroke is null || _liveStroke.PointCount == 0)
            return;
        var facing = Vector3.Normalize(direction);
        var denominator = Vector3.Dot(facing, facing);
        var t = Vector3.Dot(_lastStamp - origin, facing) / denominator;
        if (t <= 0)
            return;
        var point = origin + facing * t;
        if (Vector3.Distance(point, _lastStamp) < MathF.Max(BrushRadius * 0.7f, _modelSize * 0.004f))
            return;
        var last = _liveStroke.PointCount - 1;
        var lastNormal = new Vector3(_liveStroke.Points[last * 6 + 3], _liveStroke.Points[last * 6 + 4], _liveStroke.Points[last * 6 + 5]);
        var heading = point - _lastStamp;
        var normal = Vector3.Normalize(lastNormal + Vector3.Normalize(heading) * 0.5f);
        AddPoint(_liveStroke, point, normal);
        if (_liveMirror is not null)
            AddPoint(_liveMirror, Mirror(point), Mirror(normal));
        _lastStamp = point;
        _extraDirty = true;
        PaintStatus = "Shift is pulling the line off the body. Let go of Shift to follow the surface again.";
        PaintChanged?.Invoke();
    }

    private void EndLine()
    {
        var stroke = _liveStroke;
        var mirror = _liveMirror;
        _liveStroke = _liveMirror = null;
        _extraDirty = true;
        if (stroke is null || stroke.PointCount < 2)
        {
            PaintStatus = "Drag along the model to draw a 3D line. A single click is too short. Use Spike for a single point.";
            PaintChanged?.Invoke();
            return;
        }
        RememberStrokes();
        _strokes.Add(stroke);
        if (mirror is not null && mirror.PointCount >= 2)
            _strokes.Add(mirror);
        CommitStrokes($"Drew 3D line {stroke.Id}{(mirror is not null ? " and its mirror" : "")}. {StrokeEnds(stroke)}");
        SelectedStroke = stroke;
    }

    private static string StrokeEnds(Stroke3D stroke) => (stroke.PointyStart, stroke.PointyEnd) switch
    {
        (true, true) => "Both ends are pointy.",
        (false, true) => "It ends in a point.",
        (true, false) => "It starts from a point.",
        _ => "Both ends are flat."
    };

    private void AddSpike(Vector3 point, Vector3 normal)
    {
        RememberStrokes();
        var spike = NewStroke(Stroke3D.ShapeSpike);
        AddPoint(spike, point, normal);
        _strokes.Add(spike);
        if (_mirrorPaint)
        {
            var twin = NewStroke(Stroke3D.ShapeSpike);
            AddPoint(twin, Mirror(point), Mirror(normal));
            _strokes.Add(twin);
        }
        CommitStrokes($"Added spike {spike.Id}{(_mirrorPaint ? " and its mirror" : "")}, {spike.Length:0.###} long. {(spike.PointyEnd ? "It ends in a point." : "Its tip is flat. Turn on Pointy end for a sharp one.")}");
        SelectedStroke = spike;
    }

    private void RememberStrokes()
    {
        _strokeUndo.Push(JsonSerializer.Serialize(_strokes));
        _strokeRedo.Clear();
        _paintOps.Push("stroke");
        _paintRedoOps.Clear();
        NotifyPaintHistory();
    }

    private void RestoreStrokes(string json)
    {
        _strokes.Clear();
        _strokes.AddRange(JsonSerializer.Deserialize<List<Stroke3D>>(json) ?? []);
        CommitStrokes(null);
    }

    private void CommitStrokes(string? message)
    {
        _extraDirty = true;
        RefreshStrokeList();
        var stored = "It is on screen only, because no project is open.";
        if (_path is not null && StrokeMesh.Save(_session.Projects.DirectoryPath, _path, _strokes) is not null)
            stored = "Stored in the project.";
        if (message is not null)
            PaintStatus = $"{message} {stored} The source model was not rewritten.";
        PaintChanged?.Invoke();
    }

    private void RefreshStrokeList()
    {
        var selected = _selectedStroke?.Id;
        Strokes.Clear();
        foreach (var stroke in _strokes)
            Strokes.Add(stroke);
        SelectedStroke = _strokes.FirstOrDefault(item => item.Id == selected);
    }

    private void DeleteStroke()
    {
        if (_selectedStroke is null)
        {
            PaintStatus = "Select a 3D shape in the list first.";
            return;
        }
        RememberStrokes();
        var id = _selectedStroke.Id;
        _strokes.RemoveAll(item => item.Id == id);
        CommitStrokes($"Removed 3D shape {id}.");
    }

    private void ClearStrokes()
    {
        if (_strokes.Count == 0)
        {
            PaintStatus = "There are no 3D shapes to remove.";
            return;
        }
        RememberStrokes();
        var count = _strokes.Count;
        _strokes.Clear();
        CommitStrokes($"Removed all {count} 3D shapes. Undo brings them back.");
    }

    private void RestyleStroke()
    {
        if (_selectedStroke is null)
        {
            PaintStatus = "Select a 3D shape in the list first.";
            return;
        }
        RememberStrokes();
        var style = NewStroke(_selectedStroke.Shape);
        var target = _strokes.First(item => item.Id == _selectedStroke.Id);
        target.Radius = style.Radius;
        target.Lift = style.Lift;
        target.PointyStart = style.PointyStart;
        target.PointyEnd = style.PointyEnd;
        target.TipLength = style.TipLength;
        target.Length = style.Length;
        target.Sides = style.Sides;
        target.R = style.R;
        target.G = style.G;
        target.B = style.B;
        target.Opacity = style.Opacity;
        target.Metal = style.Metal;
        target.Glow = style.Glow;
        CommitStrokes($"Shape {target.Id} now uses the current color, size, finish, and end settings.");
    }

    private void ExportStrokes()
    {
        if (_strokes.Count == 0 || _path is null)
        {
            PaintStatus = "Draw a 3D line or a spike first.";
            return;
        }
        var folder = _session.Projects.DirectoryPath is { Length: > 0 } project
            ? Path.Combine(project, "Models", "Drawn")
            : Path.GetDirectoryName(_path) ?? "";
        try
        {
            Directory.CreateDirectory(folder);
            var built = StrokeMesh.Build(_strokes, null, null);
            var file = Path.Combine(folder, Path.GetFileNameWithoutExtension(_path) + ".drawn-3d.obj");
            PaintStatus = StrokeMesh.WriteObj(file, built.Vertices, built.Indices) + $" It is in {folder}. It is a separate file in the model's rest pose. It is not merged into the M2.";
        }
        catch (Exception ex)
        {
            PaintStatus = $"The OBJ was not written. {ex.Message}";
        }
    }

    private void PlacePieceAt(Vector3 point)
    {
        if (_armor is null || _armor.Blocked)
        {
            SlotStatus = _armor?.LastError ?? "Open a project before placing armor. Placements are stored in the project.";
            return;
        }
        if (!_slotMeshes.ContainsKey(_selectedSlot.Id))
            UseTestShape();
        if (!ReadSlot(out _, out _, out _, out var rx, out var ry, out var rz, out var sx, out var sy, out var sz))
            return;
        WriteSlot(point.X, point.Y, point.Z, rx, ry, rz, sx, sy, sz);
        if (!_showArmor)
        {
            _showArmor = true;
            OnPropertyChanged(nameof(ShowArmor));
        }
        SetTool(ViewTool.PlacePiece, false);
        if (_selectedSlot.Id == "shoulder" && TwoShoulders)
        {
            // Two shoulders: the right one lands at once at the mirror of this spot; click either to move it on its own.
            PairShoulder(replaceModel: false);
            RefreshSlotFields();
            SceneChanged?.Invoke();
            return;
        }
        SlotStatus = $"{_selectedSlot.Label} now sits at {point.X:0.###}, {point.Y:0.###}, {point.Z:0.###}, where you clicked. Fine-tune it with Placement below, or click Place on model again. The source model was not rewritten.";
        SceneChanged?.Invoke();
    }

    private sealed class VariationManifest
    {
        public string Name { get; set; } = "";
        public string Model { get; set; } = "";
        public int CellSize { get; set; }
        public List<VariationFile> Files { get; set; } = [];
    }

    private sealed class VariationFile
    {
        public string Kind { get; set; } = "";
        public string? Target { get; set; }
        public string? Option { get; set; }
        public int Texture { get; set; } = -1;
        public string Png { get; set; } = "";
        public string? Blp { get; set; }
        public bool OnBaseTexture { get; set; }
        public bool HasModelPart { get; set; }
    }
}
