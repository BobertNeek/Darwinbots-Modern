using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;

namespace Darwinbots.Desktop.Views;

public sealed class EvolutionObservatoryWindow : Window
{
    private readonly SimulationSession _session;
    private readonly Action<bool> _setViewportSuspended;
    private readonly Action<string>? _onRestoredMilestone;
    private readonly PondTimeline _timeline;
    private readonly PondPlot _plot;
    private readonly Button _hyperWarpButton = new() { Name = "HyperWarpToggleButton", Content = "Fast-forward" };
    private readonly Button _seedZerobotButton = new() { Name = "SeedZerobotsButton", Content = "Add 12 zerobots" };
    private readonly Button _export = new() { Name = "ExportPondHistory", Content = "Export CSV" };
    private readonly NumericUpDown _batchSizeInput = new() { Name = "HyperWarpBatchSize", Minimum = 20, Maximum = 1_000, Increment = 20, Value = 60, Width = 108 };
    private readonly TextBlock _tpsValue = MetricValue("Paused");
    private readonly TextBlock _tickValue = MetricValue("0");
    private readonly TextBlock _popValue = MetricValue("0");
    private readonly TextBlock _mutValue = MetricValue("0");
    private readonly TextBlock _lineageValue = MetricValue("0");
    private readonly TextBlock _statusText = new() { Name = "ObservatoryStatus", FontSize = 13, Foreground = FieldLab.Hint, TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _treePanel = new() { Name = "LineageTreePanel", Spacing = 6 };
    private readonly StackPanel _milestonesPanel = new() { Name = "MilestoneBookmarksPanel", Spacing = 6 };
    private readonly StackPanel _tabs = new() { Spacing = 6, Orientation = Orientation.Horizontal, Margin = new Thickness(14, 5) };
    private readonly Grid _families;
    private readonly Border _chart;
    private CancellationTokenSource? _warpCts;
    private Task _pendingStep = Task.CompletedTask;
    private Button? _confirmRewind;
    private bool _restoring;
    private bool _leaving;

    public EvolutionObservatoryWindow(SimulationSession session, Action<bool> setViewportSuspended, Action<string>? onRestoredMilestone = null)
        : this(session, setViewportSuspended, onRestoredMilestone, new PondTimeline()) { }

    internal EvolutionObservatoryWindow(SimulationSession session, Action<bool> setViewportSuspended, Action<string>? onRestoredMilestone, PondTimeline timeline)
    {
        _session = session;
        _setViewportSuspended = setViewportSuspended;
        _onRestoredMilestone = onRestoredMilestone;
        _timeline = timeline;
        _plot = new(timeline);
        Width = 980;
        Height = 700;
        MinWidth = 760;
        MinHeight = 560;
        _hyperWarpButton.Background = FieldLab.Mint;
        _hyperWarpButton.Foreground = FieldLab.Water;
        _hyperWarpButton.FontWeight = FontWeight.SemiBold;
        _hyperWarpButton.Click += (_, _) => ToggleHyperWarp();
        _seedZerobotButton.Background = FieldLab.Jade;
        _seedZerobotButton.Foreground = FieldLab.Title;
        _seedZerobotButton.Click += async (_, _) => await SeedZerobotSoupAsync();
        ToolTip.SetTip(_seedZerobotButton, "Release twelve cells with blank genes and a high mutation rate.");
        _export.Click += async (_, _) => await ExportAsync();
        var controls = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10,
            Children =
            {
                new TextBlock { Text = "Cycles per step", FontSize = 13, Foreground = FieldLab.Hint, VerticalAlignment = VerticalAlignment.Center },
                _batchSizeInput, _hyperWarpButton, _seedZerobotButton, _export,
            },
        };
        var header = FieldLab.Header(this, "Evolution history",
            "Trace families, compare their fortunes and follow a survivor. Fast-forward advances this pond.", controls);
        var metrics = new Grid
        {
            ColumnDefinitions = new("*,*,*,*,*"), ColumnSpacing = 10, Margin = new Thickness(14, 12, 14, 6),
        };
        var cards = new[]
        {
            MetricCard("SPEED", _tpsValue), MetricCard("CYCLE", _tickValue),
            MetricCard("LIVING CELLS", _popValue), MetricCard("MUTATIONS", _mutValue), MetricCard("FAMILIES", _lineageValue),
        };
        for (var i = 0; i < cards.Length; i++)
        {
            Grid.SetColumn(cards[i], i);
            metrics.Children.Add(cards[i]);
        }
        Grid.SetRow(metrics, 1);
        Grid.SetRow(_tabs, 2);
        var milestones = Section("DISCOVERIES", _milestonesPanel);
        Grid.SetColumn(milestones, 1);
        _families = new Grid
        {
            ColumnDefinitions = new("*,*"), ColumnSpacing = 12, Margin = new Thickness(14, 6, 14, 10),
            Children = { Section("FAMILY TREE", _treePanel), milestones },
        };
        Grid.SetRow(_families, 3);
        _chart = new Border
        {
            Child = _plot, Margin = _families.Margin, Background = FieldLab.Water, BorderBrush = FieldLab.Edge,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(14),
        };
        Grid.SetRow(_chart, 3);
        Tab("Families", null);
        Tab("Population", PondMeasure.Population);
        Tab("Births and deaths", PondMeasure.Turnover);
        Tab("Energy", PondMeasure.Energy);
        Tab("Mutations", PondMeasure.Mutations);
        ShowPage(null);
        var footer = new Border
        {
            Background = FieldLab.Paper, BorderBrush = FieldLab.Edge, BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(14, 8), Child = _statusText,
        };
        Grid.SetRow(footer, 4);
        Content = new Grid
        {
            RowDefinitions = new("Auto,Auto,Auto,*,Auto"),
            Children = { header, metrics, _tabs, _families, _chart, footer },
        };
        UpdateSnapshotMetrics(session.LatestSnapshot);
        Opened += async (_, _) => await RefreshObservatoryAsync();
        Closing += (_, args) =>
        {
            if (_restoring) { args.Cancel = true; return; }
            _leaving = true;
            StopHyperWarp();
        };
    }

