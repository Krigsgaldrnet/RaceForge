using System.Numerics;
using RaceForge.Studio.Formats;

namespace RaceForge.Studio.ViewModels;

/// <summary>
/// Moving and turning in the 3D view: click an attached asset (Assets tab) or a placed armor piece such as a helm,
/// shoulder or belt (Armor tab) to select it, then drag the red, green, or blue arrow to slide it along X, Y, or Z,
/// or a ring to turn it about that axis.
/// </summary>
public sealed partial class ViewportViewModel
{
    public const int ArmorTabIndex = 2;
    public const int AssetsTabIndex = 3;
    public const int AnimationTabIndex = 5;
    private bool _assetMoving;
    private ArmorSlotState? _slotBefore;

    private bool OnArmorTab => _inspectorTab == ArmorTabIndex;

    /// <summary>True on the Armor and Assets tabs, and on the Animation tab for effects, when nothing else wants the pointer.</summary>
    public bool AssetGizmoActive => !ToolWantsPointer && !EditSkeleton && _inspectorTab is AssetsTabIndex or AnimationTabIndex or ArmorTabIndex;

    /// <summary>Every placed asset that can be clicked, with where it sits in model space.</summary>
    public IReadOnlyList<(RaceAsset Asset, Vector3 Point)> AssetPoints =>
        !AssetGizmoActive || OnArmorTab ? [] : _assets.Where(asset => asset.Placed && asset.Visible && (_inspectorTab == AssetsTabIndex || asset.Effect))
            .Select(asset => (asset, AssetPoint(asset, out _))).ToList();

    /// <summary>Every armor piece on the body that can be clicked on the Armor tab, at its slot position.</summary>
    public IReadOnlyList<(ArmorSlot Slot, Vector3 Point)> SlotPoints =>
        !AssetGizmoActive || !OnArmorTab || _armor is null || !ShowArmor ? []
            : ArmorSlot.All.Where(slot => _slotMeshes.ContainsKey(slot.Id)).Select(slot => (slot, PiecePoint(slot.Id))).ToList();

    /// <summary>The middle of a piece as drawn: game helms and shoulders sit away from their own origin, so the slot position alone is off the piece.</summary>
    private Vector3 PiecePoint(string slot)
    {
        var mesh = _slotMeshes[slot];
        var state = _armor!.Get(slot);
        return Vector3.Transform((mesh.BoundsMin + mesh.BoundsMax) * 0.5f, state.ToEdit().DrawMatrix() * SlotFollow(slot, state));
    }

    private ModelMesh? _followMesh;
    private readonly Dictionary<string, (Vector3 Spot, int[]? Triple)> _followTriples = new(StringComparer.Ordinal);

    /// <summary>How the body's pose on screen carries a piece placed at rest; identity when it stays still or the body is at rest.</summary>
    private Matrix4x4 SlotFollow(string slot, ArmorSlotState state)
    {
        if (state.StaysStill || _mesh is null || _drawPositions is null || ReferenceEquals(_drawPositions, _mesh.Positions) || _drawPositions.Length != _mesh.Positions.Length)
            return Matrix4x4.Identity;
        if (!ReferenceEquals(_followMesh, _mesh))
        {
            _followMesh = _mesh;
            _followTriples.Clear();
        }
        if (!_followTriples.TryGetValue(slot, out var known) || known.Spot != state.Position)
            _followTriples[slot] = known = (state.Position, RigidFollow.Triple(_mesh, state.Position));
        return known.Triple is null ? Matrix4x4.Identity : RigidFollow.Follow(_mesh.Positions, _drawPositions, known.Triple);
    }

    /// <summary>The selected piece rides on the bone under it as the body moves (the default), or stays where it was placed.</summary>
    public bool SlotFollowsBody
    {
        get => !(_armor?.Get(_selectedSlot.Id).StaysStill ?? false);
        set
        {
            if (_armor is null || _armor.Blocked || value == SlotFollowsBody)
                return;
            _armor.Commit(_selectedSlot.Id, _armor.Get(_selectedSlot.Id) with { StaysStill = !value });
            SlotStatus = value ? $"{_selectedSlot.Label} now follows the body when it moves." : $"{_selectedSlot.Label} now stays where it was placed when the body moves.";
        }
    }

    private bool SelectedPieceShown => _armor is { Blocked: false } && ShowArmor && _slotMeshes.ContainsKey(_selectedSlot.Id);

    /// <summary>The handles' center in model space, or null when nothing on this tab is selected.</summary>
    public Vector3? AssetGizmoCenter =>
        !AssetGizmoActive ? null
        : OnArmorTab ? (SelectedPieceShown ? PiecePoint(_selectedSlot.Id) : null)
        : _selectedAsset is { Placed: true, Visible: true } asset ? AssetPoint(asset, out _) : null;

    /// <summary>The arrows' length in model units.</summary>
    public float AssetGizmoLength => MathF.Max(0.02f, _modelSize * 0.09f);

