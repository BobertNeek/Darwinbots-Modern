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
/// Phase 2.1 (Full-Bleed Sci-Fi Bio-Lab Floating Dark-Glass HUD),
/// Phase 3.2 (God-Mode Dish Tools & In-Pond Gene Splicer launcher),
/// Phase 4.3 (Auto-Director Camera), Phase 5 (Biome Palette),
/// Phase 6.3 (Hall of Fame Bestiary), Phase 7 (Hyper-Warp Observatory),
/// and Phase 8 (PNG Gene Cards & League Arena) integration on MainWindow.
/// </summary>
public sealed partial class MainWindow
{
    private readonly AutoDirectorCamera _autoDirector = new();
    private bool _bioLabHudActive;
    private bool _autoDirectorEnabled;
    private bool _leftDrawerOpen = true;
    private bool _rightDrawerOpen = true;
    private bool _hyperWarpSuspendsViewport;

    private Grid? _bioLabOverlay;
    private Border? _bioLeftDrawer;
    private Border? _bioRightDrawer;
    private Button? _bioLeftToggle;
    private Button? _bioRightToggle;
    private ToggleButton? _bioAutoDirectorToggle;
    private TextBlock? _bioTelemetryText;
    private TextBlock? _bioDirectorBadge;
    private TextBlock? _bioToolStatusText;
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
        if (PlayfieldPanel.Child is not Grid playfieldGrid) return;

