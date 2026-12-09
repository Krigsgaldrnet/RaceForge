using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;

namespace RaceForge.Studio.Views.Dialogs;

/// <summary>
/// One searchable list over the studio's panels: type part of a name, press Enter, and the panel opens or comes to
/// the front. The list shows each panel with the same (open)/(closed) wording the View menu uses.
/// </summary>
public partial class QuickOpenWindow : Window
{
    private IReadOnlyList<QuickPanelItem> _panels = [];
    private Action<string> _open = _ => { };

    public QuickOpenWindow()
    {
        InitializeComponent();
        Results.ItemTemplate = new FuncDataTemplate<QuickPanelItem>((item, _) => new TextBlock { Text = item?.Label ?? "" });
        Filter.TextChanged += (_, _) => Refresh();
        Filter.KeyDown += OnKey;
        Results.KeyDown += OnKey;
        Results.DoubleTapped += (_, _) => OpenSelected();
        Opened += (_, _) => Filter.Focus();
        Refresh();
    }

    public QuickOpenWindow(IReadOnlyList<(string Id, string Title, bool Open)> panels, Action<string> open) : this()
    {
        _open = open;
        _panels = panels
            .Select(item => new QuickPanelItem(item.Id, $"{item.Title} ({(item.Open ? "open" : "closed")})"))
            .ToList();
        Refresh();
    }

    /// <summary>The labels the list is showing right now, in order.</summary>
    public IReadOnlyList<string> Shown => Results.ItemsSource is IEnumerable<QuickPanelItem> items
        ? items.Select(item => item.Label).ToList()
        : [];

    private void Refresh()
    {
        var query = (Filter.Text ?? "").Trim();
        var matches = _panels
            .Where(item => query.Length == 0 || item.Label.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();
        Results.ItemsSource = matches;
        Results.SelectedIndex = matches.Count > 0 ? 0 : -1;
        Empty.IsVisible = matches.Count == 0;
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                OpenSelected();
                e.Handled = true;
                break;
            case Key.Escape:
                Close();
                e.Handled = true;
                break;
            case Key.Down:
                if (Results.SelectedIndex < Results.ItemCount - 1)
                    Results.SelectedIndex++;
                e.Handled = true;
                break;
            case Key.Up:
                if (Results.SelectedIndex > 0)
                    Results.SelectedIndex--;
                e.Handled = true;
                break;
        }
    }

    private void OpenSelected()
    {
        if (Results.SelectedItem is not QuickPanelItem item)
            return;
        Close();
        _open(item.Id);
    }
}

public sealed record QuickPanelItem(string Id, string Label);
