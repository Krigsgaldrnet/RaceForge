using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using RaceForge.Studio.Data;
using RaceForge.Studio.Formats;
using RaceForge.Studio.Models;
using RaceForge.Studio.Services;

namespace RaceForge.Studio.ViewModels;

public sealed class ProjectExplorerViewModel : Tool
{
    private readonly StudioSession _session;
    private string _status = "No project is open.";
    private ExplorerNode? _selectedNode;

    public ProjectExplorerViewModel(StudioSession session)
    {
        _session = session;
        Id = "ProjectExplorer";
        Title = "Project Explorer";
        CanClose = false;
        RefreshCommand = new RelayCommand(Reload);
        RevealCommand = new RelayCommand(Reveal);
        IndexCommand = new RelayCommand(() =>
        {
            var result = _session.Projects.IndexAssets();
            _session.Log.Info(result.Message);
            Reload();
        });
        _session.Projects.Changed += Reload;
        Reload();
    }

    public ObservableCollection<ExplorerNode> Nodes { get; } = [];
    public IRelayCommand RefreshCommand { get; }
    public IRelayCommand RevealCommand { get; }
    public IRelayCommand IndexCommand { get; }

    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    public ExplorerNode? SelectedNode
    {
        get => _selectedNode;
        set
        {
            if (!SetProperty(ref _selectedNode, value) || value is null)
                return;
            var fields = new List<PropertyField>
            {
                new("Path", value.FullPath),
                new("Kind", value.IsDirectory ? "folder" : ProjectService.Classify(value.FullPath))
            };
            if (!value.IsDirectory && File.Exists(value.FullPath))
                fields.Add(new("Size", $"{new FileInfo(value.FullPath).Length} bytes"));
            _session.Selection.Select(new SelectionState
            {
                Kind = SelectionKind.Path,
                Title = value.Label,
                FullPath = value.FullPath,
                Fields = fields
            });
        }
    }

    private void Reload()
    {
        Dispatcher.UIThread.Post(() =>
        {
            Nodes.Clear();
            var directory = _session.Projects.DirectoryPath;
            if (directory is null)
            {
                Status = "No project is open. Create or open one to see its folders.";
                return;
            }
            Nodes.Add(Build(directory, Path.GetFileName(directory)));
            Status = directory;
        });
    }

    private static ExplorerNode Build(string path, string label)
    {
        var children = new List<ExplorerNode>();
        if (Directory.Exists(path))
        {
            foreach (var dir in Directory.EnumerateDirectories(path).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                children.Add(Build(dir, Path.GetFileName(dir)));
            foreach (var file in Directory.EnumerateFiles(path).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                children.Add(new ExplorerNode { Label = Path.GetFileName(file), FullPath = file, IsDirectory = false });
        }
        return new ExplorerNode
        {
            Label = label,
            FullPath = path,
            IsDirectory = true,
            Children = children
        };
    }

    private void Reveal()
    {
        var path = SelectedNode?.FullPath ?? _session.Projects.DirectoryPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            _session.Log.Warn("Nothing to show in File Explorer. Open a project first.");
            return;
        }
        var argument = File.Exists(path) ? $"/select,\"{path}\"" : $"\"{path}\"";
        Process.Start(new ProcessStartInfo("explorer.exe", argument) { UseShellExecute = true });
        _session.Log.Info($"Opened File Explorer at {path}.");
    }
}

public sealed class RaceLibraryViewModel : Tool
{
    private readonly StudioSession _session;
    private readonly List<CustomRaceRecord> _all = [];
    private string _filter = "";
    private string _detailTitle = "Select a race";
    private string _snapshotText = "";
    private bool _snapshotOpen;
    private IReadOnlyList<PropertyField> _detailFields = [];
    private CustomRaceRecord? _selected;

    public RaceLibraryViewModel(StudioSession session)
    {
        _session = session;
        Id = "RaceLibrary";
        Title = "My Custom Races";
        CanClose = false;
        ReloadCommand = new RelayCommand(Load);
        CreateFromSelectionCommand = new AsyncRelayCommand(CreateFromSelectionAsync);
        OpenInProjectCommand = new RelayCommand(OpenInProject);
        ShowSnapshotCommand = new RelayCommand(ShowSnapshot);
        ShowMaleCommand = new RelayCommand(() => _ = ShowModelAsync(female: false));
        ShowFemaleCommand = new RelayCommand(() => _ = ShowModelAsync(female: true));
        Load();
    }

    public IRelayCommand ShowMaleCommand { get; }
    public IRelayCommand ShowFemaleCommand { get; }

    private string _modelStatus = "Select a race to see its body in the 3D view.";
    private int _modelTicket;

    public string ModelStatus
    {
        get => _modelStatus;
        private set => SetProperty(ref _modelStatus, value);
    }

    /// <summary>Opens the race's body from the WoW client in the 3D view, where every tool works on it like any other model.</summary>
    private async Task ShowModelAsync(bool female)
    {
        var race = _selected;
        if (race is null)
        {
            ModelStatus = "Select a race first.";
            return;
        }
        var name = female ? race.FemaleModel : race.MaleModel;
        if (string.IsNullOrWhiteSpace(name) || name.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
        {
            ModelStatus = $"{race.Name} has no {(female ? "female" : "male")} model path stored.";
            return;
        }
        var path = ModelFiles.RetailModelPath(name);
        var ticket = ++_modelTicket;
        ModelStatus = $"Opening {path} from the WoW client.";
        var result = await Task.Run(() =>
        {
            var ready = ModelFiles.EnsureCasc(_session);
            return ready.Ok ? ModelFiles.OpenCasc(_session.Casc, path) : (false, ready.Message, (string?)null);
        });
        if (ticket != _modelTicket)
            return;
        if (result.Item3 is null)
        {
            ModelStatus = $"{path} is not in this WoW client, so it cannot be shown. {result.Item2} "
                + "A race that only exists in its own archive needs that model added as a project body first.";
            _session.Log.Info(ModelStatus);
            return;
        }
        _session.Selection.Select(new SelectionState
        {
            Kind = SelectionKind.Path,
            Title = Path.GetFileName(result.Item3),
            FullPath = result.Item3
        });
        ModelStatus = $"Showing {race.Name} {(female ? "female" : "male")} ({path}). Paint, armor, skeleton, and animation tools work on it. Use as male or female body copies it into the open project.";
        _session.Log.Info(ModelStatus);
    }

    public ObservableCollection<CustomRaceRecord> Visible { get; } = [];
    public IRelayCommand ReloadCommand { get; }
    public IAsyncRelayCommand CreateFromSelectionCommand { get; }
    public IRelayCommand OpenInProjectCommand { get; }
    public IRelayCommand ShowSnapshotCommand { get; }

    public string Filter
    {
        get => _filter;
        set
        {
            if (SetProperty(ref _filter, value))
                ApplyFilter();
        }
    }

    public string DetailTitle
    {
        get => _detailTitle;
        private set => SetProperty(ref _detailTitle, value);
    }

    public IReadOnlyList<PropertyField> DetailFields
    {
        get => _detailFields;
        private set => SetProperty(ref _detailFields, value);
    }

    public string SnapshotText
    {
        get => _snapshotText;
        private set => SetProperty(ref _snapshotText, value);
    }

    public bool SnapshotOpen
    {
        get => _snapshotOpen;
        private set => SetProperty(ref _snapshotOpen, value);
    }

    public CustomRaceRecord? Selected
    {
        get => _selected;
        set
        {
            if (!SetProperty(ref _selected, value))
                return;
            SnapshotOpen = false;
            SnapshotText = "";
            if (value is null)
            {
                DetailTitle = "Select a race";
                DetailFields = [];
                return;
            }
            DetailTitle = value.Summary;
            DetailFields = RaceFields(value);
            _ = ShowModelAsync(female: false);
        }
    }

    public static IReadOnlyList<PropertyField> RaceFields(CustomRaceRecord race) =>
    [
        new("Name", race.Name),
        new("Race id", race.IdLabel),
        new("Faction", race.Faction),
        new("Male model", race.MaleModel),
        new("Female model", race.FemaleModel),
        new("Model references", race.ModelReferences),
        new("Animations", race.Animations),
        new("Customization", race.Customization),
        new("Armor", race.Armor),
        new("Armor fit", race.ArmorFit),
        new("Voice", race.Voice),
        new("Racial abilities", race.RacialAbilities),
        new("Client dependencies", race.ClientDependencies),
        new("Server dependencies", race.ServerDependencies),
        new("Source files", race.SourceFiles),
        new("Compatibility", race.Compatibility),
        new("Notes", string.IsNullOrWhiteSpace(race.Notes) ? "Unknown" : race.Notes)
    ];

    private async Task CreateFromSelectionAsync()
    {
        if (Selected is null)
        {
            await NotifyAsync("No race selected", "Select a race first. This creates a project folder from that row's name and original ChrRaces id.");
            return;
        }
        if (_session.CreateProject is null)
            return;
        await _session.CreateProject(Selected);
    }

    private void ShowSnapshot()
    {
        if (Selected is null)
        {
            _ = NotifyAsync("No race selected", "Select a race first. The original snapshot is the read-only JSON stored for that package key.");
            return;
        }
        if (SnapshotOpen)
        {
            SnapshotOpen = false;
            return;
        }
        var snapshot = _session.Database.LoadCustomRaceSnapshot(Selected.PackageKey);
        SnapshotText = snapshot ?? "No original snapshot is stored for this package key.";
        SnapshotOpen = true;
        _session.Log.Info($"Opened the original snapshot for {Selected.PackageKey}.");
    }

    private void OpenInProject()
    {
        if (Selected is null)
        {
            _ = NotifyAsync("No race selected", "Select a race first. This copies that race's stored snapshot into the open project.");
            return;
        }
        if (string.IsNullOrWhiteSpace(_session.Projects.DirectoryPath))
        {
            _ = NotifyAsync(
                "No project is open",
                "Open or create a project first. This copies the stored snapshot into that project's Metadata/race.json. It does not download the archive.");
            return;
        }
        var snapshot = _session.Database.LoadCustomRaceSnapshot(Selected.PackageKey);
        if (snapshot is null)
        {
            _ = NotifyAsync("No original snapshot", "No original snapshot is stored for this package key.");
            return;
        }
        var race = ProjectRace.Import(_session.Projects.DirectoryPath, snapshot);
        if (!race.IsLoaded || race.LastError is not null)
        {
            _ = NotifyAsync("Race was not copied", race.LastError ?? "The stored snapshot was not copied.");
            return;
        }
        _session.Log.Info($"Copied {Selected.PackageKey} into {race.StorePath}. The library snapshot was not changed.");
        _session.NotifyRaceFileChanged();
        _ = NotifyAsync(
            "Race copied into the project",
            $"{Selected.Name} is now in Metadata/race.json. The library snapshot row was not changed.");
    }

    private Task NotifyAsync(string title, string message)
    {
        _session.Log.Info($"{title}: {message}");
        return _session.Notify?.Invoke(title, message) ?? Task.CompletedTask;
    }

    private void Load()
    {
        _all.Clear();
        _all.AddRange(_session.Database.LoadCustomRaces());
        ApplyFilter();
        _session.Log.Info($"My Custom Races loaded {_all.Count} rows from SQLite.");
    }

    private void ApplyFilter()
    {
        Visible.Clear();
        var filter = _filter.Trim();
        foreach (var race in _all)
        {
            if (filter.Length == 0
                || race.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || race.ArchiveName.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || race.Faction.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || race.IdLabel.Contains(filter, StringComparison.Ordinal))
            {
                Visible.Add(race);
            }
        }
    }
}

public sealed class AssetBrowserViewModel : Tool
{
    private readonly StudioSession _session;
    private string _mode = "WoW models";
    private string _category = "All";
    private string _localFilter = "All";
    private string _search = "";
    private string _cdnKey = "";
    private string _cascQuery = "";
    private int _modelSkip;
    private IRelayCommand? _nextModels;
    private IRelayCommand? _allFolders;
    private IRelayCommand? _firstModels;
    private IRelayCommand? _previousModels;
    private IRelayCommand? _clearModelSearch;
    private IRelayCommand? _lastModels;
    private string _cascStatus = "";
    private bool _cascOpened;
    private string _modelFolder = "All";
    private int _previewTicket;
    private readonly List<CascFileEntry> _cascModels = [];
    private IReadOnlyList<CascFileEntry> _cascFiles = [];
    private IReadOnlyList<CascFileEntry> _cdnModels = [];
    private IReadOnlyList<MpqListedFile> _mpqEntries = [];
    private string _mpqPath = "";
    private string _mpqQuery = "";
    private string _mpqStatus = "Drop an .mpq on the window. Its listfile is shown here.";
    private string _cdnModelStatus = "";
    private string _status = "Choose an asset folder in Settings, then scan it.";
    private string _localReport = "Choose an asset folder in Settings, then scan it. The list stays on this machine after the scan.";
    private CdnBuild? _selectedBuild;
    private BrowserRow? _selected;

    public AssetBrowserViewModel(StudioSession session)
    {
        _session = session;
        Id = "AssetBrowser";
        Title = "Models";
        CanClose = false;
        Modes = ["WoW models", "Local library", "Project files", "CDN", "MPQ"];
        Categories = ["All", "model", "texture", "animation", "sound", "dbc", "sql", "lua", "archive"];
        LocalFilters = ["All", "Models", "m2", "mdx", "skin", "blp", "anim", "skel", "bone", "phys", "wmo", "mp3", "ogg", "wav"];
        RefreshCommand = new RelayCommand(Reload);
        ImportCommand = new AsyncRelayCommand(CopyIntoProjectAsync);
        ScanCommand = new AsyncRelayCommand(ScanAsync);
        LoadBuildsCommand = new AsyncRelayCommand(LoadBuildsAsync);
        LookupCommand = new AsyncRelayCommand(LookupAsync);
        OpenCascCommand = new AsyncRelayCommand(OpenCascAsync);
        GetListfileCommand = new AsyncRelayCommand(async () =>
        {
            if (await AskForListfileAsync())
                await OpenCascAsync();
        });
        ExtractCascCommand = new AsyncRelayCommand(ExtractCascAsync);
        OpenCascModelCommand = new AsyncRelayCommand(OpenCascModelAsync);
        ExportCascModelCommand = new AsyncRelayCommand(ExportCascModelAsync);
        ListCdnModelsCommand = new AsyncRelayCommand(ListCdnModelsAsync);
        OpenCdnModelCommand = new AsyncRelayCommand(OpenCdnModelAsync);
        ExportCdnModelCommand = new AsyncRelayCommand(ExportCdnModelAsync);
        OpenMpqEntryCommand = new AsyncRelayCommand(OpenMpqEntryAsync);
        ExportMpqModelCommand = new AsyncRelayCommand(ExportMpqModelAsync);
        _session.OpenMpqRequested += path => _ = LoadMpqAsync(path);
        _session.Projects.Changed += Reload;
        Reload();
        _ = OpenCascAsync();
    }

    public ObservableCollection<string> ModelFolders { get; } = ["All"];

    public ObservableCollection<string> Modes { get; }
    public ObservableCollection<string> Categories { get; }
    public ObservableCollection<string> LocalFilters { get; }
    public RowList<BrowserRow> Visible { get; } = [];
    public ObservableCollection<CdnBuild> Builds { get; } = [];
    public IRelayCommand RefreshCommand { get; }
    public IAsyncRelayCommand ImportCommand { get; }
    public IAsyncRelayCommand ScanCommand { get; }
    public IAsyncRelayCommand LoadBuildsCommand { get; }
    public IAsyncRelayCommand LookupCommand { get; }
    public IAsyncRelayCommand OpenCascCommand { get; }

    /// <summary>Downloads the community listfile, which names the models of retail clients and of custom archives without their own list.</summary>
    public IAsyncRelayCommand GetListfileCommand { get; }

    /// <summary>Asks to download the community listfile and downloads it. True when it is now in place.</summary>
    private async Task<bool> AskForListfileAsync()
    {
        var question = "RaceForge needs a listfile to name this client's models. The community listfile from github.com/wowdev/wow-listfile "
            + "lists every known game path. It is about 150 MB and is saved once in RaceForge's data folder.\n\nDownload it now?";
        if (_session.Confirm is null || !await _session.Confirm("Get model names", question, "Download", "Not now"))
            return false;
        var progress = new Progress<double>(share => Status = $"Downloading the community listfile: {share:P0}");
        Status = "Downloading the community listfile.";
        var error = await WoWListfile.DownloadAsync(progress);
        Status = error is null ? $"Listfile saved as {WoWListfile.DownloadPath}." : $"The listfile could not be downloaded: {error}";
        _session.Log.Info(Status);
        if (error is not null)
            await NotifyAsync("Listfile", Status);
        return error is null;
    }
    public IAsyncRelayCommand ExtractCascCommand { get; }
    public IAsyncRelayCommand OpenCascModelCommand { get; }
    public IAsyncRelayCommand ExportCascModelCommand { get; }
    public IAsyncRelayCommand ListCdnModelsCommand { get; }
    public IAsyncRelayCommand OpenCdnModelCommand { get; }
    public IAsyncRelayCommand ExportCdnModelCommand { get; }
    public IAsyncRelayCommand OpenMpqEntryCommand { get; }
    public IAsyncRelayCommand ExportMpqModelCommand { get; }

    public string Mode
    {
        get => _mode;
        set
        {
            if (SetProperty(ref _mode, value))
            {
                OnPropertyChanged(nameof(IsLocal));
                OnPropertyChanged(nameof(IsProject));
                OnPropertyChanged(nameof(IsCdn));
                OnPropertyChanged(nameof(IsCasc));
                OnPropertyChanged(nameof(IsMpq));
                Reload();
            }
        }
    }

