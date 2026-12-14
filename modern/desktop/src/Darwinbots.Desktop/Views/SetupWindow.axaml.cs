using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;

namespace Darwinbots.Desktop.Views;

public sealed partial class SetupWindow : Window
{
    private const double WideSetupWidth = 1080;
    private const double WideSetupHeight = 720;
    private const ulong DefaultWorldSeed = 1;
    private bool _fromTitle;
    private bool _controlsReady;
    private bool _exitPromptOpen;
    private bool _compactLayout;
    private readonly bool _speciesEditor;
    private readonly bool _nativeSpeciesImport;
    private readonly Func<string, string, bool, Task<NativeSpeciesAppearance?>>? _stageNativeAppearance;
    public WorldSetupOptions? EditedOptions { get; private set; }
    public bool StartNewRequested { get; private set; }
    private readonly IDesktopStorageService _storage;
    private readonly float? _nativeGaussianSpare;
    private readonly byte? _nativeSunChange;
    private readonly NativeProcessCachesSnapshot? _nativeProcessCaches;
    private readonly SimulationSettingsWorkflow _workflow;
    private EnvironmentUpdate _environment = EnvironmentUpdate.Default;
    private bool _startingChloroplastsConfigured;
    private bool _liveStartingChloroplastsConfigured;
    private GlobalSettings _profileSettings = new();
    private GlobalSettings _globalSettings = new();
    private MutationSettingsUpdate _mutationSettings = MutationSettingsUpdate.Default;
    private Db2ShapeCreationOptions? _shapeCreation;
    private Db2ShapeDriftOptions? _shapeDrift;
    private IReadOnlyList<ObstacleSnapshot> _obstacles = [];
    private int? _nativeFieldSize;
    private IReadOnlyList<string>? _legacySettingsFields;
    private bool _allowEmptyStartupRoster;
    private enum SetupCulture { Starter, Evolution, Zerobots, MixedZerobots }
    private readonly Dictionary<SetupCulture, SetupSpeciesRow[]> _cultureRosters = [];
    private SetupCulture _rosterCulture;
    private long _worldIntentRevision;
    private const string ZerobotDna = "0 0 0 0 0 0 0 0 0 0 0 0 0 0 0 0 0 0 0 0";
    private const string FeederDna = "cond\r\nstart\r\n-2 .shoot store\r\n50 .shootval store\r\n314 rnd .aimdx store\r\nstop";
    private const string FeederReproducerDna = "cond\r\nstart\r\n-2 302 1 rnd rnd rnd rnd rnd rnd mult add .shoot store\r\n50 .shootval store\r\n314 rnd .aimdx store\r\nstop";

    public ObservableCollection<SetupSpeciesRow> Species { get; } = [];
    public event Action<WorldSetupOptions>? WorldCreated;
    internal bool InitialKeepGraphsUpdatingOnClose { get; }
    internal bool InitialNewSeedOnLoad { get; }
    internal bool InitialOldColors { get; }
    internal bool UsesExternalSetup { get; private set; }

    internal void OpenFromTitle()
    {
        _fromTitle = true;
        Title = "Custom pond";
        WindowState = WindowState.Normal;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _onboardingDismissed = true;
        OnboardingPanel.IsVisible = false;
        BackToTitle.IsVisible = true;
        Backend.IsVisible = BackendTitle.IsVisible = SetupWorkActions.IsVisible = false;
        SetupMenus.IsVisible = SetupMenus.IsEnabled = RestartTab.IsVisible = false;
        ResetPond.IsVisible = true;
        GlobalSettingsButton.IsVisible = false;
        RecoverButton.IsVisible = _storage.FindLatestAutosave() is not null;
        StartingModeTitle.Text = "Choose your starting population";
        CreateWorldButton.Content = "Launch pond";
        Controls.ActionIcon.SetAlwaysShowLabels(CreateWorldButton, true);
        Avalonia.Automation.AutomationProperties.SetName(CreateWorldButton, "Launch pond");
        ResetCustomPond();
    }

    private void ResetCustomPond()
    {
        var options = OpeningPond.Create(_profileSettings);
        ApplySetupOptions(options);
        _workflow.Reset(options);
        _startingChloroplastsConfigured = _liveStartingChloroplastsConfigured = true;
        _allowEmptyStartupRoster = false;
        UsesExternalSetup = false;
        SetupStatus.Text = "Adjust the starting population or add a species you designed.";
    }

    private void BackToTitle_Click(object? sender, RoutedEventArgs e) => Close();

    public SetupWindow() : this(AvaloniaDesktopStorageService.Instance)
    {
    }

