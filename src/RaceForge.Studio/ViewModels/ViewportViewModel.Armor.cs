using System.Collections.ObjectModel;
using System.Numerics;
using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using RaceForge.Studio.Formats;
using RaceForge.Studio.Models;
using RaceForge.Studio.Services;

namespace RaceForge.Studio.ViewModels;

/// <summary>Armor drawn on the body: Draw armor adds the triangles under the brush to the selected slot's plate.</summary>
public sealed partial class ViewportViewModel
{
    private readonly Dictionary<string, DrawnArmor> _drawnArmor = new();
    private readonly Stack<string> _armorUndo = new();
    private readonly Stack<string> _armorRedo = new();
    private Vector3[]? _restCenters;
    private bool _armorEraser;
    private bool _armorChanged;
    private IRelayCommand? _clearDrawnArmor, _armorUseBrush;

    public bool ArmorEraser
    {
        get => _armorEraser;
        set
        {
            if (SetProperty(ref _armorEraser, value))
                SlotStatus = value
                    ? "Draw armor now removes plate where you drag. Turn Remove off to add again."
                    : "Draw armor adds plate where you drag.";
        }
    }

    /// <summary>Plate height above the skin, in hundredths of the model's size.</summary>
    public double ArmorThickness
    {
        get => Math.Round(CurrentArmor()?.Thickness * 100 ?? 1.2, 2);
        set => EditArmor(armor => armor.Thickness = (float)Math.Clamp(value, 0.1, 8) / 100f);
    }

    public double ArmorSmooth
    {
        get => CurrentArmor()?.Smooth ?? 1;
        set => EditArmor(armor => armor.Smooth = (int)Math.Round(Math.Clamp(value, 0, 6)));
    }

    public string ArmorThicknessLabel => $"{ArmorThickness:0.##}%";
    public string ArmorSmoothLabel => $"{ArmorSmooth:0}";

    public string DrawnArmorSummary
    {
        get
        {
            var armor = CurrentArmor();
            return armor is null || armor.Triangles.Count == 0
                ? $"No armor is drawn for {_selectedSlot.Label} yet."
                : $"{_selectedSlot.Label}: {armor.Triangles.Count} body triangles are covered.";
        }
    }

    public IRelayCommand ClearDrawnArmorCommand => _clearDrawnArmor ??= new RelayCommand(ClearDrawnArmor);
    public IRelayCommand ArmorUseBrushCommand => _armorUseBrush ??= new RelayCommand(UseBrushOnArmor);

    private DrawnArmor? CurrentArmor() => _drawnArmor.TryGetValue(_selectedSlot.Id, out var armor) ? armor : null;

    private DrawnArmor ArmorForSlot()
    {
        if (_drawnArmor.TryGetValue(_selectedSlot.Id, out var armor))
            return armor;
        armor = new DrawnArmor { Slot = _selectedSlot.Id };
        ApplyBrush(armor);
        _drawnArmor[_selectedSlot.Id] = armor;
        return armor;
    }

    private void ApplyBrush(DrawnArmor armor)
    {
        var strength = (float)(_finishStrength / 100.0);
        armor.R = _brushColor.R;
        armor.G = _brushColor.G;
        armor.B = _brushColor.B;
        armor.Opacity = (float)(_brushOpacity / 100.0);
        armor.Metal = _brushFinish == FinishMetallic ? strength : _brushFinish == FinishGlowing ? 0f : 0.15f;
        armor.Glow = _brushFinish == FinishGlowing ? strength : 0f;
    }

    private void LoadDrawnArmor()
    {
        _drawnArmor.Clear();
        _armorUndo.Clear();
        _armorRedo.Clear();
        _restCenters = null;
        foreach (var armor in ArmorShell.Load(_session.Projects.DirectoryPath, _path))
            _drawnArmor[armor.Slot] = armor;
        NotifyArmorFields();
    }

    private void NotifyArmorFields()
    {
        OnPropertyChanged(nameof(HasArmorTexture));
        OnPropertyChanged(nameof(ArmorTexSize));
        OnPropertyChanged(nameof(ArmorTexShiftX));
        OnPropertyChanged(nameof(ArmorTexShiftY));
        OnPropertyChanged(nameof(ArmorTexSizeLabel));
        OnPropertyChanged(nameof(ArmorTexShiftXLabel));
        OnPropertyChanged(nameof(ArmorTexShiftYLabel));
        OnPropertyChanged(nameof(ArmorTexTurn));
        OnPropertyChanged(nameof(ArmorTexTurnLabel));
        OnPropertyChanged(nameof(ArmorThickness));
        OnPropertyChanged(nameof(ArmorThicknessLabel));
        OnPropertyChanged(nameof(ArmorSmooth));
        OnPropertyChanged(nameof(ArmorSmoothLabel));
        OnPropertyChanged(nameof(DrawnArmorSummary));
        OnPropertyChanged(nameof(DrawnPieces));
    }

