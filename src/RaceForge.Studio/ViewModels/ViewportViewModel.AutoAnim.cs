using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using RaceForge.Studio.Formats;

namespace RaceForge.Studio.ViewModels;

/// <summary>Premade animations built from the open model's skeleton. Each one opens in the frame editor to be changed.</summary>
public sealed partial class ViewportViewModel
{
    /// <summary>Which project file the frame editor reads and writes. Null is the model's own custom animation.</summary>
    private string? _clipRelative;
    private string? _selectedAutoAnimation;
    private string _autoAnimationStatus = "Create auto animations builds 29 starting animations from this model's skeleton.";
    private IRelayCommand? _createAuto, _backToCustom;

    public ObservableCollection<string> AutoAnimations { get; } = [];

    public string AutoAnimationStatus
    {
        get => _autoAnimationStatus;
        private set => SetProperty(ref _autoAnimationStatus, value);
    }

    public string EditingClipLabel => _clipRelative is null
        ? "Editing: this model's custom animation"
        : $"Editing: {_selectedAutoAnimation} (auto animation). Changes save to it.";

    public string? SelectedAutoAnimation
    {
        get => _selectedAutoAnimation;
        set
        {
            if (!SetProperty(ref _selectedAutoAnimation, value) || value is null || _path is null)
                return;
            OpenClip(AutoAnimations_RelativePath(value));
            var role = Formats.AutoAnimations.RoleFor(value);
            AutoAnimationStatus = $"Playing {value}. It fits the {role} role. Change any frame below; it is saved into this animation. "
                + "Pick a frame, pick a bone, and turn it; the change stays on that frame.";
            if (_clip.Frames.Count >= 2)
                PlayFramesCommand.Execute(null);
        }
    }

    public IRelayCommand CreateAutoAnimationsCommand => _createAuto ??= new RelayCommand(CreateAutoAnimations);
    public IRelayCommand BackToCustomClipCommand => _backToCustom ??= new RelayCommand(() =>
    {
        _selectedAutoAnimation = null;
        OnPropertyChanged(nameof(SelectedAutoAnimation));
        OpenClip(null);
        AutoAnimationStatus = "Back on this model's own custom animation.";
    });

    private string AutoAnimations_RelativePath(string name) => Formats.AutoAnimations.RelativePathFor(_path!, name);

    private void OpenClip(string? relative)
    {
        StopFrames();
        _clipRelative = relative;
        LoadClip();
        OnPropertyChanged(nameof(EditingClipLabel));
    }

    private void CreateAutoAnimations()
    {
        if (_mesh is null || _path is null)
        {
            AutoAnimationStatus = "Load a model first.";
            return;
        }
        if (_mesh.Bones.Count == 0)
        {
            AutoAnimationStatus = "This model has no bones. Borrow a skeleton on the Skeleton tab first, or add skeleton points to an OBJ.";
            return;
        }
        var project = _session.Projects.DirectoryPath;
        if (project is null)
        {
            AutoAnimationStatus = "Open or create a project first. The animations are stored in it.";
            return;
        }
        var rig = Formats.AutoAnimations.FindRig(_mesh.Bones, _mesh.Positions);
        var clips = Formats.AutoAnimations.Build(rig, _path);
        var kept = 0;
        foreach (var (name, clip) in clips)
        {
            var relative = Formats.AutoAnimations.RelativePathFor(_path, name);
            if (File.Exists(Path.Combine(project, relative.Replace('/', Path.DirectorySeparatorChar))))
            {
                kept++;
                continue;
            }
            CustomAnimation.Save(project, clip, relative);
        }
        RefreshAutoAnimations();
        AutoAnimationStatus = $"{clips.Count - kept} animations were made{(kept > 0 ? $", {kept} you already had were kept as they are" : "")}. {rig.Describe()} Click one to play and edit it.";
    }

    private void RefreshAutoAnimations()
    {
        AutoAnimations.Clear();
        var project = _session.Projects.DirectoryPath;
        if (project is null || _path is null)
            return;
        foreach (var name in Formats.AutoAnimations.Names)
        {
            if (File.Exists(Path.Combine(project, Formats.AutoAnimations.RelativePathFor(_path, name).Replace('/', Path.DirectorySeparatorChar))))
                AutoAnimations.Add(name);
        }
    }
}
