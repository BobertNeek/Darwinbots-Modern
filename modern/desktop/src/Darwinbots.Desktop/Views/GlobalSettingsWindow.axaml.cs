using Avalonia.Controls;
using Avalonia.Interactivity;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Views;

public sealed partial class GlobalSettingsWindow : Window
{
    private const int MinimumHideInterval = 150;
    private readonly bool _defaultOldColors;
    private readonly GlobalSettings _originalSettings;
    private GlobalSettings _workingLegacyBase;

    public bool Accepted { get; private set; }
    public GlobalSettings Settings { get; private set; }

    public GlobalSettingsWindow() : this(new GlobalSettings()) { }

    public GlobalSettingsWindow(GlobalSettings settings, bool nativeWorld = true)
    {
        Settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _originalSettings = _workingLegacyBase = settings;
        _defaultOldColors = nativeWorld;
        InitializeComponent();
        Populate(settings);
        InitializeSpecSettingsUi();
        CycleLength.LostFocus += (_, _) =>
        {
            var interval = ReadHideInterval();
            CycleLength.Value = interval;
            CycleLength.Minimum = Math.Min(MinimumHideInterval, interval);
        };
    }

    private void Populate(GlobalSettings settings)
    {
        PopulateMain(settings.Main);
        PopulateAdvancedMutation(settings.AdvancedMutation);
        PopulateCosts(settings.Costs);
        PopulateLeague(settings.League);
        PopulateEvolution(settings.Evolution);
    }

    private void PopulateMain(GlobalMainSettings main)
    {
        _workingLegacyBase = _workingLegacyBase with { Main = main };
        FixedRatio.IsChecked = main.FixedRatio;
        OldColors.IsChecked = main.OldColors ?? _defaultOldColors;
        SuppressBuoyancy.IsChecked = main.SuppressBuoyancy;
        VideoOff.IsChecked = main.VideoOff;
        HideTray.IsChecked = main.HideTray;
        GraphUpdates.Value = main.GraphUpdatesPerTick;
        KeepGraphsUpdatingOnClose.IsChecked = main.KeepGraphsUpdatingOnClose == true;
        BodyCutoff.Value = main.BodyCutoff;
        GreedyEnforcement.IsChecked = main.GreedyEnforcement;
        NewSeed.IsChecked = main.NewSeed;
        NewSeedOnLoad.IsChecked = main.EffectiveNewSeedOnLoad;
        SafeMode.IsChecked = main.SafeMode;
        StartChloroplasts.Value = main.StartChloroplasts ?? Db2VegetationOptions.Default.StartChloroplasts;
        FindBestWeight.Value = main.EffectiveFindBestWeight;
        MainDirectory.Text = main.MainDirectory;
    }

    private void PopulateAdvancedMutation(GlobalAdvancedMutationSettings mutation)
    {
        _workingLegacyBase = _workingLegacyBase with { AdvancedMutation = mutation };
        Point2Enabled.IsChecked = mutation.Point2Enabled;
        CopyError2Enabled.IsChecked = mutation.CopyError2Enabled;
        AmplificationEnabled.IsChecked = mutation.AmplificationEnabled;
        TranslocationEnabled.IsChecked = mutation.TranslocationEnabled;
        Delta2Enabled.IsChecked = mutation.Delta2Enabled;
        Delta2Interval.Value = mutation.Delta2Interval;
        var native = mutation.NativeDelta2;
        NativeRateExponential.Value = (decimal)native.RateExponential;
        NativeRateLinear.Value = (decimal)native.RateLinear;
        NativeDistributionExponential.Value = (decimal)native.DistributionExponential;
        NativeDistributionLinear.Value = (decimal)native.DistributionLinear;
        NativeRateChance.Value = native.RateChancePercent;
        NativeDistributionChance.Value = native.DistributionChancePercent;
        NativePreferenceStep.Value = native.PreferenceStep;
        NativeMaximumRate.Value = native.MaximumRatePerBase;
        NormalizationEnabled.IsChecked = mutation.NormalizationEnabled;
        NormalizationDnaLength.Value = mutation.NormalizationDnaLength;
        OscillationMode.ItemsSource = new[] { "Disabled", "Sine", "Square" };
        OscillationMode.SelectedIndex = (int)mutation.OscillationMode;
        OscillationPeriod.Value = mutation.OscillationHighCycles;
        OscillationAmplitude.Value = mutation.OscillationLowCycles;
        EpigeneticReset.IsChecked = mutation.EpigeneticReset;
        EpigeneticAmplification.Value = (decimal)mutation.EpigeneticExponent;
        EpigeneticOverloadThreshold.Value = mutation.EpigeneticOverloadThreshold;
        SaveAsTemporaryGene.IsChecked = mutation.SaveAsTemporaryGene;
    }

