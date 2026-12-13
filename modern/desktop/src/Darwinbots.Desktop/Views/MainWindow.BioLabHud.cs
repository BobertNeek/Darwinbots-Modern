using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;

namespace Darwinbots.Desktop.Views;

/// <summary>
/// Phase 2.1 (Full-Bleed Wet-Lab Floating Frosted-Slate HUD),
/// Phase 3.2 (Dish Tools &amp; In-Pond Gene Splicer launcher),
/// Phase 4.3 (Auto-Director Camera), Phase 5 (Biome Palette),
/// Phase 6.3 (Hall of Fame Bestiary), Phase 7 (Hyper-Warp Observatory),
/// and Phase 8 (PNG Gene Cards &amp; League Arena) integration on MainWindow.
/// </summary>
public sealed partial class MainWindow
{
    private readonly AutoDirectorCamera _autoDirector = new();
    private bool _bioLabHudActive;
    private bool _autoDirectorEnabled;
    private bool _leftDrawerOpen = true;
    private bool _rightDrawerOpen = true;
    private bool _hyperWarpSuspendsViewport;
    private HudPresetOption _lastAppliedHudPreset = GamePreferences.Interface.HudPreset;
    private bool _lastAppliedShowToolsDrawer = GamePreferences.Interface.ShowToolsDrawer;
    private bool _lastAppliedShowInspectorDrawer = GamePreferences.Interface.ShowInspectorDrawer;
    private bool _syncingBioAudioControls;
    private CheckBox? _bioMusicToggle;
    private CheckBox? _bioSfxToggle;
    private Slider? _bioMusicSlider;
    private Slider? _bioSfxSlider;

    private Grid? _bioLabOverlay;
    private Grid? _bioPauseMenuOverlay;
    private bool _pauseMenuWasRunning;
    private Border? _bioTopPill;
    private Border? _bioLeftDrawer;
    private Border? _bioRightDrawer;
    private Border? _bioPerfOverlayBadge;
    private TextBlock? _bioPerfOverlayText;
    private Button? _bioLeftToggle;
    private Button? _bioRightToggle;
    private ToggleButton? _bioFastModeToggle;
    private Button? _bioSpeedButton;
    private ToggleButton? _bioAutoDirectorToggle;
    private ToggleButton? _bioAudioMuteToggle;
    private Button? _bioGpuTurboButton;
    private Button? _bioFollowButton;
    private TextBlock? _bioTelemetryText;
    private TextBlock? _bioDirectorBadge;
    private TextBlock? _bioToolStatusText;
    private TextBlock? _bioScoreNowPlayingText;
    private Button? _bioPlaybackModeButton;
    private Border? _bioLivePulseDot;
    private readonly Dictionary<DishToolMode, (Button Button, string AccentHex)> _dishToolButtons = [];

    // Right inspector live elements
    private TextBlock? _bioCellHeader;
    private TextBlock? _bioCellActiveGenes;
    private Border? _bioWasteAlert;
    private readonly Dictionary<string, (ProgressBar Bar, TextBlock Val)> _bioResourceBars = [];

    private void InitializeBioLabHud()
    {
        Viewport.DishToolApplied += async (tool, worldPos) => await ApplyDishToolAsync(tool, worldPos);
        Viewport.OrganismKeySelected += _ => BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.CellSelect, volume: 0.7f);
        Viewport.FollowingChanged += isFollowing =>
        {
            _following = isFollowing;
            UpdateBioLabFollowButton(isFollowing);
        };
        GamePreferences.Changed += ApplyLiveGraphicsPreferences;
        Activated += (_, _) => UpdateRunTimerInterval();
        Deactivated += (_, _) => UpdateRunTimerInterval();
        Closed += (_, _) => GamePreferences.Changed -= ApplyLiveGraphicsPreferences;
        ApplyLiveGraphicsPreferences();
        if (PlayfieldPanel.Child is not Grid playfieldGrid) return;