    public SetupWindow(IDesktopStorageService storage, float? nativeGaussianSpare = null, byte? nativeSunChange = null,
        NativeProcessCachesSnapshot? nativeProcessCaches = null, WorldSetupOptions? speciesEditor = null, bool allowLastExitResume = true,
        bool loadLastExitSettings = true, bool nativeSpeciesImport = true,
        Func<string, string, bool, Task<NativeSpeciesAppearance?>>? stageNativeAppearance = null, int? startChloroplasts = null, bool? nativeOldColors = null)
    {
        _speciesEditor = speciesEditor is not null;
        _nativeSpeciesImport = nativeSpeciesImport;
        _stageNativeAppearance = stageNativeAppearance;
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _nativeGaussianSpare = nativeGaussianSpare;
        _nativeSunChange = nativeSunChange;
        _nativeProcessCaches = nativeProcessCaches;
        _workflow = new(new WorldSetupOptions());
        InitializeComponent();
        WireGeneralQuickControls();
        ButtonLabelSettings.Bind(this, _storage, () => !_fromTitle);
        ViewMenu.Items.Add(ButtonLabelSettings.CreateMenuItem(() => ButtonLabelSettings.OpenAsync(this, _storage)));
        Seed.Text = DefaultWorldSeed.ToString(CultureInfo.InvariantCulture);
        WorldWidth.ValueChanged += (_, _) => { if (_controlsReady) _nativeFieldSize = null; };
        WorldHeight.ValueChanged += (_, _) => { if (_controlsReady) _nativeFieldSize = null; };
        if (!_speciesEditor)
            CreateWorldButton.HotKey = new KeyGesture(Key.Enter, KeyModifiers.Control);
        DataContext = this;
        _controlsReady = true;
        LoadMode(StartingMode.StarterBotsAndVegetables);
        if (!_speciesEditor)
        {
            _profileSettings = ReadProfileSettings(_storage, out var error);
            if (error is not null) SetupStatus.Text = $"GLOBAL SETTINGS LOAD FAILED · {error}";
            InitialNewSeedOnLoad = _profileSettings.Main.EffectiveNewSeedOnLoad;
            ApplyGlobalSettings(_profileSettings);
            InitialKeepGraphsUpdatingOnClose = _profileSettings.Main.KeepGraphsUpdatingOnClose is true;
        }
        if ((startChloroplasts ?? _profileSettings.Main.StartChloroplasts) is { } amount)
        {
            _environment = _environment with { Vegetation = _environment.Vegetation with { StartChloroplasts = amount } };
            _startingChloroplastsConfigured = _liveStartingChloroplastsConfigured = true;
        }
        InitialOldColors = nativeOldColors ?? (speciesEditor?.GlobalSettings ?? _globalSettings).Main.EffectiveOldColors;
        _workflow.Reset(ReadSetupOptions(DefaultWorldSeed));
        if (!_speciesEditor && loadLastExitSettings) RestoreLastExitSettings();
        // A successfully opened world already records its setup. The tip is
        // optional; a returning player needn't dismiss it to be recognized.
        UpdateOnboardingVisibility();
        if (OnboardingPanel.IsVisible)
        {
            StartingModeTitle.Text = "Choose a world";
            CreateWorldButton.Content = "Make a world";
            Avalonia.Automation.AutomationProperties.SetName(CreateWorldButton, "Make a world");
            Opened += (_, _) =>
            {
                if (string.IsNullOrEmpty(SetupStatus.Text)) CreateWorldButton.Focus(NavigationMethod.Tab);
            };
        }
        ResumeMenuItem.IsVisible = !_speciesEditor && allowLastExitResume && _storage.FindLastExitSimulation() is not null;
        if (speciesEditor is not null)
        {
            ApplySetupOptions(speciesEditor);
            _workflow.Reset(speciesEditor);
            Title = "Species settings";
            WindowState = WindowState.Normal;
            SetupSurfaceGrid.ColumnDefinitions = new ColumnDefinitions("0,*,0");
            WorldSettingsPanel.IsVisible = false;
            StartingModeTitle.IsVisible = false;
            StartingModeChoices.IsVisible = false;
            SimulationSettingsTabs.IsEnabled = false;
            FileMenu.IsVisible = FileMenu.IsEnabled = false;
            ViewMenu.IsVisible = ViewMenu.IsEnabled = false;
            NewCultureActions.IsVisible = false;
            SpeciesEditActions.IsVisible = true;
            SetupStatus.Text = "Apply changes to the current world, or start a new one.";
        }
        else
        {
            SizeChanged += (_, e) => UpdateSetupLayout(e.NewSize.Width);
        }
    }

    private void UpdateSetupLayout(double width)
    {
        var compact = width is > 0 and < WideSetupWidth;
        if (_compactLayout == compact) return;

        // Never hide the input currently being edited just because the window
        // crossed the breakpoint. Both pages keep the same controls and drafts.
        var focused = FocusManager?.GetFocusedElement() as Avalonia.Visual;
        if (compact && focused is not null)
        {
            if (WorldSettingsPanel.IsVisualAncestorOf(focused))
                CompactWorld.IsChecked = true;
            else if (SpeciesRosterScroll.IsVisualAncestorOf(focused) || GeneralSettingsScroll.IsVisualAncestorOf(focused))
                CompactCulture.IsChecked = true;
        }
        _compactLayout = compact;
        FounderHeading.IsVisible = !compact;
        SetupSurfaceGrid.ColumnDefinitions = new ColumnDefinitions(compact ? "0,*,0" : "210,*,290");
        Grid.SetColumn(WorldSettingsPanel, compact ? 1 : 2);
        CompactSetupNavigation.IsVisible = compact;
        WideSetupNavigation.IsVisible = !compact;
        ShowSetupSection(CompactWorld.IsChecked == true);
        if (!compact && (ReferenceEquals(focused, CompactWorld) || ReferenceEquals(focused, CompactCulture)))
        {
            if (ReferenceEquals(focused, CompactWorld)) WorldWidth.Focus();
            else StarterMode.Focus();
        }
    }

