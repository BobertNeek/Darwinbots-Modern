using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Views;

public sealed partial class BotWorkshopWindow : Window
{
    private bool _ready;
    private string _suggestedName = string.Empty;
    private Func<SpeciesImport, Task<string>>? _release;

    public BotWorkshopWindow()
    {
        InitializeComponent();
        _ready = true;
        StyleSelector.SelectedIndex = 0;
    }

    public BotWorkshopWindow(Func<SpeciesImport, Task<string>> release, string action = "Release into pond") : this()
    {
        _release = release;
        ReleaseButton.Content = action;
    }

    public string ResultMessage { get; private set; } = string.Empty;

    private FounderStyle Style => (FounderStyle)Math.Max(0, StyleSelector.SelectedIndex);

    private void StyleChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        var (name, description) = Style switch
        {
            FounderStyle.Roamer => ("Roamer", "Explores open water and feeds when another kind of cell comes close. Swimming costs energy."),
            FounderStyle.SunCell => ("Sun cell", "Makes its own energy in light. Try changing the light after its family has grown."),
            _ => ("Grazer", "Follows nearby cells and feeds at close range. Try giving it plants to eat."),
        };
        if (string.IsNullOrWhiteSpace(FounderName.Text) || FounderName.Text == _suggestedName)
            FounderName.Text = name;
        _suggestedName = name;
        DescriptionText.Text = description;
        ThrustPanel.IsVisible = Style != FounderStyle.SunCell;
        SplitSlider.Value = BotWorkshop.SplitThreshold(Style);
        UpdatePreview();
    }

    private void SliderChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_ready) UpdatePreview();
    }

    private void UpdatePreview()
    {
        ThrustReadout.Text = $"Swimming effort: {ThrustSlider.Value:N0}";
        EnergyReadout.Text = $"Energy at release: {EnergySlider.Value:N0}";
        SplitReadout.Text = $"Energy before splitting: {SplitSlider.Value:N0}";
        SplitHint.Text = EnergySlider.Value > SplitSlider.Value
            ? "Starts above the split threshold, so it may reproduce almost immediately."
            : "A split gives part of the parent’s energy to its offspring.";
        DnaPreview.Text = Build("Preview").Dna;
    }

    private SpeciesImport Build(string name) => BotWorkshop.Build(name, Style,
        (int)ThrustSlider.Value, (int)EnergySlider.Value, (int)SplitSlider.Value);

    private void CancelClicked(object? sender, RoutedEventArgs e) => Close(false);

    private async void ReleaseClicked(object? sender, RoutedEventArgs e)
    {
        if (!ReleaseButton.IsEnabled || _release is null) return;
        try
        {
            ReleaseButton.IsEnabled = CancelButton.IsEnabled = false;
            ErrorText.Text = string.Empty;
            ResultMessage = await _release(Build(FounderName.Text?.Trim() ?? ""));
            Close(true);
        }
        catch (ArgumentException)
        {
            ErrorText.Text = "Give your founder a name first.";
        }
        catch (Exception error)
        {
            ErrorText.Text = error.Message;
        }
        finally
        {
            ReleaseButton.IsEnabled = CancelButton.IsEnabled = true;
        }
    }
}
