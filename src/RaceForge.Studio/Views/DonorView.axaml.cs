using Avalonia.Controls;
using Avalonia.Input;
using RaceForge.Studio.Formats;
using RaceForge.Studio.ViewModels;

namespace RaceForge.Studio.Views;

/// <summary>The swap tab's 3D view of the model a body part is taken from, with the selection drawn over it.</summary>
public partial class DonorView : UserControl
{
    private ViewportViewModel? _model;
    private ModelMesh? _shown;
    private bool _brushing;

    public DonorView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_model is not null)
                _model.DonorChanged -= Show;
            _model = DataContext as ViewportViewModel;
            if (_model is not null)
                _model.DonorChanged += Show;
            Show();
        };
    }

    private void Show()
    {
        if (_model?.Donor is not { } donor)
            return;
        IReadOnlyList<SlotDraw> slots = _model.SwapHighlight is { } highlight ? [new SlotDraw("swap:selection", highlight, donor.ModelMatrix)] : [];
        Surface.SetMesh(donor.Mesh, true, donor.ModelMatrix, donor.MeshVisible, slots, donor.Texture, donor.DrawPositions, donor.DrawNormals,
            donor.PoseStamp, donor.DrawIndices, donor.GeosetStamp, true, null, 0, donor.PartTextures, donor.VertexSlots, donor.TextureStamp);
        if (!ReferenceEquals(_shown, donor.Mesh))
        {
            _shown = donor.Mesh;
            Surface.Frame();
        }
    }

    private void Pressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(Surface);
        if (_model is { SwapBrush: true } && point.Properties.IsLeftButtonPressed && !e.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            _brushing = true;
            e.Pointer.Capture(sender as IInputElement);
            Brush(e);
            e.Handled = true;
            return;
        }
        if (sender is IInputElement capture)
            Surface.BeginDrag(e, capture, rightTurns: _model?.SwapBrush == true);
    }

    private void Moved(object? sender, PointerEventArgs e)
    {
        if (_brushing)
            Brush(e);
        else
            Surface.DragMove(e);
    }

    private void Released(object? sender, PointerReleasedEventArgs e)
    {
        if (_brushing)
        {
            _brushing = false;
            e.Pointer.Capture(null);
            return;
        }
        Surface.EndDrag(e);
    }

    private void Wheel(object? sender, PointerWheelEventArgs e)
    {
        Surface.Zoom(e);
        e.Handled = true;
    }

    private void Brush(PointerEventArgs e)
    {
        if (_model is not null && Surface.TryHit(e.GetPosition(Surface), out var position, out _))
            _model.BrushDonor(position);
    }
}