    internal OrganismKey? FollowTarget { get; private set; }
    public bool IsWarping => _warpCts is not null;
    internal Task FinishStepAsync() => _pendingStep;

    private void Tab(string title, PondMeasure? measure)
    {
        var button = new Button { Name = $"History{measure?.ToString() ?? "Families"}", Content = title, Tag = measure };
        button.Click += (_, _) => ShowPage(measure);
        _tabs.Children.Add(button);
    }

    private void ShowPage(PondMeasure? measure)
    {
        CancelRewind();
        _families.IsVisible = !measure.HasValue;
        _chart.IsVisible = measure.HasValue;
        _plot.MeasureKind = measure ?? PondMeasure.Population;
        _plot.InvalidateVisual();
        foreach (var button in _tabs.Children.OfType<Button>())
        {
            var active = Equals(button.Tag, measure);
            button.Background = active ? FieldLab.Jade : Brushes.Transparent;
            button.Foreground = active ? FieldLab.Mint : FieldLab.Hint;
            button.BorderBrush = active ? FieldLab.Edge : Brushes.Transparent;
        }
        PageHint();
    }

    private void PageHint() => _statusText.Text = _families.IsVisible
        ? "Follow a living family in the pond. Rewinding replaces the current pond with an earlier moment."
        : _plot.MeasureKind switch
        {
            PondMeasure.Population => "Move over the graph to compare plants and animals at each recorded cycle.",
            PondMeasure.Energy => "Total energy stored in living cells. Hover to read a cycle.",
            _ => "Cumulative totals since the pond began. Hover to read a cycle.",
        };

    private static TextBlock MetricValue(string initial) => new()
    {
        Text = initial, FontSize = 17, Foreground = FieldLab.Title, FontWeight = FontWeight.Bold,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private static Border MetricCard(string label, TextBlock value) => new()
    {
        Background = FieldLab.Paper, BorderBrush = FieldLab.Edge, BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8), Padding = new Thickness(11, 7),
        Child = new StackPanel
        {
            Spacing = 3, Children =
            {
                new TextBlock { Text = label, FontSize = 10, FontWeight = FontWeight.Bold, LetterSpacing = 1, Foreground = FieldLab.Mint },
                value,
            },
        },
    };

    private static Border Section(string title, StackPanel panel)
    {
        var list = new ScrollViewer { Content = panel };
        Grid.SetRow(list, 1);
        return new Border
        {
            Background = FieldLab.Water, BorderBrush = FieldLab.Edge, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(12),
            Child = new Grid
            {
                RowDefinitions = new("Auto,*"), RowSpacing = 8, Children =
                {
                    new TextBlock { Text = title, FontSize = 11, FontWeight = FontWeight.Bold, LetterSpacing = 1, Foreground = FieldLab.Mint },
                    list,
                },
            },
        };
    }

    public void ToggleHyperWarp()
    {
        if (IsWarping) { StopHyperWarp(); return; }
        if (_restoring || _leaving || !_pendingStep.IsCompleted) return;
        CancelRewind();
        _warpCts = new CancellationTokenSource();
        _hyperWarpButton.Content = "Stop";
        _seedZerobotButton.IsEnabled = _families.IsEnabled = false;
        _setViewportSuspended(true);
        _statusText.Text = "Fast-forwarding. Stop to follow a survivor or revisit a discovery.";
        _pendingStep = RunHyperWarpLoopAsync(_warpCts.Token);
    }

