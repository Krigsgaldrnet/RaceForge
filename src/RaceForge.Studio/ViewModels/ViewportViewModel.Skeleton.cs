using System.Numerics;
using CommunityToolkit.Mvvm.Input;
using RaceForge.Studio.Formats;

namespace RaceForge.Studio.ViewModels;

/// <summary>
/// Editing the skeleton in the 3D view: click a joint or a skeleton point to select it, hold and drag to move it,
/// Ctrl+C and Ctrl+V to copy a point in place, Delete to remove one, Connect to link it to another.
/// </summary>
public sealed partial class ViewportViewModel
{
    private Vector3[] _shownJoints = [];
    private int _handle = -1;
    private bool _handleMoved;
    private bool _connectMode;
    private SkeletonMark? _copiedMark;
    private bool _editSkeleton;

    /// <summary>While on, clicks in the 3D view pick and drag skeleton joints instead of turning the view.</summary>
    public bool EditSkeleton
    {
        get => _editSkeleton;
        set
        {
            if (!SetProperty(ref _editSkeleton, value))
                return;
            if (value)
            {
                StopTools();
                if (!ShowSkeleton)
                    ShowSkeleton = true;
            }
            FrameStatus = value
                ? "Click a joint or point to select it, hold and drag to move it. Ctrl+C / Ctrl+V copy a point in place, Delete removes it, Ctrl+click another one to connect. Drag empty space to turn the view."
                : "Skeleton editing in the view is off.";
        }
    }
    private IRelayCommand? _connectCommand, _copyPointCommand, _pastePointCommand;

    /// <summary>Joints of the model's bones first, then the user's skeleton points, in model space as drawn.</summary>
    public IReadOnlyList<Vector3> SkeletonHandles
    {
        get
        {
            var list = new List<Vector3>(_shownJoints.Length + _marks.Count);
            list.AddRange(_shownJoints);
            list.AddRange(_marks.Select(mark => mark.Position));
            return list;
        }
    }

    /// <summary>True when a click on the skeleton should pick a joint instead of turning the view.</summary>
    public bool SkeletonEditable => _editSkeleton && _showSkeleton && _mesh is not null && !ToolWantsPointer;

    public bool ConnectMode
    {
        get => _connectMode;
        set
        {
            if (!SetProperty(ref _connectMode, value))
                return;
            FrameStatus = value
                ? _selectedMark is null
                    ? "Select a skeleton point first, then turn on Connect and click the point or bone it should hang from."
                    : $"Click the point or bone that {_selectedMark.Name} should hang from. Ctrl+click does the same at any time."
                : "Connect is off.";
        }
    }

    public IRelayCommand ConnectPointCommand => _connectCommand ??= new RelayCommand(() => ConnectMode = !ConnectMode);
    public IRelayCommand CopyPointCommand => _copyPointCommand ??= new RelayCommand(CopySkeletonPoint);
    public IRelayCommand PastePointCommand => _pastePointCommand ??= new RelayCommand(PasteSkeletonPoint);

    private readonly List<(BoneAdjustment[] Bones, SkeletonMark[] Marks)> _skeletonUndo = [];
    private readonly List<(BoneAdjustment[] Bones, SkeletonMark[] Marks)> _skeletonRedo = [];

    private (BoneAdjustment[], SkeletonMark[]) SkeletonSnapshot() =>
        (_adjustments.ToArray(), _marks.Select(item => new SkeletonMark { Id = item.Id, Name = item.Name, X = item.X, Y = item.Y, Z = item.Z, ParentId = item.ParentId, ParentBone = item.ParentBone }).ToArray());

    /// <summary>Call before a skeleton change, so Ctrl+Z can bring the skeleton back.</summary>
    private void RememberSkeleton()
    {
        _skeletonUndo.Add(SkeletonSnapshot());
        if (_skeletonUndo.Count > 100)
            _skeletonUndo.RemoveAt(0);
        _skeletonRedo.Clear();
    }

    /// <summary>Ctrl+Z (or Ctrl+Y with <paramref name="redo"/>) while editing the skeleton. False when there is nothing to undo.</summary>
    public bool SkeletonUndo(bool redo)
    {
        var from = redo ? _skeletonRedo : _skeletonUndo;
        var to = redo ? _skeletonUndo : _skeletonRedo;
        if (from.Count == 0)
        {
            FrameStatus = redo ? "Nothing to redo on the skeleton." : "Nothing to undo on the skeleton.";
            return false;
        }
        to.Add(SkeletonSnapshot());
        var (bones, marks) = from[^1];
        from.RemoveAt(from.Count - 1);
        _adjustments.Clear();
        _adjustments.AddRange(bones);
        _marks.Clear();
        _marks.AddRange(marks);
        SaveMarks();
        RefreshMarkList();
        StorePose();
        FrameStatus = redo ? "Redid the last skeleton change." : "Undid the last skeleton change. Ctrl+Y redoes it.";
        return true;
    }

