using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace RaceForge.Studio.Views.Dialogs;

public partial class NewProjectWindow : Window
{
    public string? ProjectName { get; private set; }
    public string? ParentDirectory { get; private set; }
    public int? ChrRacesId { get; private set; }
    public string? Notes { get; private set; }
    public bool Accepted { get; private set; }

    public NewProjectWindow()
    {
        InitializeComponent();
    }

    public NewProjectWindow(string? name, string? parent, int? chrRacesId, string? notes) : this()
    {
        NameBox.Text = name ?? "";
        FolderBox.Text = parent ?? "";
        RaceIdBox.Text = chrRacesId?.ToString() ?? "";
        NotesBox.Text = notes ?? "";
    }

    private async void OnBrowse(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose the parent folder",
            AllowMultiple = false
        });
        if (folders.Count > 0)
            FolderBox.Text = folders[0].Path.LocalPath;
    }

    private void OnCancel(object? sender, RoutedEventArgs e)
    {
        Accepted = false;
        Close();
    }

    private void OnCreate(object? sender, RoutedEventArgs e)
    {
        ErrorText.Text = "";
        var name = NameBox.Text?.Trim() ?? "";
        var folder = FolderBox.Text?.Trim() ?? "";
        if (name.Length == 0)
        {
            ErrorText.Text = "Enter a project name.";
            return;
        }
        if (folder.Length == 0)
        {
            ErrorText.Text = "Choose a parent folder.";
            return;
        }
        int? raceId = null;
        var raceText = RaceIdBox.Text?.Trim() ?? "";
        if (raceText.Length > 0)
        {
            if (!int.TryParse(raceText, out var parsed) || parsed < 0)
            {
                ErrorText.Text = "ChrRaces id must be a non-negative integer, or blank when it is unknown.";
                return;
            }
            raceId = parsed;
        }
        ProjectName = name;
        ParentDirectory = folder;
        ChrRacesId = raceId;
        Notes = NotesBox.Text ?? "";
        Accepted = true;
        Close();
    }
}
