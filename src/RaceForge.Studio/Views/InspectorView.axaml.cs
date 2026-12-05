using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using RaceForge.Studio.ViewModels;

namespace RaceForge.Studio.Views;

public partial class InspectorView : UserControl
{
    public InspectorView()
    {
        InitializeComponent();
    }

    private ViewportViewModel? Model => DataContext as ViewportViewModel;

    private void FrameBone(object? sender, RoutedEventArgs e) => Model?.FrameSelectedBone();

    private void CommitEdit(object? sender, RoutedEventArgs e)
    {
        Model?.CommitTexts(PosX.Text, PosY.Text, PosZ.Text, RotX.Text, RotY.Text, RotZ.Text, ScaleX.Text, ScaleY.Text, ScaleZ.Text);
    }

    private void CommitBone(object? sender, RoutedEventArgs e)
    {
        Model?.CommitBonePose(BoneRotX.Text, BoneRotY.Text, BoneRotZ.Text, BonePosX.Text, BonePosY.Text, BonePosZ.Text);
    }

    private void CommitSlot(object? sender, RoutedEventArgs e)
    {
        Model?.CommitSlotTexts(
            SlotPosX.Text, SlotPosY.Text, SlotPosZ.Text,
            SlotRotX.Text, SlotRotY.Text, SlotRotZ.Text,
            SlotScaleX.Text, SlotScaleY.Text, SlotScaleZ.Text);
    }

    private void CommitEditKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        CommitEdit(sender, e);
        e.Handled = true;
    }

    private void CommitBoneKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        CommitBone(sender, e);
        e.Handled = true;
    }

    private void CommitSlotKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        CommitSlot(sender, e);
        e.Handled = true;
    }

    private void BrowseSlotModel(object? sender, RoutedEventArgs e)
    {
        if (Model is not { } model)
            return;
        ArmorPickerCard.BringIntoView();
        model.ArmorPicker.SearchCommand.Execute(null);
    }

    private async void LoadSlotModel(object? sender, RoutedEventArgs e)
    {
        var model = Model;
        if (model is null || !model.CanEditSlots)
            return;
        var path = await Pick("Armor piece model", "M2 or MDX", ["*.m2", "*.mdx"]);
        if (path is not null)
            model.LoadSlotModel(path);
    }

    private async void ChooseSound(object? sender, RoutedEventArgs e)
    {
        var model = Model;
        if (model is null || !model.CanAssignSound)
            return;
        var path = await Pick("Sound", "Wav or ogg", ["*.wav", "*.ogg"]);
        if (path is not null)
            model.AssignSound(path);
    }

    private async void AddAssetFile(object? sender, RoutedEventArgs e)
    {
        var path = await Pick("Asset model", "M2, OBJ, or STL", ["*.m2", "*.obj", "*.stl"], CacheFolder());
        if (path is not null)
            Model?.AddAssetFile(path);
    }

    private async void ChooseDonor(object? sender, RoutedEventArgs e)
    {
        var path = await Pick("Model to take the skeleton from", "M2", ["*.m2"], CacheFolder());
        if (path is not null)
            Model?.BorrowSkeletonFrom(path);
    }

    private static string? CacheFolder()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RaceForgeStudio", "casc-cache");
        return Directory.Exists(folder) ? folder : null;
    }

    private async void OpenChr(object? sender, RoutedEventArgs e)
    {
        var path = await Pick("WoW Model Viewer character", "WMV character", ["*.chr"]);
        if (path is not null && Model is not null)
            await Model.ImportChrAsync(path);
    }

    private async void OpenSpellSql(object? sender, RoutedEventArgs e)
    {
        var path = await Pick("Server SQL", "SQL", ["*.sql"]);
        if (path is not null)
            Model?.ReadSpellFile(path, true);
    }

    private async void OpenSpellDbc(object? sender, RoutedEventArgs e)
    {
        var path = await Pick("Client DBC or DB2", "DBC or DB2", ["*.dbc", "*.db2"]);
        if (path is not null)
            Model?.ReadSpellFile(path, false);
    }

    private async void ChooseStampImage(object? sender, RoutedEventArgs e)
    {
        var path = await Pick("Image to stamp on the model", "Images", ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp", "*.blp"]);
        if (path is not null)
            Model?.LoadStampImage(path);
    }

    private async Task<string?> Pick(string title, string kind, string[] patterns, string? startFolder = null)
    {
        var top = TopLevel.GetTopLevel(this);
        if (top is null)
            return null;
        var start = startFolder is null ? null : await top.StorageProvider.TryGetFolderFromPathAsync(startFolder);
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            SuggestedStartLocation = start,
            FileTypeFilter = [new FilePickerFileType(kind) { Patterns = patterns }]
        });
        if (files.Count == 0)
            return null;
        var path = files[0].TryGetLocalPath();
        return string.IsNullOrWhiteSpace(path) ? null : path;
    }
}