    public void PickAsset(RaceAsset asset)
    {
        SelectedAsset = asset;
        if (asset.Effect)
            SelectedEffect = asset;
        AssetStatus = $"{asset.Name} is selected. Drag an arrow to slide it along X, Y, or Z, or a ring to turn it.";
        SceneChanged?.Invoke();
    }

    public void PickSlot(ArmorSlot slot)
    {
        SelectedArmorSlot = slot;
        SlotStatus = $"{slot.Label} is selected. Drag an arrow to slide it along X, Y, or Z, or a ring to turn it.";
        SceneChanged?.Invoke();
    }

    /// <summary>Del in the view: takes off the selected asset, or the selected armor piece on the Armor tab. False when nothing with handles is selected.</summary>
    public bool DeleteGizmoTarget()
    {
        if (AssetGizmoCenter is null)
            return false;
        EndAssetMove();
        if (OnArmorTab)
        {
            var label = _selectedSlot.Label;
            ClearSlotModel();
            SlotStatus = $"Took the piece off {label}. Undo puts it back.";
        }
        else
            RemoveAsset();
        SceneChanged?.Invoke();
        return true;
    }

    public void BeginAssetMove()
    {
        if (OnArmorTab)
        {
            if (!SelectedPieceShown)
                return;
            _slotBefore = _armor!.Get(_selectedSlot.Id);
            _assetMoving = true;
            return;
        }
        if (_selectedAsset is null)
            return;
        RememberAssets();
        _assetMoving = true;
    }

    /// <summary>Slides the selected asset or piece by a model-space step.</summary>
    public void MoveAsset(Vector3 step)
    {
        if (!_assetMoving)
            return;
        if (_slotBefore is not null)
            PreviewSlot(state => state with { Position = state.Position + step });
        else if (_selectedAsset is { } asset)
            asset.Position = [asset.Position[0] + step.X, asset.Position[1] + step.Y, asset.Position[2] + step.Z];
        SceneChanged?.Invoke();
    }

    /// <summary>Turns the selected asset or piece about X (0), Y (1) or Z (2) by some degrees.</summary>
    // shortcut: adds to that axis's angle, so after turns on other axes the ring and the turn drift apart a little; compose quaternions if that bothers people.
    public void TurnAsset(int axis, float degrees)
    {
        if (!_assetMoving || degrees == 0)
            return;
        var turn = axis == 0 ? new Vector3(degrees, 0, 0) : axis == 1 ? new Vector3(0, degrees, 0) : new Vector3(0, 0, degrees);
        if (_slotBefore is not null)
        {
            // Turn about the piece's middle, where the rings are, not its origin: shift it back by however far the middle moved.
            var before = PiecePoint(_selectedSlot.Id);
            PreviewSlot(state => state with { RotationDegrees = Wrap(state.RotationDegrees + turn) });
            var after = PiecePoint(_selectedSlot.Id);
            PreviewSlot(state => state with { Position = state.Position + before - after });
        }
        else if (_selectedAsset is { } asset)
        {
            asset.TurnX = Wrap(asset.TurnX + turn.X);
            asset.TurnY = Wrap(asset.TurnY + turn.Y);
            asset.TurnZ = Wrap(asset.TurnZ + turn.Z);
            OnPropertyChanged(nameof(AssetTurnX));
            OnPropertyChanged(nameof(AssetTurnY));
            OnPropertyChanged(nameof(AssetTurnZ));
            OnPropertyChanged(nameof(AssetTurnXLabel));
            OnPropertyChanged(nameof(AssetTurnYLabel));
            OnPropertyChanged(nameof(AssetTurnZLabel));
        }
        SceneChanged?.Invoke();
    }

    private static float Wrap(float degrees) => degrees > 180 ? degrees - 360 : degrees < -180 ? degrees + 360 : degrees;
    private static Vector3 Wrap(Vector3 degrees) => new(Wrap(degrees.X), Wrap(degrees.Y), Wrap(degrees.Z));

    private void PreviewSlot(Func<ArmorSlotState, ArmorSlotState> change)
    {
        _armor!.Preview(_selectedSlot.Id, change(_armor.Get(_selectedSlot.Id)));
        RefreshSlotFields();
    }

    public void EndAssetMove()
    {
        if (!_assetMoving)
            return;
        _assetMoving = false;
        if (_slotBefore is { } before)
        {
            _slotBefore = null;
            var moved = _armor!.Get(_selectedSlot.Id);
            _armor.Preview(_selectedSlot.Id, before);
            _armor.Commit(_selectedSlot.Id, moved); // one undo step and one save for the whole drag
            SlotStatus = $"Moved {_selectedSlot.Label}. Undo puts it back.";
            return;
        }
        SaveAssets();
        if (_selectedAsset is { } asset)
            AssetStatus = $"Moved {asset.Name}. Undo puts it back.";
    }
}