        var glassFill = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            [
                new GradientStop(Color.Parse("#EA0A1220"), 0.0),
                new GradientStop(Color.Parse("#E2080E19"), 1.0),
            ],
        };
        var glassBorder = new SolidColorBrush(Color.Parse("#29415D"));
        var cyan = new SolidColorBrush(Color.Parse("#22D3EE"));
        var muted = new SolidColorBrush(Color.Parse("#8FA9C5"));
        var cardShadow = BoxShadows.Parse("0 10 30 0 #B5000000");

        // 1. Top-Left Floating Transport & Telemetry Pill
        _bioLivePulseDot = new Border
        {
            Width = 8,
            Height = 8,
            CornerRadius = new CornerRadius(4),
            Background = new SolidColorBrush(Color.Parse("#10B981")),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 2, 0),
            BoxShadow = BoxShadows.Parse("0 0 10 1 #AA10B981"),
        };

        var playBtn = HudActionButton("▶  Play", "#0D9488", "#34D399", (_, _) => Run_Click(null, new RoutedEventArgs()));
        var pauseBtn = HudActionButton("⏸  Pause", "#162336", "#2D4663", (_, _) => Pause_Click(null, new RoutedEventArgs()));
        var stepBtn = HudActionButton("⏭  Step", "#162336", "#2D4663", (_, _) => Step_Click(null, new RoutedEventArgs()));
        _bioAutoDirectorToggle = new ToggleButton
        {
            Name = "BioLabAutoDirectorToggle",
            Content = "◎  Auto-Director",
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(10, 5),
            CornerRadius = new CornerRadius(7),
            Background = new SolidColorBrush(Color.Parse("#132238")),
            BorderBrush = new SolidColorBrush(Color.Parse("#294869")),
            BorderThickness = new Thickness(1),
            Foreground = new SolidColorBrush(Color.Parse("#E2F2FF")),
        };
        _bioAutoDirectorToggle.IsCheckedChanged += (_, _) =>
        {
            _autoDirectorEnabled = _bioAutoDirectorToggle.IsChecked == true;
            _bioAutoDirectorToggle.BorderBrush = new SolidColorBrush(Color.Parse(_autoDirectorEnabled ? "#22D3EE" : "#294869"));
            _bioAutoDirectorToggle.Background = new SolidColorBrush(Color.Parse(_autoDirectorEnabled ? "#14384E" : "#132238"));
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
        var exitHudBtn = HudActionButton("Classic Lab", "#141F30", "#2A3F59", (_, _) => SetBioLabHudMode(false));
        exitHudBtn.Name = "ExitBioLabHudButton";

        _bioTelemetryText = new TextBlock
        {
            Name = "BioLabTelemetryText",
            Text = "CYCLE 0  ·  POP 0  ·  0.0 TPS",
            FontFamily = DesktopFonts.Inspector,
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = cyan,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var telemetryChip = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#AA070E18")),
            BorderBrush = new SolidColorBrush(Color.Parse("#223A54")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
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
            FontWeight = FontWeight.Bold,
            Foreground = new SolidColorBrush(Color.Parse("#FBBF24")),
            VerticalAlignment = VerticalAlignment.Center,
        };

        var topPill = new Border
        {
            Name = "BioLabTopPill",
            Background = glassFill,
            BorderBrush = glassBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(11, 7),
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
                        Children = { _bioLivePulseDot, playBtn, pauseBtn, stepBtn, _bioAutoDirectorToggle, telemetryChip, exitHudBtn },
                    },
                    _bioDirectorBadge,
                },
            },
        };

        // 2. Left Collapsible Glass Drawer: Dish Tools, Biomes, and Commercial Suites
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
        RegisterDishToolButton(toolGrid, 0, 0, DishToolMode.None, "Select", "#38BDF8");
        RegisterDishToolButton(toolGrid, 0, 1, DishToolMode.NutrientDropper, "Nutrients", "#10B981");
        RegisterDishToolButton(toolGrid, 1, 0, DishToolMode.MutagenBrush, "Mutagen", "#C084FC");
        RegisterDishToolButton(toolGrid, 1, 1, DishToolMode.QuarantineBarrier, "Barrier", "#22D3EE");
        UpdateDishToolButtonHighlights(DishToolMode.None);

        var biomeGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            ColumnSpacing = 5,
            RowSpacing = 5,
        };
        AddGridButton(biomeGrid, 0, 0, "+ Light", "#78490E", "#F59E0B", async (_, _) => await AddQuickBiomeAsync("light_zone"));
        AddGridButton(biomeGrid, 0, 1, "+ Vent", "#882C14", "#FB923C", async (_, _) => await AddQuickBiomeAsync("thermal_vent"));
        AddGridButton(biomeGrid, 0, 2, "+ Flow", "#0D4E73", "#38BDF8", async (_, _) => await AddQuickBiomeAsync("fluid_current"));
        AddGridButton(biomeGrid, 1, 0, "+ Mud", "#5C3712", "#D97706", async (_, _) => await AddQuickBiomeAsync("viscosity_zone"));
        AddGridButton(biomeGrid, 1, 1, "+ Toxin", "#571E82", "#C084FC", async (_, _) => await AddQuickBiomeAsync("toxin_pocket"));
        AddGridButton(biomeGrid, 1, 2, "Clear", "#1B283A", "#475569", async (_, _) => await ClearQuickBiomesAsync());

        var leftContent = new StackPanel
        {
            Spacing = 9,
            Children =
            {
                DrawerHeading("GOD-MODE DISH TOOLS", "#C084FC"),
                toolGrid,
                new Border
                {
                    Background = new SolidColorBrush(Color.Parse("#88070E18")),
                    BorderBrush = new SolidColorBrush(Color.Parse("#1F334C")),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(8, 5),
                    Child = new StackPanel
                    {
                        Spacing = 2,
                        Children =
                        {
                            new TextBlock { Text = "BRUSH RADIUS", FontSize = 9.5, FontWeight = FontWeight.Bold, LetterSpacing = 1.0, Foreground = muted },
                            brushRadiusSlider,
                            _bioToolStatusText,
                        },
                    },
                },

                DrawerDivider(),
                DrawerHeading("ENVIRONMENTAL BIOMES", "#38BDF8"),
                biomeGrid,

                DrawerDivider(),
                DrawerHeading("COMMERCIAL LAB SUITES", "#34D399"),
                HudSuiteButton("Bot Workshop", "Snap-In Genes + RPN IDE", "#38BDF8", (_, _) => BuildFounder_Click(null, new RoutedEventArgs())),
                HudSuiteButton("In-Pond Gene Splicer", "Side-by-side hybrid lab", "#C084FC", (_, _) => OpenGeneSplicer()),
                HudSuiteButton("Hall of Fame Bestiary", "9 classic DB2 legends", "#F59E0B", (_, _) => OpenHallOfFame()),
                HudSuiteButton("Campaign Missions", "Missions 1–5 + Fen", "#10B981", (_, _) => Campaign_Click(null, new RoutedEventArgs())),
                HudSuiteButton("Evolution Observatory", "Hyper-Warp + time-travel", "#A78BFA", (_, _) => OpenEvolutionObservatory()),
                HudSuiteButton("Async League Arena", "F1 / F2 / Shortbot ELO", "#FB7185", (_, _) => OpenLeagueArena()),
                new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("*,*"),
                    ColumnSpacing = 6,
                    Children =
                    {
                        HudActionButton("Export PNG", "#13294A", "#3B82F6", async (_, _) => await ExportSelectedGeneCardAsync()),
                        SetCol(HudActionButton("Import PNG", "#12263E", "#22D3EE", async (_, _) => await ImportGeneCardToPondAsync()), 1),
                    },
                },
            },
        };

        _bioLeftDrawer = new Border
        {
            Name = "BioLabLeftDrawer",
            Width = 276,
            MaxHeight = 610,
            Background = glassFill,
            BorderBrush = glassBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(13),
            BoxShadow = cardShadow,
            Child = new ScrollViewer { Content = leftContent },
        };

        _bioLeftToggle = new Button
        {
            Name = "BioLabLeftDrawerToggle",
            Content = "◀",
            Width = 28,
            Height = 46,
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(0, 9, 9, 0),
            Background = glassFill,
            BorderBrush = glassBorder,
            Foreground = cyan,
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

        // 3. Right Collapsible Glass Drawer: Live Cell Telemetry & Active Genes
        _bioCellHeader = new TextBlock
        {
            Text = "Click any cell to inspect",
            FontFamily = DesktopFonts.Heading,
            FontSize = 14,
            FontWeight = FontWeight.Bold,
            Foreground = new SolidColorBrush(Color.Parse("#F1F8FF")),
            TextWrapping = TextWrapping.Wrap,
        };
        _bioCellActiveGenes = new TextBlock
        {
            Text = "Active genes: —",
            FontFamily = DesktopFonts.Inspector,
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.Parse("#6EE7B7")),
            TextWrapping = TextWrapping.Wrap,
        };
        _bioWasteAlert = new Border
        {
            Name = "BioLabAlzheimersWarning",
            IsVisible = false,
            Background = new SolidColorBrush(Color.Parse("#66DC2626")),
            BorderBrush = new SolidColorBrush(Color.Parse("#F87171")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(9, 6),
            Child = new TextBlock
            {
                Text = "⚠ ALZHEIMER'S WARNING: Waste overflow is corrupting memory!",
                FontSize = 11,
                FontWeight = FontWeight.Bold,
                Foreground = new SolidColorBrush(Color.Parse("#FEE2E2")),
                TextWrapping = TextWrapping.Wrap,
            },
        };

        var rightBars = new StackPanel { Spacing = 6 };
        AddBioResourceRow(rightBars, "Energy", "#F59E0B", 10_000);
        AddBioResourceRow(rightBars, "Body", "#38BDF8", 2_000);
        AddBioResourceRow(rightBars, "Shell", "#CBD5E1", 1_000);
        AddBioResourceRow(rightBars, "Slime", "#34D399", 1_000);
        AddBioResourceRow(rightBars, "Venom", "#22D3EE", 1_000);
        AddBioResourceRow(rightBars, "Poison", "#A3E635", 1_000);
        AddBioResourceRow(rightBars, "Waste", "#C084FC", 1_000);

        var inspectorActions = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto"),
            ColumnSpacing = 6,
            RowSpacing = 6,
        };
        AddGridButton(inspectorActions, 0, 0, "9-Eye View", "#0E4569", "#38BDF8", (_, _) => OpenRetinalInspector());
        AddGridButton(inspectorActions, 0, 1, "Edit DNA", "#153D73", "#60A5FA", (_, _) => EditDna_Click(null, new RoutedEventArgs()));
        AddGridButton(inspectorActions, 1, 0, "Splice", "#4C1D95", "#C084FC", (_, _) => OpenGeneSplicer());
        AddGridButton(inspectorActions, 1, 1, "Gene Card", "#1E3A8A", "#60A5FA", async (_, _) => await ExportSelectedGeneCardAsync());
        var followBtn = HudActionButton("◎  Follow Cell", "#0D4F4A", "#2DD4BF", (_, _) => Follow_Click(null, new RoutedEventArgs()));
        followBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
        Grid.SetRow(followBtn, 2);
        Grid.SetColumnSpan(followBtn, 2);
        inspectorActions.Children.Add(followBtn);

        var rightContent = new StackPanel
        {
            Spacing = 9,
            Children =
            {
                DrawerHeading("LIVE BOT INSPECTOR", "#22D3EE"),
                new Border
                {
                    Background = new SolidColorBrush(Color.Parse("#99070E18")),
                    BorderBrush = new SolidColorBrush(Color.Parse("#223954")),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 7),
                    Child = _bioCellHeader,
                },
                rightBars,
                _bioWasteAlert,
                new Border
                {
                    Background = new SolidColorBrush(Color.Parse("#880A1C19")),
                    BorderBrush = new SolidColorBrush(Color.Parse("#1F5243")),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(7),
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
            Width = 282,
            MaxHeight = 560,
            Background = glassFill,
            BorderBrush = glassBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(13),
            BoxShadow = cardShadow,
            Child = new ScrollViewer { Content = rightContent },
        };

        _bioRightToggle = new Button
        {
            Name = "BioLabRightDrawerToggle",
            Content = "▶",
            Width = 28,
            Height = 46,
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(9, 0, 0, 9),
            Background = glassFill,
            BorderBrush = glassBorder,
            Foreground = cyan,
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

        _bioLabOverlay = new Grid
        {
            Name = "BioLabHudOverlay",
            IsVisible = false,
            ZIndex = 12,
            Children = { topPill, leftDock, rightDock },
        };
        playfieldGrid.Children.Add(_bioLabOverlay);
    }

    private void RegisterDishToolButton(Grid grid, int row, int col, DishToolMode mode, string label, string accentHex)
    {
        var btn = HudActionButton(label, "#121E30", "#29415D", (_, _) => SetDishTool(mode));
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
                : new SolidColorBrush(Color.Parse("#29415D"));
            pair.Button.Background = selected
                ? new SolidColorBrush(Color.FromArgb(80, accent.R, accent.G, accent.B))
                : new SolidColorBrush(Color.Parse("#121E30"));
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

    private void AddBioResourceRow(StackPanel host, string name, string hex, double max)
    {
        var valText = new TextBlock
        {
            Text = "0",
            FontFamily = DesktopFonts.Inspector,
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.Parse("#EAF4FF")),
        };
        Grid.SetColumn(valText, 1);
        var labelRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Children =
            {
                new TextBlock { Text = name, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(Color.Parse("#94AEC9")) },
                valText,
            },
        };
        var bar = new ProgressBar
        {
            Minimum = 0,
            Maximum = max,
            Value = 0,
            Height = 7,
            CornerRadius = new CornerRadius(4),
            Foreground = new SolidColorBrush(Color.Parse(hex)),
            Background = new SolidColorBrush(Color.Parse("#162336")),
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
        Background = new SolidColorBrush(Color.Parse("#1F334C")),
        Margin = new Thickness(0, 2),
    };

    private static TextBlock DrawerHeading(string text, string hex) => new()
    {
        Text = text,
        FontFamily = DesktopFonts.Heading,
        FontSize = 11,
        FontWeight = FontWeight.Bold,
        LetterSpacing = 1.4,
        Foreground = new SolidColorBrush(Color.Parse(hex)),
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
            CornerRadius = new CornerRadius(7),
            Background = new SolidColorBrush(Color.Parse(bgHex)),
            BorderBrush = new SolidColorBrush(Color.Parse(borderHex)),
            BorderThickness = new Thickness(1),
            Foreground = new SolidColorBrush(Color.Parse("#F0F8FF")),
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        btn.Click += onClick;
        return btn;
    }

    private static Button HudSuiteButton(string title, string subtitle, string accentHex, EventHandler<RoutedEventArgs> onClick)
    {
        var accentBar = new Border
        {
            Width = 3.5,
            CornerRadius = new CornerRadius(2),
            Background = new SolidColorBrush(Color.Parse(accentHex)),
            Margin = new Thickness(0, 1, 9, 1),
        };
        var textStack = new StackPanel
        {
            Spacing = 1,
            Children =
            {
                new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(Color.Parse("#ECF6FF")) },
                new TextBlock { Text = subtitle, FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#8AA4C0")) },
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
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.Parse("#111D2F")),
            BorderBrush = new SolidColorBrush(Color.Parse("#223852")),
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

    private void SetDishTool(DishToolMode mode)
    {
        Viewport.ActiveDishTool = mode;
        UpdateDishToolButtonHighlights(mode);
        if (_bioToolStatusText is not null)
        {
            _bioToolStatusText.Text = mode switch
            {
                DishToolMode.NutrientDropper => "Click anywhere on dish to drop Nutrient Pellets.",
                DishToolMode.MutagenBrush => "Click on bots to irradiate with Point/Copy/Insertion mutations!",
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
                    _viewModel.Status = $"Dropped {spawned} nutrient pellets at ({worldPos[0]:0}, {worldPos[1]:0}).";
                    break;
                case DishToolMode.MutagenBrush:
                    var mutated = await _session.ApplyMutagenBrushAsync(worldPos, Viewport.DishToolWorldRadius, 2);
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
                        Color = 0xff38bdf8u,
                        Opacity = 0.85f,
                    };
                    await _session.AddObstacleAsync(obstacle);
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
        if (_autoDirectorEnabled) ApplyAutoDirector(snapshot);
        if (!_bioLabHudActive) return;

        if (_bioLivePulseDot is not null)
        {
            var running = snapshot.TicksPerSecond > 0 || _viewModel.Status.StartsWith("RUNNING", StringComparison.OrdinalIgnoreCase);
            _bioLivePulseDot.Background = new SolidColorBrush(Color.Parse(running ? "#10B981" : "#F59E0B"));
            _bioLivePulseDot.BoxShadow = BoxShadows.Parse(running ? "0 0 10 1 #AA10B981" : "0 0 10 1 #AAF59E0B");
        }

        if (_bioTelemetryText is not null)
            _bioTelemetryText.Text = $"CYCLE {snapshot.Tick:N0}  ·  POP {snapshot.Population:N0}  ·  {snapshot.TicksPerSecond:0.0} TPS";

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
            _bioDirectorBadge.Text = target.Headline;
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
