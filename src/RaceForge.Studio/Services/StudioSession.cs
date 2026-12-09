namespace RaceForge.Studio.Services;

public sealed class StudioSession
{
    public StudioSession()
    {
        Log = new LogService();
        Settings = new SettingsService(Log);
        Database = new DatabaseService(Log);
        Projects = new ProjectService(Log, Database);
        LocalAssets = new LocalAssetLibrary(Log, Database);
        Cdn = new CdnService(Log, Database);
        CdnModels = new CdnModelCatalog(Cdn);
        Casc = new CascLocalService();
        Selection = new SelectionService();
    }

    public LogService Log { get; }
    public SettingsService Settings { get; }
    public DatabaseService Database { get; }
    public ProjectService Projects { get; }
    public LocalAssetLibrary LocalAssets { get; }
    public CdnService Cdn { get; }
    public CdnModelCatalog CdnModels { get; }
    public CascLocalService Casc { get; }
    public SelectionService Selection { get; }
    /// <summary>Every named .m2 in the open WoW client, once the Models list or the Armor tab has read it.</summary>
    public IReadOnlyList<Models.CascFileEntry> CascModels { get; set; } = [];
    /// <summary>The model on screen in the 3D view, or null.</summary>
    public string? CurrentModelPath { get; set; }

    /// <summary>Parts and textures taken from a model (Swap parts), kept while other models are opened.</summary>
    public Formats.TakenParts? TakenParts { get; set; }

    /// <summary>The 3D view, for the MCP tools.</summary>
    public ViewModels.ViewportViewModel? Viewport { get; set; }
    public Func<string, string, Task>? Notify { get; set; }

    /// <summary>Asks a yes/no question in a dialog (title, message, yes text, no text). Null when no window is up.</summary>
    public Func<string, string, string, string, Task<bool>>? Confirm { get; set; }
    /// <summary>Alliance/Horde, start zone, and character-create icon before a 3.3.5 export.</summary>
    public Func<string, Task<bool>>? AskRaceInstall { get; set; }
    public Func<Data.CustomRaceRecord?, Task>? CreateProject { get; set; }
    public event Action? RaceFileChanged;
    public event Action<string>? OpenMpqRequested;
    public event Action? ReloadModelRequested;
    /// <summary>Help menu: true opens the keybinds page, false the feature guide.</summary>
    public event Action<bool>? HelpRequested;

    public void NotifyRaceFileChanged() => RaceFileChanged?.Invoke();

    public void RequestOpenMpq(string path) => OpenMpqRequested?.Invoke(path);

    public void RequestReloadModel() => ReloadModelRequested?.Invoke();

    public void RequestHelp(bool keybinds) => HelpRequested?.Invoke(keybinds);

    public void Start()
    {
        Directory.CreateDirectory(AppPaths.Root);
        Log.Info("RaceForge Studio starting.");
        Settings.Load();
        Settings.TakeInstallerChoice();
        Database.Initialize();
        Log.Info($"Log file: {AppPaths.LogFile}");
    }
}
