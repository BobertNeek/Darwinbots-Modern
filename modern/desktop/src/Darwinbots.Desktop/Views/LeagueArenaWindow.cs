using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Views;

/// <summary>
/// Phase 8.2: Automated F1 / F2 / Shortbot / Multibot League & King-of-the-Hill ELO Arena.
/// Pits player strains (or imported PNG Gene Cards) against Hall of Fame bots in deterministic
/// best-of-5 matches on the headless Rust engine and computes ELO ratings automatically.
/// </summary>
public sealed class LeagueArenaWindow : Window
{
    private readonly SimulationSession? _session;
    private readonly ComboBox _divisionSelector = new() { Name = "LeagueDivisionSelector", Width = 160 };
    private readonly ComboBox _challengerSelector = new() { Name = "LeagueChallengerSelector", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _defenderSelector = new() { Name = "LeagueDefenderSelector", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button _runMatchButton = new() { Name = "RunLeagueMatchButton", Content = "Run Best-of-5 Match" };
    private readonly Button _runLadderButton = new() { Name = "RunFullLadderButton", Content = "Run King-of-the-Hill Round" };
    private readonly Button _addSelectedButton = new() { Name = "AddPondBotToLeagueButton", Content = "+ Add Selected Pond Bot" };
    private readonly Button _importCardButton = new() { Name = "ImportGeneCardToLeagueButton", Content = "+ Import PNG Gene Card" };

    private readonly StackPanel _standingsPanel = new() { Name = "LeagueStandingsPanel", Spacing = 5 };
    private readonly StackPanel _matchLogPanel = new() { Name = "LeagueMatchLogPanel", Spacing = 5 };
    private readonly TextBlock _statusText = new() { Name = "LeagueArenaStatus", FontSize = 12, Foreground = new SolidColorBrush(Color.Parse("#8B949E")) };

    private readonly Dictionary<LeagueDivision, List<LeagueEntrant>> _rostersByDivision = [];
    private int _divisionGeneration;
    private List<LeagueEntrant> _roster = [];
    private CancellationTokenSource? _runCts;

    public LeagueArenaWindow(SimulationSession? session, OrganismKey? selectedPondBot = null)
    {
        _session = session;
        Title = "Darwinbots League Arena · F1 / F2 / Shortbot / Multibot ELO Ladder";
        Width = 960;
        Height = 680;
        MinWidth = 760;
        MinHeight = 540;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.Parse("#0B0F14"));
        Foreground = new SolidColorBrush(Color.Parse("#E6EDF3"));

        _divisionSelector.ItemsSource = Enum.GetNames<LeagueDivision>();
        _divisionSelector.SelectedIndex = 0;
        _divisionSelector.SelectionChanged += (_, _) => RebuildDivisionRoster();

        _runMatchButton.Background = new SolidColorBrush(Color.Parse("#238636"));
        _runMatchButton.Foreground = Brushes.White;
        _runMatchButton.FontWeight = FontWeight.Bold;
        _runMatchButton.Click += async (_, _) => await RunSelectedMatchAsync();

        _runLadderButton.Background = new SolidColorBrush(Color.Parse("#1F6FEB"));
        _runLadderButton.Foreground = Brushes.White;
        _runLadderButton.FontWeight = FontWeight.SemiBold;
        _runLadderButton.Click += async (_, _) => await RunLadderRoundAsync();

        _addSelectedButton.IsEnabled = _session is not null && selectedPondBot is not null;
        _addSelectedButton.Click += async (_, _) =>
        {
            if (selectedPondBot is { } key) await AddPondBotAsync(key);
        };

        _importCardButton.Click += async (_, _) => await ImportGeneCardAsync();

        var header = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#161B22")),
            BorderBrush = new SolidColorBrush(Color.Parse("#30363D")),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(16, 12),
            Child = new StackPanel
            {
                Spacing = 3,
                Children =
                {
                    new TextBlock
                    {
                        Text = "ASYNC AUTO-BATTLER LEAGUES · ELO LADDER",
                        FontSize = 18,
                        FontWeight = FontWeight.Bold,
                        LetterSpacing = 1.2,
                        Foreground = new SolidColorBrush(Color.Parse("#F59E0B")),
                    },
                    new TextBlock
                    {
                        Text = "Deterministic Best-of-5 Rust matches across F1, F2, Shortbot (≤60 bp), and Multibot divisions with automatic ELO updates.",
                        FontSize = 12,
                        Foreground = new SolidColorBrush(Color.Parse("#8B949E")),
                    },
                },
            },
        };

        var controlsBar = new WrapPanel
        {
            Margin = new Thickness(14, 10, 14, 6),
            ItemSpacing = 8,
            LineSpacing = 8,
            Children =
            {
                new TextBlock { Text = "Division:", VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.Parse("#9FB3C8")) },
                _divisionSelector,
                _addSelectedButton,
                _importCardButton,
                _runLadderButton,
            },
        };
        Grid.SetRow(controlsBar, 1);

