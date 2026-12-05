using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Darwinbots.Desktop.Controls;

/// <summary>A bounded decimal setting: slide to explore, use arrows for one fine
/// step, or select the displayed number to enter an exact value.</summary>
public sealed class SettingSlider : NumericUpDown
{
    public static readonly StyledProperty<bool> WholeNumbersProperty =
        AvaloniaProperty.Register<SettingSlider, bool>(nameof(WholeNumbers));
    public bool WholeNumbers { get => GetValue(WholeNumbersProperty); set => SetValue(WholeNumbersProperty, value); }

    private Slider? _track;
    private Button? _readout;
    private TextBox? _entry;
    private bool _syncing;
    private (decimal Minimum, decimal Maximum)? _usualLimits;

    // Imported worlds may have valid values outside the range offered by new
    // presets. Expand this slider to the real saved value; never move the value
    // to the usual range just because a settings panel was opened.
    public void LoadTrusted(decimal value)
    {
        _usualLimits ??= (Minimum, Maximum);
        Minimum = Math.Min(_usualLimits.Value.Minimum, value);
        Maximum = Math.Max(_usualLimits.Value.Maximum, value);
        SetCurrentValue(ValueProperty, (decimal?)value);
    }
    private decimal FineStep => Math.Clamp(Increment, 0.000000001m, 1m);

    public SettingSlider()
    {
        // NumericUpDown tabs into its text box. This template hides that box:
        // the slider itself is the Tab stop and owns the fine-adjustment keys.
        IsTabStop = true;
        AddHandler(PointerPressedEvent, (_, _) =>
        {
            if (_entry is { IsVisible: false }) Focus();
        }, RoutingStrategies.Tunnel);
    }

