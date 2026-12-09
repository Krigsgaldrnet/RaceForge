using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Controls;
using Dock.Model.Core;
using RaceForge.Studio.Data;
using RaceForge.Studio.Formats;
using RaceForge.Studio.Docking;
using RaceForge.Studio.Models;
using RaceForge.Studio.Services;
using RaceForge.Studio.Views.Dialogs;

namespace RaceForge.Studio.ViewModels;

public sealed partial class MainWindowViewModel : Dock.Model.Mvvm.Core.DockableBase
{
    public const string ExportClientReason = "Export client package writes race.sql and one ChrRaces.dbc row only when race.json already has every required column. A missing column fails the export and writes no DBC. It does not write an MPQ or Lua.";

    private readonly StudioSession _session;
    private Window? _owner;
    private string _status = "Ready";
    private bool _updateAvailable;

    public MainWindowViewModel(StudioSession session)
    {
        _session = session;
        _factory = new StudioDockFactory(session);
        Factory = _factory;
        Layout = _factory.Build();
        InitLayoutCommands();
        NewProjectCommand = new AsyncRelayCommand(NewProjectAsync);
        OpenProjectCommand = new AsyncRelayCommand(OpenProjectAsync);
        SaveCommand = new RelayCommand(Save);
        SettingsCommand = new AsyncRelayCommand(SettingsAsync);
        IndexCommand = new RelayCommand(Index);
        CheckPathsCommand = new AsyncRelayCommand(CheckPathsAsync);
        ExitCommand = new RelayCommand(Exit);
        CheckUpdatesCommand = new AsyncRelayCommand(CheckUpdatesAsync);
        AboutCommand = new AsyncRelayCommand(AboutAsync);
        OpenProjectFolderCommand = new RelayCommand(OpenProjectFolder);
        ImportModelCommand = new AsyncRelayCommand(ImportModelAsync);
        ImportTextureCommand = new AsyncRelayCommand(ImportTextureAsync);
        ExportProjectCommand = new AsyncRelayCommand(ExportProjectAsync);
        ExportClientCommand = new AsyncRelayCommand(ExportClientAsync);
        ExportServerCommand = new AsyncRelayCommand(ExportServerAsync);
        PlayableRaceCommand = new AsyncRelayCommand(PlayableRaceAsync);
        BuyCoffeeCommand = new RelayCommand(BuyCoffee);
        JoinDiscordCommand = new RelayCommand(() => OpenPage("https://discord.gg/CkV2EYxfMj", "the RaceForge Discord"));
        HelpGuideCommand = new RelayCommand(() => session.RequestHelp(false));
        HelpKeysCommand = new RelayCommand(() => session.RequestHelp(true));
        session.Notify = (title, message) => NoticeAsync(title, message);
        session.Confirm = async (title, message, yes, no) =>
        {
            if (_owner is null)
                return false;
            var ask = new ConfirmWindow(title, message, yes, no);
            await ask.ShowDialog(_owner);
            return ask.Accepted;
        };
        session.AskRaceInstall = async project =>
        {
            if (_owner is null || string.IsNullOrWhiteSpace(project))
                return false;
            var ask = new RaceInstallWindow(project);
            await ask.ShowDialog(_owner);
            return ask.Accepted;
        };
        // Install tests (the MCP test script) answer the dialogs themselves, but only in a test data folder.
        if (Environment.GetEnvironmentVariable("RACEFORGE_TEST_YES") == "1" && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RACEFORGE_APPDATA")))
        {
            session.Notify = (title, message) =>
            {
                session.Log.Info($"[test] {title}: {message}");
                return Task.CompletedTask;
            };
            session.Confirm = (_, _, _, _) => Task.FromResult(true);
            session.AskRaceInstall = _ => Task.FromResult(true);
        }
        session.CreateProject = CreateProjectAsync;
        session.Projects.Changed += UpdateStatus;
        UpdateStatus();
    }

    public IRootDock Layout { get; }
    public IAsyncRelayCommand NewProjectCommand { get; }
    public IAsyncRelayCommand OpenProjectCommand { get; }
    public IRelayCommand SaveCommand { get; }
    public IAsyncRelayCommand SettingsCommand { get; }
    public IRelayCommand IndexCommand { get; }
    public IAsyncRelayCommand CheckPathsCommand { get; }
    public IRelayCommand ExitCommand { get; }
    public IAsyncRelayCommand CheckUpdatesCommand { get; }

    /// <summary>Looks for a newer version on GitHub (download/ on main) and, if you agree, installs it and restarts the app.</summary>
    private async Task CheckUpdatesAsync()
    {
        Status = "Checking GitHub for a newer version...";
        var (release, message) = await RaceForge.Studio.Services.AppUpdater.CheckAsync();
        UpdateAvailable = release is not null;
        _session.Log.Info(message);
        Status = message;
        if (release is null)
        {
            await NoticeAsync("Updates", message);
            return;
        }
        if (_owner is null)
            return;
        var size = release.Size > 0 ? $" ({release.Size / 1048576.0:0.#} MB)" : "";
        var notes = string.IsNullOrWhiteSpace(release.Notes) ? "" : "\n\nWhat's new:\n" + release.Notes.Trim();
        var ask = new ConfirmWindow("Update available",
            $"RaceForge Studio {release.Version} is available. You have {RaceForge.Studio.Services.AppUpdater.Current.ToString(3)}.\n\n"
            + $"Update now downloads {release.AssetName}{size} from GitHub, closes the app (you are asked to save first), replaces the program files and starts the new version. Your projects and settings are not touched.{notes}",
            "Update now", "Later");
        await ask.ShowDialog(_owner);
        if (!ask.Accepted)
        {
            Status = "Update skipped. Help > Check for updates asks again.";
            return;
        }
        var progress = new Progress<double>(share => Status = $"Downloading {release.AssetName}: {share:P0}");
        var error = await RaceForge.Studio.Services.AppUpdater.PrepareAsync(release, progress);
        if (error is not null)
        {
            Status = error;
            await NoticeAsync("Update", error);
            return;
        }
        Status = $"Version {release.Version} is ready. The app closes now and starts again updated.";
        _session.Log.Info(Status);
        _owner.Close(); // the update script waits for this process to end; cancelling the close applies it at the next exit
    }
    public IAsyncRelayCommand AboutCommand { get; }
    public IRelayCommand OpenProjectFolderCommand { get; }
    public IAsyncRelayCommand ImportModelCommand { get; }
    public IAsyncRelayCommand ImportTextureCommand { get; }
    public IAsyncRelayCommand ExportProjectCommand { get; }
    public IAsyncRelayCommand ExportClientCommand { get; }
    public IAsyncRelayCommand ExportServerCommand { get; }
    public IAsyncRelayCommand PlayableRaceCommand { get; }
    public IRelayCommand BuyCoffeeCommand { get; }
    public IRelayCommand JoinDiscordCommand { get; }
    public IRelayCommand HelpGuideCommand { get; }
    public IRelayCommand HelpKeysCommand { get; }

    /// <summary>The footer's name and version, read from the build so it never goes stale.</summary>
    public string VersionLabel { get; } = "RaceForge Studio " + RaceForge.Studio.Services.AppUpdater.Current.ToString(3);

    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    /// <summary>True when GitHub has a newer installer than this build. Shows the bell next to Update.</summary>
    public bool UpdateAvailable
    {
        get => _updateAvailable;
        private set => SetProperty(ref _updateAvailable, value);
    }

    public void Attach(Window owner)
    {
        _owner = owner;
        AttachLayout(owner);
        ApplyTooltips();
        _ = CheckQuietAsync();
    }

    /// <summary>Looks for a newer version without a dialog; a bell appears next to Update when one is ready.</summary>
    private async Task CheckQuietAsync()
    {
        try
        {
            var (release, message) = await RaceForge.Studio.Services.AppUpdater.CheckAsync();
            UpdateAvailable = release is not null;
            if (release is not null)
                _session.Log.Info(message);
        }
        catch (Exception ex)
        {
            _session.Log.Info("Update check: " + ex.Message);
        }
    }

    private void ApplyTooltips()
    {
        if (_owner is not null)
            ToolTip.SetServiceEnabled(_owner, _session.Settings.Current.ShowTooltips);
    }

    private async Task NewProjectAsync() => await CreateProjectAsync(null);

    private async Task PlayableRaceAsync()
    {
        if (_owner is null)
            return;
        var dialog = new PlayableRaceWizardWindow(_session);
        await dialog.ShowDialog(_owner);
    }

    private async Task CreateProjectAsync(CustomRaceRecord? race)
    {
        if (_owner is null)
            return;
        var dialog = new NewProjectWindow(
            race?.Name,
            _session.Settings.Current.ProjectsDirectory,
            race?.RaceId,
            race is null ? "" : $"Created from the custom race library ({race.PackageKey}). The original race id is {race.IdLabel}.");
        await dialog.ShowDialog(_owner);
        if (!dialog.Accepted || dialog.ProjectName is null || dialog.ParentDirectory is null)
        {
            _session.Log.Info("New project cancelled.");
            return;
        }
        var result = _session.Projects.Create(dialog.ProjectName, dialog.ParentDirectory, dialog.ChrRacesId, dialog.Notes);
        Status = result.Message;
        if (!result.Ok)
            await NoticeAsync("Project was not created", result.Message);
    }

    private async Task OpenProjectAsync()
    {
        if (_owner is null)
            return;
        var folders = await _owner.StorageProvider.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions
        {
            Title = "Open a race project folder",
            AllowMultiple = false
        });
        if (folders.Count == 0)
        {
            _session.Log.Info("Open project cancelled.");
            return;
        }
        var result = _session.Projects.Open(folders[0].Path.LocalPath);
        Status = result.Message;
        if (!result.Ok)
            await NoticeAsync("Project was not opened", result.Message);
    }

