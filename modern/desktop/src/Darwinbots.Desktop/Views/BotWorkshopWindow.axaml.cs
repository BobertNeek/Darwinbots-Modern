using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;

namespace Darwinbots.Desktop.Views;

public sealed partial class BotWorkshopWindow : Window
{
    private bool _ready;
    private MissionDesign? _missionDesign;
    private string _baseDescription = "";
    private string _suggestedName = string.Empty;
    private readonly Func<SpeciesImport, WorkshopFounderRecipe, Task<string>>? _release;
    private readonly WorkshopFounderRecipe? _startingRecipe;

    public BotWorkshopWindow()
    {
        InitializeComponent();
        SnapInGenes.RecipeChanged += (_, _) => { if (_ready) UpdatePreview(); };
        TurnBeforeDivision.IsCheckedChanged += (_, _) => { if (_ready) UpdatePreview(); };
        RawRpnEditor.TextChanged += (_, _) => UseCustomRawRpnToggle.IsChecked = true;
        UseCustomRawRpnToggle.IsCheckedChanged += (_, _) => { if (_ready) UpdatePreview(); };
        _ready = true;
        FounderName.TextChanged += (_, _) => PreviewName.Text = FounderName.Text?.Trim();
        SizeChanged += (_, e) =>
        {
            SpecimenPanel.IsVisible = e.NewSize.Width >= 780 && e.NewSize.Height >= 540;
            SnapInGenes.SetCompact(e.NewSize.Width < 610 || e.NewSize.Width is >= 780 and < 880);
        };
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

    internal void UseMissionStarter(CampaignMission mission, WorkshopFounderRecipe? retry = null, bool refit = false)
    {
        _missionDesign = MissionDesign.For(mission.Id, refit);
        WorkshopTitle.Text = mission.Title;
        WorkshopBrief.Text = _missionDesign.Hint;
        StartingEnergyPanel.IsVisible = SplitHint.IsVisible = false;
        ReleaseButton.Content = refit ? "Deploy revised draft" : retry is null ? "Start mission" : "Retry with this draft";
        ExampleButton.Content = refit ? "Try refit" : "Load example";
        Experiment.IsVisible = true;
        Question.Text = _missionDesign.Question;
        LeftTactic.Content = _missionDesign.Left;
        RightTactic.Content = _missionDesign.Right;
        ExampleButton.IsVisible = true;
        ToolTip.SetTip(ExampleButton, "Load an editable design for this stage.");
        var initial = retry ?? _missionDesign.Starter;
        ApplyRecipe(initial, initial.Name);
    }

    private void Tactic_Click(object? sender, RoutedEventArgs e)
    {
        if (_missionDesign is not { } design || UseCustomRawRpnToggle.IsChecked == true) return;
        var recipe = design.Tune(ReadRecipe(FounderName.Text ?? ""), sender == RightTactic);
        OffspringShareSlider.Value = recipe.OffspringSharePercent;
        SnapInGenes.Restore(recipe.SnapInGenes);
        UpdatePreview();
    }

    private void ShowExperiment(WorkshopFounderRecipe recipe, bool editedDna)
    {
        if (_missionDesign is not { } design) return;
        LeftTactic.IsEnabled = RightTactic.IsEnabled = !editedDna;
        var left = !editedDna && design.Tune(recipe, false) == recipe;
        var right = !editedDna && design.Tune(recipe, true) == recipe;
        LeftTactic.Classes.Set("chosen", left);
        RightTactic.Classes.Set("chosen", right);
        ExperimentHint.Text = editedDna ? "Your edited DNA is active. Restore generated DNA to try these choices."
            : left || right ? "Applied to the draft. Adjust the genes below to refine it."
            : "Pick an approach or test a design of your own.";
    }

    private void TryExample_Click(object? sender, RoutedEventArgs e)
    {
        if (_missionDesign is not { } design) return;
        ApplyRecipe(design.Example, design.Example.Name);
        JumpTraits_Click(this, e);
    }

    private void JumpTraits_Click(object? sender, RoutedEventArgs e)
    {
        WorkshopModeTabs.SelectedIndex = 0;
        WorkshopContentsScroll.Offset = default;
    }

    private void JumpGenes_Click(object? sender, RoutedEventArgs e)
    {
        WorkshopModeTabs.SelectedIndex = 0;
        Dispatcher.UIThread.Post(() =>
        {
            if (SnapInGenes.TranslatePoint(default, WorkshopContentsScroll) is { } offset)
                WorkshopContentsScroll.Offset += new Vector(0, offset.Y - 6);
        }, DispatcherPriority.Loaded);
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
        _baseDescription = description;
        SplitSlider.Value = BotWorkshop.SplitThreshold(Style);
        TurnBeforeDivision.IsChecked = Style == FounderStyle.SunCell;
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
        var recipe = ReadRecipe("Preview", includeCustomRawRpn: false);
        var draft = recipe.Build();
        var generated = draft.Dna;
        Specimen.Present(recipe, draft.Color);
        var custom = UseCustomRawRpnToggle.IsChecked == true;
        ShowExperiment(recipe, custom);
        DescriptionText.Text = custom ? "Your edited DNA controls this cell. Open the DNA editor to restore these controls."
            : rack.ReplacesPresetSwimmingAndFeeding ? "Equipped genes replace the base swimming and feeding behavior."
            : _baseDescription;
        PreviewTraits.Text = custom ? "Edited DNA" : PreviewSummary(recipe, draft);
        PreviewSplit.Text = custom ? "The preview shows the base cell. Division follows your DNA."
            : $"Divide above {recipe.SplitThreshold:N0} energy\n{100 - recipe.OffspringSharePercent}% parent   /   {recipe.OffspringSharePercent}% daughter";
        DnaPreview.Text = generated;
        if (UseCustomRawRpnToggle.IsChecked != true)
            RawRpnEditor.Text = generated;
    }

    private static string PreviewSummary(WorkshopFounderRecipe recipe, SpeciesImport draft)
    {
        var genes = recipe.SnapInGenes;
        var traits = new List<string>();
        if (draft.Vegetable) traits.Add("Photosynthesis");
        if (genes?.ReplacesPresetSwimmingAndFeeding != true && !draft.Vegetable)
            traits.Add(recipe.Style == FounderStyle.Grazer ? "Pursuit" : "Roaming");
        if (genes?.Flagella is { } tails) traits.Add(tails.Count == 1 ? "1 tail" : $"{tails.Count} tails");
        if (genes?.Cruise is not null) traits.Add("Cruising");
        if (genes?.Family is not null) traits.Add("Kin recognition");
        if (genes?.Hunt is not null) traits.Add("Hunting");
        if (genes?.Tie is { } tie) traits.Add(tie.Mode == WorkshopTieMode.Drain ? "Drain" : "Sharing");
        if (genes?.Armor is { SlimeTarget: > 0 }) traits.Add("Slime");
        if (genes?.Armor is { ShellTarget: > 0 }) traits.Add("Shell");
        if (genes?.SwimHairs is not null) traits.Add("Cilia");
        if (genes?.TurnBeforeDivision == true) traits.Add("Spiral budding");
        if (genes?.AirBubbles is not null) traits.Add("Buoyancy");
        if (genes?.Flee is not null) traits.Add("Escape");
        if (genes?.Harpoon is not null) traits.Add("Hook");
        if (genes?.StretchyArm is not null) traits.Add("Grasp");
        if (genes?.SolarThief is not null) traits.Add("Chloroplast theft");
        if (genes?.Solar is not null) traits.Add("Chloroplast growth");
        if (genes?.Hibernation is not null) traits.Add("Dormancy");
        if (genes?.VenomPoison is not null) traits.Add("Toxins");
        if (genes?.GlowDisguise is not null) traits.Add("Camouflage");
        if (genes?.BodyStore is not null) traits.Add("Reserves");
        if (genes?.WasteFlush is not null) traits.Add("Waste removal");
        if (genes?.SmellTrails is not null) traits.Add("Scent");
        if (genes?.PackNest is not null) traits.Add("Nest");
        if (genes?.GeneBuddy is not null) traits.Add("Gene sharing");
        if (genes?.Virus is not null) traits.Add("Viral transfer");
        return string.Join("  ·  ", traits.Take(4)) + (traits.Count > 4 ? $"  +{traits.Count - 4}" : "");
    }

    private void SyncRawRpnClicked(object? sender, RoutedEventArgs e)
    {
        UseCustomRawRpnToggle.IsChecked = false;
        UpdatePreview();
    }

    private WorkshopFounderRecipe ReadRecipe(string name, bool includeCustomRawRpn = true)
    {
        var rack = SnapInGenes.Read() with { TurnBeforeDivision = TurnBeforeDivision.IsChecked == true };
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

    internal void ApplyRecipe(WorkshopFounderRecipe recipe, string name)
    {
        // StyleChanged sets a style default for division; restore the recorded knobs after it.
        UseCustomRawRpnToggle.IsChecked = recipe.CustomRawRpn is not null;
        StyleSelector.SelectedIndex = (int)recipe.Style;
        ThrustSlider.Value = recipe.Thrust;
        EnergySlider.Value = recipe.StartingEnergy;
        SplitSlider.Value = recipe.SplitThreshold;
        OffspringShareSlider.Value = recipe.OffspringSharePercent;
        SnapInGenes.Restore(recipe.SnapInGenes);
        TurnBeforeDivision.IsChecked = recipe.SnapInGenes?.TurnBeforeDivision == true;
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
                ErrorText.Text = "Your DNA is empty. Add a gene or uncheck “Use my edited DNA”.";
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
