using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using RaceForge.Studio.Models;
using RaceForge.Studio.Services;
using RaceForge.Studio.ViewModels;

namespace RaceForge.Studio.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, DragOver);
        AddHandler(DragDrop.DropEvent, Drop);
        Opened += (_, _) =>
        {
            if (DataContext is MainWindowViewModel viewModel)
                viewModel.Attach(this);
            Dispatcher.UIThread.Post(OpenRequestedModel, DispatcherPriority.Background);
        };
        Closing += OnClosing;
    }

    private bool _allowClose;
    private bool _askingToSave;

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_allowClose)
            return;
        if (_askingToSave || DataContext is not MainWindowViewModel viewModel || !viewModel.ProjectDirty)
        {
            if (_askingToSave)
                e.Cancel = true;
            return;
        }
        e.Cancel = true;
        _askingToSave = true;
        try
        {
            if (await viewModel.ConfirmCloseAsync())
            {
                _allowClose = true;
                Close();
            }
        }
        finally
        {
            _askingToSave = false;
        }
    }

    private void OpenRequestedModel()
    {
        var project = App.OpenProjectPath;
        if (!string.IsNullOrWhiteSpace(project))
        {
            var opened = App.Session.Projects.Open(project);
            App.Session.Log.Info(opened.Message);
        }
        var path = App.OpenModelPath;
        if (string.IsNullOrWhiteSpace(path))
            return;
        App.Session.Selection.Select(new SelectionState
        {
            Kind = SelectionKind.Path,
            Title = Path.GetFileName(path),
            FullPath = path
        });
        App.Session.Log.Info("Opened " + path);
    }

    private void DragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Drop(object? sender, DragEventArgs e)
    {
        var paths = new List<string>();
        foreach (var item in e.DataTransfer.TryGetFiles() ?? [])
        {
            if (item.TryGetLocalPath() is string path && path.Length > 0)
                paths.Add(path);
        }
        FileDrop.Accept(App.Session, paths);
        e.Handled = true;
    }
}
