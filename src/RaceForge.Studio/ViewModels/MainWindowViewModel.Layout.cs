using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Controls;
using Dock.Model.Core;
using RaceForge.Studio.Docking;
using RaceForge.Studio.Views.Dialogs;

namespace RaceForge.Studio.ViewModels;

/// <summary>
/// The window layout: saved as it changes and put back on the next launch, named layouts (File > Layouts), View > Panels
/// to close and reopen panels, Ctrl+P quick-open, and keyboard commands to float, dock, close, focus and reset panels.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private readonly StudioDockFactory _factory;

    private void InitLayoutCommands()
    {
        ResetLayoutCommand = new RelayCommand(ResetLayout);
        OpenLayoutFolderCommand = new RelayCommand(OpenLayoutFolder);
        QuickOpenCommand = new RelayCommand(QuickOpen);
        SaveLayoutAsCommand = new AsyncRelayCommand(SaveLayoutAsAsync);
        SwitchLayoutCommand = new RelayCommand<string?>(SwitchLayout);
        FloatFocusedPanelCommand = new RelayCommand(FloatFocusedPanel);
        DockFocusedPanelCommand = new RelayCommand(DockFocusedPanel);
        CloseFocusedPanelCommand = new RelayCommand(CloseFocusedPanel);
        NextPanelCommand = new RelayCommand(FocusNextPanel);
        ResetFocusedPaneCommand = new RelayCommand(ResetFocusedPane);
        ReopenPanelCommand = new RelayCommand<string?>(ReopenPanel);
        _factory.ActiveDockableChanged += (_, e) =>
        {
            if (e.Dockable is { } dockable and not IDock && !string.IsNullOrEmpty(dockable.Id))
                _focused = dockable;
        };
    }

    /// <summary>Puts every panel back in its default pane and saves that, so the next launch is clean too.</summary>
    public IRelayCommand ResetLayoutCommand { get; private set; } = null!;

    /// <summary>Takes a panel's id and brings it back into its pane, for a panel a saved layout had closed.</summary>
    public IRelayCommand<string?> ReopenPanelCommand { get; private set; } = null!;

    /// <summary>Opens the folder holding the layout file and its recovery copies, so a bad file can be recovered.</summary>
    public IRelayCommand OpenLayoutFolderCommand { get; private set; } = null!;

    /// <summary>The Ctrl+P list: type part of a panel's name and open it, or bring it to the front.</summary>
    public IRelayCommand QuickOpenCommand { get; private set; } = null!;

    /// <summary>View menu: floats the panel last in front, so a panel can be moved to its own window without the mouse.</summary>
    public IRelayCommand FloatFocusedPanelCommand { get; private set; } = null!;

    /// <summary>View menu: docks the focused panel back into the pane it belongs to, as its context menu does.</summary>
    public IRelayCommand DockFocusedPanelCommand { get; private set; } = null!;

    /// <summary>View menu: closes the focused panel, the same hide View > Panels reopens.</summary>
    public IRelayCommand CloseFocusedPanelCommand { get; private set; } = null!;

    /// <summary>View menu: puts the next panel in View > Panels order in front, skipping closed ones.</summary>
    public IRelayCommand NextPanelCommand { get; private set; } = null!;

    /// <summary>View menu: puts the pane holding the panel in front back to the size the factory default gives it.</summary>
    public IRelayCommand ResetFocusedPaneCommand { get; private set; } = null!;

    /// <summary>File > Layouts > Save current as, naming the arrangement so it can be switched back to.</summary>
    public IAsyncRelayCommand SaveLayoutAsCommand { get; private set; } = null!;

    /// <summary>Takes a saved arrangement's name and makes it the live layout, saving it as the current one too.</summary>
    public IRelayCommand<string?> SwitchLayoutCommand { get; private set; } = null!;

    /// <summary>Whether a saved arrangement matches the live layout, for the (current) label in File > Layouts.</summary>
    public bool IsCurrentPreset(string name) =>
        StudioLayoutStore.ReadPreset(name) is { } saved
        && SameArrangement(StudioLayoutStore.Capture(Layout), saved);

    /// <summary>
    /// Whether two layouts place the same panels the same way. Float pixel positions and the main window box are left
    /// out: nudging a window does not make a saved arrangement stop being the one in use.
    /// </summary>
    private static bool SameArrangement(StudioLayout live, StudioLayout saved) =>
        live.Panels.Count == saved.Panels.Count
        && live.Panels.All(place => saved.Panels.FirstOrDefault(other => other.Id == place.Id) is { } other
            && other.Dock == place.Dock
            && other.Index == place.Index
            && other.Floating == place.Floating
            && other.Closed == place.Closed)
        && live.Docks.Count == saved.Docks.Count
        && live.Docks.All(size => saved.Docks.FirstOrDefault(other => other.Id == size.Id) is { } other
            && Math.Abs(other.Proportion - size.Proportion) < 0.001
            && other.Active == size.Active);

    /// <summary>Whether a panel is on screen right now, read by the View menu each time it opens.</summary>
    public bool IsPanelOpen(string panel) => StudioLayoutStore.IsOpen(Layout, panel);

    private void AttachLayout(Window owner)
    {
        // The restore-down bounds of a maximized window are not readable from the window itself, so they are kept as the
        // window reports them while it is normal.
        owner.PositionChanged += (_, _) =>
        {
            if (_pendingNormal is not null)
                ApplyPendingNormal();
            else
                NoteWindowBounds();
        };
        owner.SizeChanged += (_, _) =>
        {
            if (_pendingNormal is not null)
                ApplyPendingNormal();
            else
                NoteWindowBounds();
        };
        owner.PropertyChanged += (_, args) =>
        {
            if (args.Property.Name == nameof(Window.WindowState))
                OnWindowStateChanged();
        };
        // Every floating window is followed from the moment it opens, so maximizing one still leaves its restore-down
        // bounds known when the layout is saved.
        if (Factory is { } factory)
        {
            factory.WindowAdded += (_, args) => StudioLayoutStore.TrackFloat(args.Window);
            factory.WindowOpened += (_, args) => StudioLayoutStore.TrackFloat(args.Window);
        }
        NoteWindowBounds();
    }

    /// <summary>Every dock and panel under a dock, including hidden panels and the ones in floating windows.</summary>
    private static IEnumerable<IDockable> Flatten(IDockable root)
    {
        yield return root;
        if (root is IDock dock)
            foreach (var child in dock.VisibleDockables ?? [])
                foreach (var item in Flatten(child))
                    yield return item;
        if (root is IRootDock rootDock)
        {
            foreach (var hidden in rootDock.HiddenDockables ?? [])
                foreach (var item in Flatten(hidden))
                    yield return item;
            foreach (var window in rootDock.Windows ?? [])
                if (window.Layout is { } layout)
                    foreach (var item in Flatten(layout))
                        yield return item;
        }
    }

    /// <summary>The panel the keyboard commands act on: the one last in front, if it is still on screen.</summary>
    private IDockable? FocusedPanel()
    {
        // Dock records the dockable last made active, which is the panel in front even when nothing changed focus
        // this session; the change event covers the panels it reports on.
        foreach (var candidate in new[] { _lastAction, (Layout as IRootDock)?.FocusedDockable, _focused, (Layout as IRootDock)?.ActiveDockable })
        {
            if (candidate is null || candidate is IDock || string.IsNullOrEmpty(candidate.Id) || !IsPanelOpen(candidate.Id))
                continue;
            // A restore or a layout switch rebuilds the panel objects, so the live one is looked up by id.
            if (Flatten(Layout).FirstOrDefault(item => item is not IDock && item.Id == candidate.Id) is IDockable live)
                return live;
        }
        var first = StudioDockDefaults.MenuPanels.Select(item => item.Panel).FirstOrDefault(IsPanelOpen);
        return first is null ? null : Flatten(Layout).FirstOrDefault(item => item is not IDock && item.Id == first) as IDockable;
    }

    private void FloatFocusedPanel()
    {
        if (Factory is not { } factory)
            return;
        if (FocusedPanel() is not { } panel)
        {
            Status = "No panel is in front to float.";
            return;
        }
        // Dock gives the main layout root a window too, so a panel is only floating when its own root is not the main one.
        var root = factory.FindRoot(panel, _ => true);
        if (root is not null && !ReferenceEquals(root, Layout))
        {
            Status = $"The {PanelTitle(panel.Id)} panel is already in its own window.";
            return;
        }
        factory.FloatDockable(panel);
        // Floating hands activation back to the pane it left, so the panel that was floated is remembered as the one the
        // next keyboard command acts on.
        _lastAction = panel;
        _focused = panel;
        SaveLayoutIfChanged();
        Status = $"Floated the {PanelTitle(panel.Id)} panel.";
        _session.Log.Info($"Floated the {panel.Id} panel from the keyboard.");
    }

    private void DockFocusedPanel()
    {
        if (Factory is not { } factory)
            return;
        if (FocusedPanel() is not { } panel)
        {
            Status = "No panel is in front to dock.";
            return;
        }
        // The pane the panel belongs to, the same target View > Panels restores it into.
        var home = StudioDockDefaults.Placements.FirstOrDefault(item => item.Panel == panel.Id).Dock;
        var target = home is null ? null : Flatten(Layout).OfType<IDock>().FirstOrDefault(dock => dock.Id == home);
        var floatRoot = factory.FindRoot(panel, _ => true);
        if (target is not null && floatRoot is not null && !ReferenceEquals(floatRoot, Layout)
            && panel.Owner is IDock floatDock && !ReferenceEquals(floatDock, target))
        {
            // Move out of the float first, then drop the window it left behind, as the float check does.
            factory.MoveDockable(floatDock, target, panel, null);
            if (floatRoot.Window is { } floatWindow && Layout.Windows?.Contains(floatWindow) == true)
                factory.RemoveWindow(floatWindow);
        }
        else if (!IsPanelOpen(panel.Id))
        {
            ReopenPanel(panel.Id);
        }
        // The panel just docked is the one in front, even when the move left another tab in front instead.
        if (target is not null && target.VisibleDockables?.Contains(panel) == true)
            target.ActiveDockable = panel;
        _lastAction = panel;
        _focused = panel;
        SaveLayoutIfChanged();
        Status = $"Docked the {PanelTitle(panel.Id)} panel.";
        _session.Log.Info($"Docked the {panel.Id} panel from the keyboard.");
    }

    private void CloseFocusedPanel()
    {
        if (Factory is not { } factory)
            return;
        if (FocusedPanel() is not { } panel)
        {
            Status = "No panel is in front to close.";
            return;
        }
        factory.CloseDockable(panel);
        _lastAction = panel;
        SaveLayoutIfChanged();
        Status = $"Closed the {PanelTitle(panel.Id)} panel; View > Panels brings it back.";
        _session.Log.Info($"Closed the {panel.Id} panel from the keyboard.");
    }

    private void FocusNextPanel()
    {
        var order = StudioDockDefaults.MenuPanels.Select(item => item.Panel).ToList();
        var current = FocusedPanel()?.Id;
        var start = current is null ? -1 : order.IndexOf(current);
        for (var step = 1; step <= order.Count; step++)
        {
            var id = order[(start + step + order.Count) % order.Count];
            if (id == current && step == 1)
                continue;
            if (!IsPanelOpen(id))
                continue;
            if (!StudioLayoutStore.Focus(Layout, id))
                continue;
            _focused = Flatten(Layout).FirstOrDefault(item => item is not IDock && item.Id == id) as IDockable;
            _lastAction = _focused;
            Status = $"Focused the {PanelTitle(id)} panel.";
            _session.Log.Info($"Focused the {id} panel from the keyboard.");
            return;
        }
        Status = "No other panel is open to focus.";
    }

    private void ResetFocusedPane()
    {
        if (FocusedPanel() is not { } panel)
        {
            Status = "No panel is in front, so there is no pane to reset.";
            return;
        }
        var home = StudioDockDefaults.Placements.FirstOrDefault(item => item.Panel == panel.Id).Dock;
        var size = home is null ? double.NaN : StudioDockDefaults.Proportion(home);
        var dock = home is null ? null : Flatten(Layout).OfType<IDock>().FirstOrDefault(item => item.Id == home);
        if (dock is null || !double.IsFinite(size))
        {
            Status = $"The {PanelTitle(panel.Id)} panel does not sit in a pane with a default size.";
            return;
        }
        dock.Proportion = size;
        dock.CollapsedProportion = size;
        _lastAction = panel;
        SaveLayoutIfChanged();
        Status = $"Reset the {PanelTitle(panel.Id)} pane to its default size.";
        _session.Log.Info($"Reset the {home} pane to its default size from the keyboard.");
    }

    private static string PanelTitle(string id) =>
        Services.Translations.T(StudioDockDefaults.MenuPanels.FirstOrDefault(item => item.Panel == id).Title ?? id);

    private async Task SaveLayoutAsAsync()
    {
        if (_owner is null)
            return;
        var name = await new NameLayoutWindow().ShowDialog<string?>(_owner);
        if (name is null)
            return;
        if (!StudioLayoutStore.SavePreset(name, CaptureAll()))
        {
            _session.Log.Error($"The layout could not be saved as {name}.");
            Status = $"The layout could not be saved as {name}.";
            return;
        }
        _session.Log.Info($"Saved the layout as {name} ({StudioLayoutStore.PresetFile(name)}).");
        Status = $"Saved the layout as {name}.";
    }

    private void SwitchLayout(string? name)
    {
        if (string.IsNullOrEmpty(name) || Factory is not { } factory)
            return;
        if (StudioLayoutStore.ReadPreset(name) is not { } preset)
        {
            // A saved arrangement this build cannot read keeps its bytes beside itself and leaves the window exactly
            // as it is, so the menu can never strand someone with a layout they did not choose.
            StudioLayoutStore.PreserveUnreadable(StudioLayoutStore.PresetFile(name));
            _session.Log.Warn($"The saved {name} layout could not be read; the current layout was left as it is.");
            Status = $"The saved {name} layout could not be read.";
            return;
        }
        // The mid-switch saves would otherwise record half an arrangement before the whole one is applied.
        _switchingLayout = true;
        try
        {
            if (preset.Window is { } savedWindow)
                RestoreWindow(savedWindow);
            StudioLayoutStore.Apply(Layout, factory, preset);
            var screens = _owner?.Screens.All;
            if (screens is { Count: > 0 })
            {
                StudioLayoutStore.KeepReachable(
                    Layout, screens.Select(screen => screen.WorkingArea).ToList(), _owner!.RenderScaling);
            }
        }
        finally
        {
            _switchingLayout = false;
        }
        // The switch is the arrangement now, so a restart opens it rather than the one it replaced.
        SaveLayout();
        _session.Log.Info($"Switched to the saved {name} layout.");
        Status = $"Switched to the {name} layout.";
    }

    private void QuickOpen()
    {
        if (_owner is null)
            return;
        var panels = StudioDockDefaults.MenuPanels
            .Select(item => (item.Panel, Services.Translations.T(item.Title), IsPanelOpen(item.Panel)))
            .ToList();
        var dialog = new QuickOpenWindow(panels, OpenFromQuickOpen);
        _ = dialog.ShowDialog(_owner);
    }

    private void OpenFromQuickOpen(string id)
    {
        if (IsPanelOpen(id))
        {
            StudioLayoutStore.Focus(Layout, id);
            _session.Log.Info($"Brought the {id} panel forward.");
            return;
        }
        ReopenPanel(id);
        StudioLayoutStore.Focus(Layout, id);
    }

    private void OpenLayoutFolder()
    {
        var folder = Path.GetDirectoryName(StudioLayoutStore.File);
        if (string.IsNullOrEmpty(folder))
            return;
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        _session.Log.Info($"Opened the layout folder {folder}.");
        Status = "Opened the layout folder.";
    }

    /// <summary>Puts back the layout saved on the last exit. Runs once, after the dock control is attached, because a
    /// floating window needs the factory's host window locator, which the dock control registers when it attaches.</summary>
    public void RestoreLayout()
    {
        if (_layoutRestored)
            return;
        _layoutRestored = true;
        if (Factory is not { } factory)
            return;
        if (StudioLayoutStore.Read() is not { } layout)
        {
            // A file this build cannot read is kept before the factory default replaces it, so the arrangement it held
            // is not lost to the save that follows.
            StudioLayoutStore.PreserveUnreadable();
            AttachLayoutAutosave();
            return;
        }
        if (layout.Window is { } savedWindow)
            RestoreWindow(savedWindow);
        StudioLayoutStore.Apply(Layout, factory, layout);
        // A float saved on a monitor that has since been unplugged, or past every screen edge, is brought back onto a
        // screen here: the saved spot is kept when a screen still reaches it.
        var screens = _owner?.Screens.All;
        if (screens is { Count: > 0 })
        {
            var moved = StudioLayoutStore.KeepReachable(Layout, screens.Select(screen => screen.WorkingArea).ToList(), _owner!.RenderScaling);
            if (moved > 0)
                _session.Log.Info($"Moved {moved} floating panel(s) back onto a screen.");
        }
        _session.Log.Info($"Restored the window layout from {StudioLayoutStore.File}.");
        // The reachability fix is part of the layout now, so a stale spot is not written back on the next save. The save
        // waits for the pass that applies a restored maximized window or float, so the file records the state it is in.
        Dispatcher.UIThread.Post(SaveLayout, DispatcherPriority.Loaded);
        AttachLayoutAutosave();
    }

    /// <summary>Writes the live layout to the settings folder, so the next launch opens the same way.</summary>
    public void SaveLayout()
    {
        if (Factory is null)
            return;
        try
        {
            var layout = CaptureAll();
            StudioLayoutStore.Write(layout);
            _savedLayout = StudioLayoutStore.Serialize(layout);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _session.Log.Error($"The window layout could not be saved ({StudioLayoutStore.File}): {ex.Message}");
        }
    }

    /// <summary>Applies the saved main window state: its normal bounds first, then maximized if that is how it was left,
    /// so un-maximizing lands where the user left it. Bounds no screen can reach are slid onto one.</summary>
    private void RestoreWindow(WindowPlacement window)
    {
        if (_owner is not { } owner)
            return;
        var screens = owner.Screens.All.Count > 0
            ? owner.Screens.All.Select(screen => screen.WorkingArea).ToList()
            : [];
        var fit = StudioLayoutStore.Fit(screens, window.X, window.Y, window.Width, window.Height, owner.RenderScaling);
        if (fit.Width >= 1 && fit.Height >= 1)
        {
            owner.WindowState = WindowState.Normal;
            owner.Position = new PixelPoint((int)fit.X, (int)fit.Y);
            owner.Width = fit.Width;
            owner.Height = fit.Height;
            _normalBounds = (fit.X, fit.Y, fit.Width, fit.Height);
        }
        if (window.State == "Maximized")
        {
            // Maximized on the pass after the bounds have been laid out: the platform records the restore-down size
            // when it maximizes, so doing both in one tick would record the old size.
            Dispatcher.UIThread.Post(() =>
            {
                if (_owner is not { } target)
                    return;
                _maximized = true;
                target.WindowState = WindowState.Maximized;
            }, DispatcherPriority.Loaded);
            _session.Log.Info("Restored the main window maximized.");
        }
    }

    /// <summary>The window's own normal bounds, kept current while it is not maximized.</summary>
    private (double X, double Y, double Width, double Height)? _normalBounds;

    private bool _maximized;

    /// <summary>
    /// Restoring a maximized window can hand back the bounds the platform remembered rather than the ones in the
    /// layout, so coming back down is pinned to the tracked normal bounds: un-maximizing always lands where the user
    /// left the window before it was maximized.
    /// </summary>
    private void OnWindowStateChanged()
    {
        if (_owner is not { } owner)
            return;
        if (owner.WindowState == WindowState.Maximized)
        {
            _maximized = true;
            return;
        }
        if (owner.WindowState == WindowState.Minimized)
            // Nothing to settle: the window is not visible. Its pre-minimize state stays in _maximized for the save and
            // for coming back up.
            return;
        if (owner.WindowState != WindowState.Normal)
            return;
        var wasMaximized = _maximized;
        _maximized = false;
        if (!wasMaximized || _normalBounds is not { } normal)
        {
            NoteWindowBounds();
            return;
        }
        // The platform finishes its own restore-down sizing after the state change and can put back a size it remembered
        // from before the layout was applied, so the saved bounds are put back as soon as that size arrives.
        _pendingNormal = normal;
        ApplyPendingNormal();
    }

    /// <summary>Set while a restore-down is still landing; the window's size changes are answered with the saved bounds.</summary>
    private (double X, double Y, double Width, double Height)? _pendingNormal;

    private void ApplyPendingNormal()
    {
        if (_pendingNormal is not { } normal || _owner is not { } owner || owner.WindowState != WindowState.Normal)
            return;
        if (Math.Abs(owner.Width - normal.Width) < 1 && Math.Abs(owner.Height - normal.Height) < 1
            && Math.Abs(owner.Position.X - normal.X) < 1 && Math.Abs(owner.Position.Y - normal.Y) < 1)
        {
            _pendingNormal = null;
            return;
        }
        owner.Width = normal.Width;
        owner.Height = normal.Height;
        owner.Position = new PixelPoint((int)normal.X, (int)normal.Y);
    }

    private void NoteWindowBounds()
    {
        if (_owner is not { } owner || owner.WindowState != WindowState.Normal)
            return;
        if (owner.Width <= 0 || owner.Height <= 0 || double.IsNaN(owner.Width) || double.IsNaN(owner.Height))
            return;
        _normalBounds = (owner.Position.X, owner.Position.Y, owner.Width, owner.Height);
    }

    /// <summary>The live layout plus the main window state, as both the close path and the autosave write it.</summary>
    private StudioLayout CaptureAll()
    {
        var layout = StudioLayoutStore.Capture(Layout);
        if (_owner is { } owner)
        {
            var normal = _normalBounds ?? (owner.Position.X, owner.Position.Y, owner.Width, owner.Height);
            // Minimized is saved as minimized, with the state and bounds to come back to: a restart hands back a usable
            // window rather than one nobody can see.
            var minimized = owner.WindowState == WindowState.Minimized;
            var maximized = owner.WindowState == WindowState.Maximized || (minimized && _maximized);
            layout.Window = new WindowPlacement
            {
                State = maximized ? "Maximized" : "Normal",
                Minimized = minimized,
                X = normal.X,
                Y = normal.Y,
                Width = normal.Width,
                Height = normal.Height
            };
        }
        return layout;
    }

    private bool _layoutRestored;
    private bool _switchingLayout;
    private IDockable? _focused;
    private IDockable? _lastAction;
    private DispatcherTimer? _layoutTimer;
    private string? _savedLayout;

    /// <summary>
    /// Persists the arrangement while the app runs, not only on close, so a hard kill costs at most the gesture in
    /// flight. Dock reports tabs, floats, docks and window moves; a one second poll catches the sizes a splitter drag
    /// changes, which no factory event announces. Nothing is written until the saved layout has been restored, or a
    /// slow start would save the factory default over the file it was about to read.
    /// </summary>
    private void AttachLayoutAutosave()
    {
        if (_layoutTimer is not null || Factory is not { } factory)
            return;
        factory.ActiveDockableChanged += (_, _) => SaveLayoutIfChanged();
        factory.DockableDocked += (_, _) => SaveLayoutIfChanged();
        factory.DockableUndocked += (_, _) => SaveLayoutIfChanged();
        factory.DockableMoved += (_, _) => SaveLayoutIfChanged();
        factory.WindowAdded += (_, _) => SaveLayoutIfChanged();
        factory.WindowRemoved += (_, _) => SaveLayoutIfChanged();
        factory.WindowMoveDragEnd += (_, _) => SaveLayoutIfChanged();
        factory.DockableHidden += (_, _) => SaveLayoutIfChanged();
        factory.DockableRestored += (_, _) => SaveLayoutIfChanged();
        factory.DockableClosed += (_, _) => SaveLayoutIfChanged();
        _layoutTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _layoutTimer.Tick += (_, _) => SaveLayoutIfChanged();
        _layoutTimer.Start();
    }

    /// <summary>Stops the background saves, for a check that shares the layout file between its own payloads.</summary>
    public void StopLayoutAutosave()
    {
        _layoutTimer?.Stop();
        _layoutTimer = null;
    }

    private void SaveLayoutIfChanged()
    {
        if (Factory is null || !_layoutRestored || _switchingLayout)
            return;
        var layout = CaptureAll();
        var json = StudioLayoutStore.Serialize(layout);
        if (json == _savedLayout)
            return;
        try
        {
            StudioLayoutStore.Write(layout);
            _savedLayout = json;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _session.Log.Error($"The window layout could not be saved ({StudioLayoutStore.File}): {ex.Message}");
        }
    }

    private void ResetLayout()
    {
        if (Factory is not { } factory)
            return;
        StudioLayoutStore.ApplyDefault(Layout, factory);
        SaveLayout();
        _session.Log.Info("Reset the window layout to the factory default and saved it.");
    }

    private void ReopenPanel(string? id)
    {
        if (string.IsNullOrEmpty(id))
            return;
        if (!StudioLayoutStore.Reopen(Layout, _factory, id))
        {
            _session.Log.Warn($"The {id} panel could not be reopened.");
            return;
        }
        // A reopened panel is the one in front, so the keyboard commands act on it without a click first.
        _focused = Flatten(Layout).FirstOrDefault(item => item is not IDock && item.Id == id) as IDockable;
        _lastAction = _focused;
        SaveLayoutIfChanged();
        _session.Log.Info($"Reopened the {id} panel.");
    }
}