        var matchupBar = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,*,Auto"),
            ColumnSpacing = 10,
            Margin = new Thickness(14, 0, 14, 8),
        };
        matchupBar.Children.Add(_challengerSelector);
        var vsText = new TextBlock { Text = "VS", FontWeight = FontWeight.Bold, Foreground = new SolidColorBrush(Color.Parse("#F59E0B")), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(vsText, 1);
        matchupBar.Children.Add(vsText);
        Grid.SetColumn(_defenderSelector, 2);
        matchupBar.Children.Add(_defenderSelector);
        Grid.SetColumn(_runMatchButton, 3);
        matchupBar.Children.Add(_runMatchButton);
        Grid.SetRow(matchupBar, 2);

        var standingsCard = Card("KING-OF-THE-HILL ELO STANDINGS", "#39D0D8", _standingsPanel);
        var logCard = Card("MATCH RESULTS & GAME RECEIPTS", "#7EE787", _matchLogPanel);
        Grid.SetColumn(logCard, 1);

        var split = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            ColumnSpacing = 12,
            Margin = new Thickness(14, 4, 14, 10),
            Children = { standingsCard, logCard },
        };
        Grid.SetRow(split, 3);

        var footer = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#161B22")),
            BorderBrush = new SolidColorBrush(Color.Parse("#30363D")),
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

        Closed += (_, _) => { _runCts?.Cancel(); _runCts?.Dispose(); };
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
                    new TextBlock { Text = title, FontSize = 11, FontWeight = FontWeight.Bold, LetterSpacing = 1.0, Foreground = new SolidColorBrush(Color.Parse(accent)) },
                    scroll,
                },
            },
        };
    }

    private void RebuildDivisionRoster()
    {
        _runCts?.Cancel();
        _divisionGeneration++;
        var division = CurrentDivision;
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
        RefreshRosterUi();
        _statusText.Text = $"Loaded {_roster.Count} eligible Hall of Fame entrants for {division} division.";
    }

    private void RefreshRosterUi()
    {
        var names = _roster.Select(e => $"{e.Name} (ELO {e.Elo:0.0})").ToArray();
        var prevLeft = _challengerSelector.SelectedIndex;
        var prevRight = _defenderSelector.SelectedIndex;
        _challengerSelector.ItemsSource = names;
        _defenderSelector.ItemsSource = names;
        if (_roster.Count > 0)
        {
            _challengerSelector.SelectedIndex = Math.Clamp(prevLeft >= 0 ? prevLeft : 0, 0, _roster.Count - 1);
            _defenderSelector.SelectedIndex = Math.Clamp(prevRight >= 0 ? prevRight : Math.Min(1, _roster.Count - 1), 0, _roster.Count - 1);
        }

        _standingsPanel.Children.Clear();
        for (var i = 0; i < _roster.Count; i++)
        {
            var e = _roster[i];
            _standingsPanel.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.Parse(i == 0 ? "#1C2B1E" : "#161B22")),
                BorderBrush = new SolidColorBrush(Color.Parse(i == 0 ? "#3FB950" : "#30363D")),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 7),
                Child = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("34,*,Auto"),
                    Children =
                    {
                        new TextBlock { Text = $"#{i + 1}", FontWeight = FontWeight.Bold, Foreground = new SolidColorBrush(Color.Parse(i == 0 ? "#F2CC60" : "#8B949E")) },
                        CreateStandingsName(e),
                        CreateStandingsScore(e),
                    },
                },
            });
        }
    }

    private static TextBlock CreateStandingsName(LeagueEntrant e)
    {
        var tb = new TextBlock { Text = e.Name, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White };
        Grid.SetColumn(tb, 1);
        return tb;
    }

    private static TextBlock CreateStandingsScore(LeagueEntrant e)
    {
        var tb = new TextBlock
        {
            Text = $"ELO {e.Elo:0.0}  ({e.Wins}W-{e.Losses}L-{e.Draws}D)",
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.Parse("#39D0D8")),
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
            var entrant = new LeagueEntrant($"pond-{key.Slot}-{key.Generation}", name, dna, bot?.Phenotype.Color ?? 0xff38bdf8u, 1200.0);
            if (AsyncLeagueRunner.ValidateEntrant(CurrentDivision, entrant) is { } err)
            {
                _statusText.Text = err;
                return;
            }
            _roster.Insert(0, entrant);
            RefreshRosterUi();
            _challengerSelector.SelectedIndex = 0;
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
        var entrant = new LeagueEntrant($"card-{Guid.NewGuid():N}", $"{payload.SpeciesName} (Card)", payload.Dna, payload.ColorArgb, 1200.0);
        if (AsyncLeagueRunner.ValidateEntrant(CurrentDivision, entrant) is { } err)
        {
            _statusText.Text = err;
            return;
        }
        _roster.Insert(0, entrant);
        RefreshRosterUi();
        _challengerSelector.SelectedIndex = 0;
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
        await ExecuteMatchAsync(_roster[leftIdx], _roster[rightIdx]);
    }

    private async Task RunLadderRoundAsync()
    {
        if (_roster.Count < 2) { _statusText.Text = "Need at least 2 eligible entrants."; return; }
        var gen = _divisionGeneration;
        for (var i = _roster.Count - 1; i > 0; i--)
        {
            if (gen != _divisionGeneration) break;
            await ExecuteMatchAsync(_roster[i], _roster[i - 1]);
            if (gen != _divisionGeneration || _runCts?.IsCancellationRequested == true) break;
        }
    }

    private async Task ExecuteMatchAsync(LeagueEntrant left, LeagueEntrant right)
    {
        _runCts?.Cancel();
        var cts = new CancellationTokenSource();
        _runCts = cts;
        var matchDivision = CurrentDivision;
        var gen = _divisionGeneration;
        _runMatchButton.IsEnabled = _runLadderButton.IsEnabled = false;
        try
        {
            var progress = new Progress<string>(msg =>
            {
                if (!cts.IsCancellationRequested && gen == _divisionGeneration)
                    _statusText.Text = msg;
            });
            var summary = await AsyncLeagueRunner.RunBestOfFiveAsync(
                matchDivision, left, right,
                bestOf: 5, maxCyclesPerGame: 600, stepBatch: 100,
                progress: progress, cancellationToken: cts.Token);

            if (cts.IsCancellationRequested || gen != _divisionGeneration)
                return;

            var updated = AsyncLeagueRunner.RunKingOfTheHillUpdate(_rostersByDivision[matchDivision], summary).ToList();
            _rostersByDivision[matchDivision] = updated;
            _roster = updated;
            RefreshRosterUi();

            var winnerLabel = summary.WinnerId == summary.LeftId ? summary.LeftName
                : summary.WinnerId == summary.RightId ? summary.RightName
                : "DRAW";
            _matchLogPanel.Children.Insert(0, new Border
            {
                Background = new SolidColorBrush(Color.Parse("#161B22")),
                BorderBrush = new SolidColorBrush(Color.Parse("#30363D")),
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
                            Text = $"[{summary.Division}] {summary.LeftName} ({summary.LeftWins}) vs {summary.RightName} ({summary.RightWins}) → Winner: {winnerLabel}",
                            FontWeight = FontWeight.SemiBold,
                            FontSize = 12,
                            Foreground = Brushes.White,
                            TextWrapping = TextWrapping.Wrap,
                        },
                        new TextBlock
                        {
                            Text = $"ELO Δ: {summary.LeftName} {summary.LeftEloDelta:+0.0;-0.0;0.0} · {summary.RightName} {summary.RightEloDelta:+0.0;-0.0;0.0} · {summary.Games.Count} games",
                            FontSize = 11,
                            Foreground = new SolidColorBrush(Color.Parse("#8B949E")),
                        },
                    },
                },
            });
            _statusText.Text = $"Match complete: {winnerLabel} wins {summary.LeftWins}-{summary.RightWins}!";
        }
        catch (OperationCanceledException)
        {
            _statusText.Text = "Match cancelled.";
        }
        catch (Exception ex)
        {
            _statusText.Text = $"League match failed: {ex.Message}";
        }
        finally
        {
            _runMatchButton.IsEnabled = _runLadderButton.IsEnabled = true;
        }
    }
}