    private void Save()
    {
        var result = _session.Projects.Save();
        Status = result.Message;
        _session.Log.Info(result.Message);
    }

    /// <summary>Asks before a close that would drop unsaved project fields. True means the window may close.</summary>
    public async Task<bool> ConfirmCloseAsync()
    {
        if (!_session.Projects.IsDirty || _owner is null)
            return true;
        var dialog = new SavePromptWindow();
        await dialog.ShowDialog(_owner);
        if (dialog.Result == SavePromptWindow.Choice.Cancel)
            return false;
        if (dialog.Result == SavePromptWindow.Choice.Discard)
        {
            _session.Log.Info("Closed without saving the project fields.");
            return true;
        }
        var result = _session.Projects.Save();
        Status = result.Message;
        _session.Log.Info(result.Message);
        return result.Ok;
    }

    private void BuyCoffee() => OpenPage("https://buymeacoffee.com/ilusixne", "Buy Me a Coffee");

    private void OpenPage(string page, string label)
    {
        try
        {
            Process.Start(new ProcessStartInfo(page) { UseShellExecute = true });
            Status = $"Opened {label} in your browser.";
            _session.Log.Info("Opened " + page);
        }
        catch (Exception ex)
        {
            Status = $"{label} could not be opened. The address is {page}.";
            _session.Log.Warn(ex.Message);
        }
    }

