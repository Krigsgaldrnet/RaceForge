using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using RaceForge.Studio.Docking;

namespace RaceForge.Studio.Views.Dialogs;

/// <summary>Asks for a name for the current arrangement, refusing one that could not be a file name.</summary>
public partial class NameLayoutWindow : Window
{
    public NameLayoutWindow()
    {
        InitializeComponent();
        Opened += (_, _) => LayoutName.Focus();
        LayoutName.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter)
                return;
            OnSave(Name, e);
            e.Handled = true;
        };
    }

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        if (StudioLayoutStore.CleanPresetName(LayoutName.Text) is not { } clean)
        {
            Problem.IsVisible = true;
            return;
        }
        Close(clean);
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);
}
