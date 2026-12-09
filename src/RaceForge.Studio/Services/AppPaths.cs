namespace RaceForge.Studio.Services;

public static class AppPaths
{
    public static string Root
    {
        get
        {
            var overridden = Environment.GetEnvironmentVariable("RACEFORGE_APPDATA");
            if (!string.IsNullOrWhiteSpace(overridden))
                return overridden;
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RaceForgeStudio");
        }
    }

    public static string SettingsFile => Path.Combine(Root, "settings.json");
    public static string DatabaseFile => Path.Combine(Root, "raceforge.db");
    public static string LogDirectory => Path.Combine(Root, "logs");
    public static string LogFile => Path.Combine(LogDirectory, "raceforge.log");
    public static string CdnCache => Path.Combine(Root, "cdn-cache");
    public static string CascCache => Path.Combine(Root, "casc-cache");
    public static string MpqCache => Path.Combine(Root, "mpq-cache");
    public static string LayoutFile => Path.Combine(Root, "layout.json");
}