    public void StopHyperWarp()
    {
        if (_warpCts is not { } cts) return;
        _warpCts = null;
        cts.Cancel();
        cts.Dispose();
        _hyperWarpButton.IsEnabled = false;
        _hyperWarpButton.Content = "Fast-forward";
        _tpsValue.Text = "Paused";
        _setViewportSuspended(false);
        PageHint();
    }

    private async Task RunHyperWarpLoopAsync(CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        var start = _session.LatestSnapshot.Tick;
        var lastRefresh = Stopwatch.StartNew();
        string? error = null;
        try
        {
            while (!token.IsCancellationRequested)
            {
                var batch = (uint)Math.Clamp((int)(_batchSizeInput.Value ?? 60), 20, 1_000);
                await _session.StepAsync(batch, token);
                if (token.IsCancellationRequested) break;
                var snapshot = _session.LatestSnapshot;
                var tps = (snapshot.Tick - start) / Math.Max(0.05, clock.Elapsed.TotalSeconds);
                _tpsValue.Text = $"{tps:N0} cycles/s";
                UpdateSnapshotMetrics(snapshot);
                if (lastRefresh.ElapsedMilliseconds >= 800)
                {
                    lastRefresh.Restart();
                    await RefreshObservatoryAsync(token);
                }
                await Dispatcher.Yield(DispatcherPriority.Background);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { error = ex.Message; }
        finally
        {
            StopHyperWarp();
            if (!_leaving)
            {
                await RefreshObservatoryAsync();
                _hyperWarpButton.IsEnabled = _seedZerobotButton.IsEnabled = _families.IsEnabled = true;
                if (error is not null) _statusText.Text = $"Fast-forward stopped. {error}";
            }
        }
    }

    private async Task SeedZerobotSoupAsync()
    {
        try
        {
            _seedZerobotButton.IsEnabled = _hyperWarpButton.IsEnabled = false;
            const string dna = "start\n0 0 0 0 0 0 0 0\nstop\nend";
            await _session.ImportSpeciesAsync(new SpeciesImport("Zerobots", dna, false, 0xffc084fc, 12, 8_000, 10, true, 0.35f));
            _statusText.Text = "Released 12 cells with blank genes. Fast-forward to look for new traits.";
            await RefreshObservatoryAsync();
        }
        catch (Exception ex) { _statusText.Text = $"Could not add zerobots. {ex.Message}"; }
        finally { _seedZerobotButton.IsEnabled = _hyperWarpButton.IsEnabled = true; }
    }

    public async Task RefreshObservatoryAsync(CancellationToken token = default)
    {
        try
        {
            var data = await _session.ReadLineageObservatoryAsync(token);
            if (_leaving || token.IsCancellationRequested) return;
            UpdateSnapshotMetrics(_session.LatestSnapshot);
            _lineageValue.Text = data.Tree.Count.ToString("N0");
            RenderFamilies(data.Tree);
            RenderMilestones(data.Milestones);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { _statusText.Text = $"Could not read the family tree. {ex.Message}"; }
    }

    private void UpdateSnapshotMetrics(EngineSnapshot snapshot)
    {
        _timeline.Record(snapshot);
        _tickValue.Text = snapshot.Tick.ToString("N0");
        _popValue.Text = snapshot.Population.ToString("N0");
        _mutValue.Text = snapshot.Stats.Mutations.ToString("N0");
        if (_chart.IsVisible) _plot.InvalidateVisual();
    }

    private static string Trait(string kind) => kind switch
    {
        "conditional_repro" => "conditional division",
        "energy_predation" => "energy feeding",
        "body_predation" => "body feeding",
        "conspec_recognition" => "kin recognition",
        "tie_formation" => "cell ties",
        "viral_payload" => "viral genes",
        "armor_or_slime" => "armour or slime",
        "mutation_divergence" => "genetic divergence",
        _ => kind.Replace('_', ' '),
    };

    private static TextBlock Note(string text) => new()
    {
        Text = text, Foreground = FieldLab.Hint, FontSize = 12, TextWrapping = TextWrapping.Wrap,
    };

    private static Border Entry(string title, string subtitle, Button? action)
    {
        var details = new StackPanel
        {
            Spacing = 3, Children =
            {
                new TextBlock
                {
                    Text = title, FontWeight = FontWeight.SemiBold, FontSize = 13,
                    Foreground = FieldLab.Title, TextWrapping = TextWrapping.Wrap,
                },
                Note(subtitle),
            },
        };
        var row = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8, Children = { details } };
        if (action is not null)
        {
            Grid.SetColumn(action, 1);
            action.VerticalAlignment = VerticalAlignment.Center;
            action.Background = FieldLab.Jade;
            action.Foreground = FieldLab.Mint;
            action.FontSize = 12;
            row.Children.Add(action);
        }
        return new Border
        {
            Background = FieldLab.Paper, BorderBrush = FieldLab.Edge, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8), Child = row,
        };
    }

    private void RenderFamilies(IReadOnlyList<LineageTreeNodeSnapshot> nodes)
    {
        _treePanel.Children.Clear();
        if (nodes.Count == 0) _treePanel.Children.Add(Note("Run the pond or fast-forward to reveal family lines."));
        foreach (var family in nodes.OrderByDescending(n => n.LivingCount).ThenByDescending(n => n.MaxMutations).Take(40))
        {
            var traits = family.Milestones.Count == 0 ? "" : $"\n{string.Join("  ·  ", family.Milestones.Select(Trait))}";
            var parent = family.ParentLineageId is { } p ? $"from #{p}" : "founder";
            Button? action = null;
            if (family.LivingCount > 0)
            {
                action = new Button { Content = "Follow", Name = $"FollowFamily{family.LineageId}" };
                action.Click += (_, _) =>
                {
                    var survivor = _session.LatestSnapshot.Organisms
                        .Where(o => o.Exists && !o.IsCorpse && !o.IsHidden && o.Phenotype.LineageId == family.LineageId)
                        .MaxBy(o => o.Offspring);
                    if (survivor is null) { _statusText.Text = "This family has no visible survivors."; return; }
                    FollowTarget = new(survivor.Slot, survivor.Generation);
                    Close();
                };
            }
            _treePanel.Children.Add(Entry($"#{family.LineageId}   {family.SpeciesName}   ·   {parent}",
                $"{family.LivingCount:N0} living   ·   {family.MaxMutations:N0} max mutations   ·   {family.SampleDnaLength} bp{traits}", action));
        }
    }

    private void RenderMilestones(IReadOnlyList<LineageMilestoneSnapshot> milestones)
    {
        CancelRewind();
        _milestonesPanel.Children.Clear();
        if (milestones.Count == 0)
            _milestonesPanel.Children.Add(Note("Discoveries appear when a family first shows a new trait in its DNA."));
        // One row per family and cycle, even when several genes were discovered together.
        foreach (var group in milestones.Reverse().GroupBy(m => (m.LineageId, m.Tick)).Take(30))
        {
            var m = group.FirstOrDefault(item => item.HasCheckpoint) ?? group.First();
            var traits = string.Join("  ·  ", group.Select(item => Trait(item.Kind)).Distinct());
            Button? action = null;
            if (m.HasCheckpoint)
            {
                action = new Button { Content = "Rewind", Name = $"RewindTo{m.Id}" };
                var rewind = action;
                rewind.Click += async (_, _) => await RewindAsync(rewind, m);
            }
            _milestonesPanel.Children.Add(Entry($"{m.SpeciesName}   ·   Cycle {m.Tick:N0}", traits, action));
        }
    }

    private void CancelRewind()
    {
        if (_confirmRewind is not null) _confirmRewind.Content = "Rewind";
        _confirmRewind = null;
    }

    private async Task RewindAsync(Button button, LineageMilestoneSnapshot milestone)
    {
        if (_restoring || IsWarping || !_pendingStep.IsCompleted) return;
        if (_confirmRewind != button)
        {
            CancelRewind();
            _confirmRewind = button;
            button.Content = "Confirm";
            _statusText.Text = $"Return to cycle {milestone.Tick:N0}? Confirm to replace this pond and lose later changes.";
            return;
        }
        try
        {
            _restoring = true;
            _hyperWarpButton.IsEnabled = _seedZerobotButton.IsEnabled = _families.IsEnabled = false;
            await _session.RestoreLineageMilestoneAsync(milestone.Id);
            UpdateSnapshotMetrics(_session.LatestSnapshot);
            _onRestoredMilestone?.Invoke($"cycle {milestone.Tick:N0}   ·   {milestone.SpeciesName}");
            _restoring = false;
            Close();
        }
        catch (Exception ex) { _statusText.Text = $"Could not rewind the pond. {ex.Message}"; }
        finally
        {
            _restoring = false;
            CancelRewind();
            _hyperWarpButton.IsEnabled = _seedZerobotButton.IsEnabled = _families.IsEnabled = true;
        }
    }

    private async Task ExportAsync()
    {
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save recent pond history", SuggestedFileName = "pond-history.csv", DefaultExtension = "csv",
                FileTypeChoices = [new FilePickerFileType("CSV") { Patterns = ["*.csv"] }],
            });
            if (file is null) return;
            var csv = _timeline.Export();
            await using var stream = await file.OpenWriteAsync();
            if (stream.CanSeek) stream.SetLength(0);
            await using var writer = new StreamWriter(stream);
            await writer.WriteAsync(csv);
            _statusText.Text = $"Saved recent history to {file.Name}.";
        }
        catch (Exception ex) { _statusText.Text = $"Could not save the history. {ex.Message}"; }
    }
}
