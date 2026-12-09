using System.Text.Json;
using RaceForge.Studio.Models;

namespace RaceForge.Studio.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly LogService _log;

    public SettingsService(LogService log)
    {
        _log = log;
    }

    public AppSettings Current { get; private set; } = new();

    /// <summary>The settings file exists but could not be read; it is left alone, not overwritten.</summary>
    private bool _loadFailed;

    public void Load()
    {
        Directory.CreateDirectory(AppPaths.Root);
        if (!File.Exists(AppPaths.SettingsFile))
        {
            Current = new AppSettings();
            _log.Info($"No settings file yet. A new one will be written at {AppPaths.SettingsFile} when you save settings.");
            return;
        }

        try
        {
            var json = File.ReadAllText(AppPaths.SettingsFile);
            Current = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            _log.Info($"Loaded settings from {AppPaths.SettingsFile}.");
        }
        catch (Exception ex)
        {
            Current = new AppSettings();
            _loadFailed = true;
            _log.Error($"Settings file could not be read ({AppPaths.SettingsFile}): {ex.Message}. In-memory settings were reset. The file was not overwritten.");
            return;
        }
    }

    /// <summary>
    /// The WoW folder picked in the installer (installer\RaceForge.iss writes it), taken into the settings once and
    /// the hand-off file deleted. A folder picked there is the user's latest choice, so it replaces the saved one.
    /// </summary>
    public void TakeInstallerChoice()
    {
        TakeInstallerLanguage();
        var file = Path.Combine(AppPaths.Root, "installer-wow-folder.txt");
        if (!File.Exists(file) || _loadFailed)
            return;
        try
        {
            var folder = File.ReadAllText(file).Trim();
            if (folder.Length > 0 && Directory.Exists(folder))
            {
                Current.WowClientPath = folder;
                Save(Current);
                _log.Info($"WoW folder from the installer: {folder}.");
            }
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Error($"The WoW folder chosen in the installer could not be read ({file}): {ex.Message}");
        }
    }

    /// <summary>The language picked in the installer (installer-language.txt holds its code), taken once like the WoW folder.</summary>
    private void TakeInstallerLanguage()
    {
        var file = Path.Combine(AppPaths.Root, "installer-language.txt");
        if (!File.Exists(file) || _loadFailed)
            return;
        try
        {
            var code = File.ReadAllText(file).Trim();
            if (Translations.Languages.Any(language => language.Code == code))
            {
                Current.Language = code;
                Save(Current);
                _log.Info($"Language from the installer: {code}.");
            }
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Error($"The language chosen in the installer could not be read ({file}): {ex.Message}");
        }
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(AppPaths.Root);
        Current = settings;
        var json = JsonSerializer.Serialize(settings, Json);
        File.WriteAllText(AppPaths.SettingsFile, json);
        _log.Info($"Saved settings to {AppPaths.SettingsFile}.");
    }

    public IReadOnlyList<string> DescribePaths()
    {
        var lines = new List<string>
        {
            DescribeFolder("WoW model source", Current.WowClientPath, ClientMarkers),
            DescribeFolder("WoW export client", Current.WowExportClientPath, ClientMarkers),
            DescribeFolder("WoW export server", Current.WowServerPath, ServerMarkers),
            DescribeFolder("Projects directory", Current.ProjectsDirectory, []),
            DescribeFolder("Asset library folder", Current.AssetDirectory, [])
        };
        return lines;
    }

    private static readonly string[] ClientMarkers =
    [
        "Wow.exe", "Ascension.exe", "CoACustomRace.exe", "CoA64.exe"
    ];

    private static readonly string[] ServerMarkers =
    [
        "worldserver.exe", "authserver.exe"
    ];

    private static string DescribeFolder(string label, string? path, IReadOnlyList<string> markers)
    {
        if (string.IsNullOrWhiteSpace(path))
            return $"{label}: not set.";
        if (!Directory.Exists(path))
            return $"{label}: folder not found ({path}).";
        if (markers.Count == 0)
            return $"{label}: folder exists ({path}).";
        var found = markers.Where(name => File.Exists(Path.Combine(path, name))).ToArray();
        if (found.Length == 0)
            return $"{label}: folder exists ({path}). None of these files are in that folder: {string.Join(", ", markers)}. This is only a file check, not proof of a working install.";
        return $"{label}: folder exists ({path}). Found {string.Join(", ", found)}. This is only a file check, not proof of a working install.";
    }
}
