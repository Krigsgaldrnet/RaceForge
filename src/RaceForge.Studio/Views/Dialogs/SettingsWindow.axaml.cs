using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using RaceForge.Studio.Models;
using RaceForge.Studio.Services;

namespace RaceForge.Studio.Views.Dialogs;

public partial class SettingsWindow : Window
{
    public AppSettings? Result { get; private set; }

    public SettingsWindow()
    {
        InitializeComponent();
    }

    public SettingsWindow(AppSettings current) : this()
    {
        ClientBox.Text = current.WowClientPath ?? "";
        ExportClientBox.Text = current.WowExportClientPath ?? "";
        ServerBox.Text = current.WowServerPath ?? "";
        ProjectsBox.Text = current.ProjectsDirectory ?? "";
        AssetsBox.Text = current.AssetDirectory ?? "";
        TooltipsBox.IsChecked = current.ShowTooltips;
        DiscordBox.IsChecked = current.DiscordStatus;
        LanguageBox.ItemsSource = Translations.Languages;
        LanguageBox.SelectedItem = Translations.Languages.First(language => language.Code == Translations.Resolve(current.Language));
    }

    private async void OnBrowseClient(object? sender, RoutedEventArgs e) =>
        await PickInto(ClientBox, "WoW client to load models from");

    private async void OnBrowseExportClient(object? sender, RoutedEventArgs e) =>
        await PickInto(ExportClientBox, "3.3.5 client to export races into");

    private async void OnBrowseServer(object? sender, RoutedEventArgs e) =>
        await PickInto(ServerBox, "WoW server to export races into");

    private async void OnBrowseProjects(object? sender, RoutedEventArgs e) =>
        await PickInto(ProjectsBox, "Default project directory");

    private async void OnBrowseAssets(object? sender, RoutedEventArgs e) =>
        await PickInto(AssetsBox, "Local asset folder");

    private async Task PickInto(TextBox box, string title)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false
        });
        if (folders.Count > 0)
            box.Text = folders[0].Path.LocalPath;
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        Result = new AppSettings
        {
            WowClientPath = ResolveSource(BlankToNull(ClientBox.Text)),
            WowExportClientPath = ClientInstall.ResolveClientPath(BlankToNull(ExportClientBox.Text)),
            WowServerPath = PlayablePatch.ResolveServerPath(BlankToNull(ServerBox.Text)),
            ProjectsDirectory = BlankToNull(ProjectsBox.Text),
            AssetDirectory = BlankToNull(AssetsBox.Text),
            ShowTooltips = TooltipsBox.IsChecked != false,
            DiscordStatus = DiscordBox.IsChecked != false,
            Language = (LanguageBox.SelectedItem as Translations.Language)?.Code
        };
        Close();
    }

    private static string? BlankToNull(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static string? ResolveSource(string? path) =>
        CascLocalService.HasBuildInfo(path) ? path : ClientInstall.ResolveClientPath(path);
}
