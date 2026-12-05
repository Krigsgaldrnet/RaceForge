using Avalonia.Controls;
using Avalonia.Interactivity;
using RaceForge.Studio.ViewModels;

namespace RaceForge.Studio.Views;

public partial class PropertiesView : UserControl
{
    public PropertiesView()
    {
        InitializeComponent();
    }

    private void CommitRace(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not PropertiesViewModel viewModel)
            return;
        viewModel.CommitRaceTexts(
            RaceNameBox.Text ?? "",
            RaceDescriptionBox.Text ?? "",
            RaceFactionBox.Text ?? "",
            RaceMaleBox.Text ?? "",
            RaceFemaleBox.Text ?? "",
            RaceMaleHdBox.Text ?? "",
            RaceFemaleHdBox.Text ?? "");
    }
}
