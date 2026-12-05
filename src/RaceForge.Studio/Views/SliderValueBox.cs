using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace RaceForge.Studio.Views;

/// <summary>
/// The value beside a slider, which can also be typed: it shows the slider's label (12%, 45°) and, once clicked,
/// the plain number to edit. What is typed moves the slider at once (kept inside its range); Esc puts back the value
/// from before the box was clicked.
/// It works on the Slider in the same Grid, so a slider row only swaps its label TextBlock for this box.
/// </summary>
public sealed partial class SliderValueBox : TextBox
{
    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<SliderValueBox, string?>(nameof(Label));

    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(TextBox);

    private Slider? Slider => (Parent as Panel)?.Children.OfType<Slider>().FirstOrDefault();

    private double _before;
    private bool _selectOnRelease;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == LabelProperty && !IsKeyboardFocusWithin)
            Text = Label;
        else if (change.Property == TextProperty && IsKeyboardFocusWithin && Slider is { } slider && Parse(Text) is { } typed)
            slider.Value = Fit(slider, typed);
    }

    protected override void OnGotFocus(GotFocusEventArgs e)
    {
        base.OnGotFocus(e);
        if (Slider is { } slider)
        {
            _before = slider.Value;
            Text = Plain(slider.Value, slider.SmallChange);
        }
        SelectAll();
        // A click puts the caret where it lands after focus, so select the number again once the button is up.
        _selectOnRelease = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_selectOnRelease)
        {
            _selectOnRelease = false;
            SelectAll();
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            _selectOnRelease = false; // dragging selects part of the number on purpose
    }

    protected override void OnLostFocus(RoutedEventArgs e)
    {
        Commit();
        base.OnLostFocus(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Commit();
            SelectAll();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape)
        {
            if (Slider is { } slider)
            {
                slider.Value = _before;
                Text = Plain(_before, slider.SmallChange);
            }
            SelectAll();
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    private void Commit()
    {
        if (Slider is { } slider && Parse(Text) is { } typed)
            slider.Value = Fit(slider, typed);
        Text = IsKeyboardFocusWithin && Slider is { } now ? Plain(now.Value, now.SmallChange) : Label;
    }

    private static double Fit(Slider slider, double typed)
    {
        if (slider.IsSnapToTickEnabled && slider.TickFrequency > 0)
            typed = Math.Round(typed / slider.TickFrequency) * slider.TickFrequency;
        return Math.Clamp(typed, slider.Minimum, slider.Maximum);
    }

    /// <summary>The first number in what was typed: "12", "12%", "-45°", "0,5" or "0.5". Null when there is none.</summary>
    public static double? Parse(string? text)
    {
        var match = NumberPattern().Match(text ?? "");
        return match.Success && double.TryParse(match.Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    private static string Plain(double value, double step) =>
        Math.Round(value, step > 0 && step < 1 ? 2 : 0).ToString("0.##", CultureInfo.CurrentCulture);

    [GeneratedRegex(@"-?\d+(?:[.,]\d+)?")]
    private static partial Regex NumberPattern();
}
