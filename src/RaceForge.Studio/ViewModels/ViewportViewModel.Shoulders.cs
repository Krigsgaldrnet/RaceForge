using System.Numerics;
using RaceForge.Studio.Formats;
using RaceForge.Studio.Services;

namespace RaceForge.Studio.ViewModels;

/// <summary>
/// One or two shoulder pieces. The left one is the Shoulder slot; the right one is the "shoulder-right" slot, so it is
/// stored, drawn and exported like any other piece. Two shoulders is on when the right slot holds a model.
/// </summary>
public partial class ViewportViewModel
{
    private bool _wantTwoShoulders;

    public bool SlotIsShoulder => _selectedSlot.Id is "shoulder" or "shoulder-right";

    public bool TwoShoulders
    {
        get => _wantTwoShoulders || !string.IsNullOrWhiteSpace(_armor?.Get("shoulder-right").ModelPath);
        set
        {
            if (value == TwoShoulders || _armor is null || _armor.Blocked)
                return;
            _wantTwoShoulders = value;
            if (value && !string.IsNullOrWhiteSpace(_armor.Get("shoulder").ModelPath))
                PairShoulder(replaceModel: false);
            else if (value)
                SlotStatus = "Two shoulders: place or pick the left shoulder and the right one is mirrored onto the other side for you. Click either one in the view to move it on its own.";
            else
            {
                _armor.Commit("shoulder-right", _armor.Get("shoulder-right") with { ModelPath = null });
                SlotStatus = "One shoulder: the right piece is off. The left piece stays.";
            }
            RefreshSlotFields();
            SceneChanged?.Invoke();
            OnPropertyChanged(nameof(TwoShoulders));
            OnPropertyChanged(nameof(OneShoulder));
        }
    }

    public bool OneShoulder
    {
        get => !TwoShoulders;
        set => TwoShoulders = !value;
    }

    /// <summary>
    /// Fills the right shoulder from the left one: the game's matching r/l model when there is one, else the same model
    /// mirrored. Placed at the mirror of the left spot, unless it already holds a model and only that model changes.
    /// </summary>
    private void PairShoulder(bool replaceModel)
    {
        if (_armor is null)
            return;
        var left = _armor.Get("shoulder");
        if (string.IsNullOrWhiteSpace(left.ModelPath))
        {
            SlotStatus = "Put a piece on Shoulder first; the second shoulder copies it to the right side.";
            return;
        }
        var right = _armor.Get("shoulder-right");
        var keepSpot = replaceModel && !string.IsNullOrWhiteSpace(right.ModelPath);
        var pair = PairedShoulder(left.ModelPath);
        var model = pair ?? left.ModelPath;
        var sign = pair is null ? -1f : 1f; // no matching piece: mirror the left one
        // Mirror across the body's middle (+Y is the model's left), not the origin, in case the body is off-centre.
        var middle = _mesh is null ? 0f : (_mesh.BoundsMin.Y + _mesh.BoundsMax.Y) * 0.5f;
        var mirrored = new ArmorSlotState(
            new Vector3(left.Position.X, 2 * middle - left.Position.Y, left.Position.Z),
            new Vector3(-left.RotationDegrees.X, left.RotationDegrees.Y, -left.RotationDegrees.Z),
            left.Scale with { Y = MathF.Abs(left.Scale.Y) * sign },
            model,
            left.StaysStill);
        _armor.Commit("shoulder-right", keepSpot ? right with { ModelPath = model, Scale = right.Scale with { Y = MathF.Abs(right.Scale.Y) * sign } } : mirrored);
        OnPropertyChanged(nameof(TwoShoulders));
        OnPropertyChanged(nameof(OneShoulder));
        SlotStatus = pair is null
            ? "Two shoulders: the right one is a mirror of the left piece. Click either shoulder in the view (Armor tab) to move or turn it on its own."
            : $"Two shoulders: the right one is {Path.GetFileName(pair)}, the game's matching piece. Click either shoulder in the view (Armor tab) to move or turn it on its own.";
    }

    /// <summary>The game's other-side model for lshoulder_x.m2 or rshoulder_x.m2, beside it or from the client. Null when there is none.</summary>
    private string? PairedShoulder(string modelPath)
    {
        var name = Path.GetFileName(modelPath);
        string other;
        if (name.StartsWith("lshoulder", StringComparison.OrdinalIgnoreCase))
            other = "rshoulder" + name[9..];
        else if (name.StartsWith("rshoulder", StringComparison.OrdinalIgnoreCase))
            other = "lshoulder" + name[9..];
        else
            return null;
        var beside = Path.Combine(Path.GetDirectoryName(modelPath) ?? "", other);
        if (File.Exists(beside))
            return beside;
        if (GameTextures.GamePath(modelPath) is not { } game || !_session.Casc.CanExtract)
            return null;
        var opened = ModelFiles.OpenCasc(_session.Casc, game[..(game.LastIndexOf('/') + 1)] + other.ToLowerInvariant());
        return opened.ModelPath;
    }
}
