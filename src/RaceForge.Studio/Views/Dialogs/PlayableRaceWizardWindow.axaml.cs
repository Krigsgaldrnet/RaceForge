using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using RaceForge.Studio.Services;

namespace RaceForge.Studio.Views.Dialogs;

public partial class PlayableRaceWizardWindow : Window
{
    private readonly PlayableRaceWizard _wizard;
    private readonly StudioSession _session;
    private readonly string? _startProject;
    private readonly string? _currentModel;
    private int _step;

    public PlayableRaceWizardWindow()
        : this(App.Session)
    {
    }

    public PlayableRaceWizardWindow(StudioSession session)
    {
        _wizard = new PlayableRaceWizard(session);
        _session = session;
        _startProject = session.Projects.DirectoryPath;
        _currentModel = session.CurrentModelPath is { } model && File.Exists(model) ? model : null;
        InitializeComponent();
        if (_startProject is not null)
        {
            // Edits are stored in the project, so keeping it is what carries them into the race.
            KeepMode.Content = $"Keep the open project ({Path.GetFileName(_startProject.TrimEnd(Path.DirectorySeparatorChar))})";
            KeepMode.IsVisible = true;
            KeepMode.IsChecked = true;
        }
        if (_currentModel is not null)
        {
            UseCurrentBox.IsVisible = true;
            UseCurrentBox.IsChecked = true;
            UseCurrentHint.IsVisible = true;
            UseCurrentHint.Text = $"{Path.GetFileName(_currentModel)} is the male body, and its paint, drawn armor, placed pieces, assets, effects, pose, and animations stay with it, because they are stored in the project under that model. Uncheck to choose a file instead.";
            MaleBox.Text = _currentModel;
        }
        ShowStep();
    }

    private void ShowStep()
    {
        ErrorText.Text = "";
        ProjectStep.IsVisible = _step == 0;
        RaceStep.IsVisible = _step == 1;
        ModelStep.IsVisible = _step == 2;
        SoundStep.IsVisible = _step == 3;
        ExportStep.IsVisible = _step == 4;
        SkipButton.IsVisible = _step == 3;
        NextButton.Content = _step == 4 ? "Export" : "Next";
        StepTitle.Text = _step switch
        {
            0 => "1. Create or open a project",
            1 => "2. Race name and faction",
            2 => "3. Male model",
            3 => "4. Death sound",
            _ => "5. Export"
        };
        StepHint.Text = _step switch
        {
            0 => "Creates a new project folder, or opens one that already has Project.json.",
            1 => "Stores the name and faction you type. Race id stays unset when the box is blank. This does not copy a library race.",
            2 => "The file has to be on disk. A missing path leaves this step incomplete.",
            3 => "Optional. Skip leaves death unassigned. A chosen wav uses the existing sound assignment.",
            _ => "Runs the existing project export. The result is Failed or Ok, followed by validation.txt."
        };
    }

    private void Next(object? sender, RoutedEventArgs e)
    {
        ErrorText.Text = "";
        var result = _step switch
        {
            0 => ApplyProject(),
            1 => ApplyRace(),
            2 => ApplyModel(),
            3 => ApplySound(),
            _ => null
        };
        if (_step == 4)
        {
            var exported = _wizard.Export();
            ReportBox.Text = PlayableRaceWizard.ValidationReport(exported);
            return;
        }
        if (result is { Ok: false })
        {
            ErrorText.Text = result.Message;
            return;
        }
        _step++;
        ShowStep();
    }

    private void Skip(object? sender, RoutedEventArgs e)
    {
        if (_step != 3)
            return;
        var skipped = _wizard.SkipDeathSound();
        if (!skipped.Ok)
        {
            ErrorText.Text = skipped.Message;
            return;
        }
        _step++;
        ShowStep();
    }

    private void Back(object? sender, RoutedEventArgs e)
    {
        if (_step == 0)
            return;
        _step--;
        ShowStep();
    }

    private void CloseWindow(object? sender, RoutedEventArgs e) => Close();

    private Models.OperationResult ApplyModel()
    {
        if (UseCurrentBox.IsChecked != true || _currentModel is null)
            return _wizard.SetMaleModel(MaleBox.Text?.Trim() ?? "");
        if (_startProject is null || !string.Equals(Path.GetFullPath(_startProject), Path.GetFullPath(_session.Projects.DirectoryPath ?? ""), StringComparison.OrdinalIgnoreCase))
            return new Models.OperationResult(false, "The changes to the model in the 3D view are stored in the project that was open before. Go Back and choose Keep the open project, or uncheck the box and choose a file.");
        return _wizard.SetMaleModel(_currentModel);
    }

    private Models.OperationResult ApplyProject()
    {
        if (KeepMode.IsChecked == true && _startProject is not null)
            return new Models.OperationResult(true, "The open project is kept.");
        var folder = FolderBox.Text?.Trim() ?? "";
        if (OpenMode.IsChecked == true)
            return _wizard.OpenProject(folder);
        return _wizard.CreateProject(ProjectNameBox.Text?.Trim() ?? "", folder);
    }

    private Models.OperationResult ApplyRace()
    {
        int? raceId = null;
        var text = RaceIdBox.Text?.Trim() ?? "";
        if (text.Length > 0)
        {
            if (!int.TryParse(text, out var parsed) || parsed < 0)
                return new Models.OperationResult(false, "Race id must be a non-negative integer, or blank to leave it unset.");
            raceId = parsed;
        }
        return _wizard.SetRace(RaceNameBox.Text ?? "", FactionBox.Text ?? "", raceId);
    }

    private Models.OperationResult ApplySound()
    {
        var path = SoundBox.Text?.Trim() ?? "";
        if (path.Length == 0)
            return _wizard.SkipDeathSound();
        return _wizard.AssignDeathSound(path);
    }

    private async void BrowseFolder(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = OpenMode.IsChecked == true ? "Open a project folder" : "Choose the parent folder",
            AllowMultiple = false
        });
        if (folders.Count > 0)
            FolderBox.Text = folders[0].Path.LocalPath;
    }

    private async void BrowseModel(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Male model",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("M2 or MDX") { Patterns = ["*.m2", "*.mdx"] }]
        });
        if (files.Count > 0)
            MaleBox.Text = files[0].TryGetLocalPath();
    }

    private async void BrowseSound(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Death sound",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Wav") { Patterns = ["*.wav"] }]
        });
        if (files.Count > 0)
            SoundBox.Text = files[0].TryGetLocalPath();
    }
}