    public bool IsLocal => Mode == "Local library";
    public bool IsProject => Mode == "Project files";
    public bool IsCdn => Mode == "CDN";
    public bool IsCasc => Mode == "WoW models";
    public bool IsMpq => Mode == "MPQ";

    public string MpqPath => _mpqPath;

    public string MpqQuery
    {
        get => _mpqQuery;
        set
        {
            if (SetProperty(ref _mpqQuery, value) && IsMpq)
                Reload();
        }
    }

    public string Category
    {
        get => _category;
        set
        {
            if (SetProperty(ref _category, value))
                Reload();
        }
    }

    public string LocalFilter
    {
        get => _localFilter;
        set
        {
            if (SetProperty(ref _localFilter, value))
                Reload();
        }
    }

    public string Search
    {
        get => _search;
        set
        {
            if (SetProperty(ref _search, value))
                Reload();
        }
    }

    public string CdnKey
    {
        get => _cdnKey;
        set => SetProperty(ref _cdnKey, value);
    }

    public IRelayCommand AllFoldersCommand => _allFolders ??= new RelayCommand(() =>
    {
        ModelKind = ModelCatalog.KindAll;
        ModelFolder = "All";
    });
    public IRelayCommand FirstModelsCommand => _firstModels ??= new RelayCommand(FirstModels);
    public IRelayCommand PreviousModelsCommand => _previousModels ??= new RelayCommand(PreviousModels);

    public IRelayCommand NextModelsCommand => _nextModels ??= new RelayCommand(NextModels);
    public IRelayCommand LastModelsCommand => _lastModels ??= new RelayCommand(LastModels);
    public IRelayCommand ClearModelSearchCommand => _clearModelSearch ??= new RelayCommand(() => CascQuery = "");

    public string CascQuery
    {
        get => _cascQuery;
        set
        {
            if (SetProperty(ref _cascQuery, value) && IsCasc)
            {
                _modelSkip = 0;
                Reload();
            }
        }
    }

    private string _modelKind = ModelCatalog.KindAll;

    public IReadOnlyList<string> ModelKinds => ModelCatalog.Kinds;

    public string ModelKind
    {
        get => _modelKind;
        set
        {
            if (SetProperty(ref _modelKind, value ?? ModelCatalog.KindAll) && IsCasc)
            {
                _modelSkip = 0;
                Reload();
            }
        }
    }

    public string ModelFolder
    {
        get => _modelFolder;
        set
        {
            if (SetProperty(ref _modelFolder, value) && IsCasc)
            {
                _modelSkip = 0;
                Reload();
            }
        }
    }

    public CdnBuild? SelectedBuild
    {
        get => _selectedBuild;
        set => SetProperty(ref _selectedBuild, value);
    }

    public BrowserRow? Selected
    {
        get => _selected;
        set
        {
            if (!SetProperty(ref _selected, value) || value is null)
                return;
            if (value.Casc is CascFileEntry model && ModelCatalog.IsModel(model.Name))
            {
                _ = PreviewModelAsync(model);
                return;
            }
            _session.Selection.Select(new SelectionState
            {
                Kind = SelectionKind.Path,
                Title = value.Title,
                FullPath = value.Local?.FullPath
                    ?? value.Remote?.CachePath
                    ?? ProjectPath(value.Project),
                Fields = FieldsFor(value)
            });
        }
    }

    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    private async Task ScanAsync()
    {
        var result = await Task.Run(() => _session.LocalAssets.Scan(_session.Settings.Current.AssetDirectory));
        _localReport = result.Message;
        if (!result.Ok)
            await NotifyAsync("Asset folder was not scanned", result.Message);
        Reload();
    }

    private async Task LoadBuildsAsync()
    {
        Status = "Loading build lists from us.version.battle.net.";
        try
        {
            var (builds, report) = await _session.Cdn.LoadBuildsAsync();
            Builds.Clear();
            foreach (var build in builds)
                Builds.Add(build);
            SelectedBuild = Builds.FirstOrDefault();
            Status = report;
            Reload();
        }
        catch (Exception ex)
        {
            Status = ex.Message;
            await NotifyAsync("CDN build list failed", ex.Message);
        }
    }

    private async Task LookupAsync()
    {
        if (SelectedBuild is null)
        {
            const string reason = "Load builds and select one first. The lookup uses that row's CDN hosts. It does not invent a build.";
            Status = reason;
            await NotifyAsync("No build selected", reason);
            return;
        }
        var (ok, message, _) = await _session.Cdn.LookupAsync(SelectedBuild, CdnKey);
        Status = message;
        if (!ok)
            await NotifyAsync("CDN lookup failed", message);
        Reload();
    }

    private async Task CopyIntoProjectAsync()
    {
        var path = Selected?.Local?.FullPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            const string reason = "Select a file that is on disk. Nothing was copied.";
            Status = reason;
            await NotifyAsync("Nothing copied", reason);
            return;
        }
        var extension = Path.GetExtension(path);
        OperationResult result;
        if (extension.Equals(".m2", StringComparison.OrdinalIgnoreCase) || extension.Equals(".mdx", StringComparison.OrdinalIgnoreCase))
            result = RaceBody.UseAsBody(_session, path, female: false);
        else if (extension.Equals(".blp", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".bmp", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".png", StringComparison.OrdinalIgnoreCase))
            result = RaceBody.ImportTexture(_session, path, null);
        else
            result = new OperationResult(false, "Copy into project accepts an .m2, .blp, .bmp, or .png that is already on disk.");
        Status = result.Message;
        if (!result.Ok)
            await NotifyAsync("Nothing copied", result.Message);
        else
            Reload();
    }

    private Task NotifyAsync(string title, string message)
    {
        _session.Log.Info($"{title}: {message}");
        return _session.Notify?.Invoke(title, message) ?? Task.CompletedTask;
    }

    private IReadOnlyList<PropertyField> FieldsFor(BrowserRow row)
    {
        if (row.Local is LocalAssetRecord local)
        {
            return
            [
                new("Name from filename", local.NameFromFile),
                new("Path", local.FullPath),
                new("On disk", local.Status == AssetStatus.OnDisk ? "yes" : "no"),
                new("Status", local.Status),
                new("Extension", local.Extension),
                new("Size at last scan", $"{local.ByteSize} bytes"),
                new("Creature id", "Unknown"),
                new("Display id", "Unknown"),
                new("NPC name", "Unknown"),
                new("FileDataID", "Unknown")
            ];
        }
        if (row.Casc is CascFileEntry casc)
        {
            return
            [
                new("Name", casc.Name),
                new("Encoding key", casc.Id),
                new("FileDataID", "Unknown")
            ];
        }
        if (row.Mpq is MpqListedFile mpq)
        {
            return
            [
                new("Archive", _mpqPath),
                new("Name", mpq.Name),
                new("Size", $"{mpq.FileSize} bytes"),
                new("Compressed", $"{mpq.CompressedSize} bytes")
            ];
        }
        if (row.Remote is CdnObjectRecord remote)
        {
            return
            [
                new("Status", remote.Status),
                new("Encoding key", remote.EncodingKey),
                new("Cache path", remote.CachePath),
                new("Size", $"{remote.ByteSize} bytes"),
                new("Content-Length", remote.ContentLength?.ToString() ?? "not provided"),
                new("Bucket", remote.Bucket),
                new("Source URL", remote.SourceUrl),
                new("Product", remote.Product),
                new("Version", remote.VersionName),
                new("Build id", remote.BuildId),
                new("FileDataID", "Unknown"),
                new("NPC name", "Unknown"),
                new("Decoded file type", "Unknown")
            ];
        }
        return
        [
            new("Path", row.Detail),
            new("Kind", row.Kind),
            new("Status", row.Status)
        ];
    }

    private void Reload()
    {
        Dispatcher.UIThread.Post(() =>
        {
            Visible.Clear();
            if (IsProject)
                LoadProject();
            else if (IsCdn)
                LoadCdn();
            else if (IsCasc)
                LoadCasc();
            else if (IsMpq)
                LoadMpq();
            else
                LoadLocal();
        });
    }

    private void LoadLocal()
    {
        var assets = _session.Database.LoadLocalAssets(Search, LocalFilter);
        foreach (var asset in assets)
        {
            Visible.Add(new BrowserRow
            {
                Title = asset.NameFromFile,
                Detail = asset.FullPath,
                Status = asset.Status,
                Kind = asset.Extension,
                Local = asset
            });
        }
        Status = _localReport + $" Showing {assets.Count} row(s).";
    }

    private string? ProjectPath(AssetRecord? asset)
    {
        if (asset is null || _session.Projects.DirectoryPath is not string directory)
            return null;
        return Path.Combine(directory, asset.RelativePath.Replace('/', Path.DirectorySeparatorChar));
    }

    private void LoadProject()
    {
        var project = _session.Projects.Current;
        if (project is null)
        {
            Status = "No project is open. Indexed project files appear here after you create a project and run Index.";
            return;
        }
        var assets = _session.Database.LoadAssets(project.Id);
        foreach (var asset in assets)
        {
            if (Category != "All" && asset.Kind != Category)
                continue;
            Visible.Add(new BrowserRow
            {
                Title = asset.RelativePath,
                Detail = asset.RelativePath,
                Status = AssetStatus.OnDisk,
                Kind = asset.Kind,
                Project = asset
            });
        }
        Status = $"{Visible.Count} of {assets.Count} project file(s). This list is the open project, not the asset folder.";
    }