    private void Index()
    {
        var result = _session.Projects.IndexAssets();
        Status = result.Message;
    }

    private async Task SettingsAsync()
    {
        if (_owner is null)
            return;
        var dialog = new SettingsWindow(_session.Settings.Current);
        await dialog.ShowDialog(_owner);
        if (dialog.Result is null)
        {
            _session.Log.Info("Settings cancelled.");
            return;
        }
        _session.Settings.Save(dialog.Result);
        ApplyTooltips();
        RaceForge.Studio.Services.DiscordPresence.Enable(dialog.Result.DiscordStatus, _session.Log.Info);
        Status = dialog.Result.ShowTooltips ? "Settings saved." : "Settings saved. Hover explanations are off.";
    }

    private async Task CheckPathsAsync()
    {
        var lines = _session.Settings.DescribePaths();
        foreach (var line in lines)
            _session.Log.Info(line);
        await NoticeAsync("Configured paths", string.Join(Environment.NewLine + Environment.NewLine, lines));
    }

    private void OpenProjectFolder()
    {
        var path = _session.Projects.DirectoryPath;
        if (path is null)
        {
            _session.Log.Warn("No project is open.");
            Status = "No project is open.";
            return;
        }
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        _session.Log.Info($"Opened project folder {path}.");
    }

    private async Task AboutAsync()
    {
        await NoticeAsync(
            "RaceForge Studio",
            "Import model stores an .m2, or writes an .obj or .stl into a version 264 M2, as the male body for the detail you are editing. SD is the default. HD is optional. If no project is open, one is created in the projects folder. Use as female body on the viewport stores the other body. "
            + "Import texture copies a .blp, or converts a .bmp or .png into a palettized .blp. Armor slot offset, rotation, and scale are on the viewport once a project is open. "
            + "Select a bone and type rotation or translation to pose it around the pivot stored in the file. The source .m2 is not rewritten. "
            + "Export client package writes race.sql and one 276-byte ChrRaces.dbc row only when race.json already has every required column. Export server writes race.sql only. A missing column writes no file. It does not write an MPQ or Lua.",
            showEmblem: true);
    }

