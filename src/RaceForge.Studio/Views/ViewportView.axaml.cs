using System.Numerics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using RaceForge.Studio.ViewModels;

namespace RaceForge.Studio.Views;

public partial class ViewportView : UserControl
{
    private ViewportViewModel? _model;
    private bool _stroking;

    // Right drag left/right while a brush (or the image stamp) is on resizes it; Alt + left drag still turns the view.
    private bool _sizing;
    private Avalonia.Point _sizeFrom;
    private double _sizeStart;
    private bool _movingJoint;
    private int _movingAxis = -1;
    private int _hotAxis = -1;
    private Avalonia.Point _assetLast;
    private Vector3 _jointPlanePoint;
    private Vector3 _jointPlaneNormal;
    private int _extraStamp = -1;

    public ViewportView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Hook(DataContext as ViewportViewModel);
        Focusable = true;
        KeyDown += OnKey;
        KeyUp += (_, e) => _flyKeys.Remove(e.Key);
        LostFocus += (_, _) => _flyKeys.Clear();
        Surface.DeviceStatusChanged += () => App.Session.Log.Info(Surface.DeviceStatus);
    }

    private void Hook(ViewportViewModel? model)
    {
        if (_model is not null)
        {
            _model.SceneChanged -= PushScene;
            _model.FrameRequested -= FrameAll;
            _model.KeepCameraRequested -= KeepCamera;
            _model.LookAtRequested -= LookAtPoint;
            _model.ViewRequested -= NamedView;
            _model.CloseUpRequested -= CloseUp;
            _model.PaintChanged -= PushPaint;
            _model.BrushRingChanged -= PushRing;
        }
        _model = model;
        if (_model is null)
            return;
        _model.SceneChanged += PushScene;
        _model.FrameRequested += FrameAll;
        _model.KeepCameraRequested += KeepCamera;
        _model.LookAtRequested += LookAtPoint;
        _model.ViewRequested += NamedView;
        _model.CloseUpRequested += CloseUp;
        _model.PaintChanged += PushPaint;
        _model.BrushRingChanged += PushRing;
        PushScene();
    }

    private void PushPaint()
    {
        if (_model is null)
            return;
        Surface.SetPaint(_model.Paint, _model.PaintCells, _model.PaintSides, _model.ShowPaint);
        var extras = _model.Extras;
        if (extras.Stamp != _extraStamp)
        {
            _extraStamp = extras.Stamp;
            Surface.SetExtras(_model.ShowPaint ? extras.Vertices : [], _model.ShowPaint ? extras.Indices : []);
        }
    }

    private void PushRing(bool show, Vector3 center, Vector3 normal, float radius) => Surface.SetBrushRing(show, center, normal, radius);

    private void FrameAll() => Surface.Frame();

    private void KeepCamera() => Surface.KeepViewOnNextMesh = true;

    private void LookAtPoint(Vector3 point) => Surface.LookAt(point);

    private void PushScene()
    {
        if (_model is null)
            return;
        PushGizmo();
        Surface.SetMesh(_model.Mesh, _model.Wireframe, _model.ModelMatrix, _model.MeshVisible, _model.SlotDraws, _model.Texture, _model.DrawPositions, _model.DrawNormals, _model.PoseStamp, _model.DrawIndices, _model.GeosetStamp, _model.ShowTriangles, _model.SkeletonLines, _model.SkeletonStamp, _model.PartTextures, _model.VertexSlots, _model.TextureStamp);
        PushPaint();
    }

    private void CloseUp(System.Numerics.Vector3 point, float distance) => Surface.LookAt(point, distance);

    /// <summary>A view asked for by name (front, side, back, above), as the VIEW buttons give.</summary>
    private void NamedView(string name)
    {
        var (yaw, pitch) = name switch
        {
            "side" => ModelViewport.SideView,
            "back" => ModelViewport.BackView,
            "above" => ModelViewport.AboveView,
            _ => ModelViewport.FrontView
        };
        Surface.Look(yaw, pitch);
    }

    private void LookFront(object? sender, RoutedEventArgs e) => Surface.Look(ModelViewport.FrontView.Yaw, ModelViewport.FrontView.Pitch);

    private void LookSide(object? sender, RoutedEventArgs e) => Surface.Look(ModelViewport.SideView.Yaw, ModelViewport.SideView.Pitch);

    private void LookBack(object? sender, RoutedEventArgs e) => Surface.Look(ModelViewport.BackView.Yaw, ModelViewport.BackView.Pitch);

    private void LookAbove(object? sender, RoutedEventArgs e) => Surface.Look(ModelViewport.AboveView.Yaw, ModelViewport.AboveView.Pitch);

    // ---------- WASD camera ----------
    private readonly HashSet<Key> _flyKeys = [];
    private Avalonia.Threading.DispatcherTimer? _flyTimer;
    private DateTime _flyLast;

    /// <summary>W/S forward and back, A/D left and right, Q/E down and up, while the key is held. False for other keys.</summary>
    private bool StartFly(KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None && e.KeyModifiers != KeyModifiers.Shift)
            return false;
        if (e.Source is TextBox || e.Key is not (Key.W or Key.A or Key.S or Key.D or Key.Q or Key.E))
            return false;
        if (_flyKeys.Add(e.Key) && _flyKeys.Count == 1)
        {
            _flyLast = DateTime.UtcNow;
            _flyTimer ??= new Avalonia.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(16), Avalonia.Threading.DispatcherPriority.Render, (_, _) => FlyTick());
            _flyTimer.Start();
        }
        e.Handled = true;
        return true;
    }

    private void FlyTick()
    {
        if (_flyKeys.Count == 0)
        {
            _flyTimer?.Stop();
            return;
        }
        var now = DateTime.UtcNow;
        var seconds = (float)Math.Min(0.1, (now - _flyLast).TotalSeconds);
        _flyLast = now;
        float Axis(Key plus, Key minus) => (_flyKeys.Contains(plus) ? 1 : 0) - (_flyKeys.Contains(minus) ? 1 : 0);
        Surface.Fly(new Vector3(Axis(Key.D, Key.A), Axis(Key.W, Key.S), Axis(Key.E, Key.Q)), seconds * _flySpeed);
    }

    private float _flySpeed = 1f;

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (_model is null)
            return;
        if (StartFly(e))
        {
            _flySpeed = e.KeyModifiers == KeyModifiers.Shift ? 3f : 1f; // Shift flies faster
            return;
        }
        var control = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (control && e.Key == Key.C && _model.ShowSkeleton)
        {
            _model.CopySkeletonPoint();
            e.Handled = true;
            return;
        }
        if (control && e.Key == Key.V && _model.ShowSkeleton)
        {
            _model.PasteSkeletonPoint();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Delete && _model.SelectedSkeletonPoint is not null)
        {
            _model.DeleteSkeletonPoint();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Delete && _model.DeleteGizmoTarget())
        {
            _movingAxis = -1;
            PushGizmo();
            e.Handled = true;
            return;
        }
        if (control && _model.EditSkeleton && (e.Key == Key.Z || e.Key == Key.Y))
        {
            _model.SkeletonUndo(e.Key == Key.Y || e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            e.Handled = true;
            return;
        }
        if (control && e.Key == Key.Z && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            // Hide skin has its own steps: while it is on, Ctrl+Z takes back the last one.
            if (_model.EraseOnModel && _model.CanUndoHide)
                _model.UndoHide();
            else
                _model.PaintUndo();
            e.Handled = true;
            return;
        }
        if (control && (e.Key == Key.Y || e.Key == Key.Z))
        {
            _model.PaintRedo();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.OemOpenBrackets || e.Key == Key.OemCloseBrackets)
        {
            // Steps by a quarter so small brushes get fine steps too.
            _model.BrushSize = Math.Round(_model.BrushSize * (e.Key == Key.OemOpenBrackets ? 0.8 : 1.25), 2);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && _model.ToolWantsPointer)
        {
            _model.StopTools();
            e.Handled = true;
            return;
        }
        if (e.Key != Key.Space || !_model.TogglePlayCommand.CanExecute(null))
            return;
        _model.TogglePlayCommand.Execute(null);
        e.Handled = true;
    }

    private void OnViewPressed(object? sender, PointerPressedEventArgs e)
    {
        Focus();
        var point = e.GetCurrentPoint(Surface);
        if (_model is not null && point.Properties.IsLeftButtonPressed && _model.SkeletonEditable && !e.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            var where = e.GetPosition(Surface);
            var handle = NearestJoint(where, out var at);
            if (handle >= 0)
            {
                _model.PressSkeletonHandle(handle, e.KeyModifiers.HasFlag(KeyModifiers.Control));
                if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) && !_model.ConnectMode && Surface.TryRay(where, out _, out var direction))
                {
                    _movingJoint = true;
                    _jointPlanePoint = at;
                    _jointPlaneNormal = Vector3.Normalize(direction);
                    if (sender is IInputElement grab)
                        e.Pointer.Capture(grab);
                }
                e.Handled = true;
                return;
            }
        }
        if (_model is not null && point.Properties.IsLeftButtonPressed && _model.AssetGizmoActive && !e.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            var where = e.GetPosition(Surface);
            var axis = Surface.GizmoAxisAt(where);
            if (axis >= 0)
            {
                _movingAxis = axis;
                _assetLast = where;
                _model.BeginAssetMove();
                if (sender is IInputElement grab)
                    e.Pointer.Capture(grab);
                PushGizmo();
                e.Handled = true;
                return;
            }
            if (NearestAsset(where) is { } picked)
            {
                _model.PickAsset(picked);
                e.Handled = true;
                return;
            }
            if (NearestSlot(where) is { } piece)
            {
                _model.PickSlot(piece);
                e.Handled = true;
                return;
            }
        }
        if (_model is not null && point.Properties.IsLeftButtonPressed && _model.ToolWantsPointer && !e.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            var where = e.GetPosition(Surface);
            var hit = Surface.TryHit(where, out var at, out var normal);
            if (hit || _model.DrawOnModel || _model.EraseOnModel)
            {
                if (sender is IInputElement capture)
                    e.Pointer.Capture(capture);
                _stroking = true;
                _model.PointerDown(hit, at, normal, Surface.CameraDistance, (float)Surface.Bounds.Height);
                e.Handled = true;
                return;
            }
            // A brush that misses the body does nothing, so a stroke that slips off the edge never spins the view.
            if (!e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            {
                e.Handled = true;
                return;
            }
        }
        if (_model is not null && point.Properties.IsRightButtonPressed && (_model.ToolShowsBrush || _model.ToolStampImage)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            _sizing = true;
            _sizeFrom = e.GetPosition(Surface);
            _sizeStart = _model.ToolStampImage ? _model.StampSize : _model.BrushSize;
            if (sender is IInputElement grab)
                e.Pointer.Capture(grab);
            e.Handled = true;
            return;
        }
        if (sender is IInputElement drag)
            Surface.BeginDrag(e, drag, _model is not null && _model.ToolWantsPointer);
    }

    private void OnViewMoved(object? sender, PointerEventArgs e)
    {
        if (_movingAxis >= 0 && _model is not null)
        {
            var where = e.GetPosition(Surface);
            if (_movingAxis >= 3)
                _model.TurnAsset(_movingAxis - 3, Surface.GizmoTurn(_movingAxis, _assetLast, where));
            else
                _model.MoveAsset(Surface.GizmoStep(_movingAxis, _assetLast, where));
            _assetLast = where;
            e.Handled = true;
            return;
        }
        if (_model is not null && _model.AssetGizmoActive)
        {
            var hot = Surface.GizmoAxisAt(e.GetPosition(Surface));
            if (hot != _hotAxis)
            {
                _hotAxis = hot;
                PushGizmo();
            }
        }
        if (_movingJoint && _model is not null)
        {
            // The joint slides on a plane facing the camera through where it started.
            if (Surface.TryRay(e.GetPosition(Surface), out var origin, out var direction))
            {
                var along = Vector3.Dot(direction, _jointPlaneNormal);
                if (MathF.Abs(along) > 1e-6f)
                {
                    var t = Vector3.Dot(_jointPlanePoint - origin, _jointPlaneNormal) / along;
                    if (t > 0)
                        _model.DragSkeletonHandle(origin + direction * t);
                }
            }
            e.Handled = true;
            return;
        }
        if (_sizing && _model is not null)
        {
            // Scales with the distance moved, so small brushes change finely and big ones fast: about 140 px right doubles it.
            var grow = Math.Exp((e.GetPosition(Surface).X - _sizeFrom.X) / 200.0);
            if (_model.ToolStampImage)
                _model.StampSize = Math.Round(_sizeStart * grow);
            else
                _model.BrushSize = Math.Round(_sizeStart * grow, 2);
            // Keep the ring where the drag started, so its size can be judged against the body.
            var hit = Surface.TryHit(_sizeFrom, out var at, out var normal);
            _model.PointerHover(hit, at, normal);
            e.Handled = true;
            return;
        }
        if (_stroking)
        {
            ApplyStroke(e.GetPosition(Surface), e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            e.Handled = true;
            return;
        }
        if (_model is not null && _model.ToolShowsBrush)
        {
            var hit = Surface.TryHit(e.GetPosition(Surface), out var at, out var normal);
            _model.PointerHover(hit, at, normal);
        }
        Surface.DragMove(e);
    }

    private void OnViewReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_movingAxis >= 0)
        {
            _movingAxis = -1;
            e.Pointer.Capture(null);
            _model?.EndAssetMove();
            e.Handled = true;
            return;
        }
        if (_movingJoint)
        {
            _movingJoint = false;
            e.Pointer.Capture(null);
            _model?.EndSkeletonDrag();
            e.Handled = true;
            return;
        }
        if (_sizing)
        {
            _sizing = false;
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }
        if (_stroking)
        {
            _stroking = false;
            e.Pointer.Capture(null);
            _model?.PointerUp();
            e.Handled = true;
            return;
        }
        Surface.EndDrag(e);
    }

    private void ApplyStroke(Avalonia.Point point, bool shift = false)
    {
        if (_model is null)
            return;
        // Shift pulls a 3D line off the body: the point follows the pointer in the air instead of the surface.
        if (shift && _model.ToolLine && Surface.TryRay(point, out var origin, out var direction))
        {
            _model.PointerDragFree(origin, direction);
            return;
        }
        var found = Surface.TryHit(point, out var hit, out var normal);
        _model.PointerDrag(found, hit, normal, Surface.CameraDistance, (float)Surface.Bounds.Height);
    }

    /// <summary>The skeleton joint or point within 12 pixels of the pointer, nearest first; -1 when none.</summary>
    private int NearestJoint(Avalonia.Point pointer, out Vector3 position)
    {
        position = Vector3.Zero;
        if (_model is null)
            return -1;
        var handles = _model.SkeletonHandles;
        // Points the user added win over bone joints in the same spot, even while a playing pose moves the joints.
        var firstPoint = _model.SkeletonJointCount;
        foreach (var range in new[] { (firstPoint, handles.Count), (0, firstPoint) })
        {
            var best = -1;
            var bestDistance = 12.0 * 12.0;
            for (var i = range.Item1; i < range.Item2; i++)
            {
                if (!Surface.TryProject(handles[i], out var screen))
                    continue;
                var dx = screen.X - pointer.X;
                var dy = screen.Y - pointer.Y;
                var d = dx * dx + dy * dy;
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = i;
                    position = handles[i];
                }
            }
            if (best >= 0)
                return best;
        }
        return -1;
    }

    private void PushGizmo()
    {
        if (_model is null)
            return;
        Surface.SetGizmo(_model.AssetGizmoCenter, _model.AssetGizmoLength, _movingAxis >= 0 ? _movingAxis : _hotAxis);
    }

    /// <summary>The placed asset whose spot is within 18 pixels of the pointer, nearest first.</summary>
    private RaceForge.Studio.ViewModels.RaceAsset? NearestAsset(Avalonia.Point pointer)
    {
        if (_model is null)
            return null;
        RaceForge.Studio.ViewModels.RaceAsset? best = null;
        var bestDistance = 18.0 * 18.0;
        foreach (var (asset, at) in _model.AssetPoints)
        {
            if (!Surface.TryProject(at, out var screen))
                continue;
            var d = (screen.X - pointer.X) * (screen.X - pointer.X) + (screen.Y - pointer.Y) * (screen.Y - pointer.Y);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = asset;
            }
        }
        return best;
    }

    /// <summary>The armor piece whose slot position is within 24 pixels of the pointer, nearest first.</summary>
    private RaceForge.Studio.Formats.ArmorSlot? NearestSlot(Avalonia.Point pointer)
    {
        if (_model is null)
            return null;
        RaceForge.Studio.Formats.ArmorSlot? best = null;
        var bestDistance = 24.0 * 24.0;
        foreach (var (slot, at) in _model.SlotPoints)
        {
            if (!Surface.TryProject(at, out var screen))
                continue;
            var d = (screen.X - pointer.X) * (screen.X - pointer.X) + (screen.Y - pointer.Y) * (screen.Y - pointer.Y);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = slot;
            }
        }
        return best;
    }

    private void OnViewWheel(object? sender, PointerWheelEventArgs e) => Surface.Zoom(e);
}
