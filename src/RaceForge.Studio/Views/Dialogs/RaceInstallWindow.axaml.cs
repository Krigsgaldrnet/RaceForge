using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using RaceForge.Studio.Formats;
using RaceForge.Studio.Services;

namespace RaceForge.Studio.Views.Dialogs;

public partial class RaceInstallWindow : Window
{
    private readonly string _project;
    private bool _filling;

    public bool Accepted { get; private set; }

    public RaceInstallWindow()
    {
        InitializeComponent();
        _project = "";
    }

    public RaceInstallWindow(string projectDirectory) : this()
    {
        _project = projectDirectory;
        ZoneBox.SelectionChanged += (_, _) => ApplyZone();
        var race = ProjectRace.Open(projectDirectory);
        if (race.IsLoaded && race.Get("faction").Contains("Horde", StringComparison.OrdinalIgnoreCase))
        {
            HordeBox.IsChecked = true;
            AllianceBox.IsChecked = false;
        }
        if (race.IsLoaded && race.Get("bodyGender").Equals("female", StringComparison.OrdinalIgnoreCase))
        {
            FemaleBox.IsChecked = true;
            MaleBox.IsChecked = false;
        }
        RaceIdBox.Text = race.RaceId is int id && id >= 12 ? id.ToString(CultureInfo.InvariantCulture) : "";
        IconBox.Text = race.IsLoaded ? race.Get("raceIcon") : "";
        FillZones();
        if (race.IsLoaded && int.TryParse(race.Get("map"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var map))
        {
            MapBox.Text = race.Get("map");
            AreaBox.Text = race.Get("zone");
            XBox.Text = race.Get("position_x");
            YBox.Text = race.Get("position_y");
            ZBox.Text = race.Get("position_z");
            FacingBox.Text = race.Get("orientation");
        }
    }

    private void OnSide(object? sender, RoutedEventArgs e) => FillZones();

    private string Side => HordeBox.IsChecked == true ? "Horde" : "Alliance";

    private List<RaceStartZone> _zones = [];

    private void FillZones()
    {
        _filling = true;
        _zones = RaceStartZones.ForSide(Side).ToList();
        ZoneBox.ItemsSource = _zones.Select(zone => zone.Name).ToList();
        ZoneBox.SelectedIndex = 0;
        _filling = false;
        ApplyZone();
    }

    private void ApplyZone()
    {
        if (_filling || ZoneBox.SelectedIndex < 0 || ZoneBox.SelectedIndex >= _zones.Count)
            return;
        var zone = _zones[ZoneBox.SelectedIndex];
        if (zone.Side.Length == 0)
            return;
        MapBox.Text = zone.Map.ToString(CultureInfo.InvariantCulture);
        AreaBox.Text = zone.Zone.ToString(CultureInfo.InvariantCulture);
        XBox.Text = zone.X.ToString("G17", CultureInfo.InvariantCulture);
        YBox.Text = zone.Y.ToString("G17", CultureInfo.InvariantCulture);
        ZBox.Text = zone.Z.ToString("G17", CultureInfo.InvariantCulture);
        FacingBox.Text = zone.Facing.ToString("G17", CultureInfo.InvariantCulture);
    }

    private async void OnBrowseIcon(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Character-create icon",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Images") { Patterns = ["*.png", "*.bmp", "*.blp"] }
            ]
        });
        if (files.Count > 0)
            IconBox.Text = files[0].TryGetLocalPath() ?? "";
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();

    private void OnContinue(object? sender, RoutedEventArgs e)
    {
        ErrorText.Text = "";
        if (string.IsNullOrWhiteSpace(_project) || !Directory.Exists(_project))
        {
            ErrorText.Text = "Open a project first.";
            return;
        }
        var icon = IconBox.Text?.Trim() ?? "";
        if (icon.Length == 0 || !File.Exists(icon))
        {
            ErrorText.Text = "Choose the icon that will show on the character-create screen.";
            return;
        }
        if (!TryNumber(MapBox.Text, false, out var map) || !TryNumber(AreaBox.Text, false, out var zone)
            || !TryNumber(XBox.Text, true, out var x) || !TryNumber(YBox.Text, true, out var y)
            || !TryNumber(ZBox.Text, true, out var z) || !TryNumber(FacingBox.Text, true, out var facing))
        {
            ErrorText.Text = "Starting zone needs a map id, zone id, and X Y Z facing numbers.";
            return;
        }
        var race = ProjectRace.Open(_project);
        if (!race.IsLoaded)
        {
            race = ProjectRace.Import(_project, """{"name":"","faction":""}""");
            if (!race.IsLoaded)
            {
                ErrorText.Text = race.LastError ?? "The race file could not be created.";
                return;
            }
        }
        race.SetField("faction", Side);
        race.SetMeta("bodyGender", FemaleBox.IsChecked == true ? "female" : "male");
        var idText = RaceIdBox.Text?.Trim() ?? "";
        if (idText.Length > 0)
        {
            if (!int.TryParse(idText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var raceId) || raceId < 12)
            {
                ErrorText.Text = "Race id must be 12 or higher so it does not replace a vanilla race.";
                return;
            }
            race.ChangeRaceId(raceId);
        }
        if (race.Get("name").Length == 0)
            race.SetField("name", Path.GetFileName(_project.TrimEnd('\\', '/')));
        if (!race.SetMeta("map", map) || !race.SetMeta("zone", zone) || !race.SetMeta("position_x", x)
            || !race.SetMeta("position_y", y) || !race.SetMeta("position_z", z) || !race.SetMeta("orientation", facing)
            || !race.SetMeta("raceIcon", icon))
        {
            ErrorText.Text = race.LastError ?? "The answers could not be stored.";
            return;
        }
        Accepted = true;
        Close();
    }

    private static bool TryNumber(string? text, bool floating, out string value)
    {
        value = "";
        if (string.IsNullOrWhiteSpace(text))
            return false;
        if (floating)
        {
            if (!double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                && !double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out number))
                return false;
            value = number.ToString("G17", CultureInfo.InvariantCulture);
            return true;
        }
        if (!int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer)
            && !int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out integer))
            return false;
        value = integer.ToString(CultureInfo.InvariantCulture);
        return true;
    }
}