    private void Exit()
    {
        if (_owner is not null)
            _owner.Close();
    }

    private async Task ImportModelAsync()
    {
        var path = await PickFile("Import a model", [new FilePickerFileType("M2, OBJ, or STL") { Patterns = ["*.m2", "*.mdx", "*.obj", "*.stl"] }]);
        if (path is null)
            return;
        var hd = false;
        if (!string.IsNullOrWhiteSpace(_session.Projects.DirectoryPath))
        {
            var race = ProjectRace.Open(_session.Projects.DirectoryPath);
            hd = race.IsLoaded && race.EditingHd;
        }
        var result = RaceBody.UseAsBody(_session, path, female: false, hd);
        Status = result.Message;
        if (!result.Ok)
            await NoticeAsync("Model was not imported", result.Message);
    }

    private async Task ImportTextureAsync()
    {
        var path = await PickFile("Import a texture", [new FilePickerFileType("BLP, BMP, or PNG") { Patterns = ["*.blp", "*.bmp", "*.png"] }]);
        if (path is null)
            return;
        var result = RaceBody.ImportTexture(_session, path, _session.Selection.Current.FullPath);
        Status = result.Message;
        if (!result.Ok)
            await NoticeAsync("Texture was not imported", result.Message);
    }

    private async Task<string?> PickFile(string title, IReadOnlyList<FilePickerFileType> types)
    {
        if (_owner is null)
            return null;
        var files = await _owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = types.ToList()
        });
        if (files.Count == 0)
        {
            _session.Log.Info(title + " cancelled.");
            return null;
        }
        return files[0].TryGetLocalPath();
    }

    private async Task ExportServerAsync()
    {
        var result = ClientPackage.BuildServer(_session.Projects.DirectoryPath);
        Status = result.Message;
        await NoticeAsync(result.IsOk ? "Server SQL was written" : "Server SQL was not written", result.Message);
    }

    private async Task ExportClientAsync()
    {
        var result = ClientPackage.Build(_session.Projects.DirectoryPath);
        Status = result.Message;
        await NoticeAsync(result.IsOk ? "SQL was written" : "Client package was not written", result.Message);
    }

    private async Task ExportProjectAsync()
    {
        var result = ProjectExport.Export(_session.Projects.DirectoryPath, _session.Settings.Current.WowClientPath);
        Status = result.Message;
        await NoticeAsync(result.IsOk ? "Export is Ok" : "Export failed", result.Message);
    }

    private async Task NoticeAsync(string title, string message, bool showEmblem = false)
    {
        _session.Log.Info($"{title}: {message}");
        if (_owner is null)
            return;
        var dialog = new NoticeWindow(title, message, showEmblem);
        await dialog.ShowDialog(_owner);
    }

    private void UpdateStatus()
    {
        var project = _session.Projects.Current;
        if (project is null || _session.Projects.DirectoryPath is null)
        {
            Status = Translations.T("No project open");
            ShowProject(Translations.T("No project open"), "", false, false);
            return;
        }
        var dirty = _session.Projects.IsDirty ? "unsaved" : "saved";
        var race = project.ChrRacesId?.ToString() ?? "unknown id";
        Status = $"{project.Name}  ·  ChrRaces {race}  ·  {dirty}  ·  {_session.Projects.DirectoryPath}";
        ShowProject(project.Name, Translations.T(_session.Projects.IsDirty ? "Unsaved changes" : "Saved"), true, _session.Projects.IsDirty);
    }

    private string _projectName = "No project open";
    private string _projectState = "";
    private bool _hasProject;
    private bool _projectDirty;

    public string ProjectName { get => _projectName; private set => SetProperty(ref _projectName, value); }
    public string ProjectState { get => _projectState; private set => SetProperty(ref _projectState, value); }
    public bool HasProject { get => _hasProject; private set => SetProperty(ref _hasProject, value); }
    public bool ProjectDirty { get => _projectDirty; private set => SetProperty(ref _projectDirty, value); }
    public bool ProjectSaved => _hasProject && !_projectDirty;

    private void ShowProject(string name, string state, bool open, bool dirty)
    {
        ProjectName = name;
        ProjectState = state;
        HasProject = open;
        ProjectDirty = dirty;
        OnPropertyChanged(nameof(ProjectSaved));
    }
}
