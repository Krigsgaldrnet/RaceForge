using Avalonia.Controls;
using Avalonia.Interactivity;

namespace RaceForge.Studio.Views.Dialogs;

public partial class NoticeWindow : Window
{
    public NoticeWindow()
    {
        InitializeComponent();
    }

    public NoticeWindow(string title, string message, bool showEmblem = false) : this()
    {
        Title = title;
        Body.Text = message;
        Emblem.IsVisible = showEmblem;
    }

    private void OnOk(object? sender, RoutedEventArgs e) => Close();
}