    /// <summary>One row per drawn piece, with a box to show or hide it on screen.</summary>
    public IReadOnlyList<DrawnPieceRow> DrawnPieces =>
        _drawnArmor.Values.Where(armor => armor.Triangles.Count > 0)
            .OrderBy(armor => ArmorSlot.All.ToList().FindIndex(slot => slot.Id == armor.Slot))
            .Select(armor => new DrawnPieceRow(ArmorSlot.All.FirstOrDefault(slot => slot.Id == armor.Slot)?.Label ?? armor.Slot, !armor.Hidden, shown =>
            {
                armor.Hidden = !shown;
                StoreArmor(armor);
                _extraDirty = true;
                SceneChanged?.Invoke();
                PaintChanged?.Invoke();
            }))
            .ToList();

    private string ArmorSnapshot() => JsonSerializer.Serialize(_drawnArmor.Values.ToList());

    private void RememberArmor()
    {
        _armorUndo.Push(ArmorSnapshot());
        _armorRedo.Clear();
        _paintOps.Push("armor");
        _paintRedoOps.Clear();
        NotifyPaintHistory();
    }

    private void RestoreArmor(string snapshot)
    {
        var before = _drawnArmor.Keys.ToList();
        _drawnArmor.Clear();
        foreach (var armor in JsonSerializer.Deserialize<List<DrawnArmor>>(snapshot) ?? [])
            _drawnArmor[armor.Slot] = armor;
        foreach (var slot in before.Union(_drawnArmor.Keys).Distinct())
            StoreArmor(_drawnArmor.TryGetValue(slot, out var armor) ? armor : new DrawnArmor { Slot = slot });
        _extraDirty = true;
        NotifyArmorFields();
        SceneChanged?.Invoke();
    }

    /// <summary>Undo and redo for drawn armor, called from the shared paint history.</summary>
    private bool StepArmor(bool undo)
    {
        var from = undo ? _armorUndo : _armorRedo;
        var to = undo ? _armorRedo : _armorUndo;
        if (from.Count == 0)
            return false;
        to.Push(ArmorSnapshot());
        RestoreArmor(from.Pop());
        return true;
    }

    private void EditArmor(Action<DrawnArmor> change)
    {
        var armor = CurrentArmor();
        if (armor is null)
        {
            SlotStatus = $"Draw some armor on {_selectedSlot.Label} first, then shape it.";
            NotifyArmorFields();
            return;
        }
        change(armor);
        StoreArmor(armor);
        _extraDirty = true;
        NotifyArmorFields();
        SceneChanged?.Invoke();
        PaintChanged?.Invoke();
    }

    private void StoreArmor(DrawnArmor armor)
    {
        var project = _session.Projects.DirectoryPath;
        if (project is null || _path is null)
            return;
        var error = ArmorShell.Save(project, _path, armor);
        if (error is not null)
            SlotStatus = error;
    }

    /// <summary>One brush stamp of Draw armor: add (or with Remove on, take away) the triangles under the brush.</summary>
    private void DrawArmorAt(Vector3 point, Vector3 normal)
    {
        if (_mesh is null)
            return;
        if (!_armorChanged)
        {
            RememberArmor();
            _armorChanged = true;
        }
        var armor = ArmorForSlot();
        var positions = _drawPositions ?? _mesh.Positions;
        var under = ArmorShell.TrianglesUnder(positions, _mesh.Indices, point, normal, BrushRadius, _paintThrough).ToList();
        if (_mirrorPaint && under.Count > 0)
        {
            _restCenters ??= ArmorShell.Centers(_mesh.Positions, _mesh.Indices);
            under.AddRange(under.Select(t => ArmorShell.MirrorTriangle(_mesh.Positions, _mesh.Indices, t, _restCenters)).Where(t => t >= 0).ToList());
        }
        var set = new HashSet<int>(armor.Triangles);
        var before = set.Count;
        if (_armorEraser)
            set.ExceptWith(under);
        else
            set.UnionWith(under);
        if (set.Count == before && !_armorEraser)
            return;
        armor.Triangles = set.OrderBy(t => t).ToList();
        _extraDirty = true;
        if (!_showArmor)
        {
            _showArmor = true;
            OnPropertyChanged(nameof(ShowArmor));
        }
        OnPropertyChanged(nameof(DrawnArmorSummary));
        PaintChanged?.Invoke();
    }

