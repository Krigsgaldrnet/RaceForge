using System.Diagnostics;
using RaceForge.Studio.Services;
using RaceForge.Studio.Views.Dialogs;

namespace RaceForge.Studio.ViewModels;

/// <summary>The language picker at the top right. Text is swapped as each control loads, so a new language shows after a restart.</summary>
public sealed partial class MainWindowViewModel
{
    private Translations.Language? _language;

    public IReadOnlyList<Translations.Language> Languages => Translations.Languages;

    /// <summary>True once the user chose to restart for a new language; the window starts the new copy when it has closed.</summary>
    public bool RestartOnClose { get; set; }

    public Translations.Language SelectedLanguage
    {
        get => _language ??= Languages.FirstOrDefault(language => language.Code == Translations.Current) ?? Languages[0];
        set
        {
            if (value is null || value == SelectedLanguage)
                return;
            _language = value;
            OnPropertyChanged();
            _ = ChangeLanguageAsync(value);
        }
    }

    private async Task ChangeLanguageAsync(Translations.Language language)
    {
        _session.Settings.Current.Language = language.Code;
        _session.Settings.Save(_session.Settings.Current);
        _session.Log.Info($"Language set to {language.Name}.");
        if (_owner is null || language.Code == Translations.Current)
            return;
        // Asked in the language just picked, so the person can read it.
        var text = Translations.Build(language.Code);
        string In(string english) => text.TryGetValue(english, out var local) ? local : english;
        var ask = new ConfirmWindow(language.Name, In("Restart RaceForge Studio now to show it in this language?"), In("Restart now"), In("Later"));
        await ask.ShowDialog(_owner);
        if (!ask.Accepted)
            return;
        RestartOnClose = true;
        _owner.Close();
    }

    /// <summary>Starts a new copy that waits for this one to exit (see Program, --after), so the MCP pipe moves over to it.</summary>
    public static void StartNewCopy()
    {
        if (Environment.ProcessPath is { } exe)
            Process.Start(new ProcessStartInfo(exe, $"--after {Environment.ProcessId}") { UseShellExecute = true });
    }
}
