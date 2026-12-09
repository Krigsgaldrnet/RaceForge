using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using RaceForge.Studio.Services;
using RaceForge.Studio.ViewModels;
using RaceForge.Studio.Views;

namespace RaceForge.Studio;

public partial class App : Application
{
    public static StudioSession Session { get; } = new();
    public static string? OpenModelPath { get; set; }
    public static string? OpenProjectPath { get; set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        try
        {
            Session.Start();
        }
        catch (Exception ex)
        {
            Session.Log.Error("Startup failed: " + ex);
            throw;
        }

        RaceForge.Studio.Services.Translations.Use(RaceForge.Studio.Services.Translations.Resolve(Session.Settings.Current.Language));
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow
            {
                DataContext = new MainWindowViewModel(Session)
            };
            Session.Log.Info("Main window created.");
            RaceForge.Studio.Services.McpHost.Start(Session);
            RaceForge.Studio.Services.DiscordPresence.Enable(Session.Settings.Current.DiscordStatus, Session.Log.Info);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