    private void EndArmorStroke()
    {
        if (!_armorChanged)
            return;
        _armorChanged = false;
        OnPropertyChanged(nameof(DrawnPieces));
        if (CurrentArmor() is { } armor)
        {
            // On a creature the game texture is stretched over what is drawn, so it follows the plate as it grows; the Size, Move and Rotate settings stay.
            if (armor.TextureFiles.Count > 0 && _mesh is not null && !_mesh.Textures.Any(texture => texture.Type == 1))
            {
                var (size, shiftU, shiftV, turn) = (armor.TexSize, armor.TexShiftU, armor.TexShiftV, armor.TexTurn);
                if (ArmorTextures.Fit(armor, _mesh.Uvs, _mesh.Indices, ArmorArea(armor)))
                    (armor.TexSize, armor.TexShiftU, armor.TexShiftV, armor.TexTurn) = (size, shiftU, shiftV, turn);
            }
            StoreArmor(armor);
        }
        SlotStatus = _session.Projects.DirectoryPath is null
            ? "The armor is on screen only, because no project is open."
            : $"{DrawnArmorSummary} Stored in the project. It moves with the body when a pose plays. The source model was not rewritten.";
        SceneChanged?.Invoke();
    }

    private void ClearDrawnArmor()
    {
        var armor = CurrentArmor();
        if (armor is null || armor.Triangles.Count == 0)
        {
            SlotStatus = $"Nothing is drawn on {_selectedSlot.Label}.";
            return;
        }
        RememberArmor();
        armor.Triangles.Clear();
        StoreArmor(armor);
        _drawnArmor.Remove(armor.Slot);
        _extraDirty = true;
        NotifyArmorFields();
        SlotStatus = $"Cleared the drawn armor on {_selectedSlot.Label}. Undo brings it back.";
        SceneChanged?.Invoke();
        PaintChanged?.Invoke();
    }

    private void UseBrushOnArmor()
    {
        var armor = CurrentArmor();
        if (armor is null)
        {
            SlotStatus = "New armor already takes the brush color and finish from the Paint tab. Draw some first.";
            return;
        }
        RememberArmor();
        ApplyBrush(armor);
        StoreArmor(armor);
        _extraDirty = true;
        SlotStatus = $"{_selectedSlot.Label} now uses {_brushHex}, {_brushFinish}.";
        SceneChanged?.Invoke();
        PaintChanged?.Invoke();
    }

    /// <summary>Adds every slot's drawn plate to the 3D shapes, built on the body as it is drawn right now.</summary>
    private void AppendDrawnArmor(List<float> vertices, List<uint> indices)
    {
        _texturedShells.Clear();
        if (_mesh is null || !_showArmor || _drawnArmor.Count == 0)
            return;
        var positions = _drawPositions ?? _mesh.Positions;
        var normals = _drawNormals ?? _mesh.Normals;
        foreach (var armor in _drawnArmor.Values.Where(item => !item.Hidden))
        {
            // A plate wearing game textures is drawn as its own textured mesh.
            if (armor.TextureFiles.Count > 0 && AddTexturedShell(armor, positions, normals))
                continue;
            ArmorShell.Build(armor, positions, normals, _mesh.Indices, _modelSize, vertices, indices);
        }
    }

    // ---------- auto attach points ----------

    private IRelayCommand? _autoAttach;

    public IRelayCommand AutoAttachCommand => _autoAttach ??= new RelayCommand(AutoAttachAll);

    /// <summary>Puts every 3D piece (helm, shoulders, back, belt, weapons, sheaths) on the spot this body has for it.</summary>
    private void AutoAttachAll()
    {
        if (_mesh is null || string.IsNullOrWhiteSpace(_path))
        {
            SlotStatus = "Load a model first.";
            return;
        }
        if (_armor is null || _armor.Blocked)
        {
            SlotStatus = _armor?.LastError ?? "Open a project first. Attach points are stored in the project.";
            return;
        }
        var spots = AutoAttach.Find(M2Extras.Attachments(_path), _mesh.Bones, _mesh.Positions);
        foreach (var (slot, spot) in spots)
        {
            var state = _armor.Get(slot);
            _armor.Commit(slot, state with { Position = spot.Position });
        }
        RefreshSlotFields();
        SceneChanged?.Invoke();
        var fromFile = spots.Count(item => item.Value.Source.StartsWith("attach", StringComparison.Ordinal));
        var fromBones = spots.Count(item => item.Value.Source.EndsWith("bone", StringComparison.Ordinal));
        var fromShape = spots.Count - fromFile - fromBones;
        var mine = spots.TryGetValue(_selectedSlot.Id, out var selected) ? $" {_selectedSlot.Label} uses the {selected.Source}." : "";
        SlotStatus = $"Placed {spots.Count} pieces: {fromFile} on the model's own attach points, {fromBones} on key bones, {fromShape} read from the body's shape.{mine} Fine-tune any of them with Placement below.";
    }

}

/// <summary>A drawn armor piece in the show/hide list.</summary>
public sealed class DrawnPieceRow(string label, bool shown, Action<bool> changed)
{
    private bool _shown = shown;
    public string Label { get; } = label;
    public bool Shown
    {
        get => _shown;
        set
        {
            if (_shown == value)
                return;
            _shown = value;
            changed(value);
        }
    }
}
