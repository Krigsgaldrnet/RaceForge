using Avalonia.Controls;
using Avalonia.Interactivity;

namespace RaceForge.Studio.Views.Dialogs;

public partial class SavePromptWindow : Window
{
    public enum Choice { Cancel, Save, Discard }

    public SavePromptWindow()
    {
        InitializeComponent();
    }

    public Choice Result { get; private set; } = Choice.Cancel;

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        Result = Choice.Save;
        Close();
    }

    private void OnDiscard(object? sender, RoutedEventArgs e)
    {
        Result = Choice.Discard;
        Close();
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();
}
