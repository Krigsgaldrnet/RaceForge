using System.Numerics;
using Avalonia.Controls;
using Avalonia.Input;
using RaceForge.Studio.ViewModels;

namespace RaceForge.Studio.Views;

public partial class GameModelPickerView : UserControl
{
    private GameModelPickerViewModel? _model;

    public GameModelPickerView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_model is not null)
                _model.PreviewChanged -= Show;
            _model = DataContext as GameModelPickerViewModel;
            if (_model is not null)
                _model.PreviewChanged += Show;
            Show();
        };
    }

    private void Show()
    {
        Preview.SetMesh(_model?.PreviewMesh, false, Matrix4x4.Identity, true, [], _model?.PreviewTexture);
        Preview.Frame();
    }

    private void QueryKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || _model is null)
            return;
        _model.SearchCommand.Execute(null);
        e.Handled = true;
    }

    private void PreviewPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is IInputElement capture)
            Preview.BeginDrag(e, capture);
    }

    private void PreviewMoved(object? sender, PointerEventArgs e) => Preview.DragMove(e);

    private void PreviewReleased(object? sender, PointerReleasedEventArgs e) => Preview.EndDrag(e);

    private void PreviewWheel(object? sender, PointerWheelEventArgs e)
    {
        Preview.Zoom(e);
        e.Handled = true;
    }
}
