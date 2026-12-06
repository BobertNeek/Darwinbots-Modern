using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Views;

/// <summary>
/// Phase 7.1 & 7.2: "Hyper-Warp" Evolution Observatory.
/// - Pauses viewport redrawing and runs headless Rust engine batches at maximum TPS
/// - Live telemetry dashboard (TPS, Tick, Population, Mutations, Lineages)
/// - Phylogenetic Lineage Tree + Auto-Bookmarked evolutionary milestones with DB3S time-travel restore.
/// </summary>
public sealed class EvolutionObservatoryWindow : Window
{
    private readonly SimulationSession _session;
    private readonly Action<bool> _setViewportSuspended;
    private readonly Action<string>? _onRestoredMilestone;

    private readonly Button _hyperWarpButton = new() { Name = "HyperWarpToggleButton", Content = "ENGAGE HYPER-WARP" };
    private readonly Button _seedZerobotButton = new() { Name = "SeedZerobotsButton", Content = "Seed Zerobot Soup" };
    private readonly Button _refreshButton = new() { Name = "RefreshObservatoryButton", Content = "Refresh Tree" };
    private readonly NumericUpDown _batchSizeInput = new() { Name = "HyperWarpBatchSize", Minimum = 20, Maximum = 1_000, Increment = 50, Value = 150, Width = 110 };

    private readonly TextBlock _tpsValue = MetricValue("0.0 TPS");
    private readonly TextBlock _tickValue = MetricValue("0");
    private readonly TextBlock _popValue = MetricValue("0");
    private readonly TextBlock _mutValue = MetricValue("0");
    private readonly TextBlock _lineageValue = MetricValue("0");
    private readonly TextBlock _statusText = new() { Name = "ObservatoryStatus", FontSize = 12, Foreground = new SolidColorBrush(Color.Parse("#8B949E")) };

    private readonly StackPanel _treePanel = new() { Name = "LineageTreePanel", Spacing = 6 };
    private readonly StackPanel _milestonesPanel = new() { Name = "MilestoneBookmarksPanel", Spacing = 6 };

    private CancellationTokenSource? _warpCts;
    private bool _warping;

    public EvolutionObservatoryWindow(
        SimulationSession session,
        Action<bool> setViewportSuspended,
        Action<string>? onRestoredMilestone = null)
    {
        _session = session;
        _setViewportSuspended = setViewportSuspended;
        _onRestoredMilestone = onRestoredMilestone;

        Title = "Hyper-Warp Evolution Observatory & Lineage Tree";
        Width = 980;
        Height = 700;
        MinWidth = 780;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.Parse("#0B0F14"));
        Foreground = new SolidColorBrush(Color.Parse("#E6EDF3"));

        _hyperWarpButton.Background = new SolidColorBrush(Color.Parse("#7C3AED"));
        _hyperWarpButton.Foreground = Brushes.White;
        _hyperWarpButton.FontWeight = FontWeight.Bold;
        _hyperWarpButton.Click += (_, _) => ToggleHyperWarp();

        _seedZerobotButton.Background = new SolidColorBrush(Color.Parse("#1F6FEB"));
        _seedZerobotButton.Foreground = Brushes.White;
        _seedZerobotButton.Click += async (_, _) => await SeedZerobotSoupAsync();

        _refreshButton.Click += async (_, _) => await RefreshObservatoryAsync();