    /// <summary>How many of <see cref="SkeletonHandles"/> are bone joints; the user's points follow them.</summary>
    public int SkeletonJointCount => _shownJoints.Length;

    private bool HandleIsBone(int index) => index < _shownJoints.Length;

    private SkeletonMark? MarkAt(int index)
    {
        var at = index - _shownJoints.Length;
        return at >= 0 && at < _marks.Count ? _marks[at] : null;
    }

    /// <summary>The pointer pressed on handle <paramref name="index"/>. With connect (Ctrl, or Connect on) it links instead of selecting.</summary>
    public void PressSkeletonHandle(int index, bool connect)
    {
        if (connect || _connectMode)
        {
            ConnectSelectedTo(index);
            return;
        }
        _handle = index;
        _handleMoved = false;
        if (HandleIsBone(index))
        {
            SelectedSkeletonPoint = null;
            SelectedBone = BoneNode.Find(BoneRoots, index);
            FrameStatus = $"Bone {index} is selected. Hold and drag to move its joint; the skin follows. Reset bone puts it back.";
        }
        else if (MarkAt(index) is { } mark)
        {
            SelectedSkeletonPoint = mark;
            FrameStatus = $"{mark.Name} is selected. Drag to move it. Ctrl+C then Ctrl+V copies it in place. Delete removes it. Connect links it to another point.";
        }
        RebuildSkeleton();
        SceneChanged?.Invoke();
    }

    /// <summary>Moves the pressed handle to a model-space point under the pointer.</summary>
    public void DragSkeletonHandle(Vector3 target)
    {
        if (_handle < 0 || _mesh is null)
            return;
        if (!_handleMoved)
            RememberSkeleton();
        _handleMoved = true;
        if (MarkAt(_handle) is { } mark)
        {
            mark.X = target.X;
            mark.Y = target.Y;
            mark.Z = target.Z;
            RebuildSkeleton();
            SceneChanged?.Invoke();
            return;
        }
        if (!HandleIsBone(_handle))
            return;
        // The still pose is drawn turned and lifted by the frame's Turn and Raise; a playing sequence is not.
        var animated = SequenceShown;
        var local = target;
        if (!animated)
        {
            var radians = -_turnDegrees * (MathF.PI / 180f);
            local = new Vector3(target.X, target.Y, target.Z - _liftZ);
            local = new Vector3(local.X * MathF.Cos(radians) - local.Y * MathF.Sin(radians), local.X * MathF.Sin(radians) + local.Y * MathF.Cos(radians), local.Z);
        }
        var bone = _mesh.Bones[_handle];
        for (var step = 0; step < 4; step++)
        {
            var worlds = (animated ? BoneTrackPlayback.WorldsAt(_mesh, _sequenceIndex, _shownMs, _adjustments) : null)
                ?? SkeletonPose.Worlds(_mesh, _adjustments);
            var joint = Vector3.Transform(bone.Pivot, worlds[_handle]);
            var miss = local - joint;
            if (miss.LengthSquared() < 1e-10f)
                break;
            // The joint's move is stored in its parent's space, which the parent's own pose (or animation) turns and scales.
            if (bone.ParentIndex >= 0 && bone.ParentIndex < worlds.Length && bone.ParentIndex != _handle
                && Matrix4x4.Invert(worlds[bone.ParentIndex], out var toParent))
                miss = Vector3.TransformNormal(miss, toParent);
            var old = _adjustments.FirstOrDefault(item => item.Index == _handle);
            _adjustments.RemoveAll(item => item.Index == _handle);
            _adjustments.Add(new BoneAdjustment
            {
                Index = _handle,
                RotationX = old?.RotationX ?? 0,
                RotationY = old?.RotationY ?? 0,
                RotationZ = old?.RotationZ ?? 0,
                TranslationX = (old?.TranslationX ?? 0) + miss.X,
                TranslationY = (old?.TranslationY ?? 0) + miss.Y,
                TranslationZ = (old?.TranslationZ ?? 0) + miss.Z
            });
        }
        ApplyPose(keepCamera: true);
    }

    public void EndSkeletonDrag()
    {
        var handle = _handle;
        _handle = -1;
        if (handle < 0 || !_handleMoved)
            return;
        if (MarkAt(handle) is { } mark)
        {
            SaveMarks();
            RefreshMarkList();
            FrameStatus = $"{mark.Name} is at {mark.X:0.###}, {mark.Y:0.###}, {mark.Z:0.###}. The source file was not rewritten.";
        }
        else if (HandleIsBone(handle))
        {
            StorePose();
            if (_selectedBone is { } bone)
            {
                _selectedBone = null;
                SelectedBone = bone;
            }
            FrameStatus = $"Moved bone {handle}. The move is stored as this bone's translation in the project pose. Reset bone undoes it.";
        }
    }

