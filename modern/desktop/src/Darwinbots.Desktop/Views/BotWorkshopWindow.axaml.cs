using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;

namespace Darwinbots.Desktop.Views;

public sealed partial class BotWorkshopWindow : Window
{
    private bool _ready;
    private string _suggestedName = string.Empty;
    private readonly Func<SpeciesImport, WorkshopFounderRecipe, Task<string>>? _release;
    private readonly WorkshopFounderRecipe? _startingRecipe;

    public BotWorkshopWindow()
    {
        InitializeComponent();
        SnapInGenes.RecipeChanged += (_, _) => { if (_ready) UpdatePreview(); };
        _ready = true;
        StyleSelector.SelectedIndex = 0;
        Closing += (_, args) => { if (_draftOperation) args.Cancel = true; };
    }

    public BotWorkshopWindow(Func<SpeciesImport, Task<string>> release, string action = "Release into pond")
        : this((draft, _) => release(draft), null)
    {
        ReleaseButton.Content = action;
    }

    internal BotWorkshopWindow(Func<SpeciesImport, WorkshopFounderRecipe, Task<string>> release,
        WorkshopFounderRecipe? startingRecipe) : this()
    {
        _release = release;
        _startingRecipe = startingRecipe;
        if (startingRecipe is not null)
        {
            StartingRecipeSource.Text = $"Starting recipe: {startingRecipe.Name}";
            StartingRecipePanel.IsVisible = true;
        }
    }

    public string ResultMessage { get; private set; } = string.Empty;

    internal void UseMissionStarter(string? restrictions, WorkshopFounderRecipe? retry = null, bool refit = false)
    {
        WorkshopTitle.Text = "Program the mission starter";
        WorkshopBrief.Text = restrictions ?? "The starter keeps the pond’s opening energy and chloroplasts.";
        StartingEnergyPanel.IsVisible = false;
        SplitHint.IsVisible = false;
        ReleaseButton.Content = refit ? "Deploy revised draft" : retry is null ? "Start mission" : "Retry with this draft";
        if (retry is not null) ApplyRecipe(retry, retry.Name);
    }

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
        SplitSlider.Value = BotWorkshop.SplitThreshold(Style);
        UpdatePreview();
    }

    private void SliderChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_ready) UpdatePreview();
    }

    private void UpdatePreview()
    {
        var rack = SnapInGenes.Read();
        ThrustPanel.IsVisible = Style != FounderStyle.SunCell && !rack.ReplacesPresetSwimmingAndFeeding;
        ThrustReadout.Text = $"Swimming effort: {ThrustSlider.Value:N0}";
        EnergyReadout.Text = $"Energy at release: {EnergySlider.Value:N0}";
        SplitReadout.Text = $"Try dividing above {SplitSlider.Value:N0} energy";
        SplitHint.Text = EnergySlider.Value > SplitSlider.Value
            ? "It starts above this amount, so it can try to divide right away if there’s room."
            : "It can try to divide when its energy goes above this amount.";
        OffspringShareReadout.Text = $"Give to offspring: {OffspringShareSlider.Value:N0}%";
        var generated = ReadRecipe("Preview", includeCustomRawRpn: false).Build().Dna;
        DnaPreview.Text = generated;
        if (UseCustomRawRpnToggle.IsChecked != true)
            RawRpnEditor.Text = generated;
    }

    private void SyncRawRpnClicked(object? sender, RoutedEventArgs e)
    {
        UseCustomRawRpnToggle.IsChecked = false;
        UpdatePreview();
    }

    private WorkshopFounderRecipe ReadRecipe(string name, bool includeCustomRawRpn = true)
    {
        var rack = SnapInGenes.Read();
        var customRaw = includeCustomRawRpn && UseCustomRawRpnToggle.IsChecked == true
            ? (RawRpnEditor.Text ?? string.Empty)
            : null;
        return new(name, Style, (int)ThrustSlider.Value, (int)EnergySlider.Value, (int)SplitSlider.Value,
            (int)OffspringShareSlider.Value, rack.IsEmpty ? null : rack, customRaw);
    }

    private void UseStartingRecipeClicked(object? sender, RoutedEventArgs e)
    {
        if (_startingRecipe is not { } recipe || !ReleaseButton.IsEnabled) return;
        var suggestion = $"{recipe.Name} copy";
        ApplyRecipe(recipe, suggestion.Length <= 36 ? suggestion : string.Empty);
    }

    private void ApplyRecipe(WorkshopFounderRecipe recipe, string name)
    {
        // StyleChanged sets a style default for division; restore the recorded knobs after it.
        UseCustomRawRpnToggle.IsChecked = recipe.CustomRawRpn is not null;
        StyleSelector.SelectedIndex = (int)recipe.Style;
        ThrustSlider.Value = recipe.Thrust;
        EnergySlider.Value = recipe.StartingEnergy;
        SplitSlider.Value = recipe.SplitThreshold;
        OffspringShareSlider.Value = recipe.OffspringSharePercent;
        SnapInGenes.Restore(recipe.SnapInGenes);
        FounderName.Text = name;
        if (recipe.CustomRawRpn is not null)
            RawRpnEditor.Text = recipe.CustomRawRpn;
        UpdatePreview();
        FounderName.Focus();
        FounderName.SelectAll();
    }

    private void CancelClicked(object? sender, RoutedEventArgs e) => Close(false);

    private async void ReleaseClicked(object? sender, RoutedEventArgs e)
    {
        if (!ReleaseButton.IsEnabled || _release is null) return;
        try
        {
            ReleaseButton.IsEnabled = CancelButton.IsEnabled = DraftActions.IsEnabled = false;
            ErrorText.Text = string.Empty;
            ToolTip.SetTip(ErrorText, null);
            if (UseCustomRawRpnToggle.IsChecked == true && string.IsNullOrWhiteSpace(RawRpnEditor.Text))
            {
                ErrorText.Text = "Custom Raw RPN is enabled, but the editor is empty. Enter DNA or uncheck Custom Raw RPN.";
                return;
            }
            var recipe = ReadRecipe(FounderName.Text?.Trim() ?? "");
            var draft = recipe.Build();
            try { BotWorkshop.ValidateGeneratedDna(draft); }
            catch (Exception error)
            {
                ErrorText.Text = "Couldn’t validate the DNA. The draft hasn’t been added.";
                ToolTip.SetTip(ErrorText, error.Message);
                return;
            }

            ResultMessage = await _release(draft, recipe);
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
            ReleaseButton.IsEnabled = CancelButton.IsEnabled = DraftActions.IsEnabled = true;
        }
    }
}