    private async Task OpenCascAsync()
    {
        var configured = _session.Settings.Current.WowClientPath;
        var install = CascLocalService.ResolveInstall(configured);
        if (install is null)
        {
            _cascOpened = true;
            _cascModels.Clear();
            _cascStatus = "No WoW client was found. In Settings, set Load models from to any client (retail, Classic, 3.3.5, CoA, ChromieCraft), then click Open WoW client.";
            Status = _cascStatus;
            Reload();
            return;
        }
        Status = "Reading models from " + install;
        var result = await Task.Run(() => _session.Casc.Open(install));
        _cascOpened = true;
        _cascFiles = result.Files;
        _cascModels.Clear();
        var listfile = WoWListfile.Find();
        if (_session.Casc.IsMpqClient)
        {
            // An MPQ client (3.3.5a, Ascension, CoA...) names its own files; Open already found its models.
            _cascModels.AddRange(_session.Casc.MpqModels);
            _session.CascModels = _cascModels.ToList();
            _cascStatus = _cascModels.Count > 0
                ? $"{_cascModels.Count:N0} models from this WoW client. Search or pick a folder, then click a model to see it in 3D."
                : result.Message;
            if (listfile is null)
                _cascStatus += " Models in custom archives that have no listfile of their own show up after you download the community listfile (Get model names).";
            _session.Log.Info(result.Message);
        }
        else if (listfile is null && await AskForListfileAsync())
        {
            await OpenCascAsync();
            return;
        }
        else if (listfile is null)
        {
            _cascStatus = result.Message + " This client stores content keys, not model names. No listfile.txt was found next to RaceForge or in the wow.export listfile folder, so no model names are shown.";
            _session.Log.Info(_cascStatus);
        }
        else
        {
            Status = "Matching listfile names to this client's root.";
            var listed = await Task.Run(() =>
            {
                var models = WoWListfile.Models(listfile);
                var rootFile = _session.Casc.Extract(".root");
                if (!rootFile.Ok || rootFile.CachePath is null)
                    return (Ok: false, Message: rootFile.Message, Files: (IReadOnlyList<CascFileEntry>)[]);
                var rootBytes = File.ReadAllBytes(rootFile.CachePath);
                return _session.Casc.ModelsInRoot(models, rootBytes);
            });
            _cascModels.AddRange(listed.Files);
            _session.CascModels = _cascModels.ToList();
            var where = configured is not null && !string.Equals(configured, install, StringComparison.OrdinalIgnoreCase)
                ? $" Settings pointed at {configured}, which has no .build.info. Opened {install} instead."
                : "";
            _cascStatus = listed.Files.Count == 0
                ? listed.Message
                : $"{listed.Files.Count:N0} models from this WoW client. Search or pick a folder, then click a model to see it in 3D.";
            if (where.Length > 0)
                _cascStatus += where;
            _session.Log.Info(result.Message + " " + listed.Message);
        }
        var folders = ModelCatalog.Folders(_cascModels);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            ModelFolders.Clear();
            foreach (var folder in folders)
                ModelFolders.Add(folder);
            if (!ModelFolders.Contains(_modelFolder))
                _modelFolder = "All";
            Reload();
        });
    }

    private async Task PreviewModelAsync(CascFileEntry model)
    {
        var ticket = ++_previewTicket;
        Status = "Opening " + model.Name + " in the 3D view.";
        var result = await Task.Run(() => ModelFiles.OpenCasc(_session.Casc, model.Name));
        if (ticket != _previewTicket)
            return;
        if (result.ModelPath is null)
        {
            Status = result.Message;
            _session.Log.Info(result.Message);
            return;
        }
        SelectFile(result.ModelPath);
        Status = "Showing " + model.Name + ". Export OBJ writes this model after it is on screen.";
        _session.Log.Info(result.Message);
    }

    private async Task ExtractCascAsync()
    {
        var query = _cascQuery.Trim();
        if (query.Length == 0 && Selected?.Casc is { } selected)
            query = selected.Name;
        var result = await Task.Run(() => _session.Casc.Extract(query));
        Status = result.Message;
        _session.Log.Info(result.Message);
        if (!result.Ok)
            await NotifyAsync("CASC extract", result.Message);
    }

    private async Task OpenCascModelAsync()
    {
        var name = CascTarget();
        if (name is null)
            return;
        var result = await Task.Run(() => ModelFiles.OpenCasc(_session.Casc, name));
        Status = result.Message;
        _session.Log.Info(result.Message);
        if (result.ModelPath is null)
        {
            await NotifyAsync("CASC model", result.Message);
            return;
        }
        SelectFile(result.ModelPath);
    }

    private async Task ExportCascModelAsync()
    {
        var name = Selected?.Casc is CascFileEntry selected && ModelCatalog.IsModel(selected.Name)
            ? selected.Name
            : null;
        if (name is null)
        {
            Status = "Click a model in the list. It opens in the 3D view, and Export OBJ writes that model.";
            return;
        }
        Status = "Opening " + name + " before export.";
        var opened = await Task.Run(() => ModelFiles.OpenCasc(_session.Casc, name));
        if (opened.ModelPath is null)
        {
            Status = opened.Message;
            await NotifyAsync("Model", opened.Message);
            return;
        }
        SelectFile(opened.ModelPath);
        var exported = ModelFiles.ExportObj(opened.ModelPath);
        Status = exported.Message;
        _session.Log.Info(exported.Message);
        if (exported.ObjPath is null)
            await NotifyAsync("OBJ export", exported.Message);
    }

    private string? CascTarget()
    {
        var query = _cascQuery.Trim();
        if (query.Length == 0 && Selected?.Casc is { } selected)
            query = selected.Name;
        if (query.Length > 0)
            return query;
        Status = "Select an enumerated file or type its name.";
        return null;
    }

    private async Task ListCdnModelsAsync()
    {
        if (SelectedBuild is null)
        {
            Status = "Load the CDN builds and select one. Nothing is listed.";
            return;
        }
        Status = "Downloading the build config and vfs-root for " + SelectedBuild.Label;
        var build = SelectedBuild;
        var result = await _session.CdnModels.ListAsync(build);
        _cdnModels = result.Files;
        _cdnModelStatus = result.Message;
        _session.Log.Info(result.Message);
        Reload();
    }

    private async Task OpenCdnModelAsync()
    {
        var name = CdnModelTarget();
        if (name is null)
            return;
        Status = "Downloading " + name;
        var result = await _session.CdnModels.MaterializeAsync(name);
        Status = result.Message;
        _session.Log.Info(result.Message);
        if (result.ModelPath is null)
        {
            await NotifyAsync("CDN model", result.Message);
            return;
        }
        SelectFile(result.ModelPath);
    }

    private async Task ExportCdnModelAsync()
    {
        var name = CdnModelTarget();
        if (name is null)
            return;
        Status = "Downloading " + name;
        var opened = await _session.CdnModels.MaterializeAsync(name);
        if (opened.ModelPath is null)
        {
            Status = opened.Message;
            await NotifyAsync("CDN model", opened.Message);
            return;
        }
        var exported = ModelFiles.ExportObj(opened.ModelPath);
        Status = exported.Message;
        _session.Log.Info(exported.Message);
        if (exported.ObjPath is null)
            await NotifyAsync("OBJ export", exported.Message);
        else
            SelectFile(opened.ModelPath);
    }

    private string? CdnModelTarget()
    {
        if (Selected?.Kind == "cdn-model")
            return Selected.Title;
        Status = "Select a listed .m2. Nothing was downloaded.";
        return null;
    }

    private void SelectFile(string path)
    {
        _session.Selection.Select(new SelectionState
        {
            Kind = SelectionKind.Path,
            Title = Path.GetFileName(path),
            FullPath = path
        });
    }

    private async Task LoadMpqAsync(string path)
    {
        Status = "Opening " + path;
        var listed = await Task.Run(() => MpqArchiveReader.List(path));
        _mpqPath = path;
        _mpqEntries = listed.Entries;
        _mpqStatus = listed.Message;
        _session.Log.Info(listed.Message);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            OnPropertyChanged(nameof(MpqPath));
            if (_mode != "MPQ")
                Mode = "MPQ";
            else
                Reload();
        });
    }

    private async Task OpenMpqEntryAsync()
    {
        if (Selected?.Mpq is not MpqListedFile entry || _mpqPath.Length == 0)
        {
            Status = "Select a named file in the MPQ list. Nothing was extracted.";
            return;
        }
        var extension = Path.GetExtension(entry.Name);
        var opened = await Task.Run(() => ModelFiles.OpenMpq(_mpqPath, entry.Name));
        Status = opened.Message;
        _session.Log.Info(opened.Message);
        if (opened.ModelPath is null)
        {
            await NotifyAsync("MPQ extract", opened.Message);
            return;
        }
        if (extension.Equals(".m2", StringComparison.OrdinalIgnoreCase) || extension.Equals(".mdx", StringComparison.OrdinalIgnoreCase))
        {
            SelectFile(opened.ModelPath);
            return;
        }
        if (extension.Equals(".blp", StringComparison.OrdinalIgnoreCase))
        {
            var decoded = BlpImage.Decode(opened.ModelPath);
            SelectDescribed(opened.ModelPath, decoded.Message, [("Decode", decoded.Message)]);
            return;
        }
        if (extension.Equals(".dbc", StringComparison.OrdinalIgnoreCase) || extension.Equals(".db2", StringComparison.OrdinalIgnoreCase))
        {
            var table = DbcTable.Read(opened.ModelPath);
            SelectDescribed(opened.ModelPath, table.Message, table.Rows);
            return;
        }
        SelectFile(opened.ModelPath);
    }

    private async Task ExportMpqModelAsync()
    {
        if (Selected?.Mpq is not MpqListedFile entry || _mpqPath.Length == 0)
        {
            Status = "Select an .m2 in the MPQ list. No OBJ file was written.";
            return;
        }
        var extension = Path.GetExtension(entry.Name);
        if (!extension.Equals(".m2", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".mdx", StringComparison.OrdinalIgnoreCase))
        {
            Status = $"{entry.Name} is not an .m2. No OBJ file was written.";
            return;
        }
        var opened = await Task.Run(() => ModelFiles.OpenMpq(_mpqPath, entry.Name));
        if (opened.ModelPath is null)
        {
            Status = opened.Message;
            await NotifyAsync("MPQ model", opened.Message);
            return;
        }
        var exported = ModelFiles.ExportObj(opened.ModelPath);
        Status = exported.Message;
        _session.Log.Info(exported.Message);
        if (exported.ObjPath is null)
            await NotifyAsync("OBJ export", exported.Message);
        else
            SelectFile(opened.ModelPath);
    }

    private void SelectDescribed(string path, string message, IReadOnlyList<(string Label, string Value)> rows)
    {
        var fields = new List<PropertyField> { new("File", path), new("Result", message) };
        foreach (var row in rows)
            fields.Add(new PropertyField(row.Label, row.Value));
        _session.Selection.Select(new SelectionState
        {
            Kind = SelectionKind.Path,
            Title = Path.GetFileName(path),
            FullPath = path,
            Fields = fields
        });
    }

    private void LoadMpq()
    {
        var query = _mpqQuery.Trim();
        var rows = _mpqEntries.Where(entry => query.Length == 0 || entry.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Select(entry => new BrowserRow
            {
                Title = entry.Name,
                Detail = $"{entry.FileSize} bytes",
                Status = "MPQ",
                Kind = Path.GetExtension(entry.Name),
                Mpq = entry
            }).ToList();
        Visible.AddRange(rows);
        var shown = rows.Count;
        OnPropertyChanged(nameof(MpqPath));
        Status = _mpqStatus + $" Showing {shown}.";
    }

    private void FirstModels()
    {
        if (!IsCasc || _modelSkip == 0)
        {
            NotePageEdge(IsCasc && _modelSkip == 0, " This is the first page.");
            return;
        }
        _modelSkip = 0;
        Reload();
    }

    private void PreviousModels()
    {
        if (!IsCasc || _modelSkip == 0)
        {
            NotePageEdge(IsCasc && _modelSkip == 0, " This is the first page.");
            return;
        }
        _modelSkip = Math.Max(0, _modelSkip - ModelCatalog.PageSize);
        Reload();
    }

    private void LastModels()
    {
        if (!IsCasc)
            return;
        var page = ModelCatalog.Page(_cascModels, _modelFolder, _cascQuery, 0, _modelKind);
        if (page.Matched <= ModelCatalog.PageSize)
        {
            NotePageEdge(true, " This is the last page.");
            return;
        }
        var last = ModelCatalog.LastSkip(page.Matched, ModelCatalog.PageSize);
        if (last == _modelSkip)
        {
            NotePageEdge(true, " This is the last page.");
            return;
        }
        _modelSkip = last;
        Reload();
    }

    private void NextModels()
    {
        if (!IsCasc)
            return;
        var next = _modelSkip + ModelCatalog.PageSize;
        var probe = ModelCatalog.Page(_cascModels, _modelFolder, _cascQuery, next, _modelKind);
        if (probe.Files.Count == 0)
        {
            NotePageEdge(true, " This is the last page.");
            return;
        }
        _modelSkip = next;
        Reload();
    }

    private void NotePageEdge(bool apply, string sentence)
    {
        if (!apply || Status.EndsWith(sentence, StringComparison.Ordinal))
            return;
        Status += sentence;
    }

    private void LoadCasc()
    {
        if (!_cascOpened)
            _cascStatus = "Reading the WoW client for .m2 files.";
        // Every match is listed; the list draws only the rows on screen, so scrolling reaches the last one.
        _modelSkip = 0;
        var page = ModelCatalog.Page(_cascModels, _modelFolder, _cascQuery, 0, _modelKind, int.MaxValue);
        Visible.AddRange(page.Files.Select(file => new BrowserRow
        {
            Title = Path.GetFileName(file.Name),
            Detail = file.Name,
            Status = "Model",
            Kind = "m2",
            Casc = file
        }));
        var narrowing = $" Showing all {page.Files.Count:N0}.";
        Status = _cascStatus + narrowing;
    }

    private void LoadCdn()
    {
        var query = Search.Trim();
        var rows = _cdnModels.Where(file => query.Length == 0 || file.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Select(file => new BrowserRow
            {
                Title = file.Name,
                Detail = "Battle.net CDN TVFS path",
                Status = "CDN",
                Kind = "cdn-model"
            }).ToList();
        Visible.AddRange(rows);
        if (_cdnModelStatus.Length > 0)
            Status = _cdnModelStatus + $" Showing all {rows.Count:N0}.";
        foreach (var row in _session.Database.LoadCdnObjects())
        {
            Visible.Add(new BrowserRow
            {
                Title = row.EncodingKey,
                Detail = row.CachePath,
                Status = row.Status,
                Kind = row.Bucket,
                Remote = row
            });
        }
    }
}

public sealed class GeosetRow : INotifyPropertyChanged
{
    private readonly Action _changed;
    private bool _visible = true;

    public GeosetRow(int index, ushort id, int indexCount, Action changed, Action<GeosetRow> only, bool visible = true)
    {
        _visible = visible;
        Index = index;
        Id = id;
        var triangles = indexCount % 3 == 0 ? $"{indexCount / 3} triangles" : $"{indexCount} indices";
        Label = $"{index} id {id}, {triangles}";
        _changed = changed;
        OnlyThisCommand = new RelayCommand(() => only(this));
    }

    public IRelayCommand OnlyThisCommand { get; }

    /// <summary>
    /// Whether the game shows this geoset with nothing equipped or customized: the base (0), the first style of hair (1),
    /// the first variant of every group (x01, such as 401 bare hands or 1301 plain legs) and group 32; never the eye glows
    /// (17xx) or group 35. The same rule as wow.export's model viewer (MIT).
    /// </summary>
    public static bool IsDefault(ushort id)
    {
        if (id is 0 or 1)
            return true;
        var text = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (text.StartsWith("17", StringComparison.Ordinal) || text.StartsWith("35", StringComparison.Ordinal))
            return false;
        return text.EndsWith("01", StringComparison.Ordinal) || text.StartsWith("32", StringComparison.Ordinal);
    }

    public bool Matches(string query)
    {
        if (query.Length == 0)
            return true;
        if (Label.Contains(query, StringComparison.OrdinalIgnoreCase))
            return true;
        return int.TryParse(query, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
            && (number == Index || number == Id);
    }

    public int Index { get; }
    public ushort Id { get; }
    public string Label { get; }

    public bool Visible
    {
        get => _visible;
        set
        {
            if (_visible == value)
                return;
            _visible = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Visible)));
            _changed();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class BoneNode
{
    public BoneNode(int index, string label, bool named = false)
    {
        Index = index;
        Label = label;
        Named = named;
    }

    public int Index { get; }
    public string Label { get; }
    public bool Named { get; }
    public List<BoneNode> Children { get; } = [];

    public bool IsKey(string name) =>
        Named && Label.Contains(" " + name + " ", StringComparison.Ordinal);

    public static BoneNode? Find(IEnumerable<BoneNode> roots, int index)
    {
        var stack = new Stack<BoneNode>();
        foreach (var root in roots)
            stack.Push(root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (node.Index == index)
                return node;
            for (var i = node.Children.Count - 1; i >= 0; i--)
                stack.Push(node.Children[i]);
        }
        return null;
    }
}

public sealed partial class ViewportViewModel : Document
{
    private readonly StudioSession _session;
    private string _detail = "Select a local .m2 or .mdx in the asset browser. The viewport draws the triangles parsed from that file and its 00.skin.";
    private string? _path;
    private bool _wireframe;
    private ModelMesh? _mesh;
    private MeshEditHistory? _history;
    private string _positionXText = "0";
    private string _positionYText = "0";
    private string _positionZText = "0";
    private string _rotationXText = "0";
    private string _rotationYText = "0";
    private string _rotationZText = "0";
    private string _scaleXText = "1";
    private string _scaleYText = "1";
    private string _scaleZText = "1";
    private string _editLocation = "No mesh is loaded. Position, rotation, and scale are not written into the .m2 or .skin.";
    private string _editStatus = "";
    private ArmorSlotHistory? _armor;
    private ArmorSlot _selectedSlot = ArmorSlot.Head;
    private readonly Dictionary<string, ModelMesh> _slotMeshes = new(StringComparer.Ordinal);
    private string _slotPositionXText = "0";
    private string _slotPositionYText = "0";
    private string _slotPositionZText = "0";
    private string _slotRotationXText = "0";
    private string _slotRotationYText = "0";
    private string _slotRotationZText = "0";
    private string _slotScaleXText = "1";
    private string _slotScaleYText = "1";
    private string _slotScaleZText = "1";
    private string _slotStatus = "Open a project to store armor slot offsets.";
    private AnimationAssignmentHistory? _sequences;
    private CharacterSlot _selectedCharacterSlot = CharacterSlot.Stand;
    private AnimationSequence? _selectedSequence;
    private string _sequenceSummary = "No model is loaded.";
    private string _missingSlotText = "";
    private string _sequenceStatus = "Open a project to store sequence assignments.";
    private string? _slotParseError;
    private IReadOnlyList<BoneNode> _boneRoots = [];
    private IReadOnlyList<BoneNode> _namedBones = [];
    private IReadOnlyList<BoneNode> _filteredNamedBones = [];
    private string _boneFilter = "";
    private bool _namedBonesOnly = true;
    private IReadOnlyList<AnimationSequence> _filteredSequences = [];
    private string _sequenceFilter = "";
    private string _boneStatus = "No model is loaded.";
    private BoneNode? _selectedBone;
    private readonly List<BoneAdjustment> _adjustments = [];
    private float[]? _drawPositions;
    private uint[]? _drawIndices;
    private int _geosetStamp;
    private IReadOnlyList<GeosetRow> _geosets = [];
    private IReadOnlyList<GeosetRow> _filteredGeosets = [];
    private string _geosetFilter = "";
    private string _geosetStatus = "";
    private float[]? _drawNormals;
    private int _poseStamp;
    private string _boneRotationXText = "0";
    private string _boneRotationYText = "0";
    private string _boneRotationZText = "0";
    private string _boneTranslationXText = "0";
    private string _boneTranslationYText = "0";
    private string _boneTranslationZText = "0";
    private DecodedTexture? _texture;
    private IReadOnlyList<PartTexture> _partTextures = [];
    private float[]? _vertexSlots;
    private bool _eachPart;
    private bool _partsWaiting;
    private int _textureStamp;
    private IReadOnlyList<M2Parser.StoredTexture> _textureChoices = [];
    private M2Parser.StoredTexture? _selectedTextureChoice;
    private string _textureStatus = "No model is loaded.";
    private bool _showWithTexture = true;
    private bool _showArmor = true;
    private bool _showTriangles = true;
    private bool _showSkeleton = true;
    private bool _drawOnModel;
    private bool _eraseOnModel;
    private readonly HashSet<TriangleKey> _erased = [];
    private float[] _skeletonLines = [];
    private int _skeletonStamp;
    private Vector3[]? _trackedJoints;
    private readonly List<SkeletonMark> _marks = [];
    private SkeletonMark? _selectedMark;
    private bool _editingHd;
    private string _modelDetailLabel = "Editing SD. Use as male body and Use as female body store the SD paths. HD paths are optional.";
    private float _liftZ;
    private float _turnDegrees;
    private SoundAssignmentHistory? _sounds;
    private SoundEvent _selectedSoundEvent = SoundEvent.Attack;
    private string _soundStatus = "Open a project to store sound assignments.";

    public ViewportViewModel(StudioSession session)
    {
        _session = session;
        Id = "Viewport";
        Title = "Viewport";
        CanClose = false;
        ReloadCommand = new RelayCommand(() => Load(_path));
        ExportObjCommand = new RelayCommand(ExportObj, () => HasMesh);
        ExportPosedObjCommand = new RelayCommand(ExportPosedObj, () => HasMesh);
        ResetCameraCommand = new RelayCommand(() => FrameRequested?.Invoke());
        UndoCommand = new RelayCommand(() => _history?.Undo(), () => _history is { CanUndo: true });
        RedoCommand = new RelayCommand(() => _history?.Redo(), () => _history is { CanRedo: true });
        UndoSlotCommand = new RelayCommand(() => _armor?.Undo(), () => _armor is { CanUndo: true });
        RedoSlotCommand = new RelayCommand(() => _armor?.Redo(), () => _armor is { CanRedo: true });
        ClearSlotModelCommand = new RelayCommand(ClearSlotModel, () => CanEditSlots && _armor?.Get(_selectedSlot.Id).ModelPath is not null);
        AssignSequenceCommand = new RelayCommand(AssignSequence, () => CanAssignSequence);
        UndoSequenceCommand = new RelayCommand(() => _sequences?.Undo(), () => _sequences is { CanUndo: true });
        RedoSequenceCommand = new RelayCommand(() => _sequences?.Redo(), () => _sequences is { CanRedo: true });
        UndoSoundCommand = new RelayCommand(() => _sounds?.Undo(), () => _sounds is { CanUndo: true });
        PlaySoundCommand = new RelayCommand(PlayAssignedSound, () => CanPlaySound);
        UseMaleCommand = new RelayCommand(() => UseBody(false), () => _path is not null);
        UseFemaleCommand = new RelayCommand(() => UseBody(true), () => _path is not null);
        ResetBoneCommand = new RelayCommand(ResetSelectedBone, () => _selectedBone is not null && _mesh is { Bones.Count: > 0 });
        _session.Selection.Changed += () =>
        {
            _selectionSerial++;
            Dispatcher.UIThread.Post(OnSelection);
        };
        _session.ReloadModelRequested += () => Dispatcher.UIThread.Post(() => Load(_path));
        _session.HelpRequested += keybinds => Dispatcher.UIThread.Post(() => ShowHelp(keybinds));
        _session.Projects.Changed += () =>
        {
            var serial = _selectionSerial;
            Dispatcher.UIThread.Post(() => OnProjectChanged(serial));
        };
        _session.RaceFileChanged += () => Dispatcher.UIThread.Post(RefreshModelDetail);
        _session.Casc.RootReady += OnCascRootReady;
        GameTextures.Ready += OnCascRootReady;
        GameTextures.Ready += () => Avalonia.Threading.Dispatcher.UIThread.Post(RefreshPieceTextures);
        ItemTextures.Ready += OnItemTexturesReady;
        BindArmor();
        BindSequences();
        BindSounds();
        LoadRacial();
        RefreshModelDetail();
    }

    public bool EditingHd
    {
        get => _editingHd;
        private set => SetProperty(ref _editingHd, value);
    }

    public string ModelDetailLabel
    {
        get => _modelDetailLabel;
        private set => SetProperty(ref _modelDetailLabel, value);
    }

    public string ModelDetailChip => _editingHd ? "HD" : "SD";

    public void SetModelDetail(bool hd)
    {
        ApplyModelDetail(hd);
        var directory = _session.Projects.DirectoryPath;
        if (string.IsNullOrWhiteSpace(directory))
            return;
        var race = ProjectRace.Open(directory);
        if (!race.IsLoaded)
            return;
        var text = hd ? ProjectRace.DetailHd : ProjectRace.DetailSd;
        if (!race.Get("modelDetail").Equals(text, StringComparison.OrdinalIgnoreCase))
            race.SetField("modelDetail", text);
        _session.NotifyRaceFileChanged();
    }

    private void RefreshModelDetail()
    {
        var hd = _editingHd;
        var directory = _session.Projects.DirectoryPath;
        if (!string.IsNullOrWhiteSpace(directory))
        {
            var race = ProjectRace.Open(directory);
            if (race.IsLoaded)
                hd = race.EditingHd;
        }
        ApplyModelDetail(hd);
    }

    private void ApplyModelDetail(bool hd)
    {
        if (_editingHd != hd)
        {
            _editingHd = hd;
            OnPropertyChanged(nameof(EditingHd));
            OnPropertyChanged(nameof(ModelDetailChip));
        }
        ModelDetailLabel = hd
            ? "Editing HD. Use as male body and Use as female body store the HD paths. The SD paths stay as they are."
            : "Editing SD. Use as male body and Use as female body store the SD paths. HD paths are optional.";
    }

    public IRelayCommand ReloadCommand { get; }
    public IRelayCommand ExportObjCommand { get; }
    public IRelayCommand ExportPosedObjCommand { get; }
    public IRelayCommand ResetCameraCommand { get; }
    public IRelayCommand UndoCommand { get; }
    public IRelayCommand RedoCommand { get; }
    public IRelayCommand UndoSlotCommand { get; }
    public IRelayCommand RedoSlotCommand { get; }
    public IRelayCommand ClearSlotModelCommand { get; }
    public IRelayCommand AssignSequenceCommand { get; }
    public IRelayCommand UndoSequenceCommand { get; }
    public IRelayCommand RedoSequenceCommand { get; }
    public IRelayCommand UndoSoundCommand { get; }
    public IRelayCommand PlaySoundCommand { get; }
    public IRelayCommand UseMaleCommand { get; }
    public IRelayCommand UseFemaleCommand { get; }
    public IRelayCommand ResetBoneCommand { get; }
    public event Action? SceneChanged;
    public event Action? FrameRequested;
    public event Action<Vector3>? LookAtRequested;
    public event Action<string>? ViewRequested;

    public void FrameSelectedBone()
    {
        if (_mesh is null || _selectedBone is null)
            return;
        var bone = _mesh.Bones.FirstOrDefault(item => item.Index == _selectedBone.Index);
        if (bone is not null)
            LookAtRequested?.Invoke(Vector3.Transform(bone.Pivot, ModelMatrix));
    }

    public void RequestView(string name) => ViewRequested?.Invoke(name);

    public ModelMesh? Mesh
    {
        get => _mesh;
        private set
        {
            if (SetProperty(ref _mesh, value))
            {
                LoadPose();
                OnPropertyChanged(nameof(SequenceChoices));
                OnPropertyChanged(nameof(HasMesh));
                OnPropertyChanged(nameof(NoMesh));
                OnPropertyChanged(nameof(ModelTitle));
                OnPropertyChanged(nameof(ModelStats));
                UseMaleCommand.NotifyCanExecuteChanged();
                UseFemaleCommand.NotifyCanExecuteChanged();
                RefreshSequences();
                RefreshBones();
                ResetLook();
                RefreshGeosets();
                RefreshSwap();
                LoadPaint();
                LoadAssets();
                RefreshLookChoices();
                _ = RestoreWornAsync();
                SoundModelReport = "";
                SceneChanged?.Invoke();
            }
        }
    }

    public bool HasMesh => _mesh is not null;

    public bool NoMesh => _mesh is null;

    public string ModelTitle => _mesh is null ? "No model" : Path.GetFileName(_mesh.SourcePath);

    public string ModelStats => _mesh is null
        ? ""
        : string.Create(
            CultureInfo.InvariantCulture,
            $"{_mesh.IndexCount / 3:N0} triangles   {_mesh.VertexCount:N0} vertices   {_mesh.Bones.Count:N0} bones   {_mesh.Sequences.Count:N0} sequences   M2 v{_mesh.Version}");

    public Matrix4x4 ModelMatrix => _history?.Current.DrawMatrix() ?? Matrix4x4.Identity;

    public bool MeshVisible
    {
        get => _history?.Current.Visible ?? true;
        set
        {
            if (_history is null || _history.Current.Visible == value)
                return;
            _history.Commit(_history.Current with { Visible = value });
        }
    }

    public bool Wireframe
    {
        get => _wireframe;
        set
        {
            if (SetProperty(ref _wireframe, value))
                SceneChanged?.Invoke();
        }
    }

    public bool ShowWithTexture
    {
        get => _showWithTexture;
        set
        {
            if (!SetProperty(ref _showWithTexture, value))
                return;
            OnPropertyChanged(nameof(Texture));
            SceneChanged?.Invoke();
        }
    }

    public bool ShowArmor
    {
        get => _showArmor;
        set
        {
            if (SetProperty(ref _showArmor, value))
            {
                _extraDirty = true;
                SceneChanged?.Invoke();
            }
        }
    }

    public bool ShowTriangles
    {
        get => _showTriangles;
        set
        {
            if (SetProperty(ref _showTriangles, value))
                SceneChanged?.Invoke();
        }
    }

    public bool ShowSkeleton
    {
        get => _showSkeleton;
        set
        {
            if (!SetProperty(ref _showSkeleton, value))
                return;
            OnPropertyChanged(nameof(SkeletonLines));
            SceneChanged?.Invoke();
        }
    }

    public bool DrawOnModel
    {
        get => _drawOnModel;
        set
        {
            if (!SetProperty(ref _drawOnModel, value))
                return;
            if (value && _eraseOnModel)
            {
                _eraseOnModel = false;
                OnPropertyChanged(nameof(EraseOnModel));
            }
            if (value)
                ClearViewTool();
            else
                NotifyToolHint();
            SlotStatus = value
                ? $"Draw armor is on for {_selectedSlot.Label}. Drag on the body: the covered part becomes a raised plate. Size sets the brush, and Both sides draws the mirror too."
                : SlotStatus;
        }
    }

    public bool EraseOnModel
    {
        get => _eraseOnModel;
        set
        {
            if (!SetProperty(ref _eraseOnModel, value))
                return;
            if (value && _drawOnModel)
            {
                _drawOnModel = false;
                OnPropertyChanged(nameof(DrawOnModel));
            }
            if (value)
                ClearViewTool();
            else
                NotifyToolHint();
            SlotStatus = value
                ? "Erase is on. Drag on the mesh to hide those triangles. The source model is not rewritten."
                : SlotStatus;
        }
    }

    public bool UsesAttachPoint => _selectedSlot.Id is "head" or "shoulder" or "shoulder-right";

    public float[] SkeletonLines => _showSkeleton ? _skeletonLines : [];

    public int SkeletonStamp => _skeletonStamp;

    public ObservableCollection<SkeletonMark> SkeletonPoints { get; } = [];

    public string Detail
    {
        get => _detail;
        private set => SetProperty(ref _detail, value);
    }

    public string PositionXText { get => _positionXText; private set => SetProperty(ref _positionXText, value); }
    public string PositionYText { get => _positionYText; private set => SetProperty(ref _positionYText, value); }
    public string PositionZText { get => _positionZText; private set => SetProperty(ref _positionZText, value); }
    public string RotationXText { get => _rotationXText; private set => SetProperty(ref _rotationXText, value); }
    public string RotationYText { get => _rotationYText; private set => SetProperty(ref _rotationYText, value); }
    public string RotationZText { get => _rotationZText; private set => SetProperty(ref _rotationZText, value); }
    public string ScaleXText { get => _scaleXText; private set => SetProperty(ref _scaleXText, value); }
    public string ScaleYText { get => _scaleYText; private set => SetProperty(ref _scaleYText, value); }
    public string ScaleZText { get => _scaleZText; private set => SetProperty(ref _scaleZText, value); }

    public string EditLocation
    {
        get => _editLocation;
        private set => SetProperty(ref _editLocation, value);
    }

    public string EditStatus
    {
        get => _editStatus;
        private set => SetProperty(ref _editStatus, value);
    }

    public void CommitTexts(
        string? positionX,
        string? positionY,
        string? positionZ,
        string? rotationX,
        string? rotationY,
        string? rotationZ,
        string? scaleX,
        string? scaleY,
        string? scaleZ)
    {
        if (_history is null)
            return;
        if (!TryComponent(positionX, "Position X", out var px)
            || !TryComponent(positionY, "Position Y", out var py)
            || !TryComponent(positionZ, "Position Z", out var pz)
            || !TryComponent(rotationX, "Rotation X", out var rx)
            || !TryComponent(rotationY, "Rotation Y", out var ry)
            || !TryComponent(rotationZ, "Rotation Z", out var rz)
            || !TryComponent(scaleX, "Scale X", out var sx)
            || !TryComponent(scaleY, "Scale Y", out var sy)
            || !TryComponent(scaleZ, "Scale Z", out var sz))
            return;

        _history.Commit(_history.Current with
        {
            Position = new Vector3(px, py, pz),
            RotationDegrees = new Vector3(rx, ry, rz),
            Scale = new Vector3(sx, sy, sz)
        });
    }

    private void OnSelection()
    {
        var path = _session.Selection.Current.FullPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            _path = null;
            ClearEdits();
            ClearTexture();
            Mesh = null;
            Detail = "No file is selected.";
            return;
        }
        var extension = Path.GetExtension(path);
        if (!extension.Equals(".m2", StringComparison.OrdinalIgnoreCase)
            && !extension.Equals(".mdx", StringComparison.OrdinalIgnoreCase)
            && !extension.Equals(".obj", StringComparison.OrdinalIgnoreCase)
            && !extension.Equals(".stl", StringComparison.OrdinalIgnoreCase))
        {
            _path = null;
            ClearEdits();
            ClearTexture();
            Mesh = null;
            Detail = $"{path}\nThis selection is not an .m2, .obj, or .stl file. The viewport opens those.";
            return;
        }
        if (!File.Exists(path))
        {
            _path = path;
            ClearEdits();
            ClearTexture();
            Mesh = null;
            Detail = $"The file is not on disk: {path}";
            return;
        }
        _path = path;
        Load(path);
        _session.CurrentModelPath = _mesh is null ? null : path;
        if (_mesh is not null)
            ProjectModelMemory.Remember(_session.Projects.DirectoryPath, path);
    }

    private int _selectionSerial;
    private string? _restoredProject;

    private void OnProjectChanged(int selectionSerial)
    {
        OnProjectChanged();
        var directory = _session.Projects.DirectoryPath;
        if (string.IsNullOrWhiteSpace(directory) || directory == _restoredProject)
            return;
        _restoredProject = directory;
        // A model picked after the project opened (such as --open) wins over the restored one.
        if (_selectionSerial != selectionSerial)
            return;
        var model = ProjectModelMemory.ModelToRestore(directory);
        if (model is null || string.Equals(model, _path, StringComparison.OrdinalIgnoreCase))
            return;
        _session.Selection.Select(new SelectionState
        {
            Kind = SelectionKind.Path,
            Title = Path.GetFileName(model),
            FullPath = model
        });
        _session.Log.Info($"Opened {Path.GetFileName(model)}, the model this project had open last.");
    }

    private void OnProjectChanged()
    {
        BindArmor();
        BindSequences();
        BindSounds();
        LoadClip();
        LoadRacial();
        LoadPaint();
        LoadAssets();
        if (string.IsNullOrWhiteSpace(_path) || _mesh is null)
        {
            RefreshEditFields();
            SceneChanged?.Invoke();
            return;
        }
        BindEdits(_path);
        SceneChanged?.Invoke();
    }

    private void Load(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            ClearEdits();
            ClearTexture();
            Mesh = null;
            Detail = "No model is selected.";
            return;
        }
        if (!File.Exists(path))
        {
            ClearEdits();
            ClearTexture();
            Mesh = null;
            Detail = $"The file is not on disk: {path}";
            return;
        }
        var extension = Path.GetExtension(path);
        if (extension.Equals(".obj", StringComparison.OrdinalIgnoreCase) || extension.Equals(".stl", StringComparison.OrdinalIgnoreCase))
        {
            var read = MeshImport.Read(path);
            BindEdits(path);
            ClearTexture();
            if (!read.Ok || read.Mesh is null)
            {
                ClearEdits();
                Mesh = null;
                Detail = read.Message;
            }
            else
            {
                Mesh = MeshImport.Preview(path, read.Mesh);
                Detail = read.Message + " Use as male body or Use as female body writes the version 264 files for the detail you are editing. No animation or texture file id is added.";
            }
            ExportObjCommand.NotifyCanExecuteChanged();
            ExportPosedObjCommand.NotifyCanExecuteChanged();
            _session.Log.Info(read.Message);
            return;
        }
        var parsed = M2Parser.Parse(path);
        BindEdits(path);
        if (parsed.Mesh is null)
        {
            ClearEdits();
            ClearTexture();
        }
        else
            ApplyTexture(path);
        Mesh = parsed.Mesh;
        if (parsed.Mesh is not null)
        {
            LoadPartTextures();
            SceneChanged?.Invoke();
        }
        Detail = TextureStatus + " " + parsed.Message;
        ExportObjCommand.NotifyCanExecuteChanged();
        ExportPosedObjCommand.NotifyCanExecuteChanged();
        _session.Log.Info(parsed.Message);
    }

    private void ExportObj()
    {
        if (string.IsNullOrWhiteSpace(_path))
            return;
        var exported = ModelFiles.ExportObj(_path);
        Detail = exported.Message;
        _session.Log.Info(exported.Message);
    }

    private IRelayCommand? _exportGlb;

    public IRelayCommand ExportGlbCommand => _exportGlb ??= new RelayCommand(ExportGlb);

    /// <summary>Writes the shown body as .glb with its textures, skeleton and stored animations, into the project's Export folder.</summary>
    private void ExportGlb()
    {
        if (_mesh is null || string.IsNullOrWhiteSpace(_path))
        {
            Detail = "Open a model first.";
            return;
        }
        var folder = _session.Projects.DirectoryPath is { } project ? Path.Combine(project, "Export") : Path.GetDirectoryName(_path);
        if (string.IsNullOrEmpty(folder))
            return;
        try
        {
            Directory.CreateDirectory(folder);
            var dest = Path.Combine(folder, Path.GetFileNameWithoutExtension(_path) + ".glb");
            var written = GlbWriter.Write(_mesh, _drawIndices ?? _mesh.Indices,
                index => _slotByTexture.TryGetValue(index, out var slot) && slot < _partTextures.Count ? _partTextures[slot].Image : null, dest);
            Detail = written.Ok ? $"{written.Message} It is at {dest}. Blender opens it with File > Import > glTF 2.0." : written.Message;
            _session.Log.Info(Detail);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Detail = $"The GLB was not written. {ex.Message}";
        }
    }

    private void ExportPosedObj()
    {
        if (_mesh is null || string.IsNullOrWhiteSpace(_path))
            return;
        var directory = Path.GetDirectoryName(_path);
        if (string.IsNullOrEmpty(directory))
            return;
        var dest = Path.Combine(directory, Path.GetFileNameWithoutExtension(_path) + ".posed.obj");
        var exported = ObjFile.Write(_mesh, dest, _drawPositions ?? _mesh.Positions, _drawNormals ?? _mesh.Normals, _drawIndices ?? _mesh.Indices);
        Detail = exported.Message + " The source model was not rewritten.";
        _session.Log.Info(exported.Message);
    }

    private void ApplyTexture(string modelPath)
    {
        var blp = Path.ChangeExtension(modelPath, ".blp");
        if (!File.Exists(blp))
        {
            _texture = null;
            TextureStatus = "No BLP is beside this model.";
            OnPropertyChanged(nameof(Texture));
            return;
        }
        var decoded = BlpImage.Decode(blp);
        _texture = decoded.Image;
        TextureStatus = decoded.Message;
        OnPropertyChanged(nameof(Texture));
        RefreshTextureChoices(modelPath);
    }

    private void RefreshTextureChoices(string modelPath)
    {
        var stored = M2Parser.TextureFiles(modelPath);
        // When the parts name their own textures (a skin, a dress, a hat), one stored file stretched over the whole mesh
        // is never right, so the box only offers it for models whose parts name none.
        if (_mesh is not null && _mesh.SubmeshMaterials.Any(material => material.TextureIndex >= 0))
            stored = [];
        TextureChoices = stored.Count > 1
            ? [new M2Parser.StoredTexture(M2Parser.StoredTexture.EachPart, 0), .. stored]
            : stored;
        _selectedTextureChoice = TextureChoices.Count == 0 ? null : TextureChoices[0];
        OnPropertyChanged(nameof(SelectedTextureChoice));
        if (stored.Count > 1)
            TextureStatus += $" {stored.Count} stored files are in the box.";
    }

    /// <summary>
    /// Loads the texture each submesh names, when that file is stored with the model. A part whose
    /// texture comes from a database row in the game, such as a character skin, stays plain shaded.
    /// </summary>
    private void LoadPartTextures()
    {
        _partTextures = [];
        _vertexSlots = null;
        _eachPart = false;
        _partsWaiting = false;
        _slotByTexture = new Dictionary<int, int>();
        _textureStamp++;
        var mesh = _mesh;
        if (mesh is null || string.IsNullOrWhiteSpace(_path) || mesh.SubmeshMaterials.Count == 0)
            return;
        var wanted = new List<ModelTexture>();
        foreach (var part in mesh.SubmeshMaterials)
        {
            if (part.TextureIndex < 0 || part.TextureIndex >= mesh.Textures.Count)
                continue;
            var texture = mesh.Textures[part.TextureIndex];
            if ((texture.FileDataId != 0 || IsGameFilled(texture.Type) || NamedInClient(texture) || File.Exists(BesideTexture(texture.Index)))
                && !wanted.Contains(texture) && wanted.Count < M2Materials.MaxPartTextures)
                wanted.Add(texture);
        }
        RefreshSkinChoices(mesh);
        if (wanted.Count == 0)
            return;
        var firstStored = M2Parser.FirstTextureFileDataId(_path);
        var folder = Path.GetDirectoryName(_path) ?? "";
        var stem = Path.GetFileNameWithoutExtension(_path);
        var loaded = new List<PartTexture>();
        var slots = new Dictionary<int, int>();
        var missing = 0;
        foreach (var texture in wanted)
        {
            var beside = Path.Combine(folder, $"{stem}.txid{texture.Index}.blp");
            var sibling = Path.ChangeExtension(_path, ".blp");
            string? file = null;
            // A texture saved beside the model (a swapped part's, or one taken from another model to retouch) wins.
            if (File.Exists(beside) && (texture.FileDataId == 0 || BesideIsOwn(beside)))
                file = beside;
            else if (NamedInClient(texture))
            {
                // 3.3.5a and other MPQ clients: the model names its own texture file.
                var named = _session.Casc.Extract(texture.Name);
                file = named.Ok ? named.CachePath : null;
            }
            else if (texture.FileDataId == 0)
            {
                // A skin or hair the game picks from a database row: take the chosen variation from the model's folder.
                file = GameFilledFile(texture);
                if (file is null && !_partsWaiting)
                    continue;
            }
            else if (File.Exists(beside))
                file = beside;
            else if (firstStored == texture.FileDataId && File.Exists(sibling))
                file = sibling;
            else if (_session.Casc.CanExtract)
            {
                var extracted = _session.Casc.ExtractFileData(texture.FileDataId, $"{stem}.txid{texture.Index}.blp");
                if (extracted.Ok && extracted.CachePath is not null)
                {
                    try
                    {
                        File.Copy(extracted.CachePath, beside, overwrite: true);
                        file = beside;
                    }
                    catch (Exception)
                    {
                        file = extracted.CachePath;
                    }
                }
            }
            else
                _partsWaiting = true;
            var decoded = file is null ? null : BlpImage.Decode(file);
            var image = LookTexture(texture, decoded?.Image);
            if (image is null)
            {
                missing++;
                continue;
            }
            slots[texture.Index] = loaded.Count;
            loaded.Add(new PartTexture(image, texture.WrapX, texture.WrapY));
        }
        if (loaded.Count == 0)
            return;
        _partTextures = loaded;
        _slotByTexture = slots;
        _vertexSlots = M2Materials.VertexSlots(mesh, slots);
        _eachPart = _selectedTextureChoice is null || _selectedTextureChoice.Value.Slot == M2Parser.StoredTexture.EachPart || TextureChoices.Count <= 1;
        var plain = mesh.SubmeshMaterials.Count(part => !slots.ContainsKey(part.TextureIndex));
        TextureStatus = $"{loaded.Count} texture {(loaded.Count == 1 ? "file is" : "files are")} drawn, each on the parts that name it."
            + (plain > 0 ? $" {plain} of {mesh.SubmeshMaterials.Count} parts name a texture the game fills in from a database row, such as a skin. Those parts are shaded plain." : "")
            + (missing > 0 ? (_partsWaiting ? $" {missing} more will load once the WoW client is open. Use Open WoW client in the Models panel." : $" {missing} stored {(missing == 1 ? "file was" : "files were")} not found in the local archives.") : "");
    }

    private static bool IsGameFilled(uint type) => type is 1 or 6 or 11 or 12 or 13;

    private IReadOnlyList<ModelName> _skinFiles = [];
    private int _skinIndex;

    /// <summary>The skin variations the client has for this model (body skin colors, or a creature's skins).</summary>
    public IReadOnlyList<string> SkinChoices { get; private set; } = [];

    public bool HasSkinChoices => SkinChoices.Count > 1;

    public int SelectedSkin
    {
        get => _skinIndex;
        set
        {
            if (value < 0 || value >= _skinFiles.Count || !SetProperty(ref _skinIndex, value))
                return;
            LoadPartTextures();
            OnPropertyChanged(nameof(PartTextures));
            Detail = TextureStatus;
            SceneChanged?.Invoke();
        }
    }

    /// <summary>
    /// The files the game can fill a texture type with, one per skin choice. A creature's skins (11 to 13) come from
    /// CreatureDisplayInfo when a row names the model, the way wow.export lists them; otherwise from the model's folder,
    /// without the textures the model stores itself (reflection maps and the like).
    /// </summary>
    private IReadOnlyList<ModelName> FilledChoices(uint type, string game)
    {
        if (type is 11 or 12 or 13 && _path is not null)
        {
            var skins = ItemTextures.CreatureSkins(_session, _path);
            if (skins.Count > 0)
            {
                var slot = (int)type - 11;
                return skins.Select(variation => slot < variation.Length && variation[slot].Id != 0 ? variation[slot] : variation.First(file => file.Id != 0)).ToList();
            }
            var own = M2Parser.TextureFiles(_path).Select(stored => stored.FileDataId).ToHashSet();
            return GameTextures.Choices(game, type).Where(file => !own.Contains(file.Id)).ToList();
        }
        return GameTextures.Choices(game, type);
    }

    private bool RefreshSkinChoices(ModelMesh mesh)
    {
        var main = mesh.Textures.FirstOrDefault(texture => texture.FileDataId == 0 && texture.Type is 1 or 11);
        var game = _path is null ? null : GameTextures.GamePath(_path);
        var files = main is null || game is null ? [] : FilledChoices(main.Type, game);
        if (files.Count == _skinFiles.Count && files.SequenceEqual(_skinFiles))
            return false;
        _skinFiles = files;
        _skinIndex = 0;
        SkinChoices = files.Select(GameTextures.Label).ToList();
        OnPropertyChanged(nameof(SkinChoices));
        OnPropertyChanged(nameof(HasSkinChoices));
        OnPropertyChanged(nameof(SelectedSkin));
        return true;
    }

    /// <summary>The creature tables finished loading: a creature opened before gets the skins the game gives it.</summary>
    private void OnItemTexturesReady()
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            RefreshPieceTextures();
            if (_mesh is null || !_mesh.Textures.Any(texture => texture.FileDataId == 0 && texture.Type is 11 or 12 or 13))
                return;
            RefreshSkinChoices(_mesh);
            LoadPartTextures();
            OnPropertyChanged(nameof(PartTextures));
            SceneChanged?.Invoke();
        });
    }

    /// <summary>The local file for a texture the game fills in, or null. Sets the waiting flag when the index or client is not ready yet.</summary>
    /// <summary>The file a texture of the open model is kept in beside it: name.txid3.blp for texture 3.</summary>
    private string BesideTexture(int index) =>
        string.IsNullOrWhiteSpace(_path) ? "" : Path.Combine(Path.GetDirectoryName(_path) ?? "", $"{Path.GetFileNameWithoutExtension(_path)}.txid{index}.blp");

    /// <summary>A beside file put there on purpose (Use texture), not a cached copy of the game's own file.</summary>
    private static bool BesideIsOwn(string beside) => File.Exists(beside + ".own");

    private bool NamedInClient(ModelTexture texture) => texture.FileDataId == 0 && texture.Type == 0 && texture.Name.Length > 0 && _session.Casc.IsMpqClient;

    private string? GameFilledFile(ModelTexture texture)
    {
        var game = _path is null ? null : GameTextures.GamePath(_path);
        if (game is null)
            return null;
        if (!GameTextures.IsReady && !(texture.Type is 11 or 12 or 13 && _path is not null && ItemTextures.CreatureSkins(_session, _path).Count > 0))
        {
            GameTextures.Warm();
            _partsWaiting = true;
            return null;
        }
        var choices = FilledChoices(texture.Type, game);
        if (choices.Count == 0)
            return null;
        var pick = texture.Type is 1 or 11 or 12 or 13 ? choices[Math.Clamp(_skinIndex, 0, choices.Count - 1)]
            : texture.Type == 6 ? choices[Math.Clamp(_hairIndex, 0, choices.Count - 1)] : choices[0];
        var cached = Path.Combine(AppPaths.CascCache, pick.Path.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(cached))
            return cached;
        if (!_session.Casc.CanExtract)
        {
            _partsWaiting = true;
            return null;
        }
        var extracted = _session.Casc.ExtractFileData(pick.Id, pick.Path);
        return extracted.Ok ? extracted.CachePath : null;
    }

    private void OnCascRootReady()
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (!_partsWaiting || _mesh is null)
                return;
            LoadPartTextures();
            OnPropertyChanged(nameof(PartTextures));
            Detail = TextureStatus;
            SceneChanged?.Invoke();
        });
    }

    private void LoadStoredTexture(M2Parser.StoredTexture choice)
    {
        if (string.IsNullOrWhiteSpace(_path))
            return;
        if (choice.Slot == M2Parser.StoredTexture.EachPart)
        {
            LoadPartTextures();
            SceneChanged?.Invoke();
            return;
        }
        _eachPart = false;
        var sibling = Path.ChangeExtension(_path, ".blp");
        if (TextureChoices.Count > 0 && choice.Slot == TextureChoices[0].Slot && File.Exists(sibling))
        {
            var decoded = BlpImage.Decode(sibling);
            _texture = decoded.Image;
            TextureStatus = decoded.Message + " The whole mesh uses this one file.";
            OnPropertyChanged(nameof(Texture));
            SceneChanged?.Invoke();
            return;
        }
        var cacheName = Path.GetFileNameWithoutExtension(_path) + $".txid{choice.Slot}.blp";
        var extracted = _session.Casc.ExtractFileData(choice.FileDataId, cacheName);
        if (!extracted.Ok || extracted.CachePath is null)
        {
            TextureStatus = extracted.Message;
            return;
        }
        var loaded = BlpImage.Decode(extracted.CachePath);
        _texture = loaded.Image;
        TextureStatus = loaded.Ok
            ? loaded.Message + " The whole mesh uses this one file. Other slots are not assigned to parts of the model."
            : loaded.Message;
        OnPropertyChanged(nameof(Texture));
        SceneChanged?.Invoke();
    }

    private void ClearTexture()
    {
        _texture = null;
        _partTextures = [];
        _vertexSlots = null;
        _eachPart = false;
        _partsWaiting = false;
        _slotByTexture = new Dictionary<int, int>();
        _textureStamp++;
        TextureStatus = "No model is loaded.";
        TextureChoices = [];
        _selectedTextureChoice = null;
        OnPropertyChanged(nameof(Texture));
        OnPropertyChanged(nameof(SelectedTextureChoice));
    }

    private void BindEdits(string path)
    {
        if (_history is not null)
            _history.Changed -= OnEditChanged;
        _history = MeshEditHistory.Open(path, _session.Projects.DirectoryPath);
        _history.Changed += OnEditChanged;
        RefreshEditFields();
    }

    private void ClearEdits()
    {
        if (_history is not null)
            _history.Changed -= OnEditChanged;
        _history = null;
        RefreshEditFields();
    }

    private void OnEditChanged()
    {
        RefreshEditFields();
        SceneChanged?.Invoke();
    }

    private void RefreshEditFields()
    {
        var edit = _history?.Current ?? MeshEdit.Identity;
        PositionXText = Format(edit.Position.X);
        PositionYText = Format(edit.Position.Y);
        PositionZText = Format(edit.Position.Z);
        RotationXText = Format(edit.RotationDegrees.X);
        RotationYText = Format(edit.RotationDegrees.Y);
        RotationZText = Format(edit.RotationDegrees.Z);
        ScaleXText = Format(edit.Scale.X);
        ScaleYText = Format(edit.Scale.Y);
        ScaleZText = Format(edit.Scale.Z);
        OnPropertyChanged(nameof(MeshVisible));
        EditLocation = _history is null
            ? "No mesh is loaded. Position, rotation, and scale are not written into the .m2 or .skin."
            : $"Stored in {_history.StorePath}. The .m2 and .skin bytes are not written.";
        EditStatus = _history?.LastError
            ?? (_history is { Current.Visible: false } ? "The mesh is hidden. The source file is unchanged." : "");
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
    }

    private bool TryComponent(string? text, string label, out float value)
    {
        if (MeshEditHistory.TryParseNumber(text, out value))
            return true;
        EditStatus = $"{label} needs a number.";
        value = 0;
        return false;
    }

    private static string Format(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    public IReadOnlyList<ArmorSlot> ArmorSlotChoices { get; } = ArmorSlot.All;

    public ArmorSlot SelectedArmorSlot
    {
        get => _selectedSlot;
        set
        {
            if (value is null || !SetProperty(ref _selectedSlot, value))
                return;
            RefreshSlotFields();
            OnArmorSlotPicked();
            OnPropertyChanged(nameof(SlotHelp));
            OnPropertyChanged(nameof(UsesAttachPoint));
            ClearSlotModelCommand.NotifyCanExecuteChanged();
        }
    }

    public bool CanEditSlots => _armor is { Blocked: false };

    public string SlotPositionXText { get => _slotPositionXText; private set => SetProperty(ref _slotPositionXText, value); }
    public string SlotPositionYText { get => _slotPositionYText; private set => SetProperty(ref _slotPositionYText, value); }
    public string SlotPositionZText { get => _slotPositionZText; private set => SetProperty(ref _slotPositionZText, value); }
    public string SlotRotationXText { get => _slotRotationXText; private set => SetProperty(ref _slotRotationXText, value); }
    public string SlotRotationYText { get => _slotRotationYText; private set => SetProperty(ref _slotRotationYText, value); }
    public string SlotRotationZText { get => _slotRotationZText; private set => SetProperty(ref _slotRotationZText, value); }
    public string SlotScaleXText { get => _slotScaleXText; private set => SetProperty(ref _slotScaleXText, value); }
    public string SlotScaleYText { get => _slotScaleYText; private set => SetProperty(ref _slotScaleYText, value); }
    public string SlotScaleZText { get => _slotScaleZText; private set => SetProperty(ref _slotScaleZText, value); }

    public string SlotStatus
    {
        get => _slotStatus;
        private set => SetProperty(ref _slotStatus, value);
    }

    public IReadOnlyList<SlotDraw> SlotDraws
    {
        get
        {
            if (_armor is null || (_mesh is not null && !MeshVisible))
                return [];
            var character = _history?.Current ?? MeshEdit.Identity;
            var draws = new List<SlotDraw>();
            foreach (var slot in ArmorSlot.All)
            {
                if (!ShowArmor || !_slotMeshes.TryGetValue(slot.Id, out var mesh))
                    continue;
                var state = _armor.Get(slot.Id);
                draws.Add(new SlotDraw(slot.Id, mesh, state.ToEdit().DrawMatrix() * SlotFollow(slot.Id, state) * character.DrawMatrix(), PieceTexture(mesh.SourcePath)));
            }
            AddAssetDraws(draws, character);
            // Reading Extras rebuilds the plates for this pose first, textured ones included.
            _ = Extras;
            draws.AddRange(_texturedShells);
            return draws;
        }
    }

    public void LoadSlotModel(string path)
    {
        if (_armor is null || _armor.Blocked)
        {
            SlotStatus = _armor?.LastError ?? "Open a project before editing armor slots.";
            return;
        }
        var parsed = M2Parser.Parse(path);
        if (parsed.Mesh is null)
        {
            SlotStatus = parsed.Message;
            return;
        }
        var current = _armor.Get(_selectedSlot.Id);
        _armor.Commit(_selectedSlot.Id, current with { ModelPath = path });
    }

    public void CommitSlotTexts(
        string? positionX,
        string? positionY,
        string? positionZ,
        string? rotationX,
        string? rotationY,
        string? rotationZ,
        string? scaleX,
        string? scaleY,
        string? scaleZ)
    {
        if (_armor is null || _armor.Blocked)
        {
            SlotStatus = _armor?.LastError ?? "Open a project before editing armor slots.";
            return;
        }
        if (!TrySlot(positionX, "Slot position X", out var px)
            || !TrySlot(positionY, "Slot position Y", out var py)
            || !TrySlot(positionZ, "Slot position Z", out var pz)
            || !TrySlot(rotationX, "Slot rotation X", out var rx)
            || !TrySlot(rotationY, "Slot rotation Y", out var ry)
            || !TrySlot(rotationZ, "Slot rotation Z", out var rz)
            || !TrySlot(scaleX, "Slot scale X", out var sx)
            || !TrySlot(scaleY, "Slot scale Y", out var sy)
            || !TrySlot(scaleZ, "Slot scale Z", out var sz))
            return;
        var current = _armor.Get(_selectedSlot.Id);
        _armor.Commit(_selectedSlot.Id, current with
        {
            Position = new Vector3(px, py, pz),
            RotationDegrees = new Vector3(rx, ry, rz),
            Scale = new Vector3(sx, sy, sz)
        });
    }

    private void ClearSlotModel()
    {
        if (_armor is null || _armor.Blocked)
            return;
        var current = _armor.Get(_selectedSlot.Id);
        _armor.Commit(_selectedSlot.Id, current with { ModelPath = null });
    }

    private void BindArmor()
    {
        if (_armor is not null)
            _armor.Changed -= OnArmorChanged;
        _armor = ArmorSlotHistory.Open(_session.Projects.DirectoryPath);
        _armor.Changed += OnArmorChanged;
        OnArmorChanged();
    }

    private void OnArmorChanged()
    {
        RefreshSlotMeshes();
        RefreshSlotFields();
        OnPropertyChanged(nameof(CanEditSlots));
        UndoSlotCommand.NotifyCanExecuteChanged();
        RedoSlotCommand.NotifyCanExecuteChanged();
        ClearSlotModelCommand.NotifyCanExecuteChanged();
        SceneChanged?.Invoke();
    }

    public IReadOnlyList<CharacterSlot> CharacterSlotChoices { get; } = CharacterSlot.All;

    public CharacterSlot SelectedCharacterSlot
    {
        get => _selectedCharacterSlot;
        set => SetProperty(ref _selectedCharacterSlot, value);
    }

    public IReadOnlyList<AnimationSequence> SequenceChoices => _mesh?.Sequences ?? [];

    public IReadOnlyList<AnimationSequence> FilteredSequences
    {
        get => _filteredSequences;
        private set => SetProperty(ref _filteredSequences, value);
    }

    public string SequenceFilter
    {
        get => _sequenceFilter;
        set
        {
            if (SetProperty(ref _sequenceFilter, value))
                ApplySequenceFilter();
        }
    }

    public AnimationSequence? SelectedSequence
    {
        get => _selectedSequence;
        set
        {
            if (!SetProperty(ref _selectedSequence, value))
                return;
            AssignSequenceCommand.NotifyCanExecuteChanged();
            var wasPlaying = _sequencePlaying;
            if (_sequencePlaying || _sequencePaused)
                StopFrameClock();
            FileSequenceNote = value is null || _mesh is null
                ? "No sequence is selected. The list shows sequences stored in this model."
                : BoneTrackPlayback.Decide(_mesh, value.Index).Message;
            if (wasPlaying && value is not null && _mesh is not null)
                PlaySequence();
        }
    }

    public string SequenceSummary
    {
        get => _sequenceSummary;
        private set => SetProperty(ref _sequenceSummary, value);
    }

    public string MissingSlotText
    {
        get => _missingSlotText;
        private set => SetProperty(ref _missingSlotText, value);
    }

    public string SequenceStatus
    {
        get => _sequenceStatus;
        private set => SetProperty(ref _sequenceStatus, value);
    }

    public IReadOnlyList<BoneNode> BoneRoots
    {
        get => _boneRoots;
        private set => SetProperty(ref _boneRoots, value);
    }

    public IReadOnlyList<BoneNode> NamedBones
    {
        get => _namedBones;
        private set => SetProperty(ref _namedBones, value);
    }

    public IReadOnlyList<BoneNode> FilteredNamedBones
    {
        get => _filteredNamedBones;
        private set => SetProperty(ref _filteredNamedBones, value);
    }

    public string BoneFilter
    {
        get => _boneFilter;
        set
        {
            if (SetProperty(ref _boneFilter, value))
                ApplyBoneFilter();
        }
    }

    public string BoneStatus
    {
        get => _boneStatus;
        private set => SetProperty(ref _boneStatus, value);
    }

    public BoneNode? SelectedBone
    {
        get => _selectedBone;
        set
        {
            if (!SetProperty(ref _selectedBone, value))
                return;
            var adjustment = value is null ? null : _adjustments.FirstOrDefault(item => item.Index == value.Index);
            BoneRotationXText = Format(adjustment?.RotationX ?? 0);
            BoneRotationYText = Format(adjustment?.RotationY ?? 0);
            BoneRotationZText = Format(adjustment?.RotationZ ?? 0);
            BoneTranslationXText = Format(adjustment?.TranslationX ?? 0);
            BoneTranslationYText = Format(adjustment?.TranslationY ?? 0);
            BoneTranslationZText = Format(adjustment?.TranslationZ ?? 0);
            ResetBoneCommand.NotifyCanExecuteChanged();
        }
    }

    public string BoneRotationXText { get => _boneRotationXText; private set => SetProperty(ref _boneRotationXText, value); }
    public string BoneRotationYText { get => _boneRotationYText; private set => SetProperty(ref _boneRotationYText, value); }
    public string BoneRotationZText { get => _boneRotationZText; private set => SetProperty(ref _boneRotationZText, value); }
    public string BoneTranslationXText { get => _boneTranslationXText; private set => SetProperty(ref _boneTranslationXText, value); }
    public string BoneTranslationYText { get => _boneTranslationYText; private set => SetProperty(ref _boneTranslationYText, value); }
    public string BoneTranslationZText { get => _boneTranslationZText; private set => SetProperty(ref _boneTranslationZText, value); }
    public float[]? DrawPositions => _drawPositions;
    public float[]? DrawNormals => _drawNormals;
    public uint[]? DrawIndices => _drawIndices;
    public int GeosetStamp => _geosetStamp;

    public IReadOnlyList<GeosetRow> Geosets
    {
        get => _geosets;
        private set => SetProperty(ref _geosets, value);
    }

    public IReadOnlyList<GeosetRow> FilteredGeosets
    {
        get => _filteredGeosets;
        private set => SetProperty(ref _filteredGeosets, value);
    }

    public string GeosetFilter
    {
        get => _geosetFilter;
        set
        {
            if (SetProperty(ref _geosetFilter, value))
                ApplyGeosetFilter();
        }
    }

    public string GeosetStatus
    {
        get => _geosetStatus;
        private set => SetProperty(ref _geosetStatus, value);
    }
    public int PoseStamp => _poseStamp;

    public DecodedTexture? Texture => ShowWithTexture ? _texture : null;

    /// <summary>Per-part textures, used when the Texture box is on "Each part uses its own texture".</summary>
    public IReadOnlyList<PartTexture> PartTextures => ShowWithTexture && _eachPart ? _partTextures : [];
    public float[]? VertexSlots => _vertexSlots;
    public int TextureStamp => _textureStamp;

    public IReadOnlyList<M2Parser.StoredTexture> TextureChoices
    {
        get => _textureChoices;
        private set => SetProperty(ref _textureChoices, value);
    }

    public M2Parser.StoredTexture? SelectedTextureChoice
    {
        get => _selectedTextureChoice;
        set
        {
            if (!SetProperty(ref _selectedTextureChoice, value) || value is null || string.IsNullOrWhiteSpace(_path))
                return;
            LoadStoredTexture(value.Value);
        }
    }

    public string TextureStatus
    {
        get => _textureStatus;
        private set => SetProperty(ref _textureStatus, value);
    }

    public bool CanAssignSequence =>
        _sequences is { Blocked: false } && _mesh is { Sequences.Count: > 0 } && _selectedSequence is not null;

    private void BindSequences()
    {
        if (_sequences is not null)
            _sequences.Changed -= OnSequencesChanged;
        _sequences = AnimationAssignmentHistory.Open(_session.Projects.DirectoryPath);
        _sequences.Changed += OnSequencesChanged;
        OnSequencesChanged();
    }

    private void OnSequencesChanged()
    {
        RefreshSequences();
        OnPropertyChanged(nameof(CanAssignSequence));
        AssignSequenceCommand.NotifyCanExecuteChanged();
        UndoSequenceCommand.NotifyCanExecuteChanged();
        RedoSequenceCommand.NotifyCanExecuteChanged();
    }

    private void ApplySequenceFilter()
    {
        var sequences = _mesh?.Sequences ?? [];
        var query = _sequenceFilter.Trim();
        if (query.Length == 0)
        {
            FilteredSequences = sequences;
            return;
        }
        var numeric = int.TryParse(query, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number);
        FilteredSequences = sequences.Where(sequence =>
            numeric
                ? sequence.Id == number || sequence.Index == number
                : sequence.MenuLabel.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || (sequence.Name?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();
    }

    private void RefreshSequences()
    {
        OnPropertyChanged(nameof(SequenceChoices));
        ApplySequenceFilter();
        RefreshRoles();
        var sequences = _mesh?.Sequences ?? [];
        if (_selectedSequence is null || !sequences.Contains(_selectedSequence))
            SelectedSequence = sequences.Count == 0 ? null : sequences[0];
        SequenceSummary = _mesh is null
            ? "No model is loaded."
            : sequences.Count == 0
                ? "No sequences in this file."
                : sequences.Count <= 14
                    ? string.Join(", ", sequences.Select(sequence => sequence.Label))
                    : $"{sequences.Count} sequences in this file, starting with {string.Join(", ", sequences.Take(10).Select(sequence => sequence.Label))}. Type a name or an id in the box below to find one.";
        if (_sequences is null)
        {
            MissingSlotText = "";
            SequenceStatus = "Open a project to store sequence assignments.";
            return;
        }
        if (_sequences.LastError is not null)
        {
            MissingSlotText = string.Join(", ", CharacterSlot.Essential.Select(slot => $"{slot.Name}: missing"));
            SequenceStatus = _sequences.LastError;
            return;
        }
        var missing = _sequences.Missing(sequences);
        MissingSlotText = missing.Count == 0
            ? "No essential slot is missing."
            : string.Join(", ", missing.Select(slot => $"{slot.Name}: missing"));
        SequenceStatus = _session.Projects.DirectoryPath is null
            ? "Open a project to store sequence assignments."
            : $"Assignments are stored in {_sequences.StorePath}. A role with no sequence is not given a placeholder animation.";
    }

    private void AssignSequence()
    {
        if (_sequences is null || _selectedSequence is null)
            return;
        if (!_sequences.Assign(_selectedCharacterSlot.Id, _selectedSequence.Id))
            SequenceStatus = _sequences.LastError ?? "That sequence is already assigned to this slot.";
    }

    public IReadOnlyList<SoundEvent> SoundEventChoices { get; } = SoundEvent.All;

    public SoundEvent SelectedSoundEvent
    {
        get => _selectedSoundEvent;
        set
        {
            if (SetProperty(ref _selectedSoundEvent, value))
            {
                OnPropertyChanged(nameof(CanPlaySound));
                PlaySoundCommand.NotifyCanExecuteChanged();
                RefreshSoundStatus();
            }
        }
    }

    public string SoundStatus
    {
        get => _soundStatus;
        private set => SetProperty(ref _soundStatus, value);
    }

    public bool CanAssignSound => _sounds is { Blocked: false };

    public bool CanPlaySound => CanAssignSound && _sounds?.Get(_selectedSoundEvent.Id) is not null;

    public void AssignSound(string path)
    {
        if (_sounds is null)
            return;
        if (!_sounds.Assign(_selectedSoundEvent.Id, path))
            SoundStatus = _sounds.LastError ?? "The sound was not assigned.";
    }

    private void BindSounds()
    {
        if (_sounds is not null)
            _sounds.Changed -= OnSoundsChanged;
        _sounds = SoundAssignmentHistory.Open(_session.Projects.DirectoryPath);
        _sounds.Changed += OnSoundsChanged;
        OnSoundsChanged();
    }

    private void OnSoundsChanged()
    {
        RefreshSoundStatus();
        OnPropertyChanged(nameof(CanAssignSound));
        OnPropertyChanged(nameof(CanPlaySound));
        UndoSoundCommand.NotifyCanExecuteChanged();
        PlaySoundCommand.NotifyCanExecuteChanged();
    }

    private void RefreshSoundStatus()
    {
        RefreshSoundRows();
        if (_sounds is null)
        {
            SoundStatus = "Open a project to store sound assignments.";
            return;
        }
        if (_sounds.LastError is not null && _sounds.Blocked)
        {
            SoundStatus = _sounds.LastError;
            return;
        }
        var filled = SoundEvent.All.Count(item => _sounds.Get(item.Id) is not null);
        var chosen = _sounds.Get(_selectedSoundEvent.Id);
        string detail;
        if (chosen is null)
            detail = $"{_selectedSoundEvent.Name} has no sound yet.";
        else
        {
            detail = $"{_selectedSoundEvent.Name} plays {chosen.File}";
            if (chosen.Source.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
            {
                var header = WavFile.Read(chosen.Source);
                detail += header.Ok && header.Info is not null
                    ? $", {header.Info.SampleRate} Hz, {header.Info.Channels} channel(s)"
                    : ", wav header was not read";
            }
            detail += ".";
        }
        var stored = _sounds.StorePath.Length == 0 ? "the project" : _sounds.StorePath;
        SoundStatus = $"{detail} {filled} of {SoundEvent.All.Count} events have a sound. Assignments are stored in {stored}.";
    }

    private void PlayAssignedSound()
    {
        if (_sounds is null)
            return;
        var path = _sounds.Resolve(_selectedSoundEvent.Id);
        if (path is null)
        {
            SoundStatus = "No sound is assigned to " + _selectedSoundEvent.Name + ".";
            return;
        }
        WavPlayback.TryPlay(path, out var message);
        SoundStatus = message;
    }

    private void RefreshGeosets()
    {
        var rows = new List<GeosetRow>();
        if (_mesh is not null)
        {
            foreach (var part in _mesh.Submeshes)
                rows.Add(new GeosetRow(part.Index, part.Id, part.IndexCount, ApplyGeosets, ShowOnlyPart, GeosetRow.IsDefault(part.Id)));
            // A model with no default part (a spell or prop with odd ids) shows everything.
            if (rows.Count > 0 && rows.All(row => !row.Visible))
                rows = _mesh.Submeshes.Select(part => new GeosetRow(part.Index, part.Id, part.IndexCount, ApplyGeosets, ShowOnlyPart)).ToList();
        }
        Geosets = rows;
        ApplyGeosetFilter();
        ApplyGeosets();
    }

    private void ShowAllParts()
    {
        foreach (var row in _geosets)
            row.Visible = true;
    }

    private void HideAllParts()
    {
        foreach (var row in _geosets)
            row.Visible = false;
    }

    private void ShowOnlyPart(GeosetRow row)
    {
        foreach (var other in _geosets)
            other.Visible = ReferenceEquals(other, row);
    }

    private void ApplyGeosetFilter()
    {
        var query = _geosetFilter.Trim();
        if (query.Length == 0)
        {
            FilteredGeosets = _geosets;
            return;
        }
        var rows = new List<GeosetRow>();
        foreach (var row in _geosets)
        {
            if (row.Matches(query))
                rows.Add(row);
        }
        FilteredGeosets = rows;
    }

    private void ApplyGeosets()
    {
        var hidden = new List<int>();
        if (_mesh is null || _geosets.Count == 0)
            _drawIndices = null;
        else
        {
            foreach (var row in _geosets)
            {
                if (!row.Visible)
                    hidden.Add(row.Index);
            }
            _drawIndices = M2Parser.IndicesExcept(_mesh.Indices, _mesh.Submeshes, hidden);
        }
        if (_mesh is not null && _erased.Count > 0)
        {
            var source = _drawIndices ?? _mesh.Indices;
            _drawIndices = MeshErase.Filter(source, _erased);
        }
        if (_mesh is null || _mesh.Submeshes.Count == 0)
            GeosetStatus = _erased.Count == 0 ? "" : $"{_erased.Count} erased triangles stay hidden. The source model was not rewritten.";
        else if (hidden.Count == 0)
            GeosetStatus = $"{_mesh.Submeshes.Count} parts. Uncheck one to hide it.";
        else if (_drawIndices is null || _drawIndices.Length == 0)
            GeosetStatus = "Every part is hidden.";
        else
            GeosetStatus = $"Hiding {hidden.Count}. {_drawIndices.Length / 3} triangles stay on screen.";
        _geosetStamp++;
        OnPropertyChanged(nameof(DrawIndices));
        OnPropertyChanged(nameof(GeosetStamp));
        SceneChanged?.Invoke();
    }

    private void RefreshBones()
    {
        var bones = _mesh?.Bones ?? [];
        BoneRoots = BuildBoneTree(bones, out var named);
        NamedBones = named;
        ApplyBoneFilter();
        BoneStatus = _mesh is null
            ? "No model is loaded."
            : bones.Count == 0
                ? "No bones in this file, so the skeleton cannot be posed. Raise and Turn still move the whole model."
                : $"{bones.Count} bones, {named.Count} with a key-bone name. Select one, then type degrees and a translation. The pose rotates around the pivot stored in the file. The source model is not rewritten.";
    }

    public bool NamedBonesOnly
    {
        get => _namedBonesOnly;
        set
        {
            if (SetProperty(ref _namedBonesOnly, value))
                ApplyBoneFilter();
        }
    }

    private void StepSequence(int step)
    {
        if (FilteredSequences.Count == 0)
        {
            FileSequenceNote = "No sequences match. Clear the box, or this model has no sequence records.";
            return;
        }
        var current = -1;
        if (_selectedSequence is not null)
        {
            for (var i = 0; i < FilteredSequences.Count; i++)
            {
                if (FilteredSequences[i].Index == _selectedSequence.Index && FilteredSequences[i].Id == _selectedSequence.Id)
                {
                    current = i;
                    break;
                }
            }
        }
        var next = CustomAnimation.StepIndex(current, FilteredSequences.Count, step);
        if (next < 0 || next >= FilteredSequences.Count)
            return;
        SelectedSequence = FilteredSequences[next];
    }

    private void ApplyBoneFilter()
    {
        var query = _boneFilter.Trim();
        if (query.Length == 0)
        {
            if (_namedBonesOnly)
                FilteredNamedBones = NamedBones;
            else
            {
                var all = new List<BoneNode>();
                CollectBones(BoneRoots, "", all);
                FilteredNamedBones = all;
            }
            return;
        }
        var matches = new List<BoneNode>();
        CollectBones(BoneRoots, query, matches);
        FilteredNamedBones = matches;
        if (matches.Count == 1)
            SelectedBone = matches[0];
    }

    private static void CollectBones(IReadOnlyList<BoneNode> nodes, string query, List<BoneNode> matches)
    {
        var numeric = int.TryParse(query, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index);
        foreach (var node in nodes)
        {
            var hit = numeric
                ? node.Index == index
                : node.Label.Contains(query, StringComparison.OrdinalIgnoreCase);
            if (hit)
                matches.Add(node);
            if (node.Children.Count > 0)
                CollectBones(node.Children, query, matches);
        }
    }

    public void CommitBonePose(
        string? rotationX,
        string? rotationY,
        string? rotationZ,
        string? translationX,
        string? translationY,
        string? translationZ)
    {
        if (_mesh is null || _mesh.Bones.Count == 0 || _selectedBone is null)
        {
            BoneStatus = _mesh is { Bones.Count: 0 }
                ? "This file has no bone records, so there is nothing to pose."
                : "Select a bone in the tree first.";
            return;
        }
        if (!TryComponent(rotationX, "Bone rotation X", out var rx)
            || !TryComponent(rotationY, "Bone rotation Y", out var ry)
            || !TryComponent(rotationZ, "Bone rotation Z", out var rz)
            || !TryComponent(translationX, "Bone translation X", out var tx)
            || !TryComponent(translationY, "Bone translation Y", out var ty)
            || !TryComponent(translationZ, "Bone translation Z", out var tz))
            return;
        _adjustments.RemoveAll(item => item.Index == _selectedBone.Index);
        _adjustments.Add(new BoneAdjustment
        {
            Index = _selectedBone.Index,
            RotationX = rx,
            RotationY = ry,
            RotationZ = rz,
            TranslationX = tx,
            TranslationY = ty,
            TranslationZ = tz
        });
        StorePose();
        RememberFrameBones();
    }

    private void SelectKeyBone(string name)
    {
        BoneNode? match = null;
        foreach (var bone in NamedBones)
        {
            if (!bone.IsKey(name))
                continue;
            match = bone;
            break;
        }
        if (match is null)
        {
            BoneStatus = $"This model has no key bone named {name}.";
            return;
        }
        SelectedBone = match;
        BoneStatus = $"Selected {match.Label}. The source model was not rewritten.";
    }

    private void StepNamedBone(int step)
    {
        if (NamedBones.Count == 0)
        {
            BoneStatus = "This model has no key-bone names. Type a bone number, or uncheck Named bones only.";
            return;
        }
        var current = -1;
        if (_selectedBone is not null)
        {
            for (var i = 0; i < NamedBones.Count; i++)
            {
                if (NamedBones[i].Index == _selectedBone.Index)
                {
                    current = i;
                    break;
                }
            }
        }
        var next = CustomAnimation.StepIndex(current, NamedBones.Count, step);
        if (next < 0 || next >= NamedBones.Count)
            return;
        SelectedBone = NamedBones[next];
        BoneStatus = $"Selected {SelectedBone.Label}. The source model was not rewritten.";
    }

    private void SelectParentBone()
    {
        if (_selectedBone is null || _mesh is null)
        {
            BoneStatus = "Select a bone first. Then Parent bone selects the parent stored in that record.";
            return;
        }
        var bone = _mesh.Bones.FirstOrDefault(item => item.Index == _selectedBone.Index);
        if (bone is null)
        {
            BoneStatus = "That bone is not in the loaded model.";
            return;
        }
        if (bone.ParentIndex < 0)
        {
            BoneStatus = "This bone's parent index is -1. It has no parent.";
            return;
        }
        if (bone.ParentIndex == bone.Index)
        {
            BoneStatus = "This bone's parent index is itself.";
            return;
        }
        var parent = BoneNode.Find(BoneRoots, bone.ParentIndex);
        if (parent is null)
        {
            BoneStatus = $"Parent {bone.ParentIndex} is not in the bone tree.";
            return;
        }
        SelectedBone = parent;
        BoneStatus = $"Selected {parent.Label}. The source model was not rewritten.";
    }

    private void ResetSelectedBone()
    {
        if (_selectedBone is null)
            return;
        _adjustments.RemoveAll(item => item.Index == _selectedBone.Index);
        BoneRotationXText = Format(0);
        BoneRotationYText = Format(0);
        BoneRotationZText = Format(0);
        BoneTranslationXText = Format(0);
        BoneTranslationYText = Format(0);
        BoneTranslationZText = Format(0);
        StorePose();
        RememberFrameBones();
    }

    private void UseBody(bool female)
    {
        if (string.IsNullOrWhiteSpace(_path))
            return;
        var result = RaceBody.UseAsBody(_session, _path, female, _editingHd);
        Detail = result.Message;
        _session.Log.Info(result.Message);
    }

    private void LoadPose()
    {
        StopFrameClock();
        _sequenceDuration = 0;
        ShowClock(0);
        ForgetTPose();
        _adjustments.Clear();
        _adjustments.AddRange(SkeletonPose.Load(_session.Projects.DirectoryPath, _path));
        _skeletonUndo.Clear();
        _skeletonRedo.Clear();
        _clipRelative = null;
        _selectedAutoAnimation = null;
        OnPropertyChanged(nameof(SelectedAutoAnimation));
        OnPropertyChanged(nameof(EditingClipLabel));
        LoadClip();
        RefreshAutoAnimations();
        _erased.Clear();
        foreach (var key in MeshErase.Load(_session.Projects.DirectoryPath, _path))
            _erased.Add(key);
        ApplyPose(keepCamera: false);
        LoadMarks();
        SelectedBone = null;
    }

    private void StorePose()
    {
        ForgetTPose(); // the arms are saved with the edit now
        var directory = _session.Projects.DirectoryPath;
        if (directory is null || _path is null)
            BoneStatus = "The pose is on screen. It is not saved, because no project is open. Import the model to create one.";
        else
        {
            var stored = SkeletonPose.Save(directory, _path, _adjustments);
            BoneStatus = File.Exists(stored)
                ? $"The pose is stored in {stored}. The source model was not rewritten."
                : "The pose is back to the bind pose. The source model was not rewritten.";
        }
        ApplyPose(keepCamera: true);
    }

    private void ApplyPose(bool keepCamera)
    {
        if (_mesh is null)
        {
            _drawPositions = null;
            _drawNormals = null;
            return;
        }
        // While a file sequence is on screen, edits play on top of it instead of snapping back to the still pose.
        if (SequenceShown && SequencePose(_shownMs) is { } animated)
        {
            ShowTrackedPose(animated);
            return;
        }
        var skinned = SkeletonPose.Skin(_mesh, _adjustments);
        var body = CustomAnimation.TransformBody(skinned.Positions, skinned.Normals, _liftZ, _turnDegrees);
        _drawPositions = body.Positions;
        _drawNormals = body.Normals;
        if (keepCamera)
            _poseStamp++;
        else
            _poseStamp = 0;
        _trackedJoints = null;
        OnPropertyChanged(nameof(DrawPositions));
        OnPropertyChanged(nameof(DrawNormals));
        OnPropertyChanged(nameof(PoseStamp));
        RebuildSkeleton();
        if (keepCamera)
            SceneChanged?.Invoke();
    }

    private static IReadOnlyList<BoneNode> BuildBoneTree(IReadOnlyList<ModelBone> bones, out List<BoneNode> named)
    {
        var nodes = new BoneNode[bones.Count];
        named = [];
        for (var i = 0; i < bones.Count; i++)
        {
            nodes[i] = new BoneNode(bones[i].Index, bones[i].Label, bones[i].KeyName is not null);
            if (nodes[i].Named)
                named.Add(nodes[i]);
        }
        var nested = new bool[bones.Count];
        for (var i = 0; i < bones.Count; i++)
        {
            var parent = bones[i].ParentIndex;
            if (parent < 0 || parent >= bones.Count || parent == i)
                continue;
            if (Reaches(nodes[i], nodes[parent]))
                continue;
            nodes[parent].Children.Add(nodes[i]);
            nested[i] = true;
        }
        var roots = new List<BoneNode>();
        for (var i = 0; i < bones.Count; i++)
        {
            if (!nested[i])
                roots.Add(nodes[i]);
        }
        return roots;
    }

    private static bool Reaches(BoneNode from, BoneNode target)
    {
        if (ReferenceEquals(from, target))
            return true;
        foreach (var child in from.Children)
        {
            if (Reaches(child, target))
                return true;
        }
        return false;
    }

    private void RefreshSlotMeshes()
    {
        _slotMeshes.Clear();
        _slotParseError = null;
        if (_armor is null)
            return;
        foreach (var slot in ArmorSlot.All)
        {
            var path = _armor.Get(slot.Id).ModelPath;
            if (string.IsNullOrWhiteSpace(path))
                continue;
            if (path == ArmorBox.PathToken)
            {
                _slotMeshes[slot.Id] = ArmorBox.Mesh;
                continue;
            }
            if (TestShapes.IsToken(path))
            {
                if (TestShapes.Mesh(path) is { } shape)
                    _slotMeshes[slot.Id] = shape;
                continue;
            }
            if (path == ArmorPaint.PathToken && _session.Projects.DirectoryPath is not null)
            {
                var painted = ArmorPaint.Load(_session.Projects.DirectoryPath, slot.Id);
                if (painted is not null)
                    _slotMeshes[slot.Id] = painted;
                continue;
            }
            var parsed = M2Parser.Parse(path);
            if (parsed.Mesh is not null)
                _slotMeshes[slot.Id] = parsed.Mesh;
            else if (slot.Id == _selectedSlot.Id)
                _slotParseError = parsed.Message;
        }
    }

    private void RefreshSlotFields()
    {
        OnPropertyChanged(nameof(SlotFollowsBody));
        OnPropertyChanged(nameof(PieceTextureChoices));
        OnPropertyChanged(nameof(HasPieceTextureChoices));
        OnPropertyChanged(nameof(SelectedPieceTexture));
        var state = _armor?.Get(_selectedSlot.Id) ?? ArmorSlotState.Empty;
        SlotPositionXText = Format(state.Position.X);
        SlotPositionYText = Format(state.Position.Y);
        SlotPositionZText = Format(state.Position.Z);
        SlotRotationXText = Format(state.RotationDegrees.X);
        SlotRotationYText = Format(state.RotationDegrees.Y);
        SlotRotationZText = Format(state.RotationDegrees.Z);
        SlotScaleXText = Format(state.Scale.X);
        SlotScaleYText = Format(state.Scale.Y);
        SlotScaleZText = Format(state.Scale.Z);
        if (_armor is null)
            SlotStatus = "Open a project to store armor slot offsets.";
        else if (_armor.LastError is not null)
            SlotStatus = _armor.LastError;
        else if (_slotParseError is not null)
            SlotStatus = _slotParseError;
        else
        {
            var model = state.ModelPath is null ? "No model on this slot." : state.ModelPath;
            SlotStatus = $"{_selectedSlot.Label} offset is stored in {_armor.StorePath}. {model} The source file is not written.";
        }
    }

    private bool TrySlot(string? text, string label, out float value)
    {
        if (MeshEditHistory.TryParseNumber(text, out value))
            return true;
        SlotStatus = $"{label} needs a number.";
        value = 0;
        return false;
    }

    public void StrokeMissed() => SlotStatus = "The pointer missed the model.";

    public void StrokeAt(Vector3 point, Vector3 normal, float distance, float viewHeight)
    {
        if (_drawOnModel)
            DrawArmorAt(point, normal);
        else if (_eraseOnModel)
            EraseAt(point, BrushRadius);
    }

    public void PaintAt(Vector3 point, Vector3 normal, float radius)
    {
        var stamp = ArmorPaint.Stamp(point, normal, radius);
        _slotMeshes.TryGetValue(_selectedSlot.Id, out var existing);
        if (existing is not null && existing.SourcePath != ArmorPaint.PathToken && existing.SourcePath != ArmorBox.PathToken)
            existing = null;
        if (existing?.SourcePath == ArmorBox.PathToken)
            existing = null;
        _slotMeshes[_selectedSlot.Id] = ArmorPaint.Merge(existing?.SourcePath == ArmorPaint.PathToken ? existing : null, stamp);
        if (!_showArmor)
        {
            _showArmor = true;
            OnPropertyChanged(nameof(ShowArmor));
        }
        SlotStatus = $"Drew a patch of radius {radius:0.###}. Zoom in to draw a smaller one. Preview armor shows it. The source model was not rewritten.";
        SceneChanged?.Invoke();
    }

    public void EraseAt(Vector3 point, float radius)
    {
        if (_mesh is null)
        {
            SlotStatus = "Load a model before erasing triangles.";
            return;
        }
        var positions = _drawPositions ?? _mesh.Positions;
        var indices = _drawIndices ?? _mesh.Indices;
        var before = _erased.Count;
        MeshErase.Collect(_erased, positions, indices, point, radius);
        ApplyGeosets();
        SlotStatus = _erased.Count == before
            ? "The brush did not cover a triangle. Zoom in and try again."
            : $"{_erased.Count} triangles are hidden. The source model was not rewritten.";
    }

    public void EndStroke()
    {
        EndArmorStroke();
        var directory = _session.Projects.DirectoryPath;
        if (_slotMeshes.TryGetValue(_selectedSlot.Id, out var painted) && painted.SourcePath == ArmorPaint.PathToken)
        {
            if (directory is null)
                SlotStatus = "The patch is on screen. It is not saved, because no project is open.";
            else
            {
                ArmorPaint.Save(directory, _selectedSlot.Id, painted);
                var current = _armor?.Get(_selectedSlot.Id) ?? ArmorSlotState.Empty;
                _armor?.Commit(_selectedSlot.Id, current with { ModelPath = ArmorPaint.PathToken });
                if (_slotMeshes.TryGetValue(_selectedSlot.Id, out var reloaded) && reloaded.SourcePath != ArmorPaint.PathToken)
                    _slotMeshes[_selectedSlot.Id] = painted;
                SlotStatus = $"The drawn armor is stored in the project. Radius follows the zoom. The source model was not rewritten.";
            }
        }
        if (directory is not null && _path is not null)
            MeshErase.Save(directory, _path, _erased);
        SceneChanged?.Invoke();
    }

    public void PreviewArmor()
    {
        if (!_showArmor)
        {
            _showArmor = true;
            OnPropertyChanged(nameof(ShowArmor));
        }
        SceneChanged?.Invoke();
        SlotStatus = _slotMeshes.Count == 0
            ? "Preview armor is on. Nothing is placed yet. Draw on the model, or place a starting box."
            : "Preview armor is on. Placed pieces are drawn with the model. The source model was not rewritten.";
    }

    public void ChooseAttach(string keyName)
    {
        var bone = _mesh?.Bones.FirstOrDefault(item => item.KeyName == keyName);
        if (bone is null)
        {
            SlotStatus = $"This model has no {keyName} key bone, so the attach point was not moved.";
            return;
        }
        if (!ReadSlot(out _, out _, out _, out var rx, out var ry, out var rz, out var sx, out var sy, out var sz))
            return;
        WriteSlot(bone.Pivot.X, bone.Pivot.Y, bone.Pivot.Z, rx, ry, rz, sx, sy, sz);
        SlotStatus = $"{_selectedSlot.Label} is attached at {keyName}, pivot {bone.Pivot.X:0.###}, {bone.Pivot.Y:0.###}, {bone.Pivot.Z:0.###}. Height, angle, and size change that placement. The source model was not rewritten.";
    }

    public void ShowTrackedPose(TrackedPose pose)
    {
        _drawPositions = pose.Positions;
        _drawNormals = pose.Normals;
        _trackedJoints = pose.Joints;
        _poseStamp++;
        OnPropertyChanged(nameof(DrawPositions));
        OnPropertyChanged(nameof(DrawNormals));
        OnPropertyChanged(nameof(PoseStamp));
        RebuildSkeleton();
        SceneChanged?.Invoke();
    }

    public SkeletonMark? SelectedSkeletonPoint
    {
        get => _selectedMark;
        set => SetProperty(ref _selectedMark, value);
    }

    public void AddSkeletonPoint()
    {
        if (_mesh is null)
        {
            FrameStatus = "Load a model before adding a skeleton point.";
            return;
        }
        var position = Vector3.Zero;
        var label = "Point";
        if (SelectedBone is not null)
        {
            var bone = _mesh.Bones.FirstOrDefault(item => item.Index == SelectedBone.Index);
            if (bone is not null)
            {
                position = bone.Pivot;
                label = bone.KeyName ?? $"Bone {bone.Index}";
            }
        }
        var mark = new SkeletonMark
        {
            Id = _marks.Count == 0 ? 1 : _marks.Max(item => item.Id) + 1,
            Name = label,
            X = position.X,
            Y = position.Y,
            Z = position.Z
        };
        _marks.Add(mark);
        SkeletonPoints.Add(mark);
        SelectedSkeletonPoint = mark;
        SaveMarks();
        RebuildSkeleton();
        SceneChanged?.Invoke();
        var kind = _path is not null && ( _path.EndsWith(".obj", StringComparison.OrdinalIgnoreCase) || _path.EndsWith(".stl", StringComparison.OrdinalIgnoreCase))
            ? "It becomes a bone when you use the body button. The source file is not rewritten."
            : "On an M2 it stays a marker and is not written into that file.";
        FrameStatus = $"Added skeleton point {mark.Name}. {kind}";
    }

    public void NudgeSkeletonPoint(int axis, float delta)
    {
        if (_selectedMark is null)
        {
            FrameStatus = "Select a skeleton point first.";
            return;
        }
        if (axis == 0)
            _selectedMark.X += delta;
        else if (axis == 1)
            _selectedMark.Y += delta;
        else
            _selectedMark.Z += delta;
        SaveMarks();
        RefreshMarkList();
        RebuildSkeleton();
        SceneChanged?.Invoke();
        FrameStatus = $"{_selectedMark.Name} is at {_selectedMark.X:0.###}, {_selectedMark.Y:0.###}, {_selectedMark.Z:0.###}. The source file was not rewritten.";
    }

    public void ParentSkeletonPoint()
    {
        if (_selectedMark is null)
        {
            FrameStatus = "Select a skeleton point first.";
            return;
        }
        var index = _marks.FindIndex(item => item.Id == _selectedMark.Id);
        if (index <= 0)
        {
            _selectedMark.ParentId = -1;
            SaveMarks();
            RefreshMarkList();
            RebuildSkeleton();
            FrameStatus = $"{_selectedMark.Name} is the first point, so it has no parent.";
            return;
        }
        _selectedMark.ParentId = _marks[index - 1].Id;
        SaveMarks();
        RefreshMarkList();
        RebuildSkeleton();
        SceneChanged?.Invoke();
        FrameStatus = $"{_selectedMark.Name} parents {_marks[index - 1].Name}. The source file was not rewritten.";
    }

    public void ClearSkeletonParent()
    {
        if (_selectedMark is null)
        {
            FrameStatus = "Select a skeleton point first.";
            return;
        }
        _selectedMark.ParentId = -1;
        SaveMarks();
        RefreshMarkList();
        RebuildSkeleton();
        SceneChanged?.Invoke();
        FrameStatus = $"{_selectedMark.Name} has no parent. The source file was not rewritten.";
    }

    public void DeleteSkeletonPoint()
    {
        if (_selectedMark is null)
        {
            FrameStatus = "Select a skeleton point first.";
            return;
        }
        RememberSkeleton();
        var id = _selectedMark.Id;
        var name = _selectedMark.Name;
        _marks.RemoveAll(item => item.Id == id);
        var cleared = 0;
        foreach (var mark in _marks)
        {
            if (mark.ParentId != id)
                continue;
            mark.ParentId = -1;
            cleared++;
        }
        _selectedMark = null;
        SaveMarks();
        RefreshMarkList();
        RebuildSkeleton();
        SceneChanged?.Invoke();
        FrameStatus = cleared == 0
            ? $"Removed {name}. The source file was not rewritten."
            : $"Removed {name}. {cleared} points that parented it now have no parent. The source file was not rewritten.";
    }

    public void NameSkeletonPoint(string name)
    {
        if (_selectedMark is null)
        {
            FrameStatus = "Select a skeleton point first.";
            return;
        }
        _selectedMark.Name = name;
        SaveMarks();
        RefreshMarkList();
        FrameStatus = KeyBoneNames.IdFor(name) is int
            ? $"{name} is a key-bone name. It is written onto the bone when an OBJ or STL becomes an M2."
            : $"{name} is not a key-bone name in the table, so the written bone has no key-bone id.";
    }

    private void LoadMarks()
    {
        _marks.Clear();
        _marks.AddRange(SkeletonMarks.Load(_session.Projects.DirectoryPath, _path));
        RefreshMarkList();
        RebuildSkeleton();
    }

    private void SaveMarks()
    {
        if (_path is null)
            return;
        var stored = SkeletonMarks.Save(_session.Projects.DirectoryPath, _path, _marks);
        if (stored is null)
            FrameStatus = "The skeleton point is on screen. It is not saved, because no project is open.";
    }

    private void RefreshMarkList()
    {
        var selected = _selectedMark?.Id;
        SkeletonPoints.Clear();
        foreach (var mark in _marks)
            SkeletonPoints.Add(mark);
        SelectedSkeletonPoint = _marks.FirstOrDefault(item => item.Id == selected);
    }

    private void RebuildSkeleton()
    {
        float[] boneLines;
        if (_mesh is null || _mesh.Bones.Count == 0)
        {
            _shownJoints = [];
            boneLines = SkeletonMarks.Lines([], [], _marks.Select(item => item.Position).ToArray());
        }
        else
        {
            Vector3[] joints;
            if (_trackedJoints is not null && _trackedJoints.Length == _mesh.Bones.Count)
                joints = _trackedJoints;
            else
            {
                var worlds = SkeletonPose.Worlds(_mesh, _adjustments);
                joints = new Vector3[worlds.Length];
                var radians = _turnDegrees * (MathF.PI / 180f);
                var cos = MathF.Cos(radians);
                var sin = MathF.Sin(radians);
                for (var i = 0; i < worlds.Length; i++)
                {
                    var joint = Vector3.Transform(_mesh.Bones[i].Pivot, worlds[i]);
                    joints[i] = new Vector3(joint.X * cos - joint.Y * sin, joint.X * sin + joint.Y * cos, joint.Z + _liftZ);
                }
            }
            boneLines = SkeletonMarks.Lines(_mesh.Bones, joints, _marks.Select(item => item.Position).ToArray());
            _shownJoints = joints;
        }
        var links = SkeletonMarks.Links(_marks);
        var extra = SkeletonEditLines();
        _skeletonLines = new float[boneLines.Length + links.Length + extra.Length];
        boneLines.CopyTo(_skeletonLines, 0);
        links.CopyTo(_skeletonLines, boneLines.Length);
        extra.CopyTo(_skeletonLines, boneLines.Length + links.Length);
        _skeletonStamp++;
        OnPropertyChanged(nameof(SkeletonLines));
        OnPropertyChanged(nameof(SkeletonStamp));
    }
}

public sealed class PropertiesViewModel : Tool
{
    private readonly StudioSession _session;
    private SelectionState _selection = new();
    private string _projectName = "";
    private string _raceIdText = "";
    private string _notes = "";
    private string _editStatus = "";
    private bool _canEditProject;
    private string? _raceDirectory;
    private ProjectRace? _race;
    private string _raceName = "";
    private string _raceDescription = "";
    private string _raceFaction = "";
    private string _raceMaleModel = "";
    private string _raceFemaleModel = "";
    private string _raceMaleModelHd = "";
    private string _raceFemaleModelHd = "";
    private string _modelDetailLabel = "Editing SD. Use as male body and Use as female body store the SD paths. HD paths are optional.";
    private string _raceIdDisplay = "";
    private string _newRaceIdText = "";
    private string _raceStatus = "";
    private bool _hasRace;
    private bool _raceMatchesOriginal;
    private string _raceChecklistSummary = "";

    public PropertiesViewModel(StudioSession session)
    {
        _session = session;
        Id = "Properties";
        Title = "Properties";
        CanClose = false;
        ApplyCommand = new RelayCommand(Apply);
        UndoRaceCommand = new RelayCommand(UndoRace, () => _race?.CanUndo == true);
        RedoRaceCommand = new RelayCommand(RedoRace, () => _race?.CanRedo == true);
        ChangeRaceIdCommand = new RelayCommand(ChangeRaceId);
        RefreshChecklistCommand = new RelayCommand(RebuildChecklist);
        EditSdCommand = new RelayCommand(() => SetDetail(false));
        EditHdCommand = new RelayCommand(() => SetDetail(true));
        _session.Selection.Changed += Refresh;
        _session.Projects.Changed += Refresh;
        _session.Projects.Changed += OnProjectChanged;
        _session.RaceFileChanged += OnRaceFileChanged;
        Refresh();
        ReloadRace();
    }

    public IRelayCommand ApplyCommand { get; }
    public IRelayCommand UndoRaceCommand { get; }
    public IRelayCommand RedoRaceCommand { get; }
    public IRelayCommand ChangeRaceIdCommand { get; }
    public IRelayCommand RefreshChecklistCommand { get; }
    public IRelayCommand EditSdCommand { get; }
    public IRelayCommand EditHdCommand { get; }
    public ObservableCollection<RaceFieldDiff> RaceDifferences { get; } = [];
    public ObservableCollection<RaceReadiness.RaceCheck> RaceChecklist { get; } = [];

    public string RaceChecklistSummary
    {
        get => _raceChecklistSummary;
        private set => SetProperty(ref _raceChecklistSummary, value);
    }

    public SelectionState Selection
    {
        get => _selection;
        private set => SetProperty(ref _selection, value);
    }

    public string ProjectName
    {
        get => _projectName;
        set => SetProperty(ref _projectName, value);
    }

    public string RaceIdText
    {
        get => _raceIdText;
        set => SetProperty(ref _raceIdText, value);
    }

    public string Notes
    {
        get => _notes;
        set => SetProperty(ref _notes, value);
    }

    public string EditStatus
    {
        get => _editStatus;
        private set => SetProperty(ref _editStatus, value);
    }

    public bool CanEditProject
    {
        get => _canEditProject;
        private set => SetProperty(ref _canEditProject, value);
    }

    private void Refresh()
    {
        Dispatcher.UIThread.Post(() =>
        {
            Selection = _session.Selection.Current;
            var project = _session.Projects.Current;
            CanEditProject = project is not null;
            if (project is null)
            {
                ProjectName = "";
                RaceIdText = "";
                Notes = "";
                EditStatus = "No project is open.";
                return;
            }
            ProjectName = project.Name;
            RaceIdText = project.ChrRacesId?.ToString() ?? "";
            Notes = project.Notes;
            EditStatus = _session.Projects.IsDirty
                ? "Project fields have unsaved edits. Save writes Project.json."
                : "Project fields match the last save.";
        });
    }

    private void Apply()
    {
        if (_session.Projects.Current is null)
        {
            EditStatus = "No project is open.";
            return;
        }
        int? raceId = null;
        var text = RaceIdText.Trim();
        if (text.Length > 0)
        {
            if (!int.TryParse(text, out var parsed) || parsed < 0)
            {
                EditStatus = "ChrRaces id must be a non-negative integer, or blank when it is unknown.";
                return;
            }
            raceId = parsed;
        }
        _session.Projects.UpdateFields(ProjectName, raceId, Notes);
        EditStatus = _session.Projects.IsDirty
            ? "Edits are in memory. Use Save to write Project.json."
            : "No field changed.";
    }

    public string RaceName
    {
        get => _raceName;
        private set => SetProperty(ref _raceName, value);
    }

    public string RaceDescription
    {
        get => _raceDescription;
        private set => SetProperty(ref _raceDescription, value);
    }

    public string RaceFaction
    {
        get => _raceFaction;
        private set => SetProperty(ref _raceFaction, value);
    }

    public string RaceMaleModel
    {
        get => _raceMaleModel;
        private set => SetProperty(ref _raceMaleModel, value);
    }

    public string RaceFemaleModel
    {
        get => _raceFemaleModel;
        private set => SetProperty(ref _raceFemaleModel, value);
    }

    public string RaceMaleModelHd
    {
        get => _raceMaleModelHd;
        private set => SetProperty(ref _raceMaleModelHd, value);
    }

    public string RaceFemaleModelHd
    {
        get => _raceFemaleModelHd;
        private set => SetProperty(ref _raceFemaleModelHd, value);
    }

    public string ModelDetailLabel
    {
        get => _modelDetailLabel;
        private set => SetProperty(ref _modelDetailLabel, value);
    }

    public bool EditingHd => _race is { IsLoaded: true, EditingHd: true };

    public string RaceIdDisplay
    {
        get => _raceIdDisplay;
        private set => SetProperty(ref _raceIdDisplay, value);
    }

    public string NewRaceIdText
    {
        get => _newRaceIdText;
        set => SetProperty(ref _newRaceIdText, value);
    }

    public string RaceStatus
    {
        get => _raceStatus;
        private set => SetProperty(ref _raceStatus, value);
    }

    public bool HasRace
    {
        get => _hasRace;
        private set => SetProperty(ref _hasRace, value);
    }

    public bool RaceMatchesOriginal
    {
        get => _raceMatchesOriginal;
        private set => SetProperty(ref _raceMatchesOriginal, value);
    }

    public void CommitRaceTexts(string name, string description, string faction, string male, string female, string maleHd, string femaleHd)
    {
        if (_race is not { IsLoaded: true })
            return;
        _race.SetField("name", name);
        _race.SetField("description", description);
        _race.SetField("faction", faction);
        _race.SetField("maleModel", male);
        _race.SetField("femaleModel", female);
        _race.SetField("maleModelHd", maleHd);
        _race.SetField("femaleModelHd", femaleHd);
    }

    private void SetDetail(bool hd)
    {
        if (_race is not { IsLoaded: true })
        {
            RaceStatus = "Open a race before choosing SD or HD.";
            return;
        }
        var text = hd ? ProjectRace.DetailHd : ProjectRace.DetailSd;
        if (!_race.Get("modelDetail").Equals(text, StringComparison.OrdinalIgnoreCase))
            _race.SetField("modelDetail", text);
        _session.NotifyRaceFileChanged();
    }

    private void OnProjectChanged()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_session.Projects.DirectoryPath != _raceDirectory)
                ReloadRace();
        });
    }

    private void OnRaceFileChanged() => Dispatcher.UIThread.Post(ReloadRace);

    private void ReloadRace()
    {
        if (_race is not null)
            _race.Changed -= OnRaceChanged;
        _raceDirectory = _session.Projects.DirectoryPath;
        var opened = ProjectRace.Open(_raceDirectory);
        _race = opened.IsLoaded || opened.LastError is not null ? opened : null;
        if (_race is { IsLoaded: true })
            _race.Changed += OnRaceChanged;
        NewRaceIdText = "";
        CopyRaceToFields();
    }

    private void OnRaceChanged() => Dispatcher.UIThread.Post(CopyRaceToFields);

    private void CopyRaceToFields()
    {
        HasRace = _race is { IsLoaded: true };
        if (_session.Projects.DirectoryPath is null)
            RaceStatus = "Open a project, then open a race from My Custom Races.";
        else if (_race?.LastError is not null)
            RaceStatus = _race.LastError;
        else if (!HasRace)
            RaceStatus = "No race is imported. Use Open in project on My Custom Races.";
        else
            RaceStatus = $"{_race!.PackageKey} is stored in Metadata/race.json. The library snapshot is unchanged.";

        RaceName = HasRace ? _race!.Get("name") : "";
        RaceDescription = HasRace ? _race!.Get("description") : "";
        RaceFaction = HasRace ? _race!.Get("faction") : "";
        RaceMaleModel = HasRace ? _race!.Get("maleModel") : "";
        RaceFemaleModel = HasRace ? _race!.Get("femaleModel") : "";
        RaceMaleModelHd = HasRace ? _race!.Get("maleModelHd") : "";
        RaceFemaleModelHd = HasRace ? _race!.Get("femaleModelHd") : "";
        ModelDetailLabel = HasRace
            ? _race!.DetailLabel
            : "Editing SD. Use as male body and Use as female body store the SD paths. HD paths are optional.";
        OnPropertyChanged(nameof(EditingHd));
        var storedId = HasRace ? _race!.Get("raceId") : "";
        RaceIdDisplay = storedId.Length > 0 ? storedId : HasRace ? "Unknown" : "";
        RaceDifferences.Clear();
        if (HasRace)
        {
            foreach (var diff in _race!.Differences())
                RaceDifferences.Add(diff);
        }
        RaceMatchesOriginal = HasRace && RaceDifferences.Count == 0;
        UndoRaceCommand.NotifyCanExecuteChanged();
        RedoRaceCommand.NotifyCanExecuteChanged();
        RebuildChecklist();
    }

    private void RebuildChecklist()
    {
        var lines = RaceReadiness.Check(_session.Projects.DirectoryPath);
        RaceChecklist.Clear();
        foreach (var line in lines)
            RaceChecklist.Add(line);
        RaceChecklistSummary = RaceReadiness.Summary(lines);
    }

    private void UndoRace() => _race?.Undo();

    private void RedoRace() => _race?.Redo();

    private void ChangeRaceId()
    {
        if (_race is not { IsLoaded: true })
        {
            RaceStatus = "Open a race into this project first.";
            return;
        }
        if (!int.TryParse(NewRaceIdText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) || id < 0)
        {
            RaceStatus = "Change race id needs a non-negative integer.";
            return;
        }
        if (!_race.ChangeRaceId(id))
            RaceStatus = "Race id is already " + _race.Get("raceId") + ".";
    }
}

