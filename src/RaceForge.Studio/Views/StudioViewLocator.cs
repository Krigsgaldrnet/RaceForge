using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using RaceForge.Studio.ViewModels;

namespace RaceForge.Studio.Views;

/// <summary>
/// Picks the view for each docked panel. The stock XAML DataTemplate hands back whatever view the
/// panel host was already showing, so switching tabs inside one dock kept the first panel's view and
/// bound it to the wrong view model. This locator keeps one view per panel instead.
/// </summary>
public sealed class StudioViewLocator : IDataTemplate
{
    private readonly ConditionalWeakTable<object, Control> _views = new();

    public bool Match(object? data) => data is
        ProjectExplorerViewModel or RaceLibraryViewModel or AssetBrowserViewModel or ViewportViewModel
        or InspectorViewModel or PropertiesViewModel or ConsoleViewModel or LogsViewModel;

    public Control? Build(object? data)
    {
        if (data is null)
        {
            return null;
        }

        if (_views.TryGetValue(data, out var kept) && kept.Parent is null)
        {
            return kept;
        }

        var view = Create(data);
        if (view is not null)
        {
            _views.AddOrUpdate(data, view);
        }

        return view;
    }

    private static Control? Create(object data) => data switch
    {
        ProjectExplorerViewModel => new ProjectExplorerView { DataContext = data },
        RaceLibraryViewModel => new RaceLibraryView { DataContext = data },
        AssetBrowserViewModel => new AssetBrowserView { DataContext = data },
        ViewportViewModel => new ViewportView { DataContext = data },
        InspectorViewModel inspector => new InspectorView { DataContext = inspector.Viewport },
        PropertiesViewModel => new PropertiesView { DataContext = data },
        ConsoleViewModel => new ConsoleView { DataContext = data },
        LogsViewModel => new LogsView { DataContext = data },
        _ => null
    };
}
