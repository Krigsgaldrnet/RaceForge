using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Dock.Model.Controls;
using Dock.Model.Core;
using RaceForge.Studio.Services;

namespace RaceForge.Studio.Docking;

/// <summary>Where one panel sits in a saved layout.</summary>
public sealed class PanelPlacement
{
    public string Id { get; set; } = "";
    /// <summary>The dock a docked panel belongs to, and the pane a floating panel goes back to.</summary>
    public string Dock { get; set; } = "";
    public int Index { get; set; }
    public bool Floating { get; set; }
    /// <summary>"Normal" or "Maximized" for a floating panel's own window; null in a file from before it was saved.</summary>
    public string? State { get; set; }
    /// <summary>True when the layout had this panel closed: it is kept restorable, not placed.</summary>
    public bool Closed { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
}

/// <summary>A dock's share of the window, and the tab that was in front of it.</summary>
public sealed class DockSize
{
    public string Id { get; set; } = "";
    public double Proportion { get; set; }
    public string? Active { get; set; }
}

/// <summary>The main window's state and its normal (restore-down) bounds.</summary>
public sealed class WindowPlacement
{
    /// <summary>The state to come back as: "Normal" or "Maximized", which is also the state before minimizing.</summary>
    public string State { get; set; } = "Normal";
    /// <summary>True when the window was minimized. Restore opens it usable at the bounds and state below.</summary>
    public bool Minimized { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
}

/// <summary>The layout as it is written to the settings folder.</summary>
public sealed class StudioLayout
{
    public int Version { get; set; } = StudioLayoutStore.Version;
    public List<DockSize> Docks { get; set; } = [];
    public List<PanelPlacement> Panels { get; set; } = [];
    /// <summary>Null in a file written before the window state was remembered.</summary>
    public WindowPlacement? Window { get; set; }
}

/// <summary>A window box that sits fully inside a screen's working area.</summary>
public readonly record struct ScreenFit(double X, double Y, double Width, double Height);

/// <summary>The layout a build starts with, shared by the factory, the reset and the layout check.</summary>
public static class StudioDockDefaults
{
    public const double LeftProportion = 0.21;
    public const double DocumentsProportion = 0.53;
    public const double RightProportion = 0.26;
    public const double BottomProportion = 0.15;

    public static readonly IReadOnlyList<string> DockIds = ["Left", "Documents", "Right", "Bottom"];

    /// <summary>Every panel in the factory default, in the order its dock shows them.</summary>
    public static readonly IReadOnlyList<(string Panel, string Dock)> Placements =
    [
        ("AssetBrowser", "Left"), ("RaceLibrary", "Left"), ("ProjectExplorer", "Left"),
        ("Viewport", "Documents"),
        ("Inspector", "Right"), ("Properties", "Right"),
        ("Console", "Bottom"), ("Logs", "Bottom")
    ];

    public static double Proportion(string dock) => dock switch
    {
        "Left" => LeftProportion,
        "Documents" => DocumentsProportion,
        "Right" => RightProportion,
        "Bottom" => BottomProportion,
        _ => double.NaN
    };

    /// <summary>The panels the View menu lists, in menu order, with the label it shows for each.</summary>
    public static readonly IReadOnlyList<(string Panel, string Title)> MenuPanels =
    [
        ("AssetBrowser", "Models"), ("RaceLibrary", "My Custom Races"), ("ProjectExplorer", "Project Explorer"),
        ("Viewport", "Viewport"), ("Inspector", "Inspector"), ("Properties", "Properties"),
        ("Console", "Console"), ("Logs", "Logs")
    ];

    public static string Active(string dock) => dock switch
    {
        "Left" => "AssetBrowser",
        "Documents" => "Viewport",
        "Right" => "Inspector",
        "Bottom" => "Console",
        _ => ""
    };
}

/// <summary>
/// Writes the dock layout to the settings folder and puts it back on the next launch. A missing, unreadable, corrupt
/// or unknown-version file falls back to the factory default, and a saved panel this build no longer ships is ignored
/// rather than placed, so a stale file can never leave the window half built.
/// </summary>
public static class StudioLayoutStore
{
    public const int Version = 1;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string File => AppPaths.LayoutFile;