    protected override Type StyleKeyOverride => typeof(SettingSlider);

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        if (_track != null) _track.ValueChanged -= TrackChanged;
        if (_readout != null) _readout.Click -= EditExact;
        if (_entry != null) _entry.LostFocus -= ExactLostFocus;
        base.OnApplyTemplate(e);
        _track = e.NameScope.Find<Slider>("SettingTrack")!;
        _readout = e.NameScope.Find<Button>("SettingReadout")!;
        _entry = e.NameScope.Find<TextBox>("SettingEntry")!;
        _track.ValueChanged += TrackChanged;
        _readout.Click += EditExact;
        _entry.LostFocus += ExactLostFocus;
        Refresh();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueProperty || change.Property == MinimumProperty ||
            change.Property == MaximumProperty || change.Property == IncrementProperty ||
            change.Property == FormatStringProperty || change.Property == NumberFormatProperty ||
            change.Property == AutomationProperties.NameProperty)
            Refresh();
    }

    // Soft logarithmic response for e.g. 100..1,000,000 organisms: a small
    // founder culture gets usable track space without losing the upper end.
    // Percentages and other ordinary bounded rates have a linear scale even when
    // their fine keyboard step is fractional.
    private bool IsLinear => Maximum - Minimum <= Math.Max(100m, 400 * FineStep);
    private double Curve(decimal distance) => Math.Log(1 + (double)(distance / (10 * FineStep)));
    private static decimal Bounded(double n, decimal min, decimal max) =>
        n <= (double)min ? min : n >= (double)max ? max : (decimal)n;
    private double ToTrack(decimal value)
    {
        var lo = Minimum; var hi = Maximum;
        if (hi <= lo) return 0;
        var n = Math.Clamp(value, lo, hi);
        if (IsLinear) return (double)((n - lo) / (hi - lo));
        if (lo < 0 && hi > 0)
            return n < 0 ? 0.5 * (1 - Curve(-n) / Curve(-lo)) : 0.5 * (1 + Curve(n) / Curve(hi));
        return Curve(n - lo) / Curve(hi - lo);
    }
    private decimal FromTrack(double t)
    {
        var lo = Minimum; var hi = Maximum;
        if (t <= 0 || hi <= lo) return lo;
        if (t >= 1) return hi;
        var n = IsLinear ? lo + (decimal)t * (hi - lo) :
            lo < 0 && hi > 0
            ? (t < 0.5 ? -1 : 1) * Bounded((Math.Exp(Math.Abs(t * 2 - 1) * Curve(t < 0.5 ? -lo : hi)) - 1)
                * (double)(10 * FineStep), 0, t < 0.5 ? -lo : hi)
            : lo + Bounded((Math.Exp(t * Curve(hi - lo)) - 1) * (double)(10 * FineStep), 0, hi - lo);
        return Math.Clamp(lo + decimal.Round((n - lo) / FineStep, MidpointRounding.AwayFromZero) * FineStep, lo, hi);
    }

    private void Refresh()
    {
        if (_track is null || _entry is null || _readout is null || _syncing) return;
        // XAML may assign only one limit before the other on creation.
        // Do not calculate a response curve over NumericUpDown's default decimal extremes.
        if (Minimum == decimal.MinValue || Maximum == decimal.MaxValue || Maximum <= Minimum) return;
        _syncing = true;
        try
        {
            var name = AutomationProperties.GetName(this) ?? Name ?? "Setting";
            var n = Value;
            var display = n?.ToString(string.IsNullOrEmpty(FormatString) ? "0.############################" : FormatString,
                NumberFormat ?? CultureInfo.CurrentCulture.NumberFormat) ?? "—";
            _track.SetCurrentValue(RangeBase.ValueProperty, ToTrack(n ?? Minimum));
            _readout.Content = display;
            AutomationProperties.SetName(_readout, $"Enter exact {name}: {display}");
            AutomationProperties.SetName(_track, $"{name}: {display}");
            AutomationProperties.SetName(_entry, $"Exact {name}");
        }
        finally { _syncing = false; }
    }

    private void TrackChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_syncing && IsEnabled && !IsReadOnly && Minimum != decimal.MinValue && Maximum != decimal.MaxValue)
            SetCurrentValue(ValueProperty, (decimal?)FromTrack(e.NewValue));
    }

    private void EditExact(object? sender, RoutedEventArgs e)
    {
        if (_entry is null || _readout is null || IsReadOnly) return;
        _entry.Text = Value?.ToString(NumberFormat ?? CultureInfo.CurrentCulture.NumberFormat);
        DataValidationErrors.ClearErrors(_entry);
        _readout.IsVisible = false;
        _entry.IsVisible = true;
        _entry.Focus();
        _entry.SelectAll();
    }

    private bool FinishExact(bool commit)
    {
        if (_entry is not { IsVisible: true } || _readout is null) return false;
        if (commit)
        {
            var parsed = decimal.TryParse(_entry.Text, NumberStyles.Number, NumberFormat ?? CultureInfo.CurrentCulture.NumberFormat, out var n);
            if (!parsed || n < Minimum || n > Maximum || (WholeNumbers && n != decimal.Truncate(n)))
            {
                DataValidationErrors.SetErrors(_entry, [$"Enter a {(WholeNumbers ? "whole " : "")}number from {Minimum} to {Maximum}."]);
                return false;
            }
            SetCurrentValue(ValueProperty, (decimal?)n);
        }
        _readout.IsVisible = true;
        _entry.IsVisible = false;
        return true;
    }
    private void ExactLostFocus(object? sender, RoutedEventArgs e)
    {
        if (!FinishExact(true)) FinishExact(false);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (IsReadOnly || _entry is null) { base.OnKeyDown(e); return; }
        if (_entry.IsVisible)
        {
            if (e.Key is Key.Enter or Key.Escape)
            {
                if (FinishExact(e.Key == Key.Enter)) Focus();
                e.Handled = true;
            }
            return;
        }
        var step = FineStep;
        var n = Value ?? Minimum;
        var next = e.Key switch
        {
            Key.Right or Key.Up => n + step, Key.Left or Key.Down => n - step,
            Key.PageUp => n + Math.Max(Increment, step * 10), Key.PageDown => n - Math.Max(Increment, step * 10),
            Key.Home => Minimum, Key.End => Maximum, _ => (decimal?)null
        };
        if (next.HasValue && Maximum >= Minimum)
        {
            e.Handled = true;
            SetCurrentValue(ValueProperty, (decimal?)Math.Clamp(next.Value, Minimum, Maximum));
        }
        else if (e.KeyModifiers == KeyModifiers.None && e.Key is Key.Enter or Key.F2)
        {
            // Enter works in the simulation, whose legacy Load command reserves F2.
            EditExact(this, e);
            e.Handled = true;
        }
        else base.OnKeyDown(e);
    }
}
