using RaceForge.Studio.Formats;

namespace RaceForge.Studio.ViewModels;

public sealed partial class ViewportViewModel
{
    private List<BoneAdjustment>? _beforeTPose;

    /// <summary>Arms straight out to the sides on screen, to make placing and painting easier. Off puts the stored pose back.</summary>
    public bool TPoseOn
    {
        get => _beforeTPose is not null;
        set
        {
            if (value == TPoseOn || _mesh is null)
                return;
            StopSequence();
            StopFrameClock();
            if (value)
            {
                var arms = TPose.Arms(_mesh);
                if (arms.Count == 0)
                {
                    BoneStatus = "No arms were found on this skeleton, so there is nothing to put in a T-pose.";
                    // The button flipped itself on; turn it back off once this change is done.
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => OnPropertyChanged(nameof(TPoseOn)));
                    return;
                }
                _beforeTPose = [.. _adjustments];
                _adjustments.RemoveAll(bone => arms.Any(arm => arm.Index == bone.Index));
                _adjustments.AddRange(arms);
                BoneStatus = "T-pose on screen. It is not saved; if you pose a bone now, the arms are saved with it.";
            }
            else
            {
                _adjustments.Clear();
                _adjustments.AddRange(_beforeTPose!);
                _beforeTPose = null;
                BoneStatus = "Back to the stored pose.";
            }
            ApplyPose(keepCamera: true);
            OnPropertyChanged();
        }
    }

    /// <summary>A new model or pose replaces the T-pose.</summary>
    private void ForgetTPose()
    {
        if (_beforeTPose is null)
            return;
        _beforeTPose = null;
        OnPropertyChanged(nameof(TPoseOn));
    }
}
