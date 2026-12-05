using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace RaceForge.Studio.Views.Dialogs;

/// <summary>A yes/no question in a small window. <see cref="Accepted"/> is true when the first button was pressed.</summary>
public sealed class ConfirmWindow : Window
{
    public bool Accepted { get; private set; }

    public ConfirmWindow(string title, string message, string yes, string no)
    {
        Title = title;
        Width = 520;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var yesButton = new Button { Content = yes, Classes = { "accent" }, IsDefault = true };
        var noButton = new Button { Content = no, Classes = { "quiet" }, IsCancel = true };
        yesButton.Click += (_, _) => { Accepted = true; Close(); };
        noButton.Click += (_, _) => Close();
        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16,
            Children =
            {
                new ScrollViewer { MaxHeight = 360, Content = new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap } },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { yesButton, noButton } }
            }
        };
    }
}