    private void PopulateCosts(GlobalSimulationCostSettings costs)
    {
        _workingLegacyBase = _workingLegacyBase with { Costs = costs };
        GlobalCostMultiplier.Value = (decimal)costs.GlobalMultiplier;
        DnaNumber.Value = (decimal)costs.DnaNumber;
        DnaDereference.Value = (decimal)costs.DnaDereference;
        DnaBasic.Value = (decimal)costs.DnaBasic;
        DnaAdvanced.Value = (decimal)costs.DnaAdvanced;
        DnaBitwise.Value = (decimal)costs.DnaBitwise;
        DnaCondition.Value = (decimal)costs.DnaCondition;
        DnaLogic.Value = (decimal)costs.DnaLogic;
        DnaStore.Value = (decimal)costs.DnaStore;
        DnaFlow.Value = (decimal)costs.DnaFlow;
        DnaUpkeep.Value = (decimal)costs.DnaUpkeep;
        DnaCopy.Value = (decimal)costs.DnaCopy;
        MovementCost.Value = (decimal)costs.Movement;
        RotationCost.Value = (decimal)costs.Rotation;
        TieFormationCost.Value = (decimal)costs.TieFormation;
        ShotFormationCost.Value = (decimal)costs.ShotFormation;
        VenomCost.Value = (decimal)costs.Venom;
        PoisonCost.Value = (decimal)costs.Poison;
        SlimeCost.Value = (decimal)costs.Slime;
        ShellCost.Value = (decimal)costs.Shell;
        BodyUpkeep.Value = (decimal)costs.BodyUpkeep;
        ChloroplastConstructionCost.Value = (decimal)costs.ChloroplastConstruction;
        VirusCost.Value = (decimal)costs.Virus;
        AgeBase.Value = (decimal)costs.AgeBase;
        AgeStart.Value = (decimal)costs.AgeStart;
        AgeLinear.Value = (decimal)costs.AgeLinear;
        AgeLinearEnabled.IsChecked = costs.EffectiveAgeLinearEnabled;
        AgeLogarithmic.Value = (decimal)costs.AgeLogarithmic;
        DynamicMultiplier.Value = (decimal)costs.DynamicMultiplier;
        DynamicAllRobots.IsChecked = costs.DynamicAllRobots;
        DynamicTargetPopulation.Value = costs.DynamicTargetPopulation;
        CustomSimulationCostsWindow.SetDisplayValue(DynamicUpperRangePercent, costs.EffectiveDynamicUpperRangePercent);
        CustomSimulationCostsWindow.SetDisplayValue(DynamicLowerRangePercent, costs.EffectiveDynamicLowerRangePercent);
        DynamicSensitivity.Value = (decimal)costs.DynamicSensitivity;
        DynamicAllowNegative.IsChecked = costs.DynamicAllowNegative;
        DynamicLowerZeroThreshold.Value = (decimal)costs.DynamicLowerZeroThreshold;
        DynamicLowerReinstateThreshold.Value = (decimal)costs.DynamicLowerReinstateThreshold;
    }

    private void PopulateLeague(GlobalLeagueSettings league)
    {
        _workingLegacyBase = _workingLegacyBase with { League = league };
        LeagueOfflineOwned.IsChecked = league.OwnedByOfflineModes;
        DisqualificationRule.SelectedIndex = league.DisqualificationRule;
        RecognitionFudging.SelectedIndex = league.RecognitionFudging;
    }

    private void PopulateEvolution(GlobalEvolutionSettings evolution)
    {
        _workingLegacyBase = _workingLegacyBase with { Evolution = evolution };
        EnableStagedEvolution.IsChecked = evolution.Enabled;
        EvolutionMode.ItemsSource = Enum.GetNames<EvolutionMode>();
        EvolutionMode.SelectedIndex = (int)evolution.Mode;
        SourceBot.Text = evolution.SourceBot;
        StageLength.Value = (decimal)evolution.StageLength;
        // Existing Modern profiles could store a shorter interval. Leave it
        // available until the field is edited.
        CycleLength.Minimum = Math.Min(MinimumHideInterval, evolution.CycleLength);
        CycleLength.Value = evolution.CycleLength;
        AutoGraphs.IsChecked = evolution.AutoGraphs;
        NormalizeDnaSize.IsChecked = evolution.NormalizeDnaSize;
        ZerobotInitialDnaLength.Value = evolution.ZerobotInitialDnaLength;
    }

