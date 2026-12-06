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

    // Right inspector live elements
    private TextBlock? _bioCellHeader;
    private TextBlock? _bioCellActiveGenes;
    private Border? _bioWasteAlert;
    private readonly Dictionary<string, (ProgressBar Bar, TextBlock Val)> _bioResourceBars = [];

    private void InitializeBioLabHud()
    {
        Viewport.DishToolApplied += async (tool, worldPos) => await ApplyDishToolAsync(tool, worldPos);
        if (PlayfieldPanel.Child is not Grid playfieldGrid) return;

        var glassFill = new SolidColorBrush(Color.Parse("#CC0D1117"));
        var glassBorder = new SolidColorBrush(Color.Parse("#304254"));
        var cyan = new SolidColorBrush(Color.Parse("#39D0D8"));
        var muted = new SolidColorBrush(Color.Parse("#94A3B8"));

        // 1. Top-Left Floating Transport & Telemetry Pill
        var playBtn = HudButton("Play", "#238636", (_, _) => Run_Click(null, new RoutedEventArgs()));
        var pauseBtn = HudButton("Pause", "#30363D", (_, _) => Pause_Click(null, new RoutedEventArgs()));
        var stepBtn = HudButton("Step", "#30363D", (_, _) => Step_Click(null, new RoutedEventArgs()));
        _bioAutoDirectorToggle = new ToggleButton
        {
            Name = "BioLabAutoDirectorToggle",
            Content = "Auto-Director",
            FontSize = 11,
            Padding = new Thickness(9, 4),
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Color.Parse("#1F2937")),
            Foreground = Brushes.White,
        };
        _bioAutoDirectorToggle.IsCheckedChanged += (_, _) =>
        {
            _autoDirectorEnabled = _bioAutoDirectorToggle.IsChecked == true;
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
        var exitHudBtn = HudButton("Exit HUD", "#1E293B", (_, _) => SetBioLabHudMode(false));
        exitHudBtn.Name = "ExitBioLabHudButton";

        _bioTelemetryText = new TextBlock
        {
            Name = "BioLabTelemetryText",
            Text = "CYCLE 0 · POP 0",
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = cyan,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 2, 0),
        };
        _bioDirectorBadge = new TextBlock
        {
            Name = "BioLabDirectorBadge",
            IsVisible = false,
            FontSize = 11,
            FontWeight = FontWeight.Bold,
            Foreground = new SolidColorBrush(Color.Parse("#F59E0B")),
            VerticalAlignment = VerticalAlignment.Center,
        };

        var topPill = new Border
        {
            Name = "BioLabTopPill",
            Background = glassFill,
            BorderBrush = glassBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 6),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(12, 34, 12, 12),
            Child = new StackPanel
            {
                Spacing = 4,
                Children =
                {
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 6,
                        Children = { playBtn, pauseBtn, stepBtn, _bioAutoDirectorToggle, exitHudBtn, _bioTelemetryText },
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

        var leftContent = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                DrawerHeading("GOD-MODE DISH TOOLS", "#C084FC"),
                new WrapPanel
                {
                    ItemSpacing = 5,
                    LineSpacing = 5,
                    Children =
                    {
                        HudButton("Select", "#334155", (_, _) => SetDishTool(DishToolMode.None)),
                        HudButton("Nutrients", "#166534", (_, _) => SetDishTool(DishToolMode.NutrientDropper)),
                        HudButton("Mutagen Brush", "#7E22CE", (_, _) => SetDishTool(DishToolMode.MutagenBrush)),
                        HudButton("Barrier", "#0E7490", (_, _) => SetDishTool(DishToolMode.QuarantineBarrier)),
                    },
                },
                new StackPanel
                {
                    Spacing = 2,
                    Children =
                    {
                        new TextBlock { Text = "Brush Radius", FontSize = 10, Foreground = muted },
                        brushRadiusSlider,
                    },
                },
                _bioToolStatusText,

                DrawerHeading("ENVIRONMENTAL BIOMES", "#38BDF8"),
                new WrapPanel
                {
                    ItemSpacing = 5,
                    LineSpacing = 5,
                    Children =
                    {
                        HudButton("+ Light", "#854D0E", async (_, _) => await AddQuickBiomeAsync("light_zone")),
                        HudButton("+ Thermal", "#9A3412", async (_, _) => await AddQuickBiomeAsync("thermal_vent")),
                        HudButton("+ Current", "#0369A1", async (_, _) => await AddQuickBiomeAsync("fluid_current")),
                        HudButton("+ Mud", "#713F12", async (_, _) => await AddQuickBiomeAsync("viscosity_zone")),
                        HudButton("+ Toxin", "#6B21A8", async (_, _) => await AddQuickBiomeAsync("toxin_pocket")),
                        HudButton("Clear", "#334155", async (_, _) => await ClearQuickBiomesAsync()),
                    },
                },

                DrawerHeading("COMMERCIAL LAB SUITES", "#4ADE80"),
                HudWideButton("Bot Workshop (Snap-In + RPN IDE)", "#1F6FEB", (_, _) => BuildFounder_Click(null, new RoutedEventArgs())),
                HudWideButton("In-Pond Gene Splicer", "#7C3AED", (_, _) => OpenGeneSplicer()),
                HudWideButton("Hall of Fame Bestiary", "#B45309", (_, _) => OpenHallOfFame()),
                HudWideButton("Campaign Missions (1–5 + Fen)", "#0F766E", (_, _) => Campaign_Click(null, new RoutedEventArgs())),
                HudWideButton("Hyper-Warp & Lineage Observatory", "#6D28D9", (_, _) => OpenEvolutionObservatory()),
                HudWideButton("Async League Arena (ELO)", "#BE123C", (_, _) => OpenLeagueArena()),
                new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("*,*"),
                    ColumnSpacing = 5,
                    Children =
                    {
                        HudWideButton("Export Card", "#1E40AF", async (_, _) => await ExportSelectedGeneCardAsync()),
                        SetCol(HudWideButton("Import Card", "#1E3A5F", async (_, _) => await ImportGeneCardToPondAsync()), 1),
                    },
                },
            },
        };

        _bioLeftDrawer = new Border
        {
            Name = "BioLabLeftDrawer",
            Width = 264,
            MaxHeight = 560,
            Background = glassFill,
            BorderBrush = glassBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12),
            Child = new ScrollViewer { Content = leftContent },
        };

        _bioLeftToggle = new Button
        {
            Name = "BioLabLeftDrawerToggle",
            Content = "◀",
            Width = 28,
            Height = 44,
            CornerRadius = new CornerRadius(0, 8, 8, 0),
            Background = glassFill,
            BorderBrush = glassBorder,
            Foreground = cyan,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 12, 0, 0),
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
            Margin = new Thickness(12, 82, 0, 12),
            Children = { _bioLeftDrawer, _bioLeftToggle },
        };

        // 3. Right Collapsible Glass Drawer: Live Cell Telemetry & Active Genes
        _bioCellHeader = new TextBlock
        {
            Text = "Click any cell to inspect",
            FontSize = 13,
            FontWeight = FontWeight.Bold,
            Foreground = Brushes.White,
            TextWrapping = TextWrapping.Wrap,
        };
        _bioCellActiveGenes = new TextBlock
        {
            Text = "Active genes: —",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.Parse("#7EE787")),
            TextWrapping = TextWrapping.Wrap,
        };
        _bioWasteAlert = new Border
        {
            Name = "BioLabAlzheimersWarning",
            IsVisible = false,
            Background = new SolidColorBrush(Color.Parse("#55DC2626")),
            BorderBrush = new SolidColorBrush(Color.Parse("#F87171")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 5),
            Child = new TextBlock
            {
                Text = "⚠ ALZHEIMER'S WARNING: Waste overflow is corrupting memory!",
                FontSize = 11,
                FontWeight = FontWeight.Bold,
                Foreground = new SolidColorBrush(Color.Parse("#FECACA")),
                TextWrapping = TextWrapping.Wrap,
            },
        };

        var rightBars = new StackPanel { Spacing = 5 };
        AddBioResourceRow(rightBars, "Energy", "#F59E0B", 10_000);
        AddBioResourceRow(rightBars, "Body", "#38BDF8", 2_000);
        AddBioResourceRow(rightBars, "Shell", "#CBD5E1", 1_000);
        AddBioResourceRow(rightBars, "Slime", "#4ADE80", 1_000);
        AddBioResourceRow(rightBars, "Venom", "#22D3EE", 1_000);
        AddBioResourceRow(rightBars, "Poison", "#A3E635", 1_000);
        AddBioResourceRow(rightBars, "Waste", "#C084FC", 1_000);

        var rightContent = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                DrawerHeading("LIVE BOT INSPECTOR", "#39D0D8"),
                _bioCellHeader,
                rightBars,
                _bioWasteAlert,
                _bioCellActiveGenes,
                new WrapPanel
                {
                    ItemSpacing = 5,
                    LineSpacing = 5,
                    Children =
                    {
                        HudButton("9-Eye Inspector", "#0369A1", (_, _) => OpenRetinalInspector()),
                        HudButton("Edit DNA", "#1F6FEB", (_, _) => EditDna_Click(null, new RoutedEventArgs())),
                        HudButton("Splice", "#7C3AED", (_, _) => OpenGeneSplicer()),
                        HudButton("Gene Card", "#1E40AF", async (_, _) => await ExportSelectedGeneCardAsync()),
                        HudButton("Follow", "#0F766E", (_, _) => Follow_Click(null, new RoutedEventArgs())),
                    },
                },
            },
        };

        _bioRightDrawer = new Border
        {
            Name = "BioLabRightDrawer",
            Width = 276,
            MaxHeight = 520,
            Background = glassFill,
            BorderBrush = glassBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12),
            Child = new ScrollViewer { Content = rightContent },
        };

        _bioRightToggle = new Button
        {
            Name = "BioLabRightDrawerToggle",
            Content = "▶",
            Width = 28,
            Height = 44,
            CornerRadius = new CornerRadius(8, 0, 0, 8),
            Background = glassFill,
            BorderBrush = glassBorder,
            Foreground = cyan,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 12, 0, 0),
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
            Margin = new Thickness(0, 82, 12, 12),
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

    private void AddBioResourceRow(StackPanel host, string name, string hex, double max)
    {
        var valText = new TextBlock { Text = "0", FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White };
        Grid.SetColumn(valText, 1);
        var labelRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Children =
            {
                new TextBlock { Text = name, FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#94A3B8")) },
                valText,
            },
        };
        var bar = new ProgressBar
        {
            Minimum = 0,
            Maximum = max,
            Value = 0,
            Height = 6,
            Foreground = new SolidColorBrush(Color.Parse(hex)),
            Background = new SolidColorBrush(Color.Parse("#1E293B")),
        };
        host.Children.Add(new StackPanel { Spacing = 2, Children = { labelRow, bar } });
        _bioResourceBars[name] = (bar, valText);
    }

    private static T SetCol<T>(T control, int col) where T : Control
    {
        Grid.SetColumn(control, col);
        return control;
    }

    private static TextBlock DrawerHeading(string text, string hex) => new()
    {
        Text = text,
        FontSize = 10,
        FontWeight = FontWeight.Bold,
        LetterSpacing = 1.1,
        Foreground = new SolidColorBrush(Color.Parse(hex)),
        Margin = new Thickness(0, 4, 0, 0),
    };

    private static Button HudButton(string label, string bgHex, EventHandler<RoutedEventArgs> onClick)
    {
        var btn = new Button
        {
            Content = label,
            FontSize = 11,
            Padding = new Thickness(8, 4),
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Color.Parse(bgHex)),
            Foreground = Brushes.White,
        };
        btn.Click += onClick;
        return btn;
    }

    private static Button HudWideButton(string label, string bgHex, EventHandler<RoutedEventArgs> onClick)
    {
        var btn = HudButton(label, bgHex, onClick);
        btn.HorizontalAlignment = HorizontalAlignment.Stretch;
        btn.HorizontalContentAlignment = HorizontalAlignment.Left;
        return btn;
    }

    public bool IsBioLabHudActive => _bioLabHudActive;

    private void BioLabHud_Click(object? sender, RoutedEventArgs e) =>
        SetBioLabHudMode(!_bioLabHudActive);

    public void SetBioLabHudMode(bool enabled)
    {
        _bioLabHudActive = enabled;
        ExtendClientAreaToDecorationsHint = enabled;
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

        if (_bioTelemetryText is not null)
            _bioTelemetryText.Text = $"CYCLE {snapshot.Tick:N0} · POP {snapshot.Population:N0} · {snapshot.TicksPerSecond:0.0} TPS";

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