    private void CompactSection_IsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        // The newly checked radio can notify before the old member unchecks.
        if (_compactLayout && sender is RadioButton { IsChecked: true } page)
            ShowSetupSection(ReferenceEquals(page, CompactWorld));
    }

    private void FitSetupDialog(Window dialog)
    {
        if (Bounds.Width >= WideSetupWidth && Bounds.Height >= WideSetupHeight) return;
        // The settings controls already scroll; keep their fixed action rows
        // inside a small owner instead of opening a larger off-screen window.
        dialog.MinWidth = Math.Min(dialog.MinWidth, Bounds.Width);
        dialog.MinHeight = Math.Min(dialog.MinHeight, Bounds.Height);
        dialog.Width = Math.Min(dialog.Width, Bounds.Width);
        dialog.Height = Math.Min(dialog.Height, Bounds.Height);
    }

    private void ShowSetupSection(bool showWorld)
    {
        var showGeneral = !_compactLayout && SimulationSettingsTabs.SelectedIndex == 1;
        WorldSettingsPanel.IsVisible = !_compactLayout || showWorld;
        GeneralSettingsScroll.IsVisible = showGeneral;
        SpeciesRosterScroll.IsVisible = (!_compactLayout && !showGeneral) || (_compactLayout && !showWorld);
    }

    internal static GlobalSettings ReadProfileSettings(IDesktopStorageService storage, out string? error)
    {
        error = null;
        try
        {
            var settings = storage.LoadGlobalSettings() ?? new();
            if (settings.Main.KeepGraphsUpdatingOnClose is null && storage.LoadGraphClosePreference() is { } keepUpdating)
                settings = settings with { Main = settings.Main with { KeepGraphsUpdatingOnClose = keepUpdating } };
            if (settings.Main.OldColors is null && storage.LoadOldColorsPreference() is { } oldColors)
                settings = settings with { Main = settings.Main with { OldColors = oldColors } };
            return settings;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or JsonException or ArgumentException or InvalidDataException)
        {
            error = exception.Message;
            return new();
        }
    }

    internal void ShowStartupLoadError(string error) => SetupStatus.Text = $"STARTUP LOAD FAILED · {error}";

    private void RestoreLastExitSettings()
    {
        var defaults = _workflow.Live;
        try
        {
            if (_storage.LoadLastExitSettings() is not { } settings) return;
            if (settings.GlobalSettings is not { Main: not null, League: not null, Costs: not null, AdvancedMutation: not null }
                || settings.Recording is null || settings.Species is null || settings.Species.Any(species => species is null)
                || settings.Gravity is not { Length: 2 } || settings.Obstacles is null)
                throw new InvalidDataException("Last-exit settings contain incomplete world data.");
            var setup = settings.ToWorldSetup();
            var saved = settings.GlobalSettings;
            // The global profile may have changed independently since the last quit.
            setup = setup with { GlobalSettings = _profileSettings with
            {
                Main = _profileSettings.Main with
                {
                    BodyCutoff = saved.Main.BodyCutoff,
                    GreedyEnforcement = saved.Main.GreedyEnforcement,
                    SafeMode = settings.Recording.SafeModeBackup,
                    EpigeneticReset = saved.Main.EpigeneticReset,
                    EpigeneticAmplification = saved.Main.EpigeneticAmplification,
                    TemporaryGeneData = saved.Main.TemporaryGeneData,
                },
                Costs = saved.Costs,
                AdvancedMutation = saved.AdvancedMutation,
                League = _profileSettings.League with
                {
                    DisqualificationRule = saved.League.DisqualificationRule,
                    RecognitionFudging = saved.League.RecognitionFudging,
                },
            }};
            _allowEmptyStartupRoster = setup.Species.Count == 0;
            ApplySetupOptions(setup);
            _workflow.Reset(setup);
            SetupStatus.Text = "LAST EXIT SETTINGS LOADED";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException
            or ArgumentException or InvalidDataException or NotSupportedException or OverflowException
            or InvalidOperationException or FormatException)
        {
            _allowEmptyStartupRoster = false;
            ApplySetupOptions(defaults);
            SetupStatus.Text = $"LAST EXIT SETTINGS LOAD FAILED · {error.Message}";
        }
    }

    private void Mode_Checked(object? sender, RoutedEventArgs e)
    {
        if (!_controlsReady) return;
        var culture = CurrentCulture();
        if (culture == _rosterCulture) return;

        // A culture card changes the recipe, not whether the current Setup
        // draft is discarded. Each card keeps its own edited rows in this window.
        _cultureRosters[_rosterCulture] = Species.ToArray();
        if (culture == SetupCulture.Evolution && DesktopControlRules.IsMaximumSpeed(Speed.SelectedIndex))
            Speed.LoadTicks(1);

        if (_cultureRosters.TryGetValue(culture, out var roster))
        {
            _rosterCulture = culture;
            UpdateSustenanceAvailability(CurrentMode());
            Species.Clear();
            foreach (var row in roster) Species.Add(row);
            SetupStatus.Text = "Restored this culture’s founder roster.";
        }
        else
        {
            LoadMode(CurrentMode());
            if (string.IsNullOrEmpty(SetupStatus.Text))
                SetupStatus.Text = "The previous roster is kept if you return to its culture.";
        }
    }

    private SetupCulture CurrentCulture() => EvolutionMode.IsChecked == true
        ? SetupCulture.Evolution
        : CurrentMode() switch
        {
            StartingMode.Zerobots => SetupCulture.Zerobots,
            StartingMode.ZerobotsAndVegetables => SetupCulture.MixedZerobots,
            _ => SetupCulture.Starter,
        };

    private void LoadMode(StartingMode mode)
    {
        _rosterCulture = CurrentCulture();
        UpdateSustenanceAvailability(mode);
        Species.Clear();
        try
        {
            if (mode == StartingMode.StarterBotsAndVegetables && EvolutionMode.IsChecked == true)
            {
                foreach (var species in OpeningPond.CreateRoster()) AddWorkshopSpecies(species);
            }
            else if (mode == StartingMode.StarterBotsAndVegetables)
            {
                Species.Add(new("Alga Minimalis", ReadBundled("Alga_Minimalis_Chloroplastus.txt"), true, 0xff4c963b, 300, 1_000, 0.5, true,
                    nativeSkin: _nativeSpeciesImport));
                Species.Add(new("Animal Minimalis", ReadBundled("Animal_Minimalis.txt"), false, 0xff239ac0, 100, 1_000, 1.0, true,
                    nativeSkin: _nativeSpeciesImport));
            }
            else
            {
                Species.Add(new("Zerobot", ZerobotDna, false, 0xff59636b, 100, 1_000, 10.0, false,
                    nativeSkin: _nativeSpeciesImport));
                if (mode == StartingMode.ZerobotsAndVegetables)
                    Species.Add(new("Energy Feeder", FeederDna, true, 0xff4c963b, 60, 2_000, 0.5, true,
                        nativeSkin: _nativeSpeciesImport));
            }
            SetupStatus.Text = string.Empty;
        }
        catch (Exception error) { SetupStatus.Text = error.Message; }
    }

    private static string ReadBundled(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Bots", name));

    internal static Func<string, string, bool, Task<NativeSpeciesAppearance?>> CreateNativeAppearanceProvider(
        uint? uniformState = null, TimeProvider? clock = null) => (filename, dna, oldColors) =>
    {
        var appearance = NativeEngineClient.StageNativeSetupAppearance(filename, dna, oldColors, uniformState, clock);
        if (appearance is not null) uniformState = appearance.UniformState;
        return Task.FromResult(appearance);
    };

    private void AddWorkshopSpecies(SpeciesImport draft) =>
        Species.Add(new(draft.Name, draft.Dna, draft.Vegetable, draft.Color, draft.InitialCount,
            draft.InitialEnergy, draft.MutationRate, draft.Reseed, draft.MinimumPopulation, skin: draft.Skin,
            mutationProfile: draft.MutationProfile, nativeSkin: _nativeSpeciesImport));

    private async void BuildSetupFounder_Click(object? sender, RoutedEventArgs e)
    {
        var designer = new BotWorkshopWindow(draft =>
        {
            if (Species.Any(row => row.Name.Equals(draft.Name, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("That name is already in the roster. Pick a different name.");
            AddWorkshopSpecies(draft);
            return Task.FromResult($"Added {draft.Name} to this pond’s founders.");
        }, "Add to roster");
        designer.UseDraftLibrary(_storage);
        FitSetupDialog(designer);
        if (await designer.ShowDialog<bool>(this))
            SetupStatus.Text = designer.ResultMessage;
    }

    private async void AddDna_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var main = (_speciesEditor ? _globalSettings : _profileSettings).Main;
            var mainDirectory = main.MainDirectory;
            var (count, energy) = _nativeSpeciesImport ? (5, 3_000) : (50, 1_000);
            var files = await _storage.OpenDnaFilesAsync(this, _nativeSpeciesImport ? mainDirectory : null,
                allowMultiple: !_nativeSpeciesImport);
            foreach (var file in files)
            {
                var name = _nativeSpeciesImport ? file.Name : Path.GetFileNameWithoutExtension(file.Name);
                var appearance = _nativeSpeciesImport && _stageNativeAppearance is not null
                    ? await _stageNativeAppearance(file.Name, file.Content, InitialOldColors)
                    : null;
                var color = appearance?.Argb ?? ((_nativeSpeciesImport, file.Name) switch
                {
                    (true, "Base.txt") => 0xff0000ff,
                    (true, "Mutate.txt" or "Test.txt") => 0xffff0000,
                    (true, "robotA.txt") => 0xffff8000,
                    (true, "robotB.txt") => 0xff0080ff,
                    _ => 0xffd07a2d,
                });
                Species.Add(new(name, file.Content, false, color, count, energy, 1.0, false,
                    comment: _nativeSpeciesImport ? LegacyDnaText.ReadLeadingComment(file.Content) : null,
                    skin: appearance?.Skin, mutationProfile: file.MutationProfile, dnaPath: file.LocalPath,
                    nativeSkin: _nativeSpeciesImport));
                UsesExternalSetup = true;
            }
        }
        catch (Exception error) { SetupStatus.Text = $"IMPORT FAILED · {error.Message}"; }
    }

    private void DuplicateSpecies_Click(object? sender, RoutedEventArgs e)
    {
        var source = sender is Button { Tag: SetupSpeciesRow row }
            ? row
            : Species.LastOrDefault();
        if (source is null)
        {
            SetupStatus.Text = "Add a species before duplicating it.";
            return;
        }

        Species.Add(source.Duplicate());
        SetupStatus.Text = $"DUPLICATED {source.Name.ToUpperInvariant()}";
    }

    private void RemoveSpecies_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: SetupSpeciesRow row }) Species.Remove(row);
    }

    private async void SpeciesMutationRates_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: SetupSpeciesRow row }) return;
        var dialog = new MutationRatesWindow(row.MutationProfile ?? _mutationSettings.Profile ?? MutationProfileUpdate.Default);
        FitSetupDialog(dialog);
        await dialog.ShowDialog(this);
        if (!dialog.Accepted) return;
        row.MutationProfile = dialog.Profile;
        SetupStatus.Text = $"MUTATION RATES SAVED FOR {row.Name.ToUpperInvariant()}";
    }

    private void CreateWorld_Click(object? sender, RoutedEventArgs e)
    {
        StartNew_Click(sender, e);
    }

    private void StartNew_Click(object? sender, RoutedEventArgs e)
    {
        if (!ValidateSpeciesRoster() || !TryReadWorldSeed(out var seed)) return;
        _workflow.UpdateWorkingCopy(_ => ReadSetupOptions(seed));
        var options = _workflow.StartNew();
        _liveStartingChloroplastsConfigured = true;
        if (_speciesEditor) { EditedOptions = options; StartNewRequested = true; Close(); }
        else PublishWorld(options);
    }

    private void Change_Click(object? sender, RoutedEventArgs e)
    {
        if (!ValidateSpeciesRoster() || !TryReadWorldSeed(out var seed)) return;
        _workflow.UpdateWorkingCopy(_ => ReadSetupOptions(seed));
        var options = _workflow.Change();
        _liveStartingChloroplastsConfigured = true;
        if (_speciesEditor) { EditedOptions = options; Close(); }
        else PublishWorld(options);
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e)
    {
        if (_speciesEditor) { Close(); return; }
        _workflow.Cancel();
        ApplySetupOptions(_workflow.WorkingCopy);
        _startingChloroplastsConfigured = _liveStartingChloroplastsConfigured;
        SetupStatus.Text = "WORKING COPY CANCELLED";
    }

    private void PublishWorld(WorldSetupOptions options)
    {
        ++_worldIntentRevision;
        WorldCreated?.Invoke(options with
        {
            GlobalSettings = WithGraphClosePreference(options.GlobalSettings),
            NativeGaussianSpare = _nativeGaussianSpare,
            NativeSunChange = _nativeSunChange,
            NativeProcessCaches = _nativeProcessCaches,
        });
    }

    private GlobalSettings WithGraphClosePreference(GlobalSettings settings) => settings with
    {
        Main = settings.Main with { KeepGraphsUpdatingOnClose = _globalSettings.Main.KeepGraphsUpdatingOnClose },
    };

    private bool ValidateSpeciesRoster()
    {
        if (Species.Count > 0 || (!_speciesEditor
            && (_allowEmptyStartupRoster || _legacySettingsFields is not null)
            && CurrentMode() == StartingMode.StarterBotsAndVegetables)) return true;
        SetupStatus.Text = "Add at least one species.";
        return false;
    }

    private bool TryReadWorldSeed(out ulong seed)
    {
        // A seed is an exact identifier, not a decimal amount to coerce or clamp.
        if (ulong.TryParse(Seed.Text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out seed)) return true;
        SetupStatus.Text = "Enter a whole-number seed from 0 to 18446744073709551615.";
        if (_compactLayout) CompactWorld.IsChecked = true;
        Seed.Focus();
        Seed.BringIntoView();
        return false;
    }

    private WorldSetupOptions ReadSetupOptions(ulong seed, WorldSetupOptions? staged = null)
    {
        staged ??= _workflow.WorkingCopy;
        var mode = CurrentMode();
        var sustenance = (ZerobotSustenance)Math.Max(0, Sustenance.SelectedIndex);
        var species = Species.Select((row, index) => row.ToImport(index)).ToList();
        if (!_speciesEditor && species.Count > 0 && mode != StartingMode.StarterBotsAndVegetables)
        {
            if (sustenance == ZerobotSustenance.PhotosyntheticZerobots)
                species[0] = species[0] with { Vegetable = true };
            if (sustenance is ZerobotSustenance.FeederReproducerVegetables or ZerobotSustenance.EnergyOnlyVegetables)
            {
                var expectedDna = sustenance == ZerobotSustenance.FeederReproducerVegetables ? FeederReproducerDna : FeederDna;
                var updatedExistingFeeder = false;
                for (var i = 0; i < species.Count; i++)
                {
                    if (!species[i].Name.Contains("Feeder", StringComparison.OrdinalIgnoreCase)) continue;
                    updatedExistingFeeder = true;
                    if (species[i].Dna == FeederDna || species[i].Dna == FeederReproducerDna)
                        species[i] = species[i] with { Dna = expectedDna };
                }
                if (!updatedExistingFeeder)
                    species.Add(new SpeciesImport("Zerobot Feeder", expectedDna, true, 0xff4c963b, 60, 2_000, 20, true, 0.5f));
            }
        }
        var speed = Speed.Ticks;
        float fieldWidth = (float)(WorldWidth.Value ?? 16_000);
        float fieldHeight = (float)(WorldHeight.Value ?? 12_000);
        return new WorldSetupOptions
        {
            StartingMode = mode,
            PreferPondView = !_speciesEditor && EvolutionMode.IsChecked == true,
            ZerobotSustenance = sustenance,
            AutomaticZerobotProgression = AutomaticProgression.IsChecked == true,
            OrdinaryRestartOnExtinction = OrdinaryRestartToggle.IsChecked == true,
            Backend = ((ComboBoxItem)Backend.SelectedItem!).Content?.ToString() ?? "Auto",
            Seed = seed,
            PopulationCapacity = (int)(PopulationCap.Value ?? 25_000),
            VegetablePopulationCap = (int)(VegetablePopulationCap.Value ?? 500),
            WorldWidth = fieldWidth,
            WorldHeight = fieldHeight,
            NativeFieldSize = _nativeFieldSize,
            NativeCostPreset = staged.NativeCostPreset ?? Db2CostPreset.Custom,
            SimulationCosts = staged.SimulationCosts,
            MetabolismCost = _environment.MetabolismCost,
            VegetableEnergyPerTick = _environment.VegetableEnergyPerTick,
            SunlightEnergy = _environment.SunlightEnergy,
            Gravity = _environment.Gravity.ToArray(),
            Drag = _environment.Drag,
            BrownianMotion = _environment.BrownianMotion,
            Physics = _environment.Physics,
            Shots = _environment.Shots,
            CorpseDecay = _environment.CorpseDecay ?? new Db2CorpseDecayOptions(),
            Waste = _environment.Waste ?? new Db2WasteOptions(),
            Vegetation = ReadSetupVegetation(mode, sustenance),
            Recording = _environment.Recording ?? new Db2RecordingOptions(),
            AutoSpeciation = _environment.AutoSpeciation,
            SpeciationGeneticDistancePercent = _environment.SpeciationGeneticDistancePercent,
            FixedBotRadii = staged.FixedBotRadii,
            TiesEnabled = staged.TiesEnabled,
            RobotFixingAllowed = staged.RobotFixingAllowed,
            AsexualReproductionAllowed = staged.AsexualReproductionAllowed,
            ToroidalWorld = _environment.ToroidalWorld,
            WrapX = _environment.WrapX,
            WrapY = _environment.WrapY,
            TicksPerUpdate = speed,
            Species = species,
            GlobalSettings = _globalSettings,
            MutationSettings = _mutationSettings,
            ShapesVisible = _environment.ShapesVisible ?? false,
            ShapeCreation = _shapeCreation,
            ShapeDrift = _shapeDrift,
            Obstacles = _obstacles.Select(obstacle => obstacle.ResolveSetupBounds(fieldWidth, fieldHeight)).ToArray(),
            LegacySettingsFields = _legacySettingsFields,
        };
    }

    private Db2VegetationOptions ReadSetupVegetation(StartingMode mode, ZerobotSustenance sustenance) =>
        !_speciesEditor && EvolutionMode.IsChecked == true && !_startingChloroplastsConfigured
            && _environment.Vegetation.StartChloroplasts == 0
            ? _environment.Vegetation with { StartChloroplasts = 160 }
            : !_speciesEditor && !_startingChloroplastsConfigured && _environment.Vegetation.StartChloroplasts == 0
            && mode != StartingMode.StarterBotsAndVegetables && sustenance == ZerobotSustenance.PhotosyntheticZerobots
            ? _environment.Vegetation with { StartChloroplasts = 16_000 }
            : _environment.Vegetation;

    private bool _syncingGeneralControls;
    private bool _onboardingDismissed;

    private void WireGeneralQuickControls()
    {
        SyncGeneralQuickControls();
        GamePreferences.Changed += OnGamePreferencesChanged;
        GeneralMusicToggle.IsCheckedChanged += (_, _) =>
        {
            if (!_syncingGeneralControls)
                GamePreferences.UpdateAudio(GamePreferences.Audio with { MusicEnabled = GeneralMusicToggle.IsChecked == true });
        };
        GeneralMusicSlider.ValueChanged += (_, _) =>
        {
            if (_syncingGeneralControls) return;
            var pct = Math.Round(GeneralMusicSlider.Value);
            GeneralMusicValue.Text = $"{pct:0}%";
            GamePreferences.UpdateAudio(GamePreferences.Audio with { MusicVolume = (float)(pct / 100.0) });
        };
        GeneralSfxToggle.IsCheckedChanged += (_, _) =>
        {
            if (!_syncingGeneralControls)
                GamePreferences.UpdateAudio(GamePreferences.Audio with { SfxEnabled = GeneralSfxToggle.IsChecked == true });
        };
        GeneralSfxSlider.ValueChanged += (_, _) =>
        {
            if (_syncingGeneralControls) return;
            var pct = Math.Round(GeneralSfxSlider.Value);
            GeneralSfxValue.Text = $"{pct:0}%";
            GamePreferences.UpdateAudio(GamePreferences.Audio with { SfxVolume = (float)(pct / 100.0) });
        };
        void PushGfx()
        {
            if (_syncingGeneralControls) return;
            GamePreferences.UpdateGraphics(GamePreferences.Graphics with
            {
                OrganicMicroscopy = GeneralOrganicCellsToggle.IsChecked == true,
                ShowShotImpacts = GeneralShotImpactsToggle.IsChecked == true,
                ShowVisionCones = GeneralVisionConesToggle.IsChecked == true,
                AmbientWaterMotion = GeneralAmbientMotionToggle.IsChecked == true,
            });
        }
        GeneralOrganicCellsToggle.IsCheckedChanged += (_, _) => PushGfx();
        GeneralShotImpactsToggle.IsCheckedChanged += (_, _) => PushGfx();
        GeneralVisionConesToggle.IsCheckedChanged += (_, _) => PushGfx();
        GeneralAmbientMotionToggle.IsCheckedChanged += (_, _) => PushGfx();
    }

    private void OnGamePreferencesChanged()
    {
        if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
        {
            SyncGeneralQuickControls();
            UpdateOnboardingVisibility();
        }
        else
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                SyncGeneralQuickControls();
                UpdateOnboardingVisibility();
            });
        }
    }

    private void UpdateOnboardingVisibility()
    {
        OnboardingPanel.IsVisible = !_speciesEditor
            && !_onboardingDismissed
            && GamePreferences.Interface.ShowContextualTips
            && _storage.IsFirstRun
            && _storage.FindLastStart() is null;
    }

    private void SyncGeneralQuickControls()
    {
        _syncingGeneralControls = true;
        var audio = GamePreferences.Audio;
        GeneralMusicToggle.IsChecked = audio.MusicEnabled;
        GeneralMusicSlider.Value = Math.Round(audio.MusicVolume * 100);
        GeneralMusicValue.Text = $"{Math.Round(audio.MusicVolume * 100):0}%";
        GeneralSfxToggle.IsChecked = audio.SfxEnabled;
        GeneralSfxSlider.Value = Math.Round(audio.SfxVolume * 100);
        GeneralSfxValue.Text = $"{Math.Round(audio.SfxVolume * 100):0}%";
        var gfx = GamePreferences.Graphics;
        GeneralOrganicCellsToggle.IsChecked = gfx.OrganicMicroscopy;
        GeneralShotImpactsToggle.IsChecked = gfx.ShowShotImpacts;
        GeneralVisionConesToggle.IsChecked = gfx.ShowVisionCones;
        GeneralAmbientMotionToggle.IsChecked = gfx.AmbientWaterMotion;
        _syncingGeneralControls = false;
    }

    private async void OpenAudioSettings_Click(object? sender, RoutedEventArgs e) => await EditGlobalSettingsAsync(4);
    private async void OpenKeyBindings_Click(object? sender, RoutedEventArgs e) => await EditGlobalSettingsAsync(5);
    private async void OpenEcosystemSettings_Click(object? sender, RoutedEventArgs e) => await EditAdvancedSettingsAsync(1);
    private void BackToSpecies_Click(object? sender, RoutedEventArgs e) => SimulationSettingsTabs.SelectedIndex = 0;

    private async void SimulationSettingsTab_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_controlsReady || _compactLayout || !ReferenceEquals(e.Source, SimulationSettingsTabs)) return;
        var section = SimulationSettingsTabs.SelectedIndex;
        if (section == 0)
        {
            SpeciesRosterScroll.IsVisible = true;
            GeneralSettingsScroll.IsVisible = false;
            return;
        }
        if (section == 1)
        {
            SyncGeneralQuickControls();
            SpeciesRosterScroll.IsVisible = false;
            GeneralSettingsScroll.IsVisible = true;
            return;
        }
        if (section == 2) await EditAdvancedSettingsAsync(2);
        else if (section == 3) await EditAdvancedSettingsAsync(0);
        else if (section == 4) await EditGlobalSettingsAsync(2);
        else return;
        _controlsReady = false;
        SimulationSettingsTabs.SelectedIndex = 0;
        SpeciesRosterScroll.IsVisible = true;
        GeneralSettingsScroll.IsVisible = false;
        _controlsReady = true;
    }

    private async void Advanced_Click(object? sender, RoutedEventArgs e) => await EditAdvancedSettingsAsync(0);

    private async Task EditAdvancedSettingsAsync(int selectedTab)
    {
        try
        {
            var snapshot = EngineSnapshot.Empty with
            {
                MutationSettings = new(_mutationSettings.Enabled, _mutationSettings.GlobalMultiplier)
                {
                    Profile = _mutationSettings.Profile ?? MutationProfileUpdate.Default,
                },
                Species = new[] { new SpeciesSnapshot("Default", false, 0, 0, false) }
                    .Concat(Species.Select(row => new SpeciesSnapshot(row.Name, row.Vegetable,
                        row.Color, row.MinimumPopulation, row.Reseed, (float)row.MutationRate))).ToArray(),
            };
            var initial = _environment.Vegetation.StartChloroplasts;
            var presented = ReadSetupVegetation(CurrentMode(), (ZerobotSustenance)Math.Max(0, Sustenance.SelectedIndex));
            var staged = _workflow.WorkingCopy;
            var costs = staged.SimulationCosts ?? _globalSettings.Costs;
            var dialog = new AdvancedSettingsWindow(_environment with { Vegetation = presented }, snapshot, selectedTab,
                costs, currentCostPreset: staged.NativeCostPreset ?? Db2CostPreset.Custom);
            FitSetupDialog(dialog);
            await dialog.ShowDialog(this);
            if (!dialog.Accepted) return;
            if (dialog.CostPresetUpdate is not null || dialog.CostUpdate is not null)
                _workflow.UpdateWorkingCopy(options => options with
                {
                    NativeCostPreset = dialog.CostPresetUpdate ?? options.NativeCostPreset ?? Db2CostPreset.Custom,
                    SimulationCosts = dialog.CostUpdate ?? costs,
                });
            _environment = dialog.Update;
            if (_environment.Vegetation.StartChloroplasts != presented.StartChloroplasts)
                _startingChloroplastsConfigured = true;
            else if (initial != presented.StartChloroplasts)
                _environment = _environment with
                {
                    Vegetation = _environment.Vegetation with { StartChloroplasts = initial },
                };
            _globalSettings = _globalSettings with
            {
                Main = _globalSettings.Main with { SafeMode = _environment.Recording?.SafeModeBackup ?? false },
            };
            var mutationUpdate = dialog.MutationUpdate;
            // Species do not have engine IDs until startup imports them. Keep
            // their percentages on the startup definitions rather than sending
            // live-world IDs to an engine that has not registered them yet.
            _mutationSettings = mutationUpdate with
            {
                SpeciesRates = [],
                Profile = mutationUpdate.Profile ?? _mutationSettings.Profile,
            };
            foreach (var rate in mutationUpdate.SpeciesRates)
                if (rate.Species > 0 && rate.Species <= Species.Count)
                    Species[(int)rate.Species - 1].MutationRate = rate.Rate;
            SetupStatus.Text = "ADVANCED SETTINGS APPLIED";
        }
        catch (Exception error)
        {
            SetupStatus.Text = $"ADVANCED SETTINGS FAILED: {error.Message}";
        }
    }

    private async void GlobalSettings_Click(object? sender, RoutedEventArgs e) => await EditGlobalSettingsAsync(0);

    private async Task EditGlobalSettingsAsync(int selectedTab)
    {
        try
        {
            var dialog = new GlobalSettingsWindow(_globalSettings);
            if (_fromTitle) dialog.ForPond(ClientSize);
            dialog.FindControl<TabControl>("Tabs")!.SelectedIndex = selectedTab;
            FitSetupDialog(dialog);
            await dialog.ShowDialog(this);
            if (!dialog.Accepted) return;
            if (_fromTitle)
            {
                SetupStatus.Text = "Game settings saved.";
                return;
            }
            await _storage.SaveGlobalSettingsAsync(dialog.Settings);
            _profileSettings = dialog.Settings;
            ApplyGlobalSettings(_profileSettings);
            SetupStatus.Text = "GLOBAL SETTINGS SAVED";
        }
        catch (Exception error)
        {
            SetupStatus.Text = $"GLOBAL SETTINGS FAILED: {error.Message}";
        }
    }

    private void ApplyGlobalSettings(GlobalSettings settings)
    {
        _globalSettings = settings;
        _environment = _environment with
        {
            Recording = (_environment.Recording ?? new()) with { SafeModeBackup = settings.Main.SafeMode },
        };
    }

    private async void SaveSettings_Click(object? sender, RoutedEventArgs e)
    {
        if (!TryReadWorldSeed(out var seed)) return;
        try
        {
            var settings = ReadDesktopSettings(seed);
            SetupStatus.Text = await _storage.SaveSettingsAsync(this, settings, _profileSettings.Main.MainDirectory)
                ? "SETTINGS SAVED"
                : "SETTINGS SAVE CANCELLED";
        }
        catch (Exception error)
        {
            SetupStatus.Text = $"SETTINGS SAVE FAILED: {error.Message}";
        }
    }

    private async void LoadSettings_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var settings = await _storage.OpenSettingsAsync(this, _profileSettings.Main.MainDirectory);
            if (settings is null)
            {
                SetupStatus.Text = "SETTINGS LOAD CANCELLED";
                return;
            }

            ApplyDesktopSettings(settings);
            UsesExternalSetup = true;
            SetupStatus.Text = "SETTINGS LOADED";
        }
        catch (Exception error)
        {
            SetupStatus.Text = $"SETTINGS LOAD FAILED: {error.Message}";
        }
    }

    private DesktopSettings ReadDesktopSettings(ulong seed)
    {
        _workflow.UpdateWorkingCopy(_ => ReadSetupOptions(seed));
        return DesktopSettings.FromWorldSetup(_workflow.WorkingCopy);
    }

    private void ApplyDesktopSettings(DesktopSettings settings)
    {
        var setup = settings.ToWorldSetup(_workflow.Live);
        if (setup.SimulationCosts is not null || settings.LegacySettingsFields is not null)
            setup = setup with
            {
                SimulationCosts = setup.EffectiveSimulationCosts,
                GlobalSettings = setup.GlobalSettings with { Costs = _profileSettings.Costs },
            };
        ApplySetupOptions(setup);
        _startingChloroplastsConfigured = true;
        _workflow.LoadWorkingCopy(setup);
    }

    private void ApplySetupOptions(WorldSetupOptions setup)
    {
        _cultureRosters.Clear();
        _controlsReady = false;
        Backend.SelectedIndex = setup.Backend.ToUpperInvariant() switch
        {
            "CPU" => 1,
            "GPU" => 2,
            _ => 0,
        };
        WorldWidth.LoadTrusted((decimal)setup.WorldWidth);
        WorldHeight.LoadTrusted((decimal)setup.WorldHeight);
        _nativeFieldSize = setup.NativeFieldSize;
        PopulationCap.LoadTrusted(setup.PopulationCapacity);
        VegetablePopulationCap.LoadTrusted(setup.VegetablePopulationCap);
        Seed.Text = setup.Seed.ToString(CultureInfo.InvariantCulture);
        Speed.LoadTicks(setup.TicksPerUpdate);
        Sustenance.SelectedIndex = (int)setup.ZerobotSustenance;
        AutomaticProgression.IsChecked = setup.AutomaticZerobotProgression;
        OrdinaryRestartToggle.IsChecked = setup.OrdinaryRestartOnExtinction;
        _environment = setup.ToEnvironmentUpdate();
        _globalSettings = _speciesEditor ? setup.GlobalSettings : WithGraphClosePreference(setup.GlobalSettings);
        _globalSettings = _globalSettings with
        {
            Main = _globalSettings.Main with { SafeMode = _environment.Recording?.SafeModeBackup ?? false },
        };
        _mutationSettings = setup.MutationSettings;
        _shapeCreation = setup.ShapeCreation;
        _shapeDrift = setup.ShapeDrift;
        _obstacles = setup.Obstacles;
        _legacySettingsFields = setup.LegacySettingsFields;
        var isEvolutionRoster = setup.StartingMode == StartingMode.StarterBotsAndVegetables
            && (setup.Species.Count == 0
                || setup.Species.Any(s => s.Name.Equals("Reef grazer", StringComparison.OrdinalIgnoreCase)
                                       || s.Name.Equals("Sun leaf", StringComparison.OrdinalIgnoreCase)));
        EvolutionMode.IsChecked = isEvolutionRoster;
        StarterMode.IsChecked = setup.StartingMode == StartingMode.StarterBotsAndVegetables && !isEvolutionRoster;
        ZerobotMode.IsChecked = setup.StartingMode == StartingMode.Zerobots;
        ZerobotVegetableMode.IsChecked = setup.StartingMode == StartingMode.ZerobotsAndVegetables;
        _rosterCulture = CurrentCulture();
        if (setup.Species.Count == 0 && setup.LegacySettingsFields is null && !_allowEmptyStartupRoster)
            LoadMode(setup.StartingMode);
        else
        {
            UpdateSustenanceAvailability(setup.StartingMode);
            Species.Clear();
            foreach (var species in setup.Species)
                Species.Add(new(species.Name, species.Dna, species.Vegetable, species.Color,
                    species.InitialCount, species.InitialEnergy, species.MutationRate, species.Reseed,
                    species.MinimumPopulation, species.Comment, species.Placement, species.Skin, species.Restrictions,
                    species.MutationProfile, species.DnaPath, species.SpeciesId, nativeSkin: _nativeSpeciesImport));
        }
        _controlsReady = true;
    }

    private void NewWorld_Click(object? sender, RoutedEventArgs e)
    {
        ++_worldIntentRevision;
        if (_fromTitle) { ResetCustomPond(); return; }
        _allowEmptyStartupRoster = false;
        UsesExternalSetup = false;
        _cultureRosters.Clear();
        _environment = EnvironmentUpdate.Default with
        {
            Vegetation = Db2VegetationOptions.Default with { StartChloroplasts = _environment.Vegetation.StartChloroplasts },
        };
        _shapeCreation = null;
        _shapeDrift = null;
        _obstacles = [];
        _legacySettingsFields = null;
        _mutationSettings = MutationSettingsUpdate.Default;
        ApplyGlobalSettings(_profileSettings);
        _nativeFieldSize = null;
        Backend.SelectedIndex = 0;
        WorldWidth.Value = 16_000;
        WorldHeight.Value = 12_000;
        Seed.Text = DefaultWorldSeed.ToString(CultureInfo.InvariantCulture);
        PopulationCap.Value = 25_000;
        VegetablePopulationCap.Value = 500;
        Speed.LoadTicks(100);
        Sustenance.SelectedIndex = 3;
        AutomaticProgression.IsChecked = true;
        OrdinaryRestartToggle.IsChecked = false;
        _legacySettingsFields = null;
        StarterMode.IsChecked = true;
        LoadMode(CurrentMode());
        _workflow.Reset(ReadSetupOptions(DefaultWorldSeed, new WorldSetupOptions()));
        _liveStartingChloroplastsConfigured = _startingChloroplastsConfigured;
        SetupStatus.Text = "New world defaults restored.";
    }

    private void ChangeSeed_Click(object? sender, RoutedEventArgs e)
    {
        Seed.Text = Random.Shared.NextInt64(1, long.MaxValue).ToString(CultureInfo.InvariantCulture);
        SetupStatus.Text = "A new local seed is staged.";
    }

    private async void OpenSave_Click(object? sender, RoutedEventArgs e)
    {
        // A newer chooser, New World, or a completed launch supersedes this answer.
        var revision = ++_worldIntentRevision;
        var path = await _storage.PickSimulationPathAsync(this);
        if (path is not null && revision == _worldIntentRevision)
            OpenSavedWorld(path);
    }

    protected override void OnClosed(EventArgs e)
    {
        ++_worldIntentRevision;
        GamePreferences.Changed -= OnGamePreferencesChanged;
        base.OnClosed(e);
    }

    private void Resume_Click(object? sender, RoutedEventArgs e)
    {
        if (!ResumeMenuItem.IsVisible) return;
        if (_storage.FindLastExitSimulation() is { } path)
            OpenSavedWorld(path);
        else
        {
            ResumeMenuItem.IsVisible = false;
            SetupStatus.Text = "No last simulation is available.";
        }
    }

    private void OpenSavedWorld(string path, bool recover = false) => PublishWorld(new WorldSetupOptions
    {
        LoadSavePath = path, IsAutosaveRecovery = recover, GlobalSettings = _profileSettings,
        Vegetation = Db2VegetationOptions.Default with { StartChloroplasts = _environment.Vegetation.StartChloroplasts },
    });

    private async void Exit_Click(object? sender, RoutedEventArgs e)
    {
        if (_fromTitle) { Close(); return; }
        if (_exitPromptOpen) return;
        _exitPromptOpen = true;
        try
        {
            if (await new QuitConfirmationWindow().ShowDialog<bool>(this)) Close();
        }
        finally { _exitPromptOpen = false; }
    }

    private async void About_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new AboutWindow();
        await dialog.ShowDialog(this);
    }

    private void SetupWindow_KeyDown(object? sender, KeyEventArgs e)
    {
        if (_fromTitle && e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
            return;
        }
        if (_speciesEditor)
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            return;
        }
        if (e.Key == Key.F1)
        {
            About_Click(sender, new RoutedEventArgs());
            e.Handled = true;
            return;
        }

        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        switch (e.Key)
        {
            case Key.Enter:
                CreateWorld_Click(sender, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.N:
                NewWorld_Click(sender, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.O:
                OpenSave_Click(sender, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.OemComma:
                Advanced_Click(sender, new RoutedEventArgs());
                e.Handled = true;
                break;
        }
    }

    private void UpdateSustenanceAvailability(StartingMode mode)
    {
        var enabled = mode != StartingMode.StarterBotsAndVegetables;
        Sustenance.IsEnabled = enabled;
        AutomaticProgression.IsEnabled = enabled;
        OrdinaryRestartToggle.IsEnabled = !enabled;
        SustenanceLabel.Text = "ZEROBOT SUSTENANCE";
        SustenanceHint.Text = enabled
            ? "Optional assistance while functional DNA evolves."
            : "Starter bots always use normal metabolism and DB2 vegetable feeding.";
    }

    private void Recover_Click(object? sender, RoutedEventArgs e)
    {
        var latest = _storage.FindLatestAutosave();
        if (latest is null) { SetupStatus.Text = "No autosave is available."; return; }
        OpenSavedWorld(latest, recover: true);
    }

    private async void OnboardingGotIt_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            await _storage.MarkFirstRunCompleteAsync();
            _onboardingDismissed = true;
            OnboardingPanel.IsVisible = false;
            // Keep error text (if any) when the player simply hides the hint.
            CreateWorldButton.Focus(NavigationMethod.Tab);
        }
        catch (Exception error)
        {
            SetupStatus.Text = $"ONBOARDING FAILED: {error.Message}";
        }
    }

    private StartingMode CurrentMode() => ZerobotMode.IsChecked == true
        ? StartingMode.Zerobots
        : ZerobotVegetableMode.IsChecked == true
            ? StartingMode.ZerobotsAndVegetables
            : StartingMode.StarterBotsAndVegetables;
}