    private void ConnectSelectedTo(int index)
    {
        ConnectMode = false;
        var mark = _selectedMark;
        if (mark is null)
        {
            FrameStatus = "Select a skeleton point first (click it), then Ctrl+click the point or bone it should hang from.";
            return;
        }
        RememberSkeleton();
        if (MarkAt(index) is { } target)
        {
            if (target.Id == mark.Id || Reaches(target, mark.Id))
            {
                FrameStatus = $"{target.Name} already hangs from {mark.Name}, so linking them that way would make a loop.";
                return;
            }
            mark.ParentId = target.Id;
            mark.ParentBone = -1;
            FrameStatus = $"{mark.Name} now hangs from {target.Name}.";
        }
        else if (HandleIsBone(index))
        {
            mark.ParentId = -1;
            mark.ParentBone = index;
            FrameStatus = $"{mark.Name} now hangs from bone {index}. On an M2 this is drawn as a link; the file is not rewritten.";
        }
        SaveMarks();
        RefreshMarkList();
        RebuildSkeleton();
        SceneChanged?.Invoke();
    }

    private bool Reaches(SkeletonMark from, int id)
    {
        // Walk up from 'from'; reaching 'id' means 'from' already hangs (somewhere) below it.
        var current = from;
        for (var steps = 0; steps <= _marks.Count && current.ParentId >= 0; steps++)
        {
            if (current.ParentId == id)
                return true;
            var parent = _marks.FirstOrDefault(item => item.Id == current.ParentId);
            if (parent is null)
                return false;
            current = parent;
        }
        return false;
    }

    public void CopySkeletonPoint()
    {
        if (_selectedMark is not null)
        {
            _copiedMark = new SkeletonMark { Name = _selectedMark.Name, X = _selectedMark.X, Y = _selectedMark.Y, Z = _selectedMark.Z, ParentId = _selectedMark.ParentId, ParentBone = _selectedMark.ParentBone };
            FrameStatus = $"Copied {_selectedMark.Name}. Ctrl+V pastes a new point in the same place.";
            return;
        }
        if (_selectedBone is not null && _selectedBone.Index < _shownJoints.Length)
        {
            var joint = _shownJoints[_selectedBone.Index];
            _copiedMark = new SkeletonMark { Name = $"Bone {_selectedBone.Index}", X = joint.X, Y = joint.Y, Z = joint.Z, ParentBone = _selectedBone.Index };
            FrameStatus = $"Copied bone {_selectedBone.Index}'s joint. Ctrl+V adds a skeleton point there.";
            return;
        }
        FrameStatus = "Click a skeleton point or a joint first, then Ctrl+C.";
    }

    public void PasteSkeletonPoint()
    {
        if (_copiedMark is null)
        {
            FrameStatus = "Copy a point with Ctrl+C first.";
            return;
        }
        if (_mesh is null)
            return;
        RememberSkeleton();
        var pasted = new SkeletonMark
        {
            Id = _marks.Count == 0 ? 1 : _marks.Max(item => item.Id) + 1,
            Name = _copiedMark.Name + " copy",
            X = _copiedMark.X,
            Y = _copiedMark.Y,
            Z = _copiedMark.Z,
            ParentId = _copiedMark.ParentId,
            ParentBone = _copiedMark.ParentBone
        };
        _marks.Add(pasted);
        SaveMarks();
        RefreshMarkList();
        SelectedSkeletonPoint = pasted;
        RebuildSkeleton();
        SceneChanged?.Invoke();
        FrameStatus = $"Pasted {pasted.Name} on top of the original. Drag it to where it should go.";
    }

    /// <summary>A bigger cross on the selected joint or point, and the links from points to bones.</summary>
    private float[] SkeletonEditLines()
    {
        var values = new List<float>();
        void Segment(Vector3 a, Vector3 b)
        {
            values.AddRange([a.X, a.Y, a.Z, 0, 0, 1, b.X, b.Y, b.Z, 0, 0, 1]);
        }
        foreach (var mark in _marks)
        {
            if (mark.ParentBone >= 0 && mark.ParentBone < _shownJoints.Length)
                Segment(_shownJoints[mark.ParentBone], mark.Position);
        }
        Vector3? chosen = _selectedMark?.Position;
        if (chosen is null && _selectedBone is not null && _selectedBone.Index < _shownJoints.Length)
            chosen = _shownJoints[_selectedBone.Index];
        if (chosen is { } p)
        {
            var size = MathF.Max(0.03f, _modelSize * 0.035f);
            Segment(p - new Vector3(size, 0, 0), p + new Vector3(size, 0, 0));
            Segment(p - new Vector3(0, size, 0), p + new Vector3(0, size, 0));
            Segment(p - new Vector3(0, 0, size), p + new Vector3(0, 0, size));
            Segment(p - new Vector3(size, size, 0) * 0.7f, p + new Vector3(size, size, 0) * 0.7f);
            Segment(p - new Vector3(size, -size, 0) * 0.7f, p + new Vector3(size, -size, 0) * 0.7f);
        }
        return values.ToArray();
    }
}
