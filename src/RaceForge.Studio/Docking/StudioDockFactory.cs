using Dock.Model.Controls;
using Dock.Model.Core;
using Dock.Model.Mvvm;
using Dock.Model.Mvvm.Controls;
using RaceForge.Studio.Services;
using RaceForge.Studio.ViewModels;

namespace RaceForge.Studio.Docking;

public sealed class StudioDockFactory : Factory
{
    private readonly StudioSession _session;

    public StudioDockFactory(StudioSession session)
    {
        _session = session;
        // Closing a panel hides it instead of destroying it, so View > Panels can bring it back and the layout can
        // remember it as closed.
        HideToolsOnClose = true;
        HideDocumentsOnClose = true;
    }

    public IRootDock Build()
    {
        var explorer = new ProjectExplorerViewModel(_session);
        var library = new RaceLibraryViewModel(_session);
        var assets = new AssetBrowserViewModel(_session);
        var viewport = new ViewportViewModel(_session);
        _session.Viewport = viewport;
        var properties = new PropertiesViewModel(_session);
        var inspector = new InspectorViewModel(viewport);
        var console = new ConsoleViewModel(_session.Log);
        var logs = new LogsViewModel(_session);
        foreach (var panel in new IDockable[] { explorer, library, assets, viewport, properties, inspector, console, logs })
            panel.CanClose = true;

        var left = new ToolDock
        {
            Id = "Left",
            Title = "Library",
            Proportion = StudioDockDefaults.LeftProportion,
            Alignment = Alignment.Left,
            AutoHide = false,
            IsExpanded = true,
            GripMode = GripMode.Visible,
            ActiveDockable = assets,
            VisibleDockables = CreateList<IDockable>(assets, library, explorer)
        };

        var documents = new DocumentDock
        {
            Id = "Documents",
            Title = "Viewport",
            Proportion = StudioDockDefaults.DocumentsProportion,
            CanCreateDocument = false,
            ActiveDockable = viewport,
            VisibleDockables = CreateList<IDockable>(viewport)
        };

        var right = new ToolDock
        {
            Id = "Right",
            Title = "Inspector",
            Proportion = StudioDockDefaults.RightProportion,
            Alignment = Alignment.Right,
            AutoHide = false,
            IsExpanded = true,
            GripMode = GripMode.Visible,
            ActiveDockable = inspector,
            VisibleDockables = CreateList<IDockable>(inspector, properties)
        };

        var center = new ProportionalDock
        {
            Id = "Center",
            Orientation = Orientation.Horizontal,
            VisibleDockables = CreateList<IDockable>(
                left,
                new ProportionalDockSplitter(),
                documents,
                new ProportionalDockSplitter(),
                right)
        };

        var bottom = new ToolDock
        {
            Id = "Bottom",
            Title = "Output",
            Proportion = StudioDockDefaults.BottomProportion,
            Alignment = Alignment.Bottom,
            AutoHide = false,
            IsExpanded = true,
            GripMode = GripMode.Visible,
            ActiveDockable = console,
            VisibleDockables = CreateList<IDockable>(console, logs)
        };

        var layout = new ProportionalDock
        {
            Id = "Layout",
            Orientation = Orientation.Vertical,
            VisibleDockables = CreateList<IDockable>(
                center,
                new ProportionalDockSplitter(),
                bottom)
        };

        var root = CreateRootDock();
        root.Id = "Root";
        root.Title = "RaceForge";
        root.ActiveDockable = layout;
        root.DefaultDockable = layout;
        root.VisibleDockables = CreateList<IDockable>(layout);
        InitLayout(root);
        return root;
    }
}