    /// <summary>The saved layout, or null when there is none, or it cannot be trusted.</summary>
    public static StudioLayout? Read(string? path = null)
    {
        var file = path ?? File;
        try
        {
            if (!System.IO.File.Exists(file))
                return null;
            var layout = JsonSerializer.Deserialize<StudioLayout>(System.IO.File.ReadAllText(file), Json);
            if (layout is not { Version: Version } || layout.Docks is null || layout.Panels is null)
                return null;
            return layout;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    public static string Serialize(StudioLayout layout) => JsonSerializer.Serialize(layout, Json);

    /// <summary>
    /// Keeps a restored float where a person can reach it. A window whose spot is still on a current screen keeps that
    /// spot exactly; one saved on a monitor that is no longer connected (or entirely past every screen edge) is moved
    /// onto the nearest screen and shrunk to fit, so a stale layout can never open an unreachable window. Returns how
    /// many windows had to be moved.
    /// </summary>
    public static int KeepReachable(IRootDock root, IReadOnlyList<PixelRect> screens, double scale)
    {
        if (screens.Count == 0)
            return 0;
        if (scale <= 0 || double.IsNaN(scale))
            scale = 1;
        var margin = (int)Math.Round(16 * scale);
        var moved = 0;
        foreach (var window in root.Windows ?? [])
        {
            var x = double.IsNaN(window.X) ? margin : window.X;
            var y = double.IsNaN(window.Y) ? margin : window.Y;
            var width = window.Width > 0 ? window.Width : 520;
            var height = window.Height > 0 ? window.Height : 640;
            var widthPixels = (int)Math.Round(width * scale);
            var heightPixels = (int)Math.Round(height * scale);
            // A float that already fits entirely on a screen is left exactly as it was saved.
            if (screens.Any(area => x >= area.X && y >= area.Y
                && x + widthPixels <= area.Right && y + heightPixels <= area.Bottom))
            {
                continue;
            }

            // Otherwise it is slid into the nearest screen that can hold it whole, keeping its size; a size that cannot
            // fit on any screen is the only case that shrinks it.
            var fit = Fit(screens, x, y, width, height, scale);
            window.Width = fit.Width;
            window.Height = fit.Height;
            window.X = fit.X;
            window.Y = fit.Y;
            if (window.Host is Window host)
            {
                host.Width = fit.Width;
                host.Height = fit.Height;
                host.Position = new PixelPoint((int)fit.X, (int)fit.Y);
            }
            moved++;
        }
        return moved;
    }

    /// <summary>
    /// Slides a box into the nearest screen that can hold it whole, keeping its size when that size fits somewhere and
    /// shrinking it only when no screen can. Used for the main window's saved bounds as well as floating ones.
    /// </summary>
    public static ScreenFit Fit(IReadOnlyList<PixelRect> screens, double x, double y, double width, double height, double scale)
    {
        if (screens.Count == 0)
            return new ScreenFit(x, y, width, height);
        if (scale <= 0 || double.IsNaN(scale))
            scale = 1;
        var margin = (int)Math.Round(16 * scale);
        var widthPixels = (int)Math.Round(width * scale);
        var heightPixels = (int)Math.Round(height * scale);
        var roomy = screens
            .Where(area => widthPixels + 2 * margin <= area.Width && heightPixels + 2 * margin <= area.Height)
            .ToList();
        var candidates = roomy.Count > 0 ? roomy : screens.ToList();
        var area = candidates.OrderBy(screen => Distance(screen, x, y, widthPixels, heightPixels)).First();
        var fittedWidth = Math.Min(widthPixels, Math.Max(1, area.Width - 2 * margin));
        var fittedHeight = Math.Min(heightPixels, Math.Max(1, area.Height - 2 * margin));
        var px = Math.Clamp((int)Math.Round(x), area.X + margin, area.Right - margin - fittedWidth);
        var py = Math.Clamp((int)Math.Round(y), area.Y + margin, area.Bottom - margin - fittedHeight);
        return new ScreenFit(px, py, fittedWidth / scale, fittedHeight / scale);
    }

    /// <summary>How far the window's box is from a screen's working area: zero when the two already overlap.</summary>
    private static double Distance(PixelRect area, double x, double y, int width, int height)
    {
        var dx = Math.Max(0, Math.Max(area.X - (x + width), x - (area.X + area.Width)));
        var dy = Math.Max(0, Math.Max(area.Y - (y + height), y - (area.Y + area.Height)));
        return dx * dx + dy * dy;
    }

    /// <summary>The copy of the last layout file this build could not read, kept beside it.</summary>
    public static string BackupFile => File + ".bak";

    public static void Write(StudioLayout layout, string? path = null)
    {
        var file = path ?? File;
        PreserveUnreadableAt(file);
        var folder = Path.GetDirectoryName(file);
        if (!string.IsNullOrEmpty(folder))
            Directory.CreateDirectory(folder);
        System.IO.File.WriteAllText(file, JsonSerializer.Serialize(layout, Json));
    }

    /// <summary>The folder the layout file and the named arrangements beside it live in.</summary>
    public static string Folder => Path.GetDirectoryName(File) ?? ".";

    /// <summary>The file a named arrangement is saved in, beside the current layout.</summary>
    public static string PresetFile(string name) => Path.Combine(Folder, $"layout.{name}.json");

    /// <summary>A name that is safe as a file name and readable in the File > Layouts menu, or null when it is not.</summary>
    public static string? CleanPresetName(string? name)
    {
        var trimmed = (name ?? "").Trim();
        if (trimmed.Length is 0 or > 40)
            return null;
        if (trimmed.Any(ch => char.IsControl(ch) || ch is '.' or '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|'))
            return null;
        return trimmed;
    }

    /// <summary>The arrangements saved beside the current layout, in name order.</summary>
    public static IReadOnlyList<string> Presets()
    {
        try
        {
            if (!Directory.Exists(Folder))
                return [];
            var stem = Path.GetFileNameWithoutExtension(File) + ".";
            var suffix = Path.GetExtension(File);
            return Directory.GetFiles(Folder, stem + "*" + suffix)
                .Select(path => Path.GetFileName(path))
                .Where(name => name.StartsWith(stem, StringComparison.OrdinalIgnoreCase)
                    && name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
                    && name.Length > stem.Length + suffix.Length)
                .Select(name => name[stem.Length..^suffix.Length])
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            return [];
        }
    }

    /// <summary>Saves the arrangement under a name beside the current layout, so it can be switched back to.</summary>
    public static bool SavePreset(string name, StudioLayout layout)
    {
        if (CleanPresetName(name) is not { } clean)
            return false;
        try
        {
            Write(layout, PresetFile(clean));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>A saved arrangement, or null when the name is unusable or the file is missing or unreadable.</summary>
    public static StudioLayout? ReadPreset(string name) =>
        CleanPresetName(name) is { } clean ? Read(PresetFile(clean)) : null;

    /// <summary>
    /// Keeps the arrangement a launch could not read before it is replaced by the factory default it fell back to, so a
    /// torn or newer file is never lost. Written once: a later save must not overwrite the copy already kept.
    /// </summary>
    public static void PreserveUnreadable() => PreserveUnreadableAt(File);

    /// <summary>Keeps a named arrangement that could not be read, so the bytes are not lost to the next save.</summary>
    public static void PreserveUnreadable(string path) => PreserveUnreadableAt(path);

    /// <summary>How many dated copies of layout files this build could not read are kept.</summary>
    private const int KeptRecoveryCopies = 8;

    /// <summary>
    /// The dated copies of layout files this build could not read, newest first. Each is a sibling of the layout file
    /// named <c>layout.json.&lt;date&gt;.bak</c>, kept so a second bad session is recoverable, not just the first.
    /// </summary>
    public static IReadOnlyList<string> RecoveryCopies()
    {
        var folder = Path.GetDirectoryName(File);
        var name = Path.GetFileName(File);
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder) || string.IsNullOrEmpty(name))
            return [];
        try
        {
            return Directory.GetFiles(folder, name + ".*.bak")
                .OrderByDescending(path => path, StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            return [];
        }
    }

    private static void PreserveUnreadableAt(string file)
    {
        try
        {
            if (!System.IO.File.Exists(file))
                return;
            var text = System.IO.File.ReadAllText(file);
            if (Parses(text))
                return;
            // layout.json.bak is the first file ever lost, kept forever; the dated copies are a short history so a
            // second or third bad session can also be recovered.
            var backup = file + ".bak";
            if (!System.IO.File.Exists(backup))
                System.IO.File.Copy(file, backup);
            KeepDated(file, text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // Losing the backup must not stop the layout being saved.
        }
    }

    private static void KeepDated(string file, string text)
    {
        var folder = Path.GetDirectoryName(file);
        var name = Path.GetFileName(file);
        if (string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(name))
            return;
        Directory.CreateDirectory(folder);
        var existing = Directory.GetFiles(folder, name + ".*.bak");
        // The same bytes as a copy already kept: nothing new was lost, so no second copy of it.
        foreach (var path in existing)
            if (System.IO.File.ReadAllText(path) == text)
                return;
        var stamp = DateTime.Now.ToString("yyyy-MM-dd-HHmmss-fff", CultureInfo.InvariantCulture);
        var target = Path.Combine(folder, $"{name}.{stamp}.bak");
        for (var suffix = 2; System.IO.File.Exists(target); suffix++)
            target = Path.Combine(folder, $"{name}.{stamp}-{suffix}.bak");
        System.IO.File.WriteAllText(target, text);
        var copies = Directory.GetFiles(folder, name + ".*.bak")
            .OrderByDescending(path => path, StringComparer.Ordinal)
            .ToList();
        foreach (var old in copies.Skip(KeptRecoveryCopies))
            System.IO.File.Delete(old);
    }

    /// <summary>Whether a payload is a layout this build can open: the same rule <see cref="Read"/> applies.</summary>
    private static bool Parses(string text)
    {
        try
        {
            var layout = JsonSerializer.Deserialize<StudioLayout>(text, Json);
            return layout is { Version: Version } && layout.Docks is not null && layout.Panels is not null;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>The live layout as it would be saved: dock sizes, front tabs, and where every panel and window sits.</summary>
    public static StudioLayout Capture(IRootDock root)
    {
        var layout = new StudioLayout();
        // Panels that are floating sit in their own window's layout, not in the main one, so both have to be walked.
        var inWindows = new List<IDockable>();
        foreach (var window in root.Windows ?? [])
            if (window.Layout is IDockable windowLayout)
                inWindows.AddRange(All(windowLayout));

        foreach (var dock in All(root).OfType<IDock>())
        {
            if (dock.Id is not { Length: > 0 } id || !StudioDockDefaults.DockIds.Contains(id))
                continue;
            layout.Docks.Add(new DockSize { Id = id, Proportion = dock.Proportion, Active = dock.ActiveDockable?.Id });
        }
        foreach (var panel in All(root).Concat(inWindows).Where(item => item is not IDock && !string.IsNullOrEmpty(item.Id)).Distinct())
        {
            var panelRoot = RootOf(panel);
            var window = ReferenceEquals(panelRoot, root) ? null : panelRoot?.Window;
            if (window is not null)
            {
                var (x, y, width, height, state) = FloatingWindowState(window);
                layout.Panels.Add(new PanelPlacement
                {
                    Id = panel.Id!,
                    Dock = panel.Owner?.Id ?? "",
                    Floating = true,
                    State = state,
                    X = x,
                    Y = y,
                    Width = width,
                    Height = height
                });
            }
            else if (panel.Owner is IDock owner && owner.VisibleDockables is { } visible)
            {
                layout.Panels.Add(new PanelPlacement
                {
                    Id = panel.Id!,
                    Dock = owner.Id ?? "",
                    Index = visible.IndexOf(panel)
                });
            }
        }
        // A panel closed with HideToolsOnClose leaves the visible tree but stays in the root's hidden list, so it is
        // recorded as closed rather than lost: the next launch keeps it closed, and View > Panels brings it back.
        foreach (var hidden in (root.HiddenDockables ?? []).Where(item => item is not IDock && !string.IsNullOrEmpty(item.Id)))
        {
            layout.Panels.Add(new PanelPlacement
            {
                Id = hidden.Id!,
                Dock = StudioDockDefaults.Placements.FirstOrDefault(item => item.Panel == hidden.Id).Dock ?? "",
                Closed = true
            });
        }
        return layout;
    }

    /// <summary>Puts a saved layout back: dock sizes, docked panels, floating panels with their windows, front tabs.</summary>
    public static void Apply(IRootDock root, IFactory factory, StudioLayout layout)
    {
        ApplyDefault(root, factory);

        var docks = All(root).OfType<IDock>()
            .Where(dock => dock.Id is { Length: > 0 })
            .GroupBy(dock => dock.Id!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var panels = Panels(root);

        foreach (var place in layout.Panels.Where(item => !item.Floating && !item.Closed).OrderBy(item => item.Dock, StringComparer.Ordinal).ThenBy(item => item.Index))
        {
            if (!panels.TryGetValue(place.Id, out var panel) || !docks.TryGetValue(place.Dock, out var target) || target is not IToolDock and not IDocumentDock)
                continue;
            if (panel.Owner is IDock owner && !ReferenceEquals(owner, target))
                factory.MoveDockable(owner, target, panel, null);
        }

        // A panel the file says was closed goes back to hidden, where View > Panels can restore it.
        foreach (var place in layout.Panels.Where(item => item.Closed))
        {
            if (!panels.TryGetValue(place.Id, out var panel) || panel.Owner is not IDock owner)
                continue;
            if (owner.VisibleDockables?.Contains(panel) == true)
                factory.HideDockable(panel);
        }

        foreach (var size in layout.Docks)
        {
            if (!docks.TryGetValue(size.Id, out var dock))
                continue;
            var order = layout.Panels
                .Where(item => !item.Floating && item.Dock == size.Id && panels.ContainsKey(item.Id))
                .OrderBy(item => item.Index)
                .Select(item => item.Id)
                .ToList();
            Reorder(dock, order);
        }

        foreach (var place in layout.Panels.Where(item => item.Floating))
        {
            if (!panels.TryGetValue(place.Id, out var panel) || panel.Owner is not IDock owner)
                continue;
            if (!Usable(place))
                continue;
            factory.SplitToWindow(owner, panel, place.X, place.Y, place.Width, place.Height);
            // A panel maximized in its own window comes back maximized on the pass after its normal bounds are laid
            // out, for the same reason the main window does: the platform records the restore size when it maximizes.
            if (place.State == "Maximized" && factory.FindRoot(panel, _ => true)?.Window?.Host is Window floatHost)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (floatHost.WindowState != WindowState.Maximized)
                        floatHost.WindowState = WindowState.Maximized;
                }, DispatcherPriority.Loaded);
            }
        }

        foreach (var size in layout.Docks)
            if (docks.TryGetValue(size.Id, out var dock) && Usable(size.Proportion))
            {
                dock.Proportion = size.Proportion;
                dock.CollapsedProportion = size.Proportion;
            }

        foreach (var size in layout.Docks)
        {
            if (!docks.TryGetValue(size.Id, out var dock) || size.Active is not { Length: > 0 } active)
                continue;
            if (dock.VisibleDockables?.FirstOrDefault(item => item.Id == active) is { } front)
                dock.ActiveDockable = front;
        }
    }

    /// <summary>Puts every panel back in the pane the build starts with, at the default size, and closes the floats.</summary>
    public static void ApplyDefault(IRootDock root, IFactory factory)
    {
        // Reset layout is the way back to a whole window, so every closed panel comes out of hiding first.
        foreach (var hidden in (root.HiddenDockables ?? []).ToList())
            if (hidden is not IDock && !string.IsNullOrEmpty(hidden.Id))
                factory.RestoreDockable(hidden);

        foreach (var window in (root.Windows ?? []).ToList())
        {
            if (window.Layout is IDock windowRoot)
            {
                foreach (var panel in All(windowRoot).Where(item => item is not IDock && !string.IsNullOrEmpty(item.Id)).ToList())
                {
                    if (panel.Owner is not IDock owner)
                        continue;
                    var home = StudioDockDefaults.Placements.FirstOrDefault(item => item.Panel == panel.Id).Dock;
                    if (home is not null && FindDock(root, home) is { } target)
                        factory.MoveDockable(owner, target, panel, null);
                }
            }
            factory.RemoveWindow(window);
        }

        var docks = All(root).OfType<IDock>()
            .Where(dock => dock.Id is { Length: > 0 })
            .GroupBy(dock => dock.Id!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var panels = Panels(root);

        foreach (var (panelId, dockId) in StudioDockDefaults.Placements)
        {
            if (!panels.TryGetValue(panelId, out var panel) || !docks.TryGetValue(dockId, out var target))
                continue;
            if (panel.Owner is IDock owner && !ReferenceEquals(owner, target))
                factory.MoveDockable(owner, target, panel, null);
        }

        foreach (var dockId in StudioDockDefaults.DockIds)
        {
            if (!docks.TryGetValue(dockId, out var dock))
                continue;
            Reorder(dock, StudioDockDefaults.Placements.Where(item => item.Dock == dockId).Select(item => item.Panel).ToList());
            var proportion = StudioDockDefaults.Proportion(dockId);
            if (Usable(proportion))
            {
                dock.Proportion = proportion;
                dock.CollapsedProportion = proportion;
            }
            if (dock.VisibleDockables?.FirstOrDefault(item => item.Id == StudioDockDefaults.Active(dockId)) is { } front)
                dock.ActiveDockable = front;
        }
    }

    /// <summary>Whether a panel is on screen right now: floating, docked, or hidden with a saved layout.</summary>
    public static bool IsOpen(IRootDock root, string id)
    {
        if (string.IsNullOrEmpty(id))
            return false;
        if ((root.HiddenDockables ?? []).Any(item => item.Id == id))
            return false;
        foreach (var window in root.Windows ?? [])
            if (window.Layout is IDockable windowLayout && All(windowLayout).Any(item => item.Id == id))
                return true;
        return All(root).Any(item => item.Id == id);
    }

    /// <summary>
    /// Brings a closed panel back through the docking library's own restore API and puts it in front of the pane it
    /// belongs to, or just brings it to the front when it is already open. Returns whether the panel is visible after.
    /// </summary>
    public static bool Reopen(IRootDock root, IFactory factory, string id)
    {
        if (string.IsNullOrEmpty(id))
            return false;
        var hidden = (root.HiddenDockables ?? []).FirstOrDefault(item => item.Id == id);
        if (hidden is not null)
            factory.RestoreDockable(hidden);
        var panel = (hidden ?? All(root).FirstOrDefault(item => item is not IDock && item.Id == id)) as IDockable;
        if (panel is null || panel is IDock)
            return false;
        var home = StudioDockDefaults.Placements.FirstOrDefault(item => item.Panel == id).Dock;
        var target = home is null ? null : FindDock(root, home);
        if (target is not null && !(target.VisibleDockables?.Contains(panel) ?? false))
        {
            if (panel.Owner is IDock owner && owner.VisibleDockables?.Contains(panel) == true)
                factory.MoveDockable(owner, target, panel, null);
            else
                factory.AddDockable(target, panel);
        }
        if (target is not null && target.VisibleDockables?.Contains(panel) == true)
            target.ActiveDockable = panel;
        return panel.Owner is IDock { VisibleDockables: { } visible } && visible.Contains(panel);
    }

    /// <summary>Brings a panel that is already open to the front of its pane, without moving it. Returns whether it is open.</summary>
    public static bool Focus(IRootDock root, string id)
    {
        var panel = All(root).FirstOrDefault(item => item is not IDock && item.Id == id);
        if (panel?.Owner is not IDock owner)
            return false;
        owner.ActiveDockable = panel;
        return true;
    }

    /// <summary>
    /// Gives the two panes a splitter separates an equal share of the space they already take, for a double-click on the
    /// splitter: the way back from a lopsided drag without reaching for Reset layout. Returns whether anything moved.
    /// </summary>
    public static bool EvenSplit(IDockable splitter)
    {
        if (splitter.Owner is not IDock owner || owner.VisibleDockables is not { } items)
            return false;
        var index = items.IndexOf(splitter);
        if (index < 0)
            return false;
        var before = items.Take(index).LastOrDefault(item => item is IDock);
        var after = items.Skip(index + 1).FirstOrDefault(item => item is IDock);
        if (before is not IDock first || after is not IDock second)
            return false;
        var total = first.Proportion + second.Proportion;
        if (!double.IsFinite(total) || total <= 0)
            return false;
        first.Proportion = total / 2;
        second.Proportion = total / 2;
        return true;
    }

    private static void Reorder(IDock dock, IReadOnlyList<string> order)
    {
        if (dock.VisibleDockables is not { } items || items.Count < 2)
            return;
        var ranked = items
            .OrderBy(item =>
            {
                for (var index = 0; index < order.Count; index++)
                    if (order[index] == item.Id)
                        return index;
                return int.MaxValue;
            })
            .ToList();
        if (ranked.SequenceEqual(items))
            return;
        var front = dock.ActiveDockable;
        items.Clear();
        foreach (var item in ranked)
            items.Add(item);
        if (front is not null)
            dock.ActiveDockable = front;
    }

    private static Dictionary<string, IDockable> Panels(IRootDock root) => All(root)
        .Where(item => item is not IDock && !string.IsNullOrEmpty(item.Id))
        .GroupBy(item => item.Id!, StringComparer.Ordinal)
        .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

    private static IDock? FindDock(IRootDock root, string id) =>
        All(root).OfType<IDock>().FirstOrDefault(dock => dock.Id == id);

    /// <summary>Starts following a floating window, so its normal bounds are known if it is later maximized.</summary>
    public static void TrackFloat(IDockWindow? window)
    {
        if (window?.Host is Window host)
            FloatBounds.Watch(host);
    }

    /// <summary>
    /// A floating window's saved box and state. A maximized window reports the maximized size, so the bounds it comes
    /// back down to are tracked while it is normal, exactly as the main window's are.
    /// </summary>
    private static (double X, double Y, double Width, double Height, string State) FloatingWindowState(IDockWindow window)
    {
        if (window.Host is not Window host)
            return (window.X, window.Y, window.Width, window.Height, "Normal");
        FloatBounds.Watch(host);
        if (host.WindowState == WindowState.Maximized && FloatBounds.TryGet(host, out var normal))
            return (normal.X, normal.Y, normal.Width, normal.Height, "Maximized");
        return (window.X, window.Y, window.Width, window.Height,
            host.WindowState == WindowState.Maximized ? "Maximized" : "Normal");
    }

    /// <summary>The bounds each floating host had while it was normal, kept per window and dropped with it.</summary>
    private static class FloatBounds
    {
        private sealed class Tracked
        {
            public double X, Y, Width, Height;
            public bool Maximized;
            public bool Pending;
            public int Agreements;
        }

        private static readonly ConditionalWeakTable<Window, Tracked> Watched = new();

        public static void Watch(Window window)
        {
            if (Watched.TryGetValue(window, out _))
                return;
            var tracked = new Tracked();
            Watched.Add(window, tracked);
            window.PositionChanged += (_, _) => Note(window, tracked);
            window.SizeChanged += (_, _) => Note(window, tracked);
            window.PropertyChanged += (_, args) =>
            {
                if (args.Property.Name == nameof(Window.WindowState))
                    StateChanged(window, tracked);
            };
            Note(window, tracked);
        }

        public static bool TryGet(Window window, out (double X, double Y, double Width, double Height) bounds)
        {
            bounds = default;
            if (!Watched.TryGetValue(window, out var tracked) || tracked.Width <= 0 || tracked.Height <= 0)
                return false;
            bounds = (tracked.X, tracked.Y, tracked.Width, tracked.Height);
            return true;
        }

        private static void Note(Window window, Tracked tracked)
        {
            if (window.WindowState != WindowState.Normal || window.Width <= 0 || window.Height <= 0)
                return;
            if (tracked.Pending)
            {
                Apply(window, tracked);
                return;
            }
            tracked.X = window.Position.X;
            tracked.Y = window.Position.Y;
            tracked.Width = window.Width;
            tracked.Height = window.Height;
        }

        /// <summary>
        /// A maximized window coming down is pinned to the bounds it had before it was maximized: the platform finishes
        /// its own restore-down sizing after the state change and can put back a size it remembered, so the bounds are
        /// re-applied as those size changes arrive.
        /// </summary>
        private static void StateChanged(Window window, Tracked tracked)
        {
            if (window.WindowState == WindowState.Maximized)
            {
                tracked.Maximized = true;
                return;
            }
            if (window.WindowState != WindowState.Normal || !tracked.Maximized)
                return;
            tracked.Maximized = false;
            tracked.Pending = tracked.Width > 0 && tracked.Height > 0;
            tracked.Agreements = 0;
            Apply(window, tracked);
        }

        private static void Apply(Window window, Tracked tracked)
        {
            if (!tracked.Pending || window.WindowState != WindowState.Normal)
                return;
            if (Math.Abs(window.Width - tracked.Width) < 1 && Math.Abs(window.Height - tracked.Height) < 1
                && Math.Abs(window.Position.X - tracked.X) < 1 && Math.Abs(window.Position.Y - tracked.Y) < 1)
            {
                // A couple of matching passes before giving up: the platform's own size can still be on its way.
                if (++tracked.Agreements >= 3)
                    tracked.Pending = false;
                return;
            }
            window.Width = tracked.Width;
            window.Height = tracked.Height;
            window.Position = new PixelPoint((int)tracked.X, (int)tracked.Y);
            tracked.Agreements = 0;
        }
    }

    private static bool Usable(double value) => !double.IsNaN(value) && value > 0.04 && value < 0.96;

    private static bool Usable(PanelPlacement place) =>
        double.IsFinite(place.X) && double.IsFinite(place.Y) && place.Width >= 120 && place.Height >= 80;

    /// <summary>Every dockable of a layout, the docks included, depth first.</summary>
    private static List<IDockable> All(IRootDock root) => All((IDockable)root);

    private static List<IDockable> All(IDockable root)
    {
        var all = new List<IDockable>();
        void Add(IDockable dockable)
        {
            all.Add(dockable);
            if (dockable is IDock dock && dock.VisibleDockables is { } children)
                foreach (var child in children)
                    Add(child);
        }
        if (root is IDock top && top.VisibleDockables is { } topChildren)
            foreach (var child in topChildren)
                Add(child);
        return all;
    }

    private static IRootDock? RootOf(IDockable dockable)
    {
        IDockable? current = dockable;
        while (current is not null)
        {
            if (current is IRootDock root)
                return root;
            current = current.Owner;
        }
        return null;
    }
}