    private GlobalSettings ReadSettings() => new()
    {
        Main = _workingLegacyBase.Main with
        {
            FixedRatio = FixedRatio.IsChecked == true,
            OldColors = _workingLegacyBase.Main.OldColors is null && (OldColors.IsChecked == true) == _defaultOldColors
                ? null : OldColors.IsChecked == true,
            SuppressBuoyancy = SuppressBuoyancy.IsChecked == true,
            VideoOff = VideoOff.IsChecked == true,
            GraphUpdatesPerTick = (int)(GraphUpdates.Value ?? 1),
            KeepGraphsUpdatingOnClose = KeepGraphsUpdatingOnClose.IsChecked == true
                ? true : _workingLegacyBase.Main.KeepGraphsUpdatingOnClose is not null ? false : null,
            HideTray = HideTray.IsChecked == true,
            BodyCutoff = (int)(BodyCutoff.Value ?? 0),
            GreedyEnforcement = GreedyEnforcement.IsChecked == true,
            NewSeed = NewSeed.IsChecked == true,
            NewSeedOnLoad = NewSeedOnLoad.IsChecked == true && _workingLegacyBase.Main.NewSeedOnLoad is null
                ? null : NewSeedOnLoad.IsChecked == true,
            MainDirectory = MainDirectory.Text ?? string.Empty,
            SafeMode = SafeMode.IsChecked == true,
            StartChloroplasts = StartChloroplasts.Value is { } amount
                && (_workingLegacyBase.Main.StartChloroplasts is not null || amount != Db2VegetationOptions.Default.StartChloroplasts)
                    ? (int)amount : null,
            FindBestEnergyWeighting = (FindBestWeight.Value ?? 0) > 0,
            FindBestWeight = (int)(FindBestWeight.Value ?? 0),
        },
        AdvancedMutation = new GlobalAdvancedMutationSettings
        {
            Point2Enabled = Point2Enabled.IsChecked == true,
            CopyError2Enabled = CopyError2Enabled.IsChecked == true,
            AmplificationEnabled = AmplificationEnabled.IsChecked == true,
            TranslocationEnabled = TranslocationEnabled.IsChecked == true,
            Delta2Enabled = Delta2Enabled.IsChecked == true,
            Delta2Interval = (ulong)(Delta2Interval.Value ?? 3000),
            Delta2RateStep = _workingLegacyBase.AdvancedMutation.Delta2RateStep,
            Delta2DistributionStep = _workingLegacyBase.AdvancedMutation.Delta2DistributionStep,
            Delta2PreferenceStepPercent = _workingLegacyBase.AdvancedMutation.Delta2PreferenceStepPercent,
            NativeDelta2 = new NativeDelta2Settings {
                RateExponential = (double)(NativeRateExponential.Value ?? 1), RateLinear = (double)(NativeRateLinear.Value ?? 0),
                DistributionExponential = (double)(NativeDistributionExponential.Value ?? 7),
                DistributionLinear = (double)(NativeDistributionLinear.Value ?? 1),
                RateChancePercent = (byte)(NativeRateChance.Value ?? 100),
                DistributionChancePercent = (byte)(NativeDistributionChance.Value ?? 30),
                PreferenceStep = (byte)(NativePreferenceStep.Value ?? 15),
                MaximumRatePerBase = (uint)(NativeMaximumRate.Value ?? 1071),
            },
            NormalizationEnabled = NormalizationEnabled.IsChecked == true,
            NormalizationDnaLength = (int)(NormalizationDnaLength.Value ?? 1071),
            OscillationMode = (GlobalMutationOscillationMode)(OscillationMode.SelectedIndex < 0 ? 0 : OscillationMode.SelectedIndex),
            OscillationPeriod = _workingLegacyBase.AdvancedMutation.OscillationPeriod,
            OscillationAmplitude = _workingLegacyBase.AdvancedMutation.OscillationAmplitude,
            OscillationHighCycles = (ulong)(OscillationPeriod.Value ?? 10000),
            OscillationLowCycles = (ulong)(OscillationAmplitude.Value ?? 10000),
            EpigeneticReset = EpigeneticReset.IsChecked == true,
            EpigeneticAmplification = _workingLegacyBase.AdvancedMutation.EpigeneticAmplification,
            EpigeneticExponent = (double)(EpigeneticAmplification.Value ?? 1.3m),
            EpigeneticOverloadThreshold = (ulong)(EpigeneticOverloadThreshold.Value ?? 17),
            SaveAsTemporaryGene = SaveAsTemporaryGene.IsChecked == true,
        },
        Costs = _workingLegacyBase.Costs with
        {
            GlobalMultiplier = (double)(GlobalCostMultiplier.Value ?? 1),
            DnaNumber = (double)(DnaNumber.Value ?? 0),
            DnaDereference = (double)(DnaDereference.Value ?? 0),
            DnaBasic = (double)(DnaBasic.Value ?? 0),
            DnaAdvanced = (double)(DnaAdvanced.Value ?? 0),
            DnaBitwise = (double)(DnaBitwise.Value ?? 0),
            DnaCondition = (double)(DnaCondition.Value ?? 0),
            DnaLogic = (double)(DnaLogic.Value ?? 0),
            DnaStore = (double)(DnaStore.Value ?? 0),
            DnaFlow = (double)(DnaFlow.Value ?? 0),
            DnaUpkeep = (double)(DnaUpkeep.Value ?? 0),
            DnaCopy = (double)(DnaCopy.Value ?? 0),
            Movement = (double)(MovementCost.Value ?? 0),
            Rotation = (double)(RotationCost.Value ?? 0),
            TieFormation = (double)(TieFormationCost.Value ?? 0),
            ShotFormation = (double)(ShotFormationCost.Value ?? 0),
            Venom = (double)(VenomCost.Value ?? 0),
            Poison = (double)(PoisonCost.Value ?? 0),
            Slime = (double)(SlimeCost.Value ?? 0),
            Shell = (double)(ShellCost.Value ?? 0),
            BodyUpkeep = (double)(BodyUpkeep.Value ?? 0),
            ChloroplastConstruction = (double)(ChloroplastConstructionCost.Value ?? 0),
            Virus = (double)(VirusCost.Value ?? 0),
            AgeBase = (double)(AgeBase.Value ?? 0),
            AgeStart = (double)(AgeStart.Value ?? 0),
            AgeLinear = (double)(AgeLinear.Value ?? 0),
            AgeLinearEnabled = CustomSimulationCostsWindow.ReadAgeLinearEnabled(AgeLinearEnabled,
                _workingLegacyBase.Costs.AgeLinearEnabled, (double)(AgeLinear.Value ?? 0)),
            AgeLogarithmic = (double)(AgeLogarithmic.Value ?? 0),
            DynamicMultiplier = (double)(DynamicMultiplier.Value ?? 0),
            DynamicAllRobots = DynamicAllRobots.IsChecked == true,
            DynamicTargetPopulation = (int)(DynamicTargetPopulation.Value ?? 0),
            DynamicUpperRangePercent = CustomSimulationCostsWindow.ReadRangePercent(DynamicUpperRangePercent,
                _workingLegacyBase.Costs.DynamicUpperRangePercent, _workingLegacyBase.Costs.EffectiveDynamicUpperRangePercent),
            DynamicLowerRangePercent = CustomSimulationCostsWindow.ReadRangePercent(DynamicLowerRangePercent,
                _workingLegacyBase.Costs.DynamicLowerRangePercent, _workingLegacyBase.Costs.EffectiveDynamicLowerRangePercent),
            DynamicSensitivity = (double)(DynamicSensitivity.Value ?? 1),
            DynamicAllowNegative = DynamicAllowNegative.IsChecked == true,
            DynamicLowerZeroThreshold = (double)(DynamicLowerZeroThreshold.Value ?? 0),
            DynamicLowerReinstateThreshold = (double)(DynamicLowerReinstateThreshold.Value ?? 0),
        },
        League = new GlobalLeagueSettings { OwnedByOfflineModes = true, DisqualificationRule = Math.Max(0, DisqualificationRule.SelectedIndex), RecognitionFudging = Math.Max(0, RecognitionFudging.SelectedIndex) },
        Evolution = _workingLegacyBase.Evolution with
        {
            Enabled = EnableStagedEvolution.IsChecked == true,
            Mode = (EvolutionMode)(EvolutionMode.SelectedIndex < 0 ? 0 : EvolutionMode.SelectedIndex),
            SourceBot = SourceBot.Text ?? string.Empty,
            StageLength = (double)(StageLength.Value ?? 10),
            CycleLength = ReadHideInterval(),
            ReducePopulationOscillation = _workingLegacyBase.Evolution.ReducePopulationOscillation,
            AutoGraphs = AutoGraphs.IsChecked == true,
            NormalizeDnaSize = NormalizeDnaSize.IsChecked == true,
            ZerobotInitialDnaLength = (int)(ZerobotInitialDnaLength.Value ?? 32_000),
            RestrictMutation = _workingLegacyBase.Evolution.RestrictMutation,
            RestrictSpeciesMixing = _workingLegacyBase.Evolution.RestrictSpeciesMixing,
        },
    };

    private int ReadHideInterval() =>
        CycleLength.Value == _workingLegacyBase.Evolution.CycleLength
            ? _workingLegacyBase.Evolution.CycleLength
            : (int)Math.Clamp(Math.Abs(CycleLength.Value ?? 0m), MinimumHideInterval, CycleLength.Maximum);

    private async void CustomSimulationCosts_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new CustomSimulationCostsWindow(ReadSettings());
        await dialog.ShowDialog(this);
        if (!dialog.Accepted) return;

        Settings = Settings with { Costs = dialog.Costs };
        var wasReady = _specUiReady;
        _specUiReady = false;
        PopulateCosts(dialog.Costs);
        _specUiReady = wasReady;
        RefreshDirtyState();
    }
}
