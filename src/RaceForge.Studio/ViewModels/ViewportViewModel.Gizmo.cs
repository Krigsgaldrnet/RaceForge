using System.Numerics;

namespace RaceForge.Studio.ViewModels;

/// <summary>
/// Moving an attached asset in the 3D view: click it to select it, then drag the red, green, or blue arrow
/// to slide it along X, Y, or Z.
/// </summary>
public sealed partial class ViewportViewModel
{
    public const int AssetsTabIndex = 3;
    public const int AnimationTabIndex = 5;
    private bool _assetMoving;

    /// <summary>True on the Assets tab, and on the Animation tab for effects, when nothing else wants the pointer.</summary>
    public bool AssetGizmoActive => !ToolWantsPointer && !EditSkeleton && (_inspectorTab == AssetsTabIndex || _inspectorTab == AnimationTabIndex);

    /// <summary>Every placed asset that can be clicked, with where it sits in model space.</summary>
    public IReadOnlyList<(RaceAsset Asset, Vector3 Point)> AssetPoints =>
        !AssetGizmoActive ? [] : _assets.Where(asset => asset.Placed && asset.Visible && (_inspectorTab == AssetsTabIndex || asset.Effect))
            .Select(asset => (asset, AssetPoint(asset, out _))).ToList();

    /// <summary>The arrows' center in model space, or null when no asset is selected or the tab does not move assets.</summary>
    public Vector3? AssetGizmoCenter =>
        AssetGizmoActive && _selectedAsset is { Placed: true, Visible: true } asset ? AssetPoint(asset, out _) : null;

    /// <summary>The arrows' length in model units.</summary>
    public float AssetGizmoLength => MathF.Max(0.02f, _modelSize * 0.09f);

    public void PickAsset(RaceAsset asset)
    {
        SelectedAsset = asset;
        if (asset.Effect)
            SelectedEffect = asset;
        AssetStatus = $"{asset.Name} is selected. Drag the red, green, or blue arrow to slide it along X, Y, or Z.";
        SceneChanged?.Invoke();
    }

    public void BeginAssetMove()
    {
        if (_selectedAsset is null)
            return;
        RememberAssets();
        _assetMoving = true;
    }

    /// <summary>Slides the selected asset by a model-space step.</summary>
    public void MoveAsset(Vector3 step)
    {
        if (!_assetMoving || _selectedAsset is not { } asset)
            return;
        asset.Position = [asset.Position[0] + step.X, asset.Position[1] + step.Y, asset.Position[2] + step.Z];
        SceneChanged?.Invoke();
    }

    public void EndAssetMove()
    {
        if (!_assetMoving)
            return;
        _assetMoving = false;
        SaveAssets();
        if (_selectedAsset is { } asset)
            AssetStatus = $"Moved {asset.Name}. Undo puts it back.";
    }
}
