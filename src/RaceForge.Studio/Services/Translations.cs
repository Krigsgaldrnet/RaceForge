using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;

namespace RaceForge.Studio.Services;

/// <summary>
/// The interface in the chosen language. Localization/en.json numbers every label, button, menu, hint and tooltip of
/// the views; each other language file gives the same numbers in its language. As each control appears, its English text
/// is swapped for the translation, so the views keep plain English and nothing has to be bound. Text the app writes
/// while it runs (status lines, the log, Help) stays English.
/// </summary>
public static class Translations
{
    public sealed record Language(string Code, string Name)
    {
        public override string ToString() => Name;
    }

    public static IReadOnlyList<Language> Languages { get; } =
    [
        new("en", "English"),
        new("fr", "Français"),
        new("de", "Deutsch"),
        new("es", "Español"),
        new("it", "Italiano"),
        new("pt-BR", "Português (Brasil)"),
        new("ru", "Русский"),
        new("uk", "Українська"),
        new("sv", "Svenska"),
        new("nb", "Norsk"),
        new("da", "Dansk"),
        new("zh", "中文"),
        new("ja", "日本語"),
        new("ar", "العربية")
    ];

    private static Dictionary<string, string> _map = new(StringComparer.Ordinal);

    public static string Current { get; private set; } = "en";

    /// <summary>The language for a setting: the stored one, else Windows' own when it is offered, else English.</summary>
    public static string Resolve(string? setting)
    {
        if (!string.IsNullOrWhiteSpace(setting) && Languages.Any(language => language.Code == setting))
            return setting;
        var culture = CultureInfo.CurrentUICulture;
        if (culture.Name == "pt-BR")
            return "pt-BR";
        var two = culture.TwoLetterISOLanguageName is "no" or "nn" ? "nb" : culture.TwoLetterISOLanguageName;
        return Languages.Any(language => language.Code == two && two != "pt-BR") ? two : "en";
    }

    /// <summary>Loads a language and starts translating controls as they load. Call once, before the main window.</summary>
    public static void Use(string code)
    {
        Current = code;
        _map = Build(code);
        if (_map.Count > 0)
            Control.LoadedEvent.AddClassHandler<Control>((control, _) => Apply(control), RoutingStrategies.Direct);
    }

    /// <summary>English text to the language's text, for every number both files have.</summary>
    public static Dictionary<string, string> Build(string code)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (code == "en")
            return map;
        var english = Read("en");
        var local = Read(code);
        foreach (var (id, text) in english)
        {
            if (local.TryGetValue(id, out var translated) && translated.Length > 0)
                map.TryAdd(text, translated);
        }
        return map;
    }

    public static Dictionary<string, string> Read(string code)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"RaceForge.Studio.Localization.{code}.json");
        return stream is null ? [] : JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
    }

    /// <summary>The text in the current language, or the English text when it has no translation.</summary>
    public static string T(string english) => _map.TryGetValue(english, out var text) ? text : english;

    private static void Apply(Control control)
    {
        Swap(control, ToolTip.TipProperty);
        switch (control)
        {
            case TextBlock block:
                Swap(block, TextBlock.TextProperty);
                break;
            case TextBox box:
                Swap(box, TextBox.WatermarkProperty);
                break;
            case ComboBox combo:
                Swap(combo, ComboBox.PlaceholderTextProperty);
                break;
            case HeaderedSelectingItemsControl menu:
                Swap(menu, HeaderedSelectingItemsControl.HeaderProperty);
                break;
            case HeaderedContentControl headered:
                Swap(headered, HeaderedContentControl.HeaderProperty);
                Swap(headered, ContentControl.ContentProperty);
                break;
            case Window window:
                Swap(window, Window.TitleProperty);
                break;
            case ContentControl content:
                Swap(content, ContentControl.ContentProperty);
                break;
        }
    }

    // shortcut: a bound value that happens to equal an English label is translated too; none do today.
    private static void Swap(AvaloniaObject target, AvaloniaProperty property)
    {
        if (target.GetValue(property) is string text && _map.TryGetValue(text, out var translated))
            target.SetCurrentValue(property, translated);
    }
}
