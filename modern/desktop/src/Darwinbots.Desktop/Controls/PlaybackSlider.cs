using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Controls;

/// <summary>The four simulation pacing presets, retaining non-preset saved values until the user changes them.</summary>
public sealed class PlaybackSlider : Slider
{
    public static readonly DirectProperty<PlaybackSlider, string> CaptionProperty =
        AvaloniaProperty.RegisterDirect<PlaybackSlider, string>(nameof(Caption), x => x.Caption);
    private string _caption = "1×";
    private uint? _loadedTicks;
    public string Caption { get => _caption; private set => SetAndRaise(CaptionProperty, ref _caption, value); }
    public int SelectedIndex { get => (int)Value; set => SetCurrentValue(ValueProperty, (double)value); }
    public uint Ticks => _loadedTicks ?? DesktopControlRules.TicksForSelection(SelectedIndex);
    protected override Type StyleKeyOverride => typeof(Slider);

    public PlaybackSlider()
    {
        Minimum = 0; Maximum = 3; TickFrequency = SmallChange = LargeChange = 1;
        IsSnapToTickEnabled = true;
    }

    public void LoadTicks(uint ticks)
    {
        SelectedIndex = ticks switch { <= 1 => 0, <= 5 => 1, <= 20 => 2, _ => 3 };
        _loadedTicks = ticks;
        UpdateCaption();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueProperty)
        {
            _loadedTicks = null;
            UpdateCaption();
        }
    }

    private void UpdateCaption()
    {
        Caption = Ticks == 100 ? "MAX" : $"{Ticks}×";
        AutomationProperties.SetHelpText(this, $"Current speed: {Caption}. Available positions: 1×, 5×, 20×, MAX.");
    }
}
