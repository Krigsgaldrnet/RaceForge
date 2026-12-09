using Dock.Model.Mvvm.Controls;

namespace RaceForge.Studio.ViewModels;

/// <summary>
/// The editing tabs for the model in the viewport. It is its own dock tool so the 3D view
/// keeps the whole document area. Every tab binds to the same ViewportViewModel.
/// </summary>
public sealed class InspectorViewModel : Tool
{
    public InspectorViewModel(ViewportViewModel viewport)
    {
        Viewport = viewport;
        Id = "Inspector";
        Title = RaceForge.Studio.Services.Translations.T("Inspector");
        CanClose = false;
    }

    public ViewportViewModel Viewport { get; }
}