        var header = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#161B22")),
            BorderBrush = new SolidColorBrush(Color.Parse("#30363D")),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(16, 12),
            Child = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                ColumnSpacing = 12,
                Children =
                {
                    new StackPanel
                    {
                        Spacing = 3,
                        Children =
                        {
                            new TextBlock
                            {
                                Text = "HYPER-WARP EVOLUTION OBSERVATORY",
                                FontSize = 18,
                                FontWeight = FontWeight.Bold,
                                LetterSpacing = 1.2,
                                Foreground = new SolidColorBrush(Color.Parse("#C084FC")),
                            },
                            new TextBlock
                            {
                                Text = "Pause pond rendering to accelerate evolution headlessly. Auto-bookmarked mutation milestones save DB3S checkpoints for instant replay.",
                                FontSize = 12,
                                Foreground = new SolidColorBrush(Color.Parse("#8B949E")),
                                TextWrapping = TextWrapping.Wrap,
                            },
                        },
                    },
                    CreateControlsStrip(),
                },
            },
        };

        var metricsGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*,*,*,*"),
            ColumnSpacing = 10,
            Margin = new Thickness(14, 12, 14, 6),
        };
        var cards = new[]
        {
            MetricCard("WARP SPEED", _tpsValue, "#C084FC"),
            MetricCard("SIM TICK", _tickValue, "#39D0D8"),
            MetricCard("POPULATION", _popValue, "#7EE787"),
            MetricCard("MUTATIONS", _mutValue, "#F2CC60"),
            MetricCard("LINEAGES", _lineageValue, "#79C0FF"),
        };
        for (var i = 0; i < cards.Length; i++)
        {
            Grid.SetColumn(cards[i], i);
            metricsGrid.Children.Add(cards[i]);
        }
        Grid.SetRow(metricsGrid, 1);

        var treeCard = SectionCard("PHYLOGENETIC LINEAGE TREE", "#39D0D8", _treePanel);
        var milestoneCard = SectionCard("AUTO-BOOKMARKED MILESTONES (DB3S CHECKPOINTS)", "#F2CC60", _milestonesPanel);
        Grid.SetColumn(milestoneCard, 1);

        var split = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            ColumnSpacing = 12,
            Margin = new Thickness(14, 6, 14, 10),
            Children = { treeCard, milestoneCard },
        };
        Grid.SetRow(split, 2);

        var footer = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#161B22")),
            BorderBrush = new SolidColorBrush(Color.Parse("#30363D")),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(14, 8),
            Child = _statusText,
        };
        Grid.SetRow(footer, 3);

        Content = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"),
            Children = { header, metricsGrid, split, footer },
        };

        Opened += async (_, _) => await RefreshObservatoryAsync();
        Closed += (_, _) => StopHyperWarp();
    }

    private StackPanel CreateControlsStrip()
    {
        var strip = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = "Batch:", VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.Parse("#8B949E")), FontSize = 11 },
                _batchSizeInput,
                _seedZerobotButton,
                _refreshButton,
                _hyperWarpButton,
            },
        };
        Grid.SetColumn(strip, 1);
        return strip;
    }

    private static TextBlock MetricValue(string initial) => new()
    {
        Text = initial,
        FontSize = 18,
        FontWeight = FontWeight.Bold,
        Foreground = Brushes.White,
    };

    private static Border MetricCard(string label, TextBlock value, string accentHex) => new()
    {
        Background = new SolidColorBrush(Color.Parse("#111720")),
        BorderBrush = new SolidColorBrush(Color.Parse("#30363D")),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(12, 8),
        Child = new StackPanel
        {
            Spacing = 2,
            Children =
            {
                new TextBlock { Text = label, FontSize = 10, FontWeight = FontWeight.Bold, LetterSpacing = 1.0, Foreground = new SolidColorBrush(Color.Parse(accentHex)) },
                value,
            },
        },
    };

    private static Border SectionCard(string title, string accentHex, StackPanel content) => new()
    {
        Background = new SolidColorBrush(Color.Parse("#111720")),
        BorderBrush = new SolidColorBrush(Color.Parse("#30363D")),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(12),
        Child = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            RowSpacing = 8,
            Children =
            {
                new TextBlock { Text = title, FontSize = 11, FontWeight = FontWeight.Bold, LetterSpacing = 1.0, Foreground = new SolidColorBrush(Color.Parse(accentHex)) },
                WrapScroll(content),
            },
        },
    };

    private static ScrollViewer WrapScroll(Control child)
    {
        var sv = new ScrollViewer { Content = child };
        Grid.SetRow(sv, 1);
        return sv;
    }

    public bool IsWarping => _warping;

    public void ToggleHyperWarp()
    {
        if (_warping) StopHyperWarp();
        else StartHyperWarp();
    }

    private void StartHyperWarp()
    {
        if (_warping) return;
        _warping = true;
        _warpCts = new CancellationTokenSource();
        _hyperWarpButton.Content = "STOP HYPER-WARP";
        _hyperWarpButton.Background = new SolidColorBrush(Color.Parse("#DA3633"));
        _setViewportSuspended(true);
        _statusText.Text = "Hyper-Warp active: pond viewport paused while Rust engine fast-forwards headlessly.";
        _ = RunHyperWarpLoopAsync(_warpCts.Token);
    }

    public void StopHyperWarp()
    {
        if (!_warping) return;
        _warping = false;
        _warpCts?.Cancel();
        _warpCts?.Dispose();
        _warpCts = null;
        _hyperWarpButton.Content = "ENGAGE HYPER-WARP";
        _hyperWarpButton.Background = new SolidColorBrush(Color.Parse("#7C3AED"));
        _setViewportSuspended(false);
        _statusText.Text = "Hyper-Warp disengaged. Pond rendering resumed.";
    }

    private async Task RunHyperWarpLoopAsync(CancellationToken token)
    {
        var sw = Stopwatch.StartNew();
        long startTick = (long)_session.LatestSnapshot.Tick;
        var lastRefresh = Stopwatch.StartNew();
        try
        {
            while (!token.IsCancellationRequested)
            {
                var batch = (uint)Math.Clamp((int)(_batchSizeInput.Value ?? 150), 20, 1_000);
                await _session.StepAsync(batch, token);
                var snapshot = _session.LatestSnapshot;
                var elapsedSec = Math.Max(0.05, sw.Elapsed.TotalSeconds);
                var ticksDone = Math.Max(0, (long)snapshot.Tick - startTick);
                var tps = ticksDone / elapsedSec;

                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    _tpsValue.Text = $"{tps:N1} TPS";
                    UpdateSnapshotMetrics(snapshot);
                });

                if (lastRefresh.ElapsedMilliseconds >= 800)
                {
                    lastRefresh.Restart();
                    await RefreshObservatoryAsync(token);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                _statusText.Text = $"Hyper-Warp halted: {ex.Message}";
                StopHyperWarp();
            });
        }
    }

    private async Task SeedZerobotSoupAsync()
    {
        try
        {
            _seedZerobotButton.IsEnabled = false;
            var zeroDna = "start\n0 0 0 0 0 0 0 0\nstop\nend";
            var import = new SpeciesImport("Zerobot Soup", zeroDna, false, 0xffc084fc, 12, 8_000, 10, true, 0.35f);
            await _session.ImportSpeciesAsync(import);
            _statusText.Text = "Seeded high-mutation Zerobot Soup into the dish. Engage Hyper-Warp to observe emergent genes.";
            await RefreshObservatoryAsync();
        }
        catch (Exception ex)
        {
            _statusText.Text = $"Could not seed Zerobot Soup: {ex.Message}";
        }
        finally
        {
            _seedZerobotButton.IsEnabled = true;
        }
    }

    public async Task RefreshObservatoryAsync(CancellationToken token = default)
    {
        try
        {
            var snapshot = _session.LatestSnapshot;
            var observatory = await _session.ReadLineageObservatoryAsync(token);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                UpdateSnapshotMetrics(snapshot);
                _lineageValue.Text = observatory.Tree.Count.ToString("N0");
                RenderTree(observatory.Tree);
                RenderMilestones(observatory.Milestones);
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            await Dispatcher.UIThread.InvokeAsync(() => _statusText.Text = $"Observatory refresh error: {ex.Message}");
        }
    }

    private void UpdateSnapshotMetrics(EngineSnapshot snapshot)
    {
        _tickValue.Text = snapshot.Tick.ToString("N0");
        _popValue.Text = snapshot.Population.ToString("N0");
        _mutValue.Text = snapshot.Stats.Mutations.ToString("N0");
    }

    private void RenderTree(IReadOnlyList<LineageTreeNodeSnapshot> nodes)
    {
        _treePanel.Children.Clear();
        if (nodes.Count == 0)
        {
            _treePanel.Children.Add(new TextBlock
            {
                Text = "Run the simulation or Hyper-Warp to populate phylogenetic lineages.",
                Foreground = new SolidColorBrush(Color.Parse("#8B949E")),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
            });
            return;
        }

        foreach (var node in nodes.OrderByDescending(n => n.LivingCount).ThenByDescending(n => n.MaxMutations).Take(40))
        {
            var traits = node.Milestones.Count > 0 ? $" · Traits: {string.Join(", ", node.Milestones)}" : string.Empty;
            var parentLabel = node.ParentLineageId is { } p ? $" ← Parent #{p}" : " (Founder Root)";
            _treePanel.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.Parse(node.LivingCount > 0 ? "#162230" : "#14181F")),
                BorderBrush = new SolidColorBrush(Color.Parse(node.LivingCount > 0 ? "#2B4964" : "#252B33")),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 7),
                Child = new StackPanel
                {
                    Spacing = 2,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = $"Lineage #{node.LineageId} · {node.SpeciesName}{parentLabel}",
                            FontWeight = FontWeight.SemiBold,
                            FontSize = 12,
                            Foreground = Brushes.White,
                        },
                        new TextBlock
                        {
                            Text = $"Living: {node.LivingCount:N0} · Max Mutations: {node.MaxMutations:N0} · Genome: {node.SampleDnaLength} bp{traits}",
                            FontSize = 11,
                            Foreground = new SolidColorBrush(Color.Parse("#9FB3C8")),
                            TextWrapping = TextWrapping.Wrap,
                        },
                    },
                },
            });
        }
    }

    private void RenderMilestones(IReadOnlyList<LineageMilestoneSnapshot> milestones)
    {
        _milestonesPanel.Children.Clear();
        if (milestones.Count == 0)
        {
            _milestonesPanel.Children.Add(new TextBlock
            {
                Text = "No evolutionary milestones bookmarked yet. Milestones trigger automatically on conditional .repro, predation, ties, viruses, or mutation divergence.",
                Foreground = new SolidColorBrush(Color.Parse("#8B949E")),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
            });
            return;
        }

        foreach (var m in milestones.Reverse().Take(30))
        {
            var jumpButton = new Button
            {
                Content = m.HasCheckpoint ? "Watch Moment (DB3S)" : "Checkpoint Pruned",
                IsEnabled = m.HasCheckpoint,
                FontSize = 11,
                Padding = new Thickness(8, 4),
                Background = new SolidColorBrush(Color.Parse(m.HasCheckpoint ? "#238636" : "#21262D")),
                Foreground = Brushes.White,
            };
            var milestoneId = m.Id;
            var desc = m.Description;
            jumpButton.Click += async (_, _) => await RestoreMilestoneAsync(milestoneId, desc);

            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                ColumnSpacing = 8,
            };
            var info = new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock { Text = m.Description, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = $"Kind: {m.Kind} · Mutations: {m.MutationCount} · Genome: {m.DnaLength} bp", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#8B949E")) },
                },
            };
            Grid.SetColumn(jumpButton, 1);
            jumpButton.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(info);
            row.Children.Add(jumpButton);

            _milestonesPanel.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.Parse("#181E27")),
                BorderBrush = new SolidColorBrush(Color.Parse("#3B4554")),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 7),
                Child = row,
            });
        }
    }

    private async Task RestoreMilestoneAsync(ulong milestoneId, string description)
    {
        try
        {
            StopHyperWarp();
            await _session.RestoreLineageMilestoneAsync(milestoneId);
            _statusText.Text = $"Restored DB3S checkpoint: {description}";
            _onRestoredMilestone?.Invoke(description);
        }
        catch (Exception ex)
        {
            _statusText.Text = $"Failed to restore milestone #{milestoneId}: {ex.Message}";
        }
    }
}