public sealed class ConsoleViewModel : Tool
{
    private readonly LogService _log;

    public ConsoleViewModel(LogService log)
    {
        _log = log;
        Id = "Console";
        Title = "Console";
        CanClose = false;
        ClearCommand = new RelayCommand(log.ClearView);
        OpenLogCommand = new RelayCommand(OpenLog);
    }

    public ObservableCollection<LogLine> Lines => _log.Lines;
    public IRelayCommand ClearCommand { get; }
    public IRelayCommand OpenLogCommand { get; }

    private void OpenLog()
    {
        if (!File.Exists(AppPaths.LogFile))
        {
            _log.Warn("The log file does not exist yet.");
            return;
        }
        Process.Start(new ProcessStartInfo(AppPaths.LogFile) { UseShellExecute = true });
    }
}

public sealed class LogsViewModel : Tool
{
    private readonly StudioSession _session;
    private string _preview = "Select a log file.";
    private string? _selectedFile;

    public LogsViewModel(StudioSession session)
    {
        _session = session;
        Id = "Logs";
        Title = "Logs";
        CanClose = false;
        RefreshCommand = new RelayCommand(Reload);
        OpenFolderCommand = new RelayCommand(OpenFolder);
        _session.Projects.Changed += Reload;
        Reload();
    }

