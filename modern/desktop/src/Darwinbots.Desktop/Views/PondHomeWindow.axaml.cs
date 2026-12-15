using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;

namespace Darwinbots.Desktop.Views;

public sealed partial class PondHomeWindow : Window
{
    private readonly IDesktopStorageService _storage;
    private readonly Action<Window> _present;
    private bool _departed;

    internal PondHomeWindow(IDesktopStorageService storage, Action<Window> present, string? message = null)
    {
        _storage = storage;
        _present = present;
        InitializeComponent();
        HomeMessage.Text = message;
        if (new MissionJournal(storage).HasBloomed)
        {
            BloomMark.IsVisible = true;
            ToolTip.SetTip(DiveButton, "First Bloom complete. Replay it from Lab → Field guide.");
        }
        SizeChanged += (_, e) =>
        {
            var width = e.NewSize.Width;
            var compact = e.NewSize.Height < 610;
            HomeLayout.Margin = new Thickness(Math.Clamp(width * .072, 32, 150), compact ? 14 : 38, 28, compact ? 10 : 32);
            TitleMark.Width = Math.Clamp(width * .44, 330, compact ? 460 : 700);
            TitleMark.Margin = new Thickness(0, 0, 0, compact ? 14 : 40);
            HomeChoices.Spacing = compact ? 1 : 4;
            foreach (var choice in HomeChoices.Children.OfType<Button>())
                if (choice != DiveButton) choice.Height = compact ? 37 : 44;
        };
        Opened += (_, _) => DiveButton.Focus();
        Closed += (_, _) => _departed = true;
    }

    private void Dive_Click(object? sender, RoutedEventArgs e) =>
        Launch(OpeningPond.Create(SetupWindow.ReadProfileSettings(_storage, out _)), guide: true);

    private async void Evolution_Click(object? sender, RoutedEventArgs e) =>
        await OpenSurvival(SurvivalMode.Evolution);

    private async void PlayCell_Click(object? sender, RoutedEventArgs e) =>
        await OpenSurvival(SurvivalMode.Pilot);

    private async Task OpenSurvival(SurvivalMode mode)
    {
        try
        {
            await new SurvivalWindow(mode, _storage, ClientSize).ShowDialog(this);
        }
        catch (Exception error) { HomeMessage.Text = $"Couldn’t open the pond. {error.Message}"; }
    }

    private async void Custom_Click(object? sender, RoutedEventArgs e)
    {
        var setup = new SetupWindow(_storage, allowLastExitResume: false, loadLastExitSettings: false,
            stageNativeAppearance: SetupWindow.CreateNativeAppearanceProvider());
        setup.WorldCreated += options => setup.Close(options);
        setup.OpenFromTitle();
        setup.Width = Math.Min(1280, ClientSize.Width - 32);
        setup.Height = Math.Min(860, ClientSize.Height - 32);
        if (await setup.ShowDialog<WorldSetupOptions?>(this) is { } options)
            Launch(options, run: options.LoadSavePath is null);
    }

    private async void Open_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (await _storage.PickSimulationPathAsync(this) is { } path)
                Launch(new WorldSetupOptions { LoadSavePath = path, GlobalSettings = SetupWindow.ReadProfileSettings(_storage, out _) });
        }
        catch (Exception error) { HomeMessage.Text = $"Couldn’t open the pond. {error.Message}"; }
    }

    private async void Missions_Click(object? sender, RoutedEventArgs e)
    {
        var lobby = new CampaignLobbyWindow(CampaignCatalog.Read(Path.Combine(AppContext.BaseDirectory, "Campaign", "m1")), ClientSize);
        lobby.ShowProgress(new MissionJournal(_storage), fromHome: true);
        if (await lobby.ShowDialog<CampaignMission?>(this) is { } mission)
            Launch(OpeningPond.Create(SetupWindow.ReadProfileSettings(_storage, out _)), mission: mission);
    }

    private async void Settings_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var settings = new GlobalSettingsWindow(SetupWindow.ReadProfileSettings(_storage, out _)).ForPond(ClientSize);
            await settings.ShowDialog(this);
            if (settings.Accepted) GlobalSettingsWindow.ApplyDisplayToWindow(this, GamePreferences.Display);
        }
        catch (Exception error) { HomeMessage.Text = $"Settings could not be saved. {error.Message}"; }
    }

    private void Exit_Click(object? sender, RoutedEventArgs e) => Close();

    private void Launch(WorldSetupOptions setup, bool guide = false, CampaignMission? mission = null, bool run = false)
    {
        if (_departed) return;
        try
        {
            var game = new MainWindow([], setup, NativeEngineClientFactory.Instance, _storage);
            game.EnterPond(_present, guide, mission, run);
            _departed = true;
            _present(game);
            game.Show();
            Close();
        }
        catch (Exception error)
        {
            _departed = false;
            _present(this);
            HomeMessage.Text = $"Couldn’t start the pond. {error.Message}";
        }
    }
}

internal static class OpeningPond
{
    internal static WorkshopFounderRecipe BloomStarter(string name = "Sunburst") =>
        new(name, FounderStyle.SunCell, 0, 12_000, 4_000, 50, new(TurnBeforeDivision: true));

    // A small, busy field keeps founders visible at overview zoom. Each trait comes from
    // the same gene rack available in the Workshop, including the split thresholds.
    internal static WorldSetupOptions Create(GlobalSettings settings) => new()
    {
        Seed = (ulong)Random.Shared.NextInt64(1, int.MaxValue),
        PreferPondView = true,
        Backend = "Cpu",
        GlobalSettings = settings,
        WorldWidth = 6_400,
        WorldHeight = 4_000,
        PopulationCapacity = 768,
        VegetablePopulationCap = 85,
        Vegetation = Db2VegetationOptions.Default with
        {
            StartChloroplasts = 160, MaxEnergyPerTick = 55, MinimumChloroplastEquivalents = 24,
            RepopulationAmount = 4, RepopulationCooldown = 28,
        },
        MetabolismCost = 3,
        SimulationCosts = GlobalSimulationCostSettings.F1Default with
        {
            Movement = 0.12, ShotFormation = 3, DnaUpkeep = 0.018, BodyUpkeep = 0.0002,
        },
        NativeCostPreset = Db2CostPreset.Custom,
        ShapesVisible = true,
        Species = CreateRoster(),
    };

    internal static IReadOnlyList<SpeciesImport> CreateRoster() =>
        [
            BotWorkshop.Build("Reef grazer", FounderStyle.Grazer, 16, 5_800, 19_500, 35,
                new WorkshopGeneRackRecipe(Flagella: new FlagellaPropulsionGene(2, 0, 105, 8, WorkshopFlagellaPreset.RearTuft)))
                with { InitialCount = 6, Color = 0xff5bdcca },
            BotWorkshop.Build("Amber roamer", FounderStyle.Roamer, 21, 5_000, 18_000, 35,
                new WorkshopGeneRackRecipe(SwimHairs: new SwimHairsGene(2, false)))
                with { InitialCount = 5, Color = 0xffecac50 },
            BotWorkshop.Build("Sun leaf", FounderStyle.SunCell, 0, 5_400, 7_900)
                with { InitialCount = 32, Color = 0xff94cd60, Reseed = true, MinimumPopulation = 8 },
        ];
}