        // Mid-tone frosted wet-lab slate glass (calm, legible, non-neon)
        var glassFill = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            [
                new GradientStop(Color.Parse("#EA354048"), 0.0),
                new GradientStop(Color.Parse("#E42D363E"), 1.0),
            ],
        };
        var glassBorder = new SolidColorBrush(Color.Parse("#5A6B77"));
        var seafoam = new SolidColorBrush(Color.Parse("#7ED0C1"));
        var muted = new SolidColorBrush(Color.Parse("#BCC9D1"));
        var cardShadow = BoxShadows.Parse("0 6 18 0 #55000000");

        // 1. Top-Left Floating Transport & Telemetry Pill
        _bioLivePulseDot = new Border
        {
            Width = 8,
            Height = 8,
            CornerRadius = new CornerRadius(4),
            Background = new SolidColorBrush(Color.Parse("#59B382")),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 2, 0),
        };

        var playBtn = HudActionButton("Play", "#3F8E67", "#6CC093", (_, _) =>
        {
            BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.TransportPlay);
            Run_Click(null, new RoutedEventArgs());
        });
        var pauseBtn = HudActionButton("Pause", "#3D4952", "#5D6E7B", (_, _) =>
        {
            BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.TransportPause);
            Pause_Click(null, new RoutedEventArgs());
        });
        var stepBtn = HudActionButton("Step", "#3D4952", "#5D6E7B", (_, _) =>
        {
            BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.CellSelect, volume: 0.65f);
            Step_Click(null, new RoutedEventArgs());
        });
        _bioFastModeToggle = new ToggleButton
        {
            Name = "BioLabFastModeToggle",
            Content = "Fast",
            IsChecked = _fastMode,
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(9, 5),
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Color.Parse(_fastMode ? "#5C492E" : "#3D4952")),
            BorderBrush = new SolidColorBrush(Color.Parse(_fastMode ? "#DFA255" : "#5D6E7B")),
            BorderThickness = new Thickness(1),
            Foreground = new SolidColorBrush(Color.Parse("#F0F5F7")),
        };
        ToolTip.SetTip(_bioFastModeToggle, "Fast Mode: skips intermediate visual frames so the pond evolves up to 10x faster.");
        _bioFastModeToggle.IsCheckedChanged += (_, _) =>
        {
            var wantFast = _bioFastModeToggle.IsChecked == true;
            if (wantFast != _fastMode)
                ToolbarFast_Click(this, new RoutedEventArgs());
        };
        _bioSpeedButton = HudActionButton(FormatHudSpeedLabel(), "#3D4952", "#5D6E7B", (_, _) =>
        {
            RuntimeSpeed.SelectedIndex = (RuntimeSpeed.SelectedIndex + 1) % 4;
            _bioSpeedButton!.Content = FormatHudSpeedLabel();
            BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.CellSelect, volume: 0.55f);
        });
        _bioSpeedButton.Name = "BioLabSpeedButton";
        ToolTip.SetTip(_bioSpeedButton, "Click to cycle simulation speed (1x -> 5x -> 20x -> Max).");

        _bioAutoDirectorToggle = new ToggleButton
        {
            Name = "BioLabAutoDirectorToggle",
            Content = "Auto-Cam",
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(10, 5),
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Color.Parse("#3D4952")),
            BorderBrush = new SolidColorBrush(Color.Parse("#5D6E7B")),
            BorderThickness = new Thickness(1),
            Foreground = new SolidColorBrush(Color.Parse("#F0F5F7")),
        };
        ToolTip.SetTip(_bioAutoDirectorToggle, "Auto-Cam: automatically pans the camera toward active fights, births, and colonies. Click to turn off.");
        _bioAutoDirectorToggle.IsCheckedChanged += (_, _) =>
        {
            _autoDirectorEnabled = _bioAutoDirectorToggle.IsChecked == true;
            _bioAutoDirectorToggle.BorderBrush = new SolidColorBrush(Color.Parse(_autoDirectorEnabled ? "#7ED0C1" : "#5D6E7B"));
            _bioAutoDirectorToggle.Background = new SolidColorBrush(Color.Parse(_autoDirectorEnabled ? "#375654" : "#3D4952"));
            if (!_autoDirectorEnabled)
            {
                _autoDirector.Reset();
                if (_bioDirectorBadge is not null) _bioDirectorBadge.IsVisible = false;
            }
            else if (_session is not null)
            {
                ApplyAutoDirector(_session.LatestSnapshot);
            }
        };
        _bioAudioMuteToggle = new ToggleButton
        {
            Name = "BioLabAudioMuteToggle",
            Content = BioLabAudioEngine.Shared.Muted ? "Muted" : "♪ Audio",
            IsChecked = !BioLabAudioEngine.Shared.Muted,
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(9, 5),
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Color.Parse(BioLabAudioEngine.Shared.Muted ? "#3D4952" : "#375654")),
            BorderBrush = new SolidColorBrush(Color.Parse(BioLabAudioEngine.Shared.Muted ? "#5D6E7B" : "#7ED0C1")),
            BorderThickness = new Thickness(1),
            Foreground = new SolidColorBrush(Color.Parse("#F0F5F7")),
        };
        _bioAudioMuteToggle.IsCheckedChanged += (_, _) =>
        {
            if (_syncingBioAudioControls) return;
            var soundOn = _bioAudioMuteToggle.IsChecked == true;
            GamePreferences.UpdateAudio(GamePreferences.Audio with { MasterMuted = !soundOn }, persist: false);
            _bioAudioMuteToggle.Content = soundOn ? "♪ Audio" : "Muted";
            _bioAudioMuteToggle.BorderBrush = new SolidColorBrush(Color.Parse(soundOn ? "#7ED0C1" : "#5D6E7B"));
            _bioAudioMuteToggle.Background = new SolidColorBrush(Color.Parse(soundOn ? "#375654" : "#3D4952"));
            if (soundOn) BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.CellSelect, volume: 0.7f);
        };
        var hudMenuBtn = HudActionButton("Menu", "#36414A", "#576874", (_, _) => TogglePauseMenu());
        hudMenuBtn.Name = "BioLabMenuButton";
        ToolTip.SetTip(hudMenuBtn, "Open Pause / Game Menu (Esc)");
        _bioGpuTurboButton = HudActionButton("GPU Turbo", "#2D4B4F", "#66C3B7", (_, _) => GpuTurboPond_Click(null, new RoutedEventArgs()));
        _bioGpuTurboButton.Name = "BioLabGpuTurboPondButton";
        ToolTip.SetTip(_bioGpuTurboButton, "Switch this live pond back and forth between CPU and GPU Turbo Mode (parallel GPU physics + mutable DNA).");
        var gpuPondBtn = _bioGpuTurboButton;
        var hudSettingsBtn = HudActionButton("Settings", "#36414A", "#576874", (_, _) => OpenGameSettingsFromHud());
        hudSettingsBtn.Name = "BioLabSettingsButton";
        var exitHudBtn = HudActionButton("Classic Lab", "#36414A", "#576874", (_, _) => SetBioLabHudMode(false));
        exitHudBtn.Name = "ExitBioLabHudButton";

        _bioTelemetryText = new TextBlock
        {
            Name = "BioLabTelemetryText",
            Text = "CYCLE 0  ·  POP 0  ·  0.0 TPS",
            FontFamily = DesktopFonts.Inspector,
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.Parse("#E6EFF2")),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var telemetryChip = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#B8252E35")),
            BorderBrush = new SolidColorBrush(Color.Parse("#4E5E6A")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(10, 4),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _bioTelemetryText,
        };

        _bioDirectorBadge = new TextBlock
        {
            Name = "BioLabDirectorBadge",
            IsVisible = false,
            FontFamily = DesktopFonts.Heading,
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.Parse("#E5B469")),
            VerticalAlignment = VerticalAlignment.Center,
        };

        var topPill = new Border
        {
            Name = "BioLabTopPill",
            Background = glassFill,
            BorderBrush = glassBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(10, 6),
            BoxShadow = cardShadow,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(14, 34, 14, 12),
            Child = new StackPanel
            {
                Spacing = 5,
                Children =
                {
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 6,
                        Children = { _bioLivePulseDot, playBtn, pauseBtn, stepBtn, _bioFastModeToggle, _bioSpeedButton, _bioAutoDirectorToggle, gpuPondBtn, telemetryChip, _bioAudioMuteToggle, hudSettingsBtn, exitHudBtn, hudMenuBtn },
                    },
                    _bioDirectorBadge,
                },
            },
        };

        // 2. Left Collapsible Slate-Glass Drawer: Dish Tools, Biomes, and Lab Modules
        _bioToolStatusText = new TextBlock
        {
            Text = "Cursor: Select / Pan",
            FontSize = 11,
            Foreground = muted,
            TextWrapping = TextWrapping.Wrap,
        };

        var brushRadiusSlider = new Slider
        {
            Name = "MutagenRadiusSlider",
            Minimum = 120,
            Maximum = 1_200,
            Value = 420,
            TickFrequency = 60,
            IsSnapToTickEnabled = true,
        };
        brushRadiusSlider.ValueChanged += (_, _) => Viewport.DishToolWorldRadius = (float)brushRadiusSlider.Value;

        var toolGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            ColumnSpacing = 6,
            RowSpacing = 6,
        };
        RegisterDishToolButton(toolGrid, 0, 0, DishToolMode.None, "Select", "#7ED0C1");
        RegisterDishToolButton(toolGrid, 0, 1, DishToolMode.NutrientDropper, "Nutrients", "#6BC28F");
        RegisterDishToolButton(toolGrid, 1, 0, DishToolMode.MutagenBrush, "Mutagen", "#C39AD6");
        RegisterDishToolButton(toolGrid, 1, 1, DishToolMode.QuarantineBarrier, "Barrier", "#87BBD4");
        UpdateDishToolButtonHighlights(DishToolMode.None);

        var biomeGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            ColumnSpacing = 5,
            RowSpacing = 5,
        };
        AddPipButton(biomeGrid, 0, 0, "Light", "#DFB864", async (_, _) => await AddQuickBiomeAsync("light_zone"));
        AddPipButton(biomeGrid, 0, 1, "Vent", "#DC8B5C", async (_, _) => await AddQuickBiomeAsync("thermal_vent"));
        AddPipButton(biomeGrid, 0, 2, "Flow", "#76B6D4", async (_, _) => await AddQuickBiomeAsync("fluid_current"));
        AddPipButton(biomeGrid, 1, 0, "Mud", "#B38A58", async (_, _) => await AddQuickBiomeAsync("viscosity_zone"));
        AddPipButton(biomeGrid, 1, 1, "Toxin", "#B48AC9", async (_, _) => await AddQuickBiomeAsync("toxin_pocket"));
        AddGridButton(biomeGrid, 1, 2, "Clear", "#38434C", "#566672", async (_, _) => await ClearQuickBiomesAsync());

        var leftContent = new StackPanel
        {
            Spacing = 9,
            Children =
            {
                DrawerHeading("DISH TOOLS"),
                toolGrid,
                new Border
                {
                    Background = new SolidColorBrush(Color.Parse("#99262F36")),
                    BorderBrush = new SolidColorBrush(Color.Parse("#4D5D69")),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(8, 5),
                    Child = new StackPanel
                    {
                        Spacing = 2,
                        Children =
                        {
                            new TextBlock { Text = "BRUSH RADIUS", FontSize = 9.5, FontWeight = FontWeight.SemiBold, LetterSpacing = 1.0, Foreground = muted },
                            brushRadiusSlider,
                            _bioToolStatusText,
                        },
                    },
                },

                DrawerDivider(),
                DrawerHeading("BIOME ZONES"),
                biomeGrid,

                DrawerDivider(),
                DrawerHeading("LAB MODULES"),
                HudSuiteButton("Bot Workshop", "Snap-In Genes & RPN IDE", "#76B6D4", (_, _) => BuildFounder_Click(null, new RoutedEventArgs())),
                HudSuiteButton("In-Pond Gene Splicer", "Side-by-side hybrid lab", "#B48AC9", (_, _) => OpenGeneSplicer()),
                HudSuiteButton("Hall of Fame Bestiary", "9 classic DB2 lineages", "#DFB064", (_, _) => OpenHallOfFame()),
                HudSuiteButton("Campaign Missions", "Missions 1–5 + Fen", "#6BC28F", (_, _) => Campaign_Click(null, new RoutedEventArgs())),
                HudSuiteButton("Evolution Observatory", "Hyper-Warp & time-travel", "#9CAAD9", (_, _) => OpenEvolutionObservatory()),
                HudSuiteButton("Async League Arena", "F1 / F2 / Shortbot ELO", "#D98A95", (_, _) => OpenLeagueArena()),
                new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("*,*"),
                    ColumnSpacing = 6,
                    Children =
                    {
                        HudActionButton("Export PNG", "#3B4750", "#5A6B78", async (_, _) => await ExportSelectedGeneCardAsync()),
                        SetCol(HudActionButton("Import PNG", "#3B4750", "#5A6B78", async (_, _) => await ImportGeneCardToPondAsync()), 1),
                    },
                },

                DrawerDivider(),
                DrawerHeading("SOUND & SCORE"),
                BuildBioLabAudioCard(muted),
            },
        };

        _bioLeftDrawer = new Border
        {
            Name = "BioLabLeftDrawer",
            Width = 272,
            MaxHeight = 610,
            Background = glassFill,
            BorderBrush = glassBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(13),
            BoxShadow = cardShadow,
            Child = new ScrollViewer { Content = leftContent },
        };

        _bioLeftToggle = new Button
        {
            Name = "BioLabLeftDrawerToggle",
            Content = "◀",
            Width = 26,
            Height = 44,
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(0, 7, 7, 0),
            Background = glassFill,
            BorderBrush = glassBorder,
            Foreground = seafoam,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 14, 0, 0),
        };
        _bioLeftToggle.Click += (_, _) =>
        {
            _leftDrawerOpen = !_leftDrawerOpen;
            if (_bioLeftDrawer is not null) _bioLeftDrawer.IsVisible = _leftDrawerOpen;
            _bioLeftToggle.Content = _leftDrawerOpen ? "◀" : "▶";
        };

        var leftDock = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(14, 86, 0, 14),
            Children = { _bioLeftDrawer, _bioLeftToggle },
        };

        // 3. Right Collapsible Slate-Glass Drawer: Live Cell Telemetry & Active Genes
        _bioCellHeader = new TextBlock
        {
            Text = "Click any cell to inspect",
            FontFamily = DesktopFonts.Heading,
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.Parse("#F1F5F7")),
            TextWrapping = TextWrapping.Wrap,
        };
        _bioCellActiveGenes = new TextBlock
        {
            Text = "Active genes: —",
            FontFamily = DesktopFonts.Inspector,
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.Parse("#A4D8B9")),
            TextWrapping = TextWrapping.Wrap,
        };
        _bioWasteAlert = new Border
        {
            Name = "BioLabAlzheimersWarning",
            IsVisible = false,
            Background = new SolidColorBrush(Color.Parse("#778A2D38")),
            BorderBrush = new SolidColorBrush(Color.Parse("#DF8B95")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(9, 6),
            Child = new TextBlock
            {
                Text = "Waste overflow is corrupting memory (Alzheimer's threshold).",
                FontSize = 11,
                FontWeight = FontWeight.SemiBold,
                Foreground = new SolidColorBrush(Color.Parse("#FCE7EA")),
                TextWrapping = TextWrapping.Wrap,
            },
        };

        var rightBars = new StackPanel { Spacing = 6 };
        AddBioResourceRow(rightBars, "Energy", "#DFA255", 10_000);
        AddBioResourceRow(rightBars, "Body", "#6EB4D1", 2_000);
        AddBioResourceRow(rightBars, "Shell", "#D2D8DC", 1_000);
        AddBioResourceRow(rightBars, "Slime", "#6EC497", 1_000);
        AddBioResourceRow(rightBars, "Venom", "#6EC2B8", 1_000);
        AddBioResourceRow(rightBars, "Poison", "#A6C96E", 1_000);
        AddBioResourceRow(rightBars, "Waste", "#B894CC", 1_000);

        var inspectorActions = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto"),
            ColumnSpacing = 6,
            RowSpacing = 6,
        };
        AddGridButton(inspectorActions, 0, 0, "9-Eye View", "#3D4952", "#5D6E7B", (_, _) => OpenRetinalInspector());
        AddGridButton(inspectorActions, 0, 1, "Edit DNA", "#3D4952", "#5D6E7B", (_, _) => EditDna_Click(null, new RoutedEventArgs()));
        AddGridButton(inspectorActions, 1, 0, "Splice", "#3D4952", "#5D6E7B", (_, _) => OpenGeneSplicer());
        AddGridButton(inspectorActions, 1, 1, "Gene Card", "#3D4952", "#5D6E7B", async (_, _) => await ExportSelectedGeneCardAsync());
        _bioFollowButton = HudActionButton("Follow Cell", "#375650", "#64AA9B", (_, _) => Follow_Click(null, new RoutedEventArgs()));
        _bioFollowButton.Name = "BioLabFollowButton";
        _bioFollowButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        Grid.SetRow(_bioFollowButton, 2);
        Grid.SetColumnSpan(_bioFollowButton, 2);
        inspectorActions.Children.Add(_bioFollowButton);

        var rightContent = new StackPanel
        {
            Spacing = 9,
            Children =
            {
                DrawerHeading("SPECIMEN INSPECTOR"),
                new Border
                {
                    Background = new SolidColorBrush(Color.Parse("#A8262F36")),
                    BorderBrush = new SolidColorBrush(Color.Parse("#4E5E6A")),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(10, 7),
                    Child = _bioCellHeader,
                },
                rightBars,
                _bioWasteAlert,
                new Border
                {
                    Background = new SolidColorBrush(Color.Parse("#99263432")),
                    BorderBrush = new SolidColorBrush(Color.Parse("#4A6B62")),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(9, 6),
                    Child = _bioCellActiveGenes,
                },
                DrawerDivider(),
                inspectorActions,
            },
        };

        _bioRightDrawer = new Border
        {
            Name = "BioLabRightDrawer",
            Width = 278,
            MaxHeight = 560,
            Background = glassFill,
            BorderBrush = glassBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(13),
            BoxShadow = cardShadow,
            Child = new ScrollViewer { Content = rightContent },
        };

        _bioRightToggle = new Button
        {
            Name = "BioLabRightDrawerToggle",
            Content = "▶",
            Width = 26,
            Height = 44,
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(7, 0, 0, 7),
            Background = glassFill,
            BorderBrush = glassBorder,
            Foreground = seafoam,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 14, 0, 0),
        };
        _bioRightToggle.Click += (_, _) =>
        {
            _rightDrawerOpen = !_rightDrawerOpen;
            if (_bioRightDrawer is not null) _bioRightDrawer.IsVisible = _rightDrawerOpen;
            _bioRightToggle.Content = _rightDrawerOpen ? "▶" : "◀";
        };

        var rightDock = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 86, 14, 14),
            Children = { _bioRightToggle, _bioRightDrawer },
        };

        _bioTopPill = topPill;
        _bioPerfOverlayText = new TextBlock
        {
            Name = "BioLabPerfOverlayText",
            Text = "0.0 TPS",
            FontFamily = DesktopFonts.Inspector,
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.Parse("#D7E8E5")),
        };
        _bioPerfOverlayBadge = new Border
        {
            Name = "BioLabPerfOverlayBadge",
            IsVisible = false,
            Background = new SolidColorBrush(Color.Parse("#D2253139")),
            BorderBrush = new SolidColorBrush(Color.Parse("#5A6B77")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(10, 5),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(14, 86, 14, 14),
            Child = _bioPerfOverlayText,
        };

        _bioLabOverlay = new Grid
        {
            Name = "BioLabHudOverlay",
            IsVisible = false,
            ZIndex = 12,
            Children = { topPill, leftDock, rightDock, _bioPerfOverlayBadge },
        };
        playfieldGrid.Children.Add(_bioLabOverlay);

        _bioPauseMenuOverlay = BuildPauseMenuOverlay();
        playfieldGrid.Children.Add(_bioPauseMenuOverlay);
        ApplyLiveGraphicsPreferences();
    }

    private void RegisterDishToolButton(Grid grid, int row, int col, DishToolMode mode, string label, string accentHex)
    {
        var btn = HudActionButton(label, "#3A464F", "#596A76", (_, _) => SetDishTool(mode));
        btn.HorizontalAlignment = HorizontalAlignment.Stretch;
        Grid.SetRow(btn, row);
        Grid.SetColumn(btn, col);
        grid.Children.Add(btn);
        _dishToolButtons[mode] = (btn, accentHex);
    }

    private void UpdateDishToolButtonHighlights(DishToolMode active)
    {
        foreach (var (mode, pair) in _dishToolButtons)
        {
            var selected = mode == active;
            var accent = Color.Parse(pair.AccentHex);
            pair.Button.BorderBrush = selected
                ? new SolidColorBrush(accent)
                : new SolidColorBrush(Color.Parse("#596A76"));
            pair.Button.Background = selected
                ? new SolidColorBrush(Color.FromArgb(72, accent.R, accent.G, accent.B))
                : new SolidColorBrush(Color.Parse("#3A464F"));
            pair.Button.FontWeight = selected ? FontWeight.Bold : FontWeight.SemiBold;
        }
    }

    private static void AddGridButton(Grid grid, int row, int col, string label, string bgHex, string borderHex, EventHandler<RoutedEventArgs> onClick)
    {
        var btn = HudActionButton(label, bgHex, borderHex, onClick);
        btn.HorizontalAlignment = HorizontalAlignment.Stretch;
        Grid.SetRow(btn, row);
        Grid.SetColumn(btn, col);
        grid.Children.Add(btn);
    }

    private static void AddPipButton(Grid grid, int row, int col, string label, string pipHex, EventHandler<RoutedEventArgs> onClick)
    {
        var pip = new Border
        {
            Width = 6,
            Height = 6,
            CornerRadius = new CornerRadius(3),
            Background = new SolidColorBrush(Color.Parse(pipHex)),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 5,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                pip,
                new TextBlock { Text = label, FontSize = 11.5, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(Color.Parse("#EFF4F7")) },
            },
        };
        var btn = new Button
        {
            Content = content,
            Padding = new Thickness(6, 5),
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Color.Parse("#3A464F")),
            BorderBrush = new SolidColorBrush(Color.Parse("#576875")),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        btn.Click += onClick;
        Grid.SetRow(btn, row);
        Grid.SetColumn(btn, col);
        grid.Children.Add(btn);
    }

    private void AddBioResourceRow(StackPanel host, string name, string hex, double max)
    {
        var valText = new TextBlock
        {
            Text = "0",
            FontFamily = DesktopFonts.Inspector,
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.Parse("#F0F5F7")),
        };
        Grid.SetColumn(valText, 1);
        var labelRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Children =
            {
                new TextBlock { Text = name, FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#BCC9D1")) },
                valText,
            },
        };
        var bar = new ProgressBar
        {
            Minimum = 0,
            Maximum = max,
            Value = 0,
            Height = 6,
            CornerRadius = new CornerRadius(3),
            Foreground = new SolidColorBrush(Color.Parse(hex)),
            Background = new SolidColorBrush(Color.Parse("#252E35")),
        };
        host.Children.Add(new StackPanel { Spacing = 2, Children = { labelRow, bar } });
        _bioResourceBars[name] = (bar, valText);
    }

    private static T SetCol<T>(T control, int col) where T : Control
    {
        Grid.SetColumn(control, col);
        return control;
    }

    private static Border DrawerDivider() => new()
    {
        Height = 1,
        Background = new SolidColorBrush(Color.Parse("#4C5B66")),
        Margin = new Thickness(0, 2),
    };

    private static TextBlock DrawerHeading(string text) => new()
    {
        Text = text,
        FontFamily = DesktopFonts.Heading,
        FontSize = 10.5,
        FontWeight = FontWeight.SemiBold,
        LetterSpacing = 1.3,
        Foreground = new SolidColorBrush(Color.Parse("#B9C8D1")),
        Margin = new Thickness(0, 2, 0, 0),
    };

    private static Button HudActionButton(string label, string bgHex, string borderHex, EventHandler<RoutedEventArgs> onClick)
    {
        var btn = new Button
        {
            Content = label,
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(9, 5),
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Color.Parse(bgHex)),
            BorderBrush = new SolidColorBrush(Color.Parse(borderHex)),
            BorderThickness = new Thickness(1),
            Foreground = new SolidColorBrush(Color.Parse("#F1F5F7")),
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        btn.Click += onClick;
        return btn;
    }

    private static Button HudSuiteButton(string title, string subtitle, string accentHex, EventHandler<RoutedEventArgs> onClick)
    {
        var accentBar = new Border
        {
            Width = 3,
            CornerRadius = new CornerRadius(1.5),
            Background = new SolidColorBrush(Color.Parse(accentHex)),
            Margin = new Thickness(0, 1, 9, 1),
        };
        var textStack = new StackPanel
        {
            Spacing = 1,
            Children =
            {
                new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(Color.Parse("#F0F5F7")) },
                new TextBlock { Text = subtitle, FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#B5C4CD")) },
            },
        };
        Grid.SetColumn(textStack, 1);

        var layout = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            Children = { accentBar, textStack },
        };

        var btn = new Button
        {
            Content = layout,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(9, 6),
            CornerRadius = new CornerRadius(7),
            Background = new SolidColorBrush(Color.Parse("#3B4750")),
            BorderBrush = new SolidColorBrush(Color.Parse("#566773")),
            BorderThickness = new Thickness(1),
        };
        btn.Click += onClick;
        return btn;
    }

    public bool IsBioLabHudActive => _bioLabHudActive;

    private void BioLabHud_Click(object? sender, RoutedEventArgs e) =>
        SetBioLabHudMode(!_bioLabHudActive);

    public void SetBioLabHudMode(bool enabled)
    {
        _bioLabHudActive = enabled;
        ExtendClientAreaToDecorationsHint = enabled;
        Viewport.DarkFieldBackdrop = enabled;
        if (_bioLabOverlay is not null) _bioLabOverlay.IsVisible = enabled;

        var rootGrid = HistoricMenuBar.Parent as Grid;
        if (rootGrid is not null && rootGrid.RowDefinitions.Count >= 2)
        {
            rootGrid.RowDefinitions[0].Height = enabled ? new GridLength(0) : new GridLength(34);
        }
        HistoricMenuBar.IsVisible = !enabled;
        RuntimeToolbarShell.IsVisible = !enabled;
        SpeciesPanel.IsVisible = !enabled;
        OrganismPanel.IsVisible = !enabled;
        LabInstruments.IsVisible = !enabled;
        LabStatusStrip.IsVisible = !enabled;
        BioLabHudButton.IsVisible = !enabled;
        BuildFounderButton.IsVisible = !enabled;

        if (enabled)
        {
            CameraToolsPanel.Margin = new Thickness(0, 36, 12, 0);
            MainSurfaceGrid.ColumnDefinitions[0].Width = new GridLength(0);
            MainSurfaceGrid.ColumnDefinitions[2].Width = new GridLength(0);
            MainSurfaceGrid.RowDefinitions[0].Height = new GridLength(0);
            MainSurfaceGrid.RowDefinitions[1].Height = new GridLength(0);
            MainSurfaceGrid.RowDefinitions[3].Height = new GridLength(0);
            MainSurfaceGrid.RowDefinitions[4].Height = new GridLength(0);
            MainSurfaceGrid.RowDefinitions[5].Height = new GridLength(0);
            PlayfieldPanel.Margin = new Thickness(0);
            PlayfieldPanel.BorderThickness = new Thickness(0);
            if (_session is not null) UpdateBioLabHudSnapshot(_session.LatestSnapshot);
        }
        else
        {
            CameraToolsPanel.Margin = new Thickness(0, 12, 12, 0);
            Viewport.ActiveDishTool = DishToolMode.None;
            UpdateDishToolButtonHighlights(DishToolMode.None);
            MainSurfaceGrid.ColumnDefinitions[0].Width = new GridLength(250);
            MainSurfaceGrid.ColumnDefinitions[2].Width = new GridLength(280);
            MainSurfaceGrid.RowDefinitions[0].Height = GridLength.Auto;
            MainSurfaceGrid.RowDefinitions[1].Height = GridLength.Auto;
            MainSurfaceGrid.RowDefinitions[5].Height = new GridLength(40);
            PlayfieldPanel.Margin = new Thickness(4, 8, 4, 4);
            PlayfieldPanel.BorderThickness = new Thickness(1);
            UpdateResponsiveLayout(ClientSize.Width);
        }
    }

    private string FormatHudSpeedLabel() => RuntimeSpeed.SelectedIndex switch
    {
        1 => "5x",
        2 => "20x",
        3 => "Max",
        _ => "1x",
    };

    private static string FormatPlaybackModeShort(MusicPlaybackMode mode) => mode switch
    {
        MusicPlaybackMode.RepeatTrack => "Repeat",
        MusicPlaybackMode.Shuffle => "Shuffle",
        _ => "Cycle",
    };

    private Grid BuildPauseMenuOverlay()
    {
        Button MenuButton(string label, bool primary, Action onClick)
        {
            var btn = new Button
            {
                Content = label,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Padding = new Thickness(16, 9),
                CornerRadius = new CornerRadius(7),
                FontSize = 13.5,
                FontWeight = FontWeight.SemiBold,
                Background = new SolidColorBrush(Color.Parse(primary ? "#44926B" : "#38444D")),
                BorderBrush = new SolidColorBrush(Color.Parse(primary ? "#6CC093" : "#596B78")),
                BorderThickness = new Thickness(1),
                Foreground = new SolidColorBrush(Color.Parse("#F5FAF7")),
            };
            btn.Click += (_, _) =>
            {
                BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.CellSelect, volume: 0.65f);
                onClick();
            };
            return btn;
        }

        var card = new Border
        {
            Width = 320,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.Parse("#F22B343B")),
            BorderBrush = new SolidColorBrush(Color.Parse("#657886")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(24, 22),
            BoxShadow = BoxShadows.Parse("0 14 36 0 #88000000"),
            Child = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new TextBlock
                    {
                        Text = "Game Menu",
                        FontFamily = DesktopFonts.Heading,
                        FontSize = 20,
                        FontWeight = FontWeight.Bold,
                        Foreground = new SolidColorBrush(Color.Parse("#F2F7F9")),
                        HorizontalAlignment = HorizontalAlignment.Center,
                    },
                    new TextBlock
                    {
                        Text = "Press Esc to resume the pond",
                        FontSize = 11.5,
                        Foreground = new SolidColorBrush(Color.Parse("#B5C4CD")),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Margin = new Thickness(0, -4, 0, 6),
                    },
                    MenuButton("Resume", true, () => SetPauseMenuOpen(false)),
                    MenuButton("Game Settings", false, () => { SetPauseMenuOpen(false); OpenGameSettingsFromHud(); }),
                    MenuButton("Save World", false, () => { SetPauseMenuOpen(false); Save_Click(this, new RoutedEventArgs()); }),
                    MenuButton("Load World", false, () => { SetPauseMenuOpen(false); Load_Click(this, new RoutedEventArgs()); }),
                    MenuButton("New World / Setup", false, async () => { SetPauseMenuOpen(false); await OpenNewSimulationSetupAsync(); }),
                    MenuButton("Quit to Desktop", false, () => { SetPauseMenuOpen(false); Close(); }),
                },
            },
        };

        return new Grid
        {
            Name = "BioLabPauseMenuOverlay",
            IsVisible = false,
            ZIndex = 30,
            Background = new SolidColorBrush(Color.Parse("#9910161B")),
            Children = { card },
        };
    }

    public bool IsPauseMenuOpen => _bioPauseMenuOverlay?.IsVisible == true;

    public void TogglePauseMenu() => SetPauseMenuOpen(!IsPauseMenuOpen);

    public void SetPauseMenuOpen(bool open)
    {
        if (_bioPauseMenuOverlay is null || _bioPauseMenuOverlay.IsVisible == open) return;
        if (open)
        {
            _pauseMenuWasRunning = _runTimer.IsEnabled;
            if (_pauseMenuWasRunning) Pause_Click(this, new RoutedEventArgs());
            _bioPauseMenuOverlay.IsVisible = true;
            BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.TransportPause, volume: 0.7f);
        }
        else
        {
            _bioPauseMenuOverlay.IsVisible = false;
            if (_pauseMenuWasRunning && _session is not null)
                Run_Click(this, new RoutedEventArgs());
            _pauseMenuWasRunning = false;
        }
    }

    private Border BuildBioLabAudioCard(IBrush muted)
    {
        var audio = BioLabAudioEngine.Shared;
        _bioScoreNowPlayingText = new TextBlock
        {
            Name = "BioLabScoreNowPlayingText",
            Text = $"♪ {audio.CurrentTrackTitle}",
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.Parse("#D7E7E4")),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        var nextTrackBtn = HudActionButton("Next", "#3A464F", "#596A76", (_, _) =>
        {
            var next = audio.NextTrack();
            GamePreferences.UpdateAudio(GamePreferences.Audio with { TrackIndex = next }, persist: false);
            _bioScoreNowPlayingText.Text = $"♪ {audio.CurrentTrackTitle}";
        });
        nextTrackBtn.Padding = new Thickness(7, 3);
        nextTrackBtn.FontSize = 10.5;
        ToolTip.SetTip(nextTrackBtn, "Skip to the next song in the soundtrack");

        _bioPlaybackModeButton = HudActionButton(FormatPlaybackModeShort(audio.PlaybackMode), "#3A464F", "#596A76", (_, _) =>
        {
            var nextMode = audio.PlaybackMode switch
            {
                MusicPlaybackMode.CyclePlaylist => MusicPlaybackMode.RepeatTrack,
                MusicPlaybackMode.RepeatTrack => MusicPlaybackMode.Shuffle,
                _ => MusicPlaybackMode.CyclePlaylist,
            };
            audio.PlaybackMode = nextMode;
            GamePreferences.UpdateAudio(GamePreferences.Audio with { PlaybackMode = nextMode }, persist: false);
            _bioPlaybackModeButton!.Content = FormatPlaybackModeShort(nextMode);
        });
        _bioPlaybackModeButton.Padding = new Thickness(7, 3);
        _bioPlaybackModeButton.FontSize = 10.5;
        ToolTip.SetTip(_bioPlaybackModeButton, "Cycle Playlist -> Repeat Track -> Shuffle");

        var trackControls = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 5,
            Children = { nextTrackBtn, _bioPlaybackModeButton },
        };

        _bioMusicToggle = new CheckBox
        {
            Name = "BioLabMusicToggle",
            Content = "Soundtrack",
            IsChecked = GamePreferences.Audio.MusicEnabled,
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.Parse("#E6EFF2")),
        };
        _bioMusicToggle.IsCheckedChanged += (_, _) =>
        {
            if (_syncingBioAudioControls) return;
            GamePreferences.UpdateAudio(GamePreferences.Audio with { MusicEnabled = _bioMusicToggle.IsChecked == true }, persist: false);
        };

        _bioMusicSlider = new Slider
        {
            Name = "BioLabMusicVolumeSlider",
            Minimum = 0,
            Maximum = 100,
            Value = Math.Round(GamePreferences.Audio.MusicVolume * 100),
            Height = 26,
        };
        _bioMusicSlider.ValueChanged += (_, _) =>
        {
            if (_syncingBioAudioControls) return;
            GamePreferences.UpdateAudio(GamePreferences.Audio with { MusicVolume = (float)(Math.Round(_bioMusicSlider.Value) / 100.0) }, persist: false);
        };

        _bioSfxToggle = new CheckBox
        {
            Name = "BioLabSfxToggle",
            Content = "Pond Sound Effects",
            IsChecked = GamePreferences.Audio.SfxEnabled,
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.Parse("#E6EFF2")),
        };
        _bioSfxToggle.IsCheckedChanged += (_, _) =>
        {
            if (_syncingBioAudioControls) return;
            GamePreferences.UpdateAudio(GamePreferences.Audio with { SfxEnabled = _bioSfxToggle.IsChecked == true }, persist: false);
        };

        _bioSfxSlider = new Slider
        {
            Name = "BioLabSfxVolumeSlider",
            Minimum = 0,
            Maximum = 100,
            Value = Math.Round(GamePreferences.Audio.SfxVolume * 100),
            Height = 26,
        };
        _bioSfxSlider.ValueChanged += (_, _) =>
        {
            if (_syncingBioAudioControls) return;
            GamePreferences.UpdateAudio(GamePreferences.Audio with { SfxVolume = (float)(Math.Round(_bioSfxSlider.Value) / 100.0) }, persist: false);
        };

        return new Border
        {
            Background = new SolidColorBrush(Color.Parse("#99262F36")),
            BorderBrush = new SolidColorBrush(Color.Parse("#4D5D69")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(9, 7),
            Child = new StackPanel
            {
                Spacing = 4,
                Children =
                {
                    _bioScoreNowPlayingText,
                    trackControls,
                    _bioMusicToggle,
                    _bioMusicSlider,
                    _bioSfxToggle,
                    _bioSfxSlider,
                },
            },
        };
    }

    private void UpdateBioLabFollowButton(bool following)
    {
        if (_bioFollowButton is null) return;
        _bioFollowButton.Content = following ? "Stop Following" : "Follow Cell";
        _bioFollowButton.Background = new SolidColorBrush(Color.Parse(following ? "#5E4A30" : "#375650"));
        _bioFollowButton.BorderBrush = new SolidColorBrush(Color.Parse(following ? "#DFA255" : "#64AA9B"));
    }

    private void ApplyLiveGraphicsPreferences()
    {
        var disp = GamePreferences.Display;
        var gfx = GamePreferences.Graphics;
        var acc = GamePreferences.Accessibility;
        var hud = GamePreferences.Interface;

        Viewport.DishBrightness = disp.BrightnessPercent / 100.0;
        Viewport.RenderSkins = gfx.OrganicMicroscopy;
        Viewport.AmbientWaterMotion = gfx.AmbientWaterMotion && !acc.DisableFluidShimmer;
        Viewport.ShowShotImpacts = gfx.ShowShotImpacts && !acc.DisableImpactFlashes;
        Viewport.ShowSelectedVision = gfx.ShowVisionCones;
        Viewport.ShowDeathPoffs = gfx.ShowDeathPoffs;
        Viewport.ShowResourceGauges = gfx.ShowResourceGauges;
        Viewport.ShowVignette = gfx.ShowVignette;
        Viewport.DisableCellPulse = acc.DisableCellPulse;
        Viewport.HighContrastMode = acc.HighContrastMode;
        Viewport.ColorblindMode = acc.ColorblindMode;

        // Apply HUD Preset changes only when HudPreset itself changed, so manual
        // Classic Lab toggles or collapsed drawers aren't overwritten by unrelated audio/gfx tweaks.
        if (_bioLabOverlay is not null)
        {
            if (hud.HudPreset != _lastAppliedHudPreset)
            {
                var wantBioHud = hud.HudPreset != HudPresetOption.ClassicLab;
                if (wantBioHud != _bioLabHudActive && IsVisible)
                    SetBioLabHudMode(wantBioHud);
                if (hud.HudPreset == HudPresetOption.Minimal)
                {
                    _leftDrawerOpen = false;
                    _rightDrawerOpen = false;
                }
                else if (hud.HudPreset == HudPresetOption.FullBioLab)
                {
                    _leftDrawerOpen = hud.ShowToolsDrawer;
                    _rightDrawerOpen = hud.ShowInspectorDrawer;
                }
            }
            if (hud.ShowToolsDrawer != _lastAppliedShowToolsDrawer)
                _leftDrawerOpen = hud.ShowToolsDrawer;
            if (hud.ShowInspectorDrawer != _lastAppliedShowInspectorDrawer)
                _rightDrawerOpen = hud.ShowInspectorDrawer;
        }
        _lastAppliedHudPreset = hud.HudPreset;
        _lastAppliedShowToolsDrawer = hud.ShowToolsDrawer;
        _lastAppliedShowInspectorDrawer = hud.ShowInspectorDrawer;

        var opacity = Math.Clamp(hud.HudOpacityPercent / 100.0, 0.4, 1.0);
        if (_bioTopPill is not null)
        {
            _bioTopPill.Opacity = opacity;
            _bioTopPill.IsVisible = hud.ShowTelemetryPill;
        }
        if (_bioLeftDrawer is not null)
        {
            _bioLeftDrawer.Opacity = opacity;
            _bioLeftDrawer.IsVisible = _leftDrawerOpen && hud.ShowToolsDrawer;
            if (_bioLeftToggle is not null) _bioLeftToggle.Content = _bioLeftDrawer.IsVisible ? "◀" : "▶";
        }
        if (_bioRightDrawer is not null)
        {
            _bioRightDrawer.Opacity = opacity;
            _bioRightDrawer.IsVisible = _rightDrawerOpen && hud.ShowInspectorDrawer;
            if (_bioRightToggle is not null) _bioRightToggle.Content = _bioRightDrawer.IsVisible ? "▶" : "◀";
        }
        if (_bioPerfOverlayBadge is not null)
        {
            _bioPerfOverlayBadge.IsVisible = hud.PerfOverlay != PerfOverlayModeOption.Off;
            _bioPerfOverlayBadge.HorizontalAlignment = hud.PerfOverlayCorner is OverlayCornerOption.TopLeft or OverlayCornerOption.BottomLeft
                ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            _bioPerfOverlayBadge.VerticalAlignment = hud.PerfOverlayCorner is OverlayCornerOption.TopLeft or OverlayCornerOption.TopRight
                ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        }
        _syncingBioAudioControls = true;
        try
        {
            var audioPref = GamePreferences.Audio;
            if (_bioAudioMuteToggle is not null)
            {
                var soundOn = !audioPref.MasterMuted;
                _bioAudioMuteToggle.IsChecked = soundOn;
                _bioAudioMuteToggle.Content = soundOn ? "♪ Audio" : "Muted";
                _bioAudioMuteToggle.BorderBrush = new SolidColorBrush(Color.Parse(soundOn ? "#7ED0C1" : "#5D6E7B"));
                _bioAudioMuteToggle.Background = new SolidColorBrush(Color.Parse(soundOn ? "#375654" : "#3D4952"));
            }
            if (_bioMusicToggle is not null) _bioMusicToggle.IsChecked = audioPref.MusicEnabled;
            if (_bioMusicSlider is not null) _bioMusicSlider.Value = Math.Round(audioPref.MusicVolume * 100);
            if (_bioSfxToggle is not null) _bioSfxToggle.IsChecked = audioPref.SfxEnabled;
            if (_bioSfxSlider is not null) _bioSfxSlider.Value = Math.Round(audioPref.SfxVolume * 100);
        }
        finally { _syncingBioAudioControls = false; }
        if (_bioScoreNowPlayingText is not null)
            _bioScoreNowPlayingText.Text = $"♪ {BioLabAudioEngine.Shared.CurrentTrackTitle}";
        if (_bioPlaybackModeButton is not null)
            _bioPlaybackModeButton.Content = FormatPlaybackModeShort(BioLabAudioEngine.Shared.PlaybackMode);
        UpdateRunTimerInterval();
    }

    private async void OpenGameSettingsFromHud()
    {
        try
        {
            var result = await OpenGlobalSettingsCommandAsync();
            if (!result.Canceled)
                _viewModel.Status = result.Status;
        }
        catch (Exception ex)
        {
            _viewModel.Status = $"Settings error: {ex.Message}";
        }
    }

    private void SetDishTool(DishToolMode mode)
    {
        Viewport.ActiveDishTool = mode;
        UpdateDishToolButtonHighlights(mode);
        if (_bioToolStatusText is not null)
        {
            _bioToolStatusText.Text = mode switch
            {
                DishToolMode.NutrientDropper => "Click anywhere on dish to drop Nutrient Pellets.",
                DishToolMode.MutagenBrush => "Click on bots to irradiate with Point/Copy/Insertion mutations.",
                DishToolMode.QuarantineBarrier => "Click on dish to place a Quarantine Barrier wall.",
                _ => "Cursor: Select / Pan",
            };
        }
        _viewModel.Status = mode == DishToolMode.None ? "CURSOR · SELECT" : $"DISH TOOL · {mode}";
    }

    private async Task ApplyDishToolAsync(DishToolMode mode, float[] worldPos)
    {
        if (_session is null) return;
        try
        {
            switch (mode)
            {
                case DishToolMode.NutrientDropper:
                    var spawned = await _session.DropNutrientPelletAsync(worldPos, 4_000, 3);
                    BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.NutrientDrop);
                    _viewModel.Status = $"Dropped {spawned} nutrient pellets at ({worldPos[0]:0}, {worldPos[1]:0}).";
                    break;
                case DishToolMode.MutagenBrush:
                    var mutated = await _session.ApplyMutagenBrushAsync(worldPos, Viewport.DishToolWorldRadius, 2);
                    BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.Mutation);
                    _viewModel.Status = mutated > 0
                        ? $"Mutagen brush irradiated {mutated} living cell(s)!"
                        : "Mutagen brush pulse hit empty water (move closer to bots).";
                    break;
                case DishToolMode.QuarantineBarrier:
                    var nextId = (_session.LatestSnapshot.Obstacles.Select(o => o.Id).DefaultIfEmpty(0u).Max()) + 1u;
                    var obstacle = new ObstacleSnapshot(
                        nextId,
                        [Math.Max(0f, worldPos[0] - 260f), Math.Max(0f, worldPos[1] - 70f)],
                        [Math.Min(_session.LatestSnapshot.WorldSize[0], worldPos[0] + 260f),
                         Math.Min(_session.LatestSnapshot.WorldSize[1], worldPos[1] + 70f)])
                    {
                        Color = 0xff76b6d4u,
                        Opacity = 0.85f,
                    };
                    await _session.AddObstacleAsync(obstacle);
                    BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.BarrierPlaced);
                    _viewModel.Status = $"Placed quarantine barrier #{nextId}.";
                    break;
            }
        }
        catch (Exception ex)
        {
            _viewModel.Status = $"Dish tool error: {ex.Message}";
        }
    }

    private async Task AddQuickBiomeAsync(string kind)
    {
        if (_session is null) return;
        try
        {
            var snap = _session.LatestSnapshot;
            var count = snap.Biomes.Count;
            var cx = snap.WorldSize[0] * (0.28f + 0.22f * (count % 3));
            var cy = snap.WorldSize[1] * (0.32f + 0.34f * ((count / 3) % 2));
            var radius = Math.Min(snap.WorldSize[0], snap.WorldSize[1]) * 0.22f;
            var zone = kind switch
            {
                "thermal_vent" => new BiomeZoneSnapshot(0, "Thermal Vent", "thermal_vent", [cx, cy], radius, 0x44f97316u, EnergyPerTick: 28f),
                "fluid_current" => new BiomeZoneSnapshot(0, "Fluid Current", "fluid_current", [cx, cy], radius * 1.2f, 0x3338bdf8u, Force: [2.2f, 0.3f]),
                "viscosity_zone" => new BiomeZoneSnapshot(0, "Mud Viscosity", "viscosity_zone", [cx, cy], radius, 0x44854d0eu, DragMultiplier: 4.5f),
                "toxin_pocket" => new BiomeZoneSnapshot(0, "Toxin Pocket", "toxin_pocket", [cx, cy], radius * 0.85f, 0x44a855f7u, DamagePerTick: 18, WastePerTick: 8),
                _ => new BiomeZoneSnapshot(0, "Light Oasis", "light_zone", [cx, cy], radius * 1.1f, 0x44facc15u, Intensity: 1.5f),
            };
            var id = await _session.AddBiomeZoneAsync(zone);
            BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.BiomePlaced);
            _viewModel.Status = $"Added biome zone #{id}: {zone.Label}.";
        }
        catch (Exception ex)
        {
            _viewModel.Status = $"Could not add biome: {ex.Message}";
        }
    }

    private async Task ClearQuickBiomesAsync()
    {
        if (_session is null) return;
        await _session.ClearBiomeZonesAsync();
        _viewModel.Status = "Cleared all environmental biome zones.";
    }

    private void UpdateBioLabHudSnapshot(EngineSnapshot snapshot)
    {
        BioLabAudioEngine.Shared.ObserveSnapshot(snapshot);
        if (_bioScoreNowPlayingText is not null)
        {
            var title = $"♪ {BioLabAudioEngine.Shared.CurrentTrackTitle}";
            if (_bioScoreNowPlayingText.Text != title) _bioScoreNowPlayingText.Text = title;
        }
        if (_bioSpeedButton is not null)
        {
            var speedText = FormatHudSpeedLabel();
            if (_bioSpeedButton.Content as string != speedText) _bioSpeedButton.Content = speedText;
        }
        UpdateGpuTurboButtons(snapshot);
        if (_autoDirectorEnabled) ApplyAutoDirector(snapshot);
        if (!_bioLabHudActive) return;

        if (_bioLivePulseDot is not null)
        {
            var running = snapshot.TicksPerSecond > 0 || _viewModel.Status.StartsWith("RUNNING", StringComparison.OrdinalIgnoreCase);
            _bioLivePulseDot.Background = new SolidColorBrush(Color.Parse(snapshot.GpuTurboActive ? "#34D399" : running ? "#59B382" : "#DFA255"));
        }

        if (_bioTelemetryText is not null)
        {
            var modePrefix = snapshot.GpuTurboActive ? "GPU TURBO  ·  " : string.Empty;
            _bioTelemetryText.Text = $"{modePrefix}CYCLE {snapshot.Tick:N0}  ·  POP {snapshot.Population:N0}  ·  {snapshot.TicksPerSecond:0.0} TPS";
        }

        if (_bioPerfOverlayBadge is { IsVisible: true } && _bioPerfOverlayText is not null)
        {
            var mode = GamePreferences.Interface.PerfOverlay;
            _bioPerfOverlayText.Text = mode == PerfOverlayModeOption.Detailed
                ? $"TPS {snapshot.TicksPerSecond:0.0} · POP {snapshot.Population:N0} · SHOTS {snapshot.Shots.Count} · TIES {snapshot.Ties.Count}"
                : $"{snapshot.TicksPerSecond:0.0} TPS · {snapshot.Population:N0} cells";
        }

        var selected = _viewModel.SelectedOrganism;
        if (selected is null)
        {
            if (_bioCellHeader is not null) _bioCellHeader.Text = "Click any cell on the dish to inspect";
            if (_bioCellActiveGenes is not null) _bioCellActiveGenes.Text = "Active genes: —";
            if (_bioWasteAlert is not null) _bioWasteAlert.IsVisible = false;
            return;
        }

        var spName = selected.Species < snapshot.Species.Count ? snapshot.Species[(int)selected.Species].Name : $"Species {selected.Species}";
        if (_bioCellHeader is not null)
            _bioCellHeader.Text = $"{spName} [{selected.Slot}:{selected.Generation}] · Age {selected.Age:N0}";

        SetBioBar("Energy", selected.Energy);
        SetBioBar("Body", selected.Body);
        SetBioBar("Shell", selected.Shell);
        SetBioBar("Slime", selected.Slime);
        SetBioBar("Venom", selected.Venom);
        SetBioBar("Poison", selected.Poison);
        var totalWaste = selected.Waste + selected.PermanentWaste;
        SetBioBar("Waste", totalWaste);
        if (_bioWasteAlert is not null) _bioWasteAlert.IsVisible = totalWaste >= 400;

        if (_bioCellActiveGenes is not null)
        {
            var fired = selected.ActivationBitmap
                .Select((on, idx) => (on, idx: idx + 1))
                .Where(x => x.on)
                .Select(x => $"G{x.idx}")
                .ToArray();
            _bioCellActiveGenes.Text = fired.Length > 0
                ? $"Firing genes: {string.Join(", ", fired)}"
                : $"Genes: {selected.GeneCount} (none fired this tick)";
        }
    }

    private void SetBioBar(string name, int value)
    {
        if (!_bioResourceBars.TryGetValue(name, out var pair)) return;
        pair.Bar.Value = Math.Clamp(value, 0, pair.Bar.Maximum);
        pair.Val.Text = value.ToString("N0");
    }

    private void ApplyAutoDirector(EngineSnapshot snapshot)
    {
        var target = _autoDirector.Update(snapshot);
        if (target is null) return;
        Viewport.ApplyDirectorTarget(target);
        if (_bioDirectorBadge is not null)
        {
            _bioDirectorBadge.Text = target.Headline
                .Replace("AUTO-DIRECTOR", "AUTO-CAM", StringComparison.OrdinalIgnoreCase)
                .Replace("motile", "active", StringComparison.OrdinalIgnoreCase);
            _bioDirectorBadge.IsVisible = true;
        }
    }

    private void OpenGeneSplicer()
    {
        if (_session is null) return;
        var win = new GeneSplicerWindow(_session, _viewModel.SelectedKey);
        win.Show(this);
    }

    private void OpenHallOfFame()
    {
        var win = new HallOfFameWindow(_session, async (specimen, dna) =>
        {
            var analysis = DnaStaticAnalyzer.Analyze(dna);
            var payload = new GeneCardPayload(
                specimen.Name, specimen.Archetype, specimen.Author, specimen.IsVegetable,
                specimen.AccentArgb, specimen.IsVegetable ? 7_000 : 5_000, 1_000, 0, 0,
                analysis.BasePairs, analysis.Genes.Count, 1, 0, dna, specimen.Summary);
            await SaveGeneCardPngAsync(payload);
        });
        win.Show(this);
    }

    private void OpenEvolutionObservatory()
    {
        if (_session is null) return;
        var win = new EvolutionObservatoryWindow(
            _session,
            suspended => _hyperWarpSuspendsViewport = suspended,
            desc => _viewModel.Status = $"RESTORED MILESTONE · {desc}");
        win.Show(this);
    }

    private void OpenLeagueArena()
    {
        var win = new LeagueArenaWindow(_session, _viewModel.SelectedKey);
        win.Show(this);
    }

    private async Task ExportSelectedGeneCardAsync()
    {
        if (_session is null || _viewModel.SelectedOrganism is not { } bot)
        {
            _viewModel.Status = "Select a living cell first to export its PNG Gene Card.";
            return;
        }
        try
        {
            var dna = await _session.ExportDnaAsync(bot.Slot, bot.Generation);
            var snap = _session.LatestSnapshot;
            var spName = bot.Species < snap.Species.Count ? snap.Species[(int)bot.Species].Name : $"Strain {bot.Species}";
            var analysis = DnaStaticAnalyzer.Analyze(dna);
            var archetype = bot.Vegetable ? "Autotroph"
                : analysis.UsesViruses ? "Viral Injector"
                : analysis.UsesTies ? "Multibot / Tie Feeder"
                : analysis.UsesShots ? "Predator"
                : "Explorer";
            var payload = new GeneCardPayload(
                spName, archetype, bot.FounderName ?? spName, bot.Vegetable,
                bot.Phenotype.Color, bot.Energy, bot.Body, bot.Shell, bot.Slime,
                analysis.BasePairs, analysis.Genes.Count,
                bot.LineageGeneration ?? bot.Generation, bot.TotalMutations, dna);
            await SaveGeneCardPngAsync(payload);
        }
        catch (Exception ex)
        {
            _viewModel.Status = $"Gene Card export failed: {ex.Message}";
        }
    }

    private async Task SaveGeneCardPngAsync(GeneCardPayload payload)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export Shareable PNG Gene Card",
            SuggestedFileName = $"{payload.SpeciesName.Replace(' ', '_')}_GeneCard.png",
            DefaultExtension = "png",
            FileTypeChoices = [new FilePickerFileType("PNG Gene Card") { Patterns = ["*.png"] }],
        });
        if (file is null) return;
        var pngBytes = GeneCardRenderer.RenderGeneCardPng(payload);
        await using var stream = await file.OpenWriteAsync();
        await stream.WriteAsync(pngBytes);
        _viewModel.Status = $"Exported PNG Gene Card for '{payload.SpeciesName}' ({pngBytes.Length:N0} bytes).";
    }

    private async Task ImportGeneCardToPondAsync()
    {
        if (_session is null) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import Shareable PNG Gene Card",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("PNG Gene Card") { Patterns = ["*.png"] }],
        });
        var file = files.FirstOrDefault();
        if (file is null) return;
        await using var stream = await file.OpenReadAsync();
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms);
        var payload = PngGeneCardCodec.TryExtractMetadata(ms.ToArray());
        if (payload is null)
        {
            _viewModel.Status = "That PNG does not contain an embedded Darwinbots Gene Card.";
            return;
        }
        var import = new SpeciesImport(
            payload.SpeciesName,
            payload.Dna,
            payload.IsVegetable,
            payload.ColorArgb,
            4,
            Math.Clamp(payload.Energy, 2_000, 10_000),
            0,
            false,
            0.01f);
        await _session.ImportSpeciesAsync(import);
        _viewModel.Status = $"Imported PNG Gene Card '{payload.SpeciesName}' ({payload.GeneCount} genes) into the pond!";
    }
}
