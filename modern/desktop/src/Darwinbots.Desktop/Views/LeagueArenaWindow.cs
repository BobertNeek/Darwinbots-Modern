using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Views;

// A ladder belongs to one pond. A visit to the workshop should not wipe the opposition.
internal sealed class PondLeague
{
    internal Dictionary<LeagueDivision, List<LeagueEntrant>> Rosters { get; } = [];
    internal LeagueDivision Division { get; set; }
    internal int Completed { get; set; }
}

public sealed class LeagueArenaWindow : Window
{
    private readonly SimulationSession? _session;
    private readonly ComboBox _divisionSelector = new() { Name = "LeagueDivisionSelector", Width = 160 };
    private readonly ComboBox _challengerSelector = new() { Name = "LeagueChallengerSelector", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _defenderSelector = new() { Name = "LeagueDefenderSelector", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button _runMatchButton = new() { Name = "RunLeagueMatchButton", Content = "Play best of five" };
    private readonly Button _runLadderButton = new() { Name = "RunFullLadderButton", Content = "Play ladder round" };
    private readonly Button _addSelectedButton = new() { Name = "AddPondBotToLeagueButton", Content = "Add selected cell" };
    private readonly Button _importCardButton = new() { Name = "ImportGeneCardToLeagueButton", Content = "Import gene card" };

    private readonly StackPanel _standingsPanel = new() { Name = "LeagueStandingsPanel", Spacing = 5 };
    private readonly StackPanel _matchLogPanel = new() { Name = "LeagueMatchLogPanel", Spacing = 5 };
    private readonly TextBlock _statusText = new() { Name = "LeagueArenaStatus", FontSize = 13, Foreground = FieldLab.Hint, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _rules = new() { Name = "DivisionRules", FontSize = 13, Foreground = FieldLab.Hint, TextWrapping = TextWrapping.Wrap };
    private readonly WorldViewport _track = new()
    {
        Name = "LeaguePond", IsVisible = false, IsHitTestVisible = false, DarkFieldBackdrop = true,
        ShowSelectionDiagnostics = false, ShowResourceGauges = false, RenderSkins = true, ClipToBounds = true,
        HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
    };
    private static readonly IBrush Blue = new SolidColorBrush(Color.FromUInt32(AsyncLeagueRunner.ChallengerColor));
    private static readonly IBrush Amber = new SolidColorBrush(Color.FromUInt32(AsyncLeagueRunner.DefenderColor));
    private readonly TextBlock _leftCount = SideLabel(Blue);
    private readonly TextBlock _rightCount = SideLabel(Amber);
    private readonly TextBlock _gameClock = new() { Name = "LeagueGameClock", FontSize = 12, Foreground = FieldLab.Hint, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly StackPanel _matchIntro = new() { VerticalAlignment = VerticalAlignment.Center, Spacing = 10, Margin = new Thickness(8, 0) };
    private readonly ScrollViewer _introScroll = new();
    private readonly ScrollViewer _results = new();
    private readonly bool _hasSelectedCell;
    private string? _activeMatch;
    internal LeagueEntrant? PickedWinner { get; private set; }

    private readonly BalanceRow _survivors = new("Survivors");
    private readonly BalanceRow _reserves = new("Reserves");
    private readonly TextBlock _verdict = new()
    {
        Name = "LeagueLeader", Foreground = FieldLab.Title, FontSize = 14,
        FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
    };
    private readonly ScrollViewer _live = new() { IsVisible = false };

    private sealed class BalanceRow : StackPanel
    {
        private readonly TextBlock _left = SideLabel(Blue);
        private readonly TextBlock _right = SideLabel(Amber);
        private readonly ProgressBar _bar = new()
        {
            Minimum = 0, Maximum = 1, Height = 5, MinHeight = 0, Foreground = Blue, Background = Amber,
        };

        public BalanceRow(string label)
        {
            Spacing = 4;
            var title = new TextBlock { Text = label, FontSize = 12, Foreground = FieldLab.Hint };
            _right.TextAlignment = TextAlignment.Right;
            Grid.SetColumn(title, 1);
            Grid.SetColumn(_right, 2);
            Children.Add(new Grid { ColumnDefinitions = new("*,Auto,*"), Children = { _left, title, _right } });
            Children.Add(_bar);
        }

        public void ShowTotals(long left, long right)
        {
            _left.Text = left.ToString("N0");
            _right.Text = right.ToString("N0");
            var total = Math.Max(0, left) + Math.Max(0, right);
            _bar.Value = total == 0 ? .5 : (double)Math.Max(0, left) / total;
        }
    }
    private sealed record Choice(string Id, string Label)
    {
        public override string ToString() => Label;
    }

    private static TextBlock SideLabel(IBrush color) => new()
    {
        FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = color, TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private readonly PondLeague _league;
    private readonly CheckBox _watch = new() { Name = "WatchMatch", Content = "Watch live", IsChecked = true };
    private readonly Dictionary<LeagueDivision, List<LeagueEntrant>> _rostersByDivision;
    private int _divisionGeneration;
    private List<LeagueEntrant> _roster = [];
    private CancellationTokenSource? _runCts;

    public LeagueArenaWindow(SimulationSession? session, OrganismKey? selectedPondBot = null)
        : this(session, selectedPondBot, new PondLeague()) { }

    internal LeagueArenaWindow(SimulationSession? session, OrganismKey? selectedPondBot, PondLeague league)
    {
        _session = session;
        _league = league;
        _rostersByDivision = _league.Rosters;
        Width = 960;
        Height = 680;
        MinWidth = 760;
        MinHeight = 540;

        _divisionSelector.ItemsSource = Enum.GetNames<LeagueDivision>();
        _divisionSelector.SelectedIndex = (int)_league.Division;
        _divisionSelector.SelectionChanged += (_, _) => RebuildDivisionRoster();

        _runMatchButton.Background = FieldLab.Mint;
        _runMatchButton.Foreground = FieldLab.Water;
        _runMatchButton.FontWeight = FontWeight.Bold;
        _runMatchButton.Click += async (_, _) =>
        {
            if (_runCts is { } running) running.Cancel();
            else await RunSelectedMatchAsync();
        };

        _runLadderButton.Background = FieldLab.Jade;
        _runLadderButton.Foreground = Brushes.White;
        _runLadderButton.FontWeight = FontWeight.SemiBold;
        _runLadderButton.Click += async (_, _) => await RunLadderRoundAsync();

        _hasSelectedCell = _session is not null && selectedPondBot is not null;
        _addSelectedButton.IsEnabled = _hasSelectedCell;
        if (!_hasSelectedCell) ToolTip.SetTip(_addSelectedButton, "Select a cell in the pond before opening the league.");
        _addSelectedButton.Click += async (_, _) =>
        {
            if (selectedPondBot is { } key) await AddPondBotAsync(key);
        };

        _importCardButton.Click += async (_, _) =>
        {
            try { await ImportGeneCardAsync(); }
            catch (Exception ex) { _statusText.Text = $"Could not read the gene card. {ex.Message}"; }
        };

        var header = FieldLab.Header(this, "League arena",
            "Play a best of five or test neighbours on the ladder. These are copies. Your pond stays intact.");

        var controlsBar = new WrapPanel
        {
            Margin = new Thickness(14, 10, 14, 6),
            ItemSpacing = 8,
            LineSpacing = 8,
            Children =
            {
                new TextBlock { Text = "Division", VerticalAlignment = VerticalAlignment.Center, Foreground = FieldLab.Hint },
                _divisionSelector,
                _addSelectedButton,
                _importCardButton,
                _runLadderButton,
                _watch,
            },
        };
        Grid.SetRow(controlsBar, 1);

        var matchupBar = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,*,Auto"),
            ColumnSpacing = 10,
            Margin = new Thickness(14, 0, 14, 8),
        };
        _challengerSelector.Foreground = Blue;
        _defenderSelector.Foreground = Amber;
        matchupBar.Children.Add(_challengerSelector);
        var vsText = new TextBlock { Text = "VS", FontWeight = FontWeight.Bold, Foreground = new SolidColorBrush(Color.Parse("#F59E0B")), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(vsText, 1);
        matchupBar.Children.Add(vsText);
        Grid.SetColumn(_defenderSelector, 2);
        matchupBar.Children.Add(_defenderSelector);
        Grid.SetColumn(_runMatchButton, 3);
        matchupBar.Children.Add(_runMatchButton);
        Grid.SetRow(matchupBar, 2);

        var standingsCard = Card("STANDINGS", "#92EAB5", _standingsPanel);
        var logCard = BuildMatchCard();
        Grid.SetColumn(logCard, 1);

        var split = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("0.92*,1.08*"),
            ColumnSpacing = 12,
            Margin = new Thickness(14, 4, 14, 10),
            Children = { standingsCard, logCard },
        };
        Grid.SetRow(split, 3);

        var footer = new Border
        {
            Background = FieldLab.Paper,
            BorderBrush = FieldLab.Edge,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(14, 8),
            Child = _statusText,
        };
        Grid.SetRow(footer, 4);

        Content = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto"),
            Children = { header, controlsBar, matchupBar, split, footer },
        };

        Closed += (_, _) => { _divisionGeneration++; _runCts?.Cancel(); };
        RebuildDivisionRoster();
    }

    private LeagueDivision CurrentDivision =>
        (LeagueDivision)Math.Clamp(_divisionSelector.SelectedIndex, 0, 3);

    private static Border Card(string title, string accent, Control body)
    {
        var scroll = new ScrollViewer { Content = body };
        Grid.SetRow(scroll, 1);
        return new Border
        {
            Background = FieldLab.Water,
            BorderBrush = FieldLab.Edge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12),
            Child = new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,*"),
                RowSpacing = 8,
                Children =
                {
                    new TextBlock { Text = title, FontSize = 11, FontWeight = FontWeight.Bold, LetterSpacing = 1.0, Foreground = new SolidColorBrush(Color.Parse(accent)) },
                    scroll,
                },
            },
        };
    }

    private Border BuildMatchCard()
    {
        _matchIntro.Children.Add(new TextBlock { Text = "How to win", FontFamily = DesktopFonts.Document, FontSize = 21, Foreground = FieldLab.Title });
        _matchIntro.Children.Add(_rules);
        _matchIntro.Children.Add(new TextBlock
        {
            Text = $"Each side starts with {AsyncLeagueRunner.StartingCells} cells. Grow the larger family in {GameLength} cycles or drive your rival extinct. In a tie, the family with more energy and body mass wins.",
            TextWrapping = TextWrapping.Wrap, Foreground = FieldLab.Title, FontSize = 14,
        });
        _matchIntro.Children.Add(new TextBlock
        {
            Text = "Try a different strategy by selecting one of your own cells in the pond, then adding it here.",
            Foreground = FieldLab.Hint, TextWrapping = TextWrapping.Wrap, FontSize = 13,
        });
        _rightCount.TextAlignment = TextAlignment.Right;
        Grid.SetColumn(_gameClock, 1);
        Grid.SetColumn(_rightCount, 2);
        var header = new Grid
        {
            ColumnDefinitions = new("*,Auto,*"), ColumnSpacing = 6,
            Children = { _leftCount, _gameClock, _rightCount },
        };
        var body = new Grid { RowDefinitions = new("Auto,1.2*,*"), RowSpacing = 8, Children = { header } };
        _live.Content = new StackPanel
        {
            Spacing = 10, Margin = new Thickness(4, 4),
            Children =
            {
                _verdict, _survivors, _reserves,
                new TextBlock
                {
                    Text = "If both sides have the same number of cells, energy and body mass break the tie.",
                    TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = FieldLab.Hint,
                },
            },
        };
        Grid.SetRow(_live, 2);
        body.Children.Add(_live);
        _results.Content = _matchLogPanel;
        Grid.SetRow(_track, 1);
        Grid.SetRow(_results, 2);
        body.Children.Add(_track);
        body.Children.Add(_results);
        _introScroll.Content = _matchIntro;
        Grid.SetRowSpan(_introScroll, 3);
        body.Children.Add(_introScroll);
        return new Border
        {
            Background = FieldLab.Water, BorderBrush = FieldLab.Edge, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(12), Child = body,
        };
    }

    private void RebuildDivisionRoster()
    {
        _runCts?.Cancel();
        _divisionGeneration++;
        var division = CurrentDivision;
        _league.Division = division;
        if (!_rostersByDivision.TryGetValue(division, out var cached))
        {
            cached = [];
            foreach (var specimen in HallOfFameCatalog.Specimens.Where(s => !s.IsVegetable))
            {
                var dna = HallOfFameCatalog.ResolveDna(specimen);
                var entrant = new LeagueEntrant(specimen.Id, specimen.Name, dna, specimen.AccentArgb, 1200.0);
                if (AsyncLeagueRunner.ValidateEntrant(division, entrant) is null)
                {
                    cached.Add(entrant);
                }
            }
            _rostersByDivision[division] = cached;
        }
        _roster = cached;
        _live.IsVisible = _track.IsVisible = false;
        _results.IsVisible = true;
        _leftCount.Text = _rightCount.Text = _gameClock.Text = "";
        _matchLogPanel.Children.Clear();
        _introScroll.IsVisible = true;
        _rules.Text = division switch
        {
            LeagueDivision.F2 => "F2   ·   No ties or viruses. Win on movement, feeding and timing.",
            LeagueDivision.Shortbot => "Shortbot   ·   Fit your entire survival strategy into 60 base pairs.",
            LeagueDivision.Multibot => "Multibot   ·   Every entrant must use ties to connect cells.",
            _ => "F1   ·   All strains welcome. Every trick in the bestiary is fair game.",
        };
        RefreshRosterUi(reset: true);
        _statusText.Text = $"{division}   ·   {_roster.Count} entrants   ·   Your standings stay with this pond.";
    }

    private void RefreshRosterUi(bool reset = false, string? challenger = null)
    {
        var leftId = challenger ?? (reset ? null : (_challengerSelector.SelectedItem as Choice)?.Id);
        var rightId = reset ? null : (_defenderSelector.SelectedItem as Choice)?.Id;
        var choices = _roster.Select(e => new Choice(e.Id, $"{e.Name}  ·  {e.Elo:0}")).ToArray();
        _challengerSelector.ItemsSource = choices;
        _defenderSelector.ItemsSource = choices;
        var left = choices.FirstOrDefault(e => e.Id == leftId) ?? choices.FirstOrDefault();
        _challengerSelector.SelectedItem = left;
        _defenderSelector.SelectedItem = choices.FirstOrDefault(e => e.Id == rightId && e != left)
            ?? choices.FirstOrDefault(e => e != left);

        _standingsPanel.Children.Clear();
        for (var i = 0; i < _roster.Count; i++)
        {
            var e = _roster[i];
            _standingsPanel.Children.Add(new Border
            {
                Background = i == 0 && e.Wins > 0 ? FieldLab.Jade : FieldLab.Paper,
                BorderBrush = i == 0 && e.Wins > 0 ? FieldLab.Mint : FieldLab.Edge,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 7),
                Child = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("34,*,Auto"),
                    Children =
                    {
                        new TextBlock { Text = $"#{i + 1}", FontWeight = FontWeight.Bold, Foreground = i == 0 && e.Wins > 0 ? Amber : FieldLab.Hint },
                        CreateStandingsName(e),
                        CreateStandingsScore(e),
                    },
                },
            });
        }
    }

    private static TextBlock CreateStandingsName(LeagueEntrant e)
    {
        var tb = new TextBlock { Text = e.Name, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = FieldLab.Title, Margin = new Thickness(0,0,5,0) };
        Grid.SetColumn(tb, 1);
        return tb;
    }

    private static TextBlock CreateStandingsScore(LeagueEntrant e)
    {
        var tb = new TextBlock
        {
            Text = $"{e.Elo:0}   ·   {e.Wins}W {e.Losses}L {e.Draws}D",
            FontSize = 12,
            Foreground = FieldLab.Mint,
        };
        Grid.SetColumn(tb, 2);
        return tb;
    }

    private async Task AddPondBotAsync(OrganismKey key)
    {
        if (_session is null) return;
        try
        {
            var dna = await _session.ExportDnaAsync(key.Slot, key.Generation);
            var snap = _session.LatestSnapshot;
            var bot = snap.Organisms.FirstOrDefault(o => o.Slot == key.Slot && o.Generation == key.Generation);
            var name = bot is not null && bot.Species < snap.Species.Count
                ? $"{snap.Species[(int)bot.Species].Name} [{key.Slot}:{key.Generation}]"
                : $"Pond Bot [{key.Slot}:{key.Generation}]";
            var signature = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(dna)))[..12];
            var entrant = new LeagueEntrant($"pond-{key.Slot}-{key.Generation}-{signature}", name, dna, bot?.Phenotype.Color ?? 0xff38bdf8u, 1200.0)
            {
                IsVegetable = bot?.Vegetable == true,
            };
            if (AsyncLeagueRunner.ValidateEntrant(CurrentDivision, entrant) is { } err)
            {
                _statusText.Text = err;
                return;
            }
            if (_roster.All(e => e.Id != entrant.Id)) _roster.Add(entrant);
            RefreshRosterUi(challenger: entrant.Id);
            _statusText.Text = $"Added '{name}' to {CurrentDivision} league roster.";
        }
        catch (Exception ex)
        {
            _statusText.Text = $"Could not add pond bot: {ex.Message}";
        }
    }

    private async Task ImportGeneCardAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import PNG Gene Card",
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
            _statusText.Text = "Selected PNG does not contain embedded Darwinbots Gene Card DNA.";
            return;
        }
        var entrant = new LeagueEntrant($"card-{Guid.NewGuid():N}", $"{payload.SpeciesName} (Card)", payload.Dna, payload.ColorArgb, 1200.0)
        {
            IsVegetable = payload.IsVegetable,
        };
        if (AsyncLeagueRunner.ValidateEntrant(CurrentDivision, entrant) is { } err)
        {
            _statusText.Text = err;
            return;
        }
        _roster.Add(entrant);
        RefreshRosterUi(challenger: entrant.Id);
        _statusText.Text = $"Imported PNG Gene Card '{payload.SpeciesName}' into {CurrentDivision} roster!";
    }

    private async Task RunSelectedMatchAsync()
    {
        if (_roster.Count < 2) { _statusText.Text = "Need at least 2 eligible entrants."; return; }
        var leftIdx = _challengerSelector.SelectedIndex;
        var rightIdx = _defenderSelector.SelectedIndex;
        if (leftIdx < 0 || rightIdx < 0 || leftIdx == rightIdx)
        {
            _statusText.Text = "Select two distinct entrants to battle.";
            return;
        }
        await RunScheduleAsync([(_roster[leftIdx].Id, _roster[rightIdx].Id)]);
    }

    private async Task RunLadderRoundAsync()
    {
        if (_roster.Count < 2) { _statusText.Text = "Add two eligible entrants first."; return; }
        // Pair neighbours at the start. Results can reorder the display between matches.
        var pairings = Enumerable.Range(1, _roster.Count - 1).Reverse()
            .Select(i => (_roster[i].Id, _roster[i - 1].Id)).ToArray();
        await RunScheduleAsync(pairings);
    }

    private const int GameLength = 240;

    private void ShowLeaders(LeagueFrame frame, string left, string right)
    {
        _results.IsVisible = false;
        _live.IsVisible = true;
        _survivors.ShowTotals(frame.LeftPopulation, frame.RightPopulation);
        _reserves.ShowTotals(frame.LeftReserves, frame.RightReserves);
        var gap = frame.LeftPopulation - frame.RightPopulation;
        _verdict.Text = gap != 0
            ? $"{(gap > 0 ? left : right)} leads by {Math.Abs(gap)} {(Math.Abs(gap) == 1 ? "cell" : "cells")}"
            : frame.LeftReserves == frame.RightReserves ? "Even on cells and reserves"
            : $"Even on cells   ·   {(frame.LeftReserves > frame.RightReserves ? left : right)} has more reserves";
    }

    private void SetRunning(bool running)
    {
        _results.IsEnabled = !running;
        if (!running)
        {
            _live.IsVisible = false;
            _results.IsVisible = true;
        }
        _runMatchButton.Content = running ? "Stop match" : "Play best of five";
        _runLadderButton.IsEnabled = _divisionSelector.IsEnabled = !running;
        _challengerSelector.IsEnabled = _defenderSelector.IsEnabled = !running;
        _addSelectedButton.IsEnabled = !running && _hasSelectedCell;
        _importCardButton.IsEnabled = _watch.IsEnabled = !running;
    }

    private async Task RunScheduleAsync(IReadOnlyList<(string Left, string Right)> pairs)
    {
        if (_runCts is not null) return;
        using var cts = new CancellationTokenSource();
        _runCts = cts;
        var generation = _divisionGeneration;
        var watch = _watch.IsChecked == true;
        SetRunning(true);
        try
        {
            foreach (var pair in pairs)
            {
                cts.Token.ThrowIfCancellationRequested();
                var left = _roster.Single(e => e.Id == pair.Left);
                var right = _roster.Single(e => e.Id == pair.Right);
                var division = CurrentDivision;
                var frames = new Progress<LeagueFrame>(frame =>
                {
                    if (cts.IsCancellationRequested || _activeMatch != pair.Left || generation != _divisionGeneration) return;
                    _introScroll.IsVisible = false;
                    _track.IsVisible = true;
                    _track.SetSnapshot(frame.Snapshot);
                    ShowLeaders(frame, left.Name, right.Name);
                    _leftCount.Text = $"{frame.LeftPopulation}  {left.Name}";
                    _rightCount.Text = $"{frame.RightPopulation}  {right.Name}";
                    _gameClock.Text = $"Game {frame.GameNumber}  ·  {frame.Snapshot.Tick}/{GameLength}";
                });
                var progress = new Progress<string>(message =>
                {
                    if (!cts.IsCancellationRequested && _activeMatch == pair.Left && generation == _divisionGeneration)
                        _statusText.Text = message;
                });
                _activeMatch = pair.Left;
                var summary = await AsyncLeagueRunner.RunBestOfFiveAsync(
                    division, left, right, bestOf: 5, maxCyclesPerGame: GameLength, stepBatch: watch ? 4 : 12,
                    baseSeed: 77_001UL + 10_000UL * (ulong)_league.Completed,
                    progress: progress, cancellationToken: cts.Token, frames: frames,
                    frameInterval: watch ? TimeSpan.FromMilliseconds(50) : TimeSpan.Zero);
                cts.Token.ThrowIfCancellationRequested();
                if (generation != _divisionGeneration) return;
                _activeMatch = null;
                _league.Completed++;
                _roster = AsyncLeagueRunner.RunKingOfTheHillUpdate(_roster, summary).ToList();
                _rostersByDivision[division] = _roster;
                RefreshRosterUi();
                ShowResults(summary);
            }
        }
        catch (OperationCanceledException)
        {
            if (generation == _divisionGeneration)
            {
                _statusText.Text = "Stopped. Only completed matches count towards the standings.";
                _gameClock.Text = "Stopped";
            }
        }
        catch (Exception ex)
        {
            if (generation == _divisionGeneration) _statusText.Text = $"The match could not finish. {ex.Message}";
        }
        finally
        {
            _activeMatch = null;
            _runCts = null;
            SetRunning(false);
        }
    }

    private void ShowResults(LeagueMatchSummary summary)
    {
        var result = summary.WinnerId is null
            ? $"Draw   ·   {summary.LeftWins} – {summary.RightWins}"
            : $"{(summary.WinnerId == summary.LeftId ? summary.LeftName : summary.RightName)} wins   " +
                $"{Math.Max(summary.LeftWins, summary.RightWins)} – {Math.Min(summary.LeftWins, summary.RightWins)}";
        if (summary.Draws > 0) result += $"   ·   {summary.Draws} tied";
        _statusText.Text = result;
        _gameClock.Text = $"Final   ·   {summary.Games.Count} games";
        var body = new StackPanel { Spacing = 4 };
        body.Children.Add(new TextBlock
        {
            Name = "LeagueResult", Text = result, Foreground = FieldLab.Title, FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });
        body.Children.Add(new TextBlock
        {
            Text = $"{summary.LeftName} {summary.LeftEloDelta:+0.#;-0.#;0}   /   {summary.RightName} {summary.RightEloDelta:+0.#;-0.#;0} Elo",
            Foreground = FieldLab.Hint, FontSize = 12, TextWrapping = TextWrapping.Wrap,
        });
        var games = new WrapPanel { ItemSpacing = 6, LineSpacing = 4 };
        foreach (var game in summary.Games)
        {
            var score = new Border
            {
                Background = FieldLab.Water, CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 4),
                Child = new TextBlock
                {
                    Text = $"{game.LeftPopulation} – {game.RightPopulation}",
                    FontWeight = FontWeight.SemiBold, FontSize = 13,
                    Foreground = game.WinnerId is null ? FieldLab.Hint : game.WinnerId == summary.LeftId ? Blue : Amber,
                },
            };
            var tieBreak = game.LeftPopulation == game.RightPopulation
                ? $"   ·   Reserves {game.LeftReserves:N0} – {game.RightReserves:N0}" : "";
            ToolTip.SetTip(score, $"Game {game.GameNumber}   ·   {game.Cycles} cycles   ·   Surviving cells{tieBreak}");
            games.Children.Add(score);
        }
        body.Children.Add(new TextBlock { Text = "Survivors by game", FontSize = 11, Foreground = FieldLab.Hint });
        body.Children.Add(games);
        if (_session is not null && summary.WinnerId is { } id && _roster.Find(e => e.Id == id) is { } winner)
        {
            var release = new Button
            {
                Name = "ReleaseLeagueWinner", Content = "Release winner into pond",
                Background = FieldLab.Mint, Foreground = FieldLab.Water, FontWeight = FontWeight.SemiBold,
                Margin = new Thickness(0, 4, 0, 0),
            };
            ToolTip.SetTip(release, $"Release one {winner.Name} with the DNA it entered with.");
            release.Click += (_, _) =>
            {
                if (_runCts is not null) return;
                PickedWinner = winner;
                Close();
            };
            body.Children.Add(release);
        }
        _matchLogPanel.Children.Insert(0, new Border
        {
            Background = FieldLab.Paper, BorderBrush = FieldLab.Edge, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 7), Child = body,
        });
        _results.ScrollToHome();
    }
}
