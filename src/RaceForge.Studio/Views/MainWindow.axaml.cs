using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using RaceForge.Studio.Docking;
using RaceForge.Studio.Models;
using RaceForge.Studio.Services;
using RaceForge.Studio.ViewModels;

namespace RaceForge.Studio.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, DragOver);
        AddHandler(DragDrop.DropEvent, Drop);
        AddHandler(Gestures.DoubleTappedEvent, OnSplitterDoubleTapped, RoutingStrategies.Bubble);
        Opened += (_, _) =>
        {
            if (DataContext is MainWindowViewModel viewModel)
            {
                viewModel.Attach(this);
                // After the dock control has attached and registered its host window locator, or a panel that was
                // left floating would come back as a window with nothing in it.
                Dispatcher.UIThread.Post(viewModel.RestoreLayout, DispatcherPriority.Background);
            }
            Dispatcher.UIThread.Post(OpenRequestedModel, DispatcherPriority.Background);
        };
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            if (DataContext is MainWindowViewModel { RestartOnClose: true })
                MainWindowViewModel.StartNewCopy();
        };
        PanelsMenu.SubmenuOpened += (_, _) => RebuildPanelsMenu();
        LayoutsMenu.SubmenuOpened += (_, _) => RebuildLayoutsMenu();
    }

    /// <summary>
    /// A double-click on a splitter gives the two panes it separates an equal share, which is the way back from a
    /// lopsided drag without losing every other pane to Reset layout.
    /// </summary>
    private void OnSplitterDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is not Control control || DataContext is not MainWindowViewModel viewModel)
            return;
        for (var node = control; node is not null; node = node.GetVisualParent() as Control)
        {
            if (node.DataContext is not Dock.Model.Controls.IProportionalDockSplitter splitter)
                continue;
            if (!StudioLayoutStore.EvenSplit(splitter))
                return;
            viewModel.SaveLayout();
            e.Handled = true;
            return;
        }
    }

    /// <summary>
    /// Builds the View → Panels entries as the menu opens: a tick means the panel is on screen, no tick means it is
    /// closed and this entry will bring it back. Read only, so opening the menu never moves anything.
    /// </summary>
    private void RebuildPanelsMenu()
    {
        PanelsMenu.Items.Clear();
        if (DataContext is not MainWindowViewModel viewModel)
            return;
        foreach (var (panel, title) in StudioDockDefaults.MenuPanels)
        {
            var open = viewModel.IsPanelOpen(panel);
            PanelsMenu.Items.Add(new MenuItem
            {
                // The tick is not read out by a screen reader, so the label says the state in words as well.
                Header = open ? $"{title} (open)" : $"{title} (closed)",
                ToggleType = MenuItemToggleType.CheckBox,
                IsChecked = open,
                Command = viewModel.ReopenPanelCommand,
                CommandParameter = panel
            });
        }
    }

    /// <summary>
    /// Builds File > Layouts as the menu opens: saving the current arrangement first, then one entry per arrangement
    /// saved beside the layout file, with the one matching the live layout marked (current).
    /// </summary>
    private void RebuildLayoutsMenu()
    {
        LayoutsMenu.Items.Clear();
        if (DataContext is not MainWindowViewModel viewModel)
            return;
        LayoutsMenu.Items.Add(new MenuItem { Header = "Save current as…", Command = viewModel.SaveLayoutAsCommand });
        var presets = StudioLayoutStore.Presets();
        if (presets.Count == 0)
            return;
        LayoutsMenu.Items.Add(new Separator());
        foreach (var name in presets)
        {
            var current = viewModel.IsCurrentPreset(name);
            LayoutsMenu.Items.Add(new MenuItem
            {
                // The tick is not read out by a screen reader, so the label says it in words as well.
                Header = current ? $"{name} (current)" : name,
                ToggleType = MenuItemToggleType.CheckBox,
                IsChecked = current,
                Command = viewModel.SwitchLayoutCommand,
                CommandParameter = name
            });
        }
    }

    private bool _allowClose;
    private bool _askingToSave;

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_allowClose)
            return;
        if (DataContext is not MainWindowViewModel viewModel)
            return;
        if (_askingToSave || !viewModel.ProjectDirty)
        {
            if (_askingToSave)
            {
                e.Cancel = true;
                return;
            }
            // Saved while the window is still whole: once it has closed, Dock has already taken the floating windows
            // down and a layout captured then would record them as docked.
            viewModel.SaveLayout();
            return;
        }
        e.Cancel = true;
        _askingToSave = true;
        try
        {
            if (await viewModel.ConfirmCloseAsync())
            {
                viewModel.SaveLayout();
                _allowClose = true;
                Close();
            }
            else
                viewModel.RestartOnClose = false;
        }
        finally
        {
            _askingToSave = false;
        }
    }

    private void OpenRequestedModel()
    {
        var project = App.OpenProjectPath;
        if (!string.IsNullOrWhiteSpace(project))
        {
            var opened = App.Session.Projects.Open(project);
            App.Session.Log.Info(opened.Message);
        }
        var path = App.OpenModelPath;
        if (string.IsNullOrWhiteSpace(path))
            return;
        App.Session.Selection.Select(new SelectionState
        {
            Kind = SelectionKind.Path,
            Title = Path.GetFileName(path),
            FullPath = path
        });
        App.Session.Log.Info("Opened " + path);
    }

    private void DragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Drop(object? sender, DragEventArgs e)
    {
        var paths = new List<string>();
        foreach (var item in e.DataTransfer.TryGetFiles() ?? [])
        {
            if (item.TryGetLocalPath() is string path && path.Length > 0)
                paths.Add(path);
        }
        FileDrop.Accept(App.Session, paths);
        e.Handled = true;
    }
}