    public ObservableCollection<string> Files { get; } = [];
    public IRelayCommand RefreshCommand { get; }
    public IRelayCommand OpenFolderCommand { get; }

    public string? SelectedFile
    {
        get => _selectedFile;
        set
        {
            if (!SetProperty(ref _selectedFile, value))
                return;
            Preview = string.IsNullOrWhiteSpace(value) || !File.Exists(value)
                ? "Select a log file."
                : Tail(value);
        }
    }

    public string Preview
    {
        get => _preview;
        private set => SetProperty(ref _preview, value);
    }

    private void Reload()
    {
        Dispatcher.UIThread.Post(() =>
        {
            Files.Clear();
            AddLogs(AppPaths.LogDirectory);
            var project = _session.Projects.DirectoryPath;
            if (project is not null)
                AddLogs(Path.Combine(project, "Logs"));
            if (Files.Count == 0)
                Preview = "No log files yet.";
        });
    }

    private void AddLogs(string directory)
    {
        if (!Directory.Exists(directory))
            return;
        foreach (var file in Directory.EnumerateFiles(directory, "*.log").OrderBy(f => f))
            Files.Add(file);
    }

    private static string Tail(string path)
    {
        var lines = File.ReadLines(path).TakeLast(200);
        return string.Join(Environment.NewLine, lines);
    }

    private void OpenFolder()
    {
        var folder = _session.Projects.DirectoryPath is null
            ? AppPaths.LogDirectory
            : Path.Combine(_session.Projects.DirectoryPath, "Logs");
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        _session.Log.Info($"Opened log folder {folder}.");
    }
}
