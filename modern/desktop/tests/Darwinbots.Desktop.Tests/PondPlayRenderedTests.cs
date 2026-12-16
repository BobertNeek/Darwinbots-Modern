using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class PondPlayRenderedTests
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    private static PondHomeWindow OpenHome(Action<Window> present, AuditStorageService? storage = null)
    {
        var window = Assert.IsType<PondHomeWindow>(typeof(App)
            .GetMethod("CreatePlayerWindow", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [Array.Empty<string>(), storage ?? new AuditStorageService(), present]));
        window.WindowState = WindowState.Normal;
        window.Width = 1280;
        window.Height = 740;
        window.Show();
        return window;
    }

    private static void Click(Window window, Control control) => RenderedSliderInput.Click(window, control);

    internal static void Capture(Window window, string file)
    {
        // Layout and hit-testing must run identically with and without screenshot output.
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        using var frame = Assert.IsAssignableFrom<Bitmap>(window.CaptureRenderedFrame());
        if (Environment.GetEnvironmentVariable("DARWINBOTS_SHOWCASE_DIR") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        frame.Save(Path.Combine(dir, file + ".png"), new PngBitmapEncoderOptions());
    }

    private static async Task Until(Func<bool> done, Func<string?>? details = null, int seconds = 45)
    {
        var limit = DateTime.UtcNow.AddSeconds(seconds);
        while (!done())
        {
            if (DateTime.UtcNow > limit) Assert.Fail(details?.Invoke() ?? "Pond did not finish transition");
            await Task.Delay(25);
        }
    }

    private static SimulationSession Session(MainWindow window) =>
        Assert.IsType<SimulationSession>(typeof(MainWindow).GetField("_session", Private)!.GetValue(window));

    private static void ClickPond(MainWindow window, Point pos)
    {
        var point = window.Viewport.TranslatePoint(pos, window)!.Value;
        Assert.Same(window.Viewport, window.InputHitTest(point));
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static Point Screen(WorldViewport viewport, EngineSnapshot snapshot, float[] pos)
    {
        var x = viewport.Bounds.Width / snapshot.WorldSize[0];
        var y = viewport.Bounds.Height / snapshot.WorldSize[1];
        if (viewport.FixedRatio) x = y = Math.Min(x, y);
        return new Point(viewport.Pan.X + pos[0] * x * viewport.Zoom, viewport.Pan.Y + pos[1] * y * viewport.Zoom);
    }

    private static void Close(Window? window)
    {
        if (window is not { IsVisible: true }) return;
        foreach (var child in window.OwnedWindows.ToArray()) Close(child);
        if (window is MainWindow)
            typeof(MainWindow).GetField("_skipLastExitCheckpoint", Private)!.SetValue(window, true);
        window.Close();
    }

    [Theory]
    [InlineData(0, "nursery")]
    [InlineData(1, "cannibal")]
    [InlineData(2, "leviathan")]
    [InlineData(3, "pandemic")]
    [InlineData(4, "symbiosis")]
    public Task MissionCanBePlayedFromHomeAndReturnedToTheList(int index, string id) =>
        DesktopTestApplication.Session.Dispatch(async () =>
        {
            Window? active = null;
            var home = OpenHome(w =>
            {
                active = w;
                w.WindowState = WindowState.Normal;
                w.Width = index == 4 ? 760 : 1280;
                w.Height = index == 4 ? 520 : 740;
            });
            try
            {
                Click(home, home.MissionsButton);
                var lobby = Assert.Single(home.OwnedWindows.OfType<CampaignLobbyWindow>());
                Assert.Equal("Back", lobby.BackToPond.Content);
                for (var i = 0; i < index; i++) RenderedSliderInput.Press(lobby, Key.Down, PhysicalKey.ArrowDown);
                Assert.True(lobby.StartMission.IsEnabled);
                Capture(lobby, $"09-{id}-brief");
                Click(lobby, lobby.StartMission);
                var pond = Assert.IsType<MainWindow>(active);
                await Until(() => pond.OwnedWindows.OfType<BotWorkshopWindow>().Any(), () => $"Missing {id} draft · {active}");
                var draft = Assert.Single(pond.OwnedWindows.OfType<BotWorkshopWindow>());
                Assert.Equal(lobby.MissionTitle.Text, draft.WorkshopTitle.Text);
                var starterDna = draft.DnaPreview.Text;
                var choice = id is "nursery" or "leviathan" ? draft.LeftTactic : draft.RightTactic;
                Click(draft, choice);
                Assert.Contains("chosen", choice.Classes);
                Assert.NotEqual(starterDna, draft.DnaPreview.Text);
                var winningDna = draft.DnaPreview.Text;
                var winnerName = draft.FounderName.Text;
                Capture(draft, $"10-{id}-draft");
                Click(draft, draft.ReleaseButton);
                await Until(() => !draft.IsVisible || draft.ErrorText.Text?.Length > 0, () => draft.ErrorText.Text);
                Assert.False(draft.IsVisible, draft.ErrorText.Text);
                var session = Session(pond);
                CampaignProgress Progress() => Assert.IsType<CampaignProgress>(session.LatestSnapshot.CampaignProgress);
                string Details() => $"{id} · {Progress().Status} · {Progress().Reason} · {Progress().CompletedTicks} · {pond.CampaignProgressObjective.Text}";
                await Until(() => pond.CampaignProgressOverlay.IsVisible && pond.Hud.PlayLabel.Text == "Pause", Details);
                Assert.Equal(id, Progress().Scenario);
                Assert.False(pond.Hud.Shelf.IsEffectivelyVisible);
                Assert.False(pond.Hud.BioLabGpuTurboPondButton.IsEffectivelyVisible);
                Capture(pond, $"11-{id}-run");
                var timed = Environment.GetEnvironmentVariable("DARWINBOTS_TIMED_POND") == "1";
                if (!timed)
                {
                    for (var i = 0; i < 3; i++) Click(pond, pond.Hud.BioLabSpeedButton);
                    Assert.Equal("Max", pond.Hud.BioLabSpeedButton.Content);
                }
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var actions = 1;
                for (var stage = 0; stage < 7; stage++)
                {
                    await Until(() => !pond.Hud.PlayPause.IsEnabled && (Progress().IsFinished || Progress().IsBetweenTrials),
                        Details, timed ? 260 : 90);
                    Capture(pond, $"12-{id}-stage{stage}");
                    if (Progress().IsFinished) break;
                    var previous = Progress();
                    if (previous.NextAction == "enter_armored_channel")
                    {
                        Click(pond, pond.CampaignReviseButton);
                        await Until(() => pond.OwnedWindows.OfType<BotWorkshopWindow>().Any());
                        var refit = Assert.Single(pond.OwnedWindows.OfType<BotWorkshopWindow>());
                        Click(refit, refit.LeftTactic);
                        Assert.Contains("chosen", refit.LeftTactic.Classes);
                        Assert.Contains(".up store", refit.DnaPreview.Text);
                        Click(refit, refit.ReleaseButton);
                        await Until(() => !refit.IsVisible, () => refit.ErrorText.Text);
                    }
                    else Click(pond, pond.CampaignContinueButton);
                    actions++;
                    await Until(() => Progress() != previous, Details);
                }
                Assert.True(Progress().Status == "won", Details());
                if (id == "pandemic")
                {
                    Assert.Equal(100, Progress().RequiredSlime);
                    Assert.True(Progress().MaxSlime >= Progress().RequiredSlime);
                    Assert.True(Progress().ProtectedCells >= 2);
                    Assert.True(Progress().FamilyCycles >= 180);
                }
                if (id == "symbiosis") Assert.True(Progress().PeakHardenedTies > 0);
                if (timed && Environment.GetEnvironmentVariable("DARWINBOTS_SHOWCASE_DIR") is { Length: > 0 } path)
                    File.WriteAllText(Path.Combine(path, $"timed-{id}.txt"),
                        $"{id} cleared in {clock.Elapsed.TotalSeconds:F1}s, {actions} design and stage actions, {Details()}");
                Click(pond, pond.CampaignListButton);
                var next = Assert.Single(pond.OwnedWindows.OfType<CampaignLobbyWindow>());
                Assert.StartsWith("1 / 6", next.ProgressText.Text);
                Assert.Equal(index + 1, next.MissionList.SelectedIndex);
                Assert.Equal("Back to results", next.BackToPond.Content);
                Capture(next, $"13-{id}-cleared");
                Click(next, next.BackToPond);
                Assert.True(pond.CampaignListButton.IsEffectivelyVisible);
                Assert.Equal(id, Progress().Scenario);
                Assert.Equal("won", Progress().Status);
                if (id == "pandemic")
                {
                    Assert.True(pond.MissionReturnButton.IsEffectivelyVisible);
                    Click(pond, pond.MissionReturnButton);
                    await Until(() => pond.OwnedWindows.OfType<HallOfFameWindow>().Any(), () => pond.Hud.Notice.Text, 24);
                    var bestiary = Assert.Single(pond.OwnedWindows.OfType<HallOfFameWindow>());
                    Assert.Null(session.LatestSnapshot.CampaignProgress);
                    Assert.Equal(0UL, session.LatestSnapshot.Tick);
                    Assert.Equal(43, session.LatestSnapshot.Population);
                    var program = Visual<RpnCodeEditor>(bestiary, "HallOfFameCodeView").Text;
                    Assert.Equal(winningDna, program, ignoreLineEndingDifferences: true);
                    Capture(bestiary, "13-winner");
                    Click(bestiary, Visual<Button>(bestiary, "ReleaseBestiaryBotButton"));
                    await Until(() => !bestiary.IsVisible && pond.Hud.Inspector.IsVisible, () => pond.Hud.Notice.Text);
                    Assert.Equal(winnerName, pond.Hud.CellName.Text);
                    Assert.Equal(44, session.LatestSnapshot.Population);
                    Capture(pond, "13-release");
                }
            }
            finally { Close(active); Close(home); }
        }, CancellationToken.None);

    private static T Visual<T>(Window owner, string name) where T : Control =>
        Assert.Single(owner.GetVisualDescendants().OfType<T>(), item => item.Name == name);

    [Fact]
    public Task ImportDnaAndRewindUseTheSameLivePond()
        => DesktopTestApplication.Session.Dispatch(async () =>
        {
            Window? active = null;
            var home = OpenHome(w => active = w, new AuditStorageService
            {
                DnaFiles = [new("Stargazer.txt", "cond *.nrg 300 > start 2 .up store stop end")],
            });
            try
            {
                Click(home, home.DiveButton);
                var pond = Assert.IsType<MainWindow>(active);
                var hud = pond.Hud;
                await Until(() => hud.PlayLabel.Text == "Pause" && Session(pond).LatestSnapshot.Tick >= 25);
                Click(pond, hud.PlayPause);
                var session = Session(pond);
                var previous = session.LatestSnapshot.Population;
                Click(pond, hud.Lab);
                Click(pond, hud.ImportDna);
                await Until(() => hud.CellName.Text == "Stargazer", () => hud.Notice.Text, 12);
                Assert.Equal(previous + 4, session.LatestSnapshot.Population);
                Assert.Equal("Play", hud.PlayLabel.Text);
                if (!hud.LabPanel.IsVisible) Click(pond, hud.Lab);
                Click(pond, hud.Observatory);
                await Until(() => pond.OwnedWindows.OfType<EvolutionObservatoryWindow>().Any());
                var history = pond.OwnedWindows.OfType<EvolutionObservatoryWindow>().Single();
                var bookmarks = Visual<StackPanel>(history, "MilestoneBookmarksPanel");
                await Until(() => bookmarks.GetVisualDescendants().OfType<Button>().Any(), () => "No snapshots to rewind", 10);
                var button = bookmarks.GetVisualDescendants().OfType<Button>().First();
                var tick = session.LatestSnapshot.Tick;
                Click(history, button);
                Assert.Equal("Confirm", button.Content);
                Assert.Equal(tick, session.LatestSnapshot.Tick);
                Click(history, button);
                await Until(() => !history.IsVisible, () => Visual<TextBlock>(history, "ObservatoryStatus").Text, 12);
                Assert.Equal(20UL, session.LatestSnapshot.Tick);
                Assert.True(session.LatestSnapshot.Tick < tick);
                Assert.DoesNotContain(session.LatestSnapshot.Species, s => s.Name == "Stargazer");
                Assert.Equal("Play", hud.PlayLabel.Text);
            }
            finally { Close(active); Close(home); }
        }, CancellationToken.None);

    [Fact]
    public Task FieldLabCanMixAndReleaseCellsPlayMatchAndAdvanceHistory()
        => DesktopTestApplication.Session.Dispatch(async () =>
        {
            Window? active = null;
            var home = OpenHome(w =>
            {
                active = w;
                w.WindowState = WindowState.Normal;
                w.Width = 1280;
                w.Height = 740;
            });
            try
            {
                Click(home, home.DiveButton);
                var pond = Assert.IsType<MainWindow>(active);
                var hud = pond.Hud;
                await Until(() => hud.PlayLabel.Text == "Pause" && Session(pond).LatestSnapshot.Tick >= 3);
                var session = Session(pond);

                async Task<T> Visit<T>(Button action) where T : Window
                {
                    if (!hud.LabPanel.IsVisible) Click(pond, hud.Lab);
                    Click(pond, action);
                    await Until(() => pond.OwnedWindows.OfType<T>().Any(w => w.IsVisible),
                        () => $"Missing {typeof(T)} · {hud.Notice.Text}", 12);
                    return Assert.Single(pond.OwnedWindows.OfType<T>(), w => w.IsVisible);
                }

                var splicer = await Visit<GeneSplicerWindow>(hud.Splicer);
                var a = Visual<ListBox>(splicer, "SplicerGenesAList");
                var b = Visual<ListBox>(splicer, "SplicerGenesBList");
                await Until(() => a.ItemCount > 0 && b.ItemCount > 0, () => Visual<TextBlock>(splicer, "SplicerStatus").Text);
                Assert.True(a.ItemCount > 1);
                Assert.True(b.ItemCount > 1);
                var tick = session.LatestSnapshot.Tick;
                var editor = Visual<RpnCodeEditor>(splicer, "SplicerHybridEditor");
                var original = editor.Text;
                Click(splicer, Visual<Button>(splicer, "SpliceGeneButton"));
                Assert.NotEqual(original, editor.Text);
                Assert.Equal(b.ItemCount + 1, DnaStaticAnalyzer.ParseGenes(editor.Text).Count);
                Click(splicer, Visual<Button>(splicer, "ResetHybridButton"));
                Assert.Equal(original, editor.Text);
                Click(splicer, Visual<Button>(splicer, "SpliceGeneButton"));
                Capture(splicer, "20-splicer");
                Assert.Equal(tick, session.LatestSnapshot.Tick);
                Click(splicer, Visual<Button>(splicer, "ReleaseHybridButton"));
                await Until(() => !splicer.IsVisible && hud.PlayLabel.Text == "Pause",
                    () => $"{Visual<TextBlock>(splicer, "SplicerStatus").Text} · {hud.Notice.Text}");
                Assert.Contains(session.LatestSnapshot.Species, row => row.Name == "Hybrid Strain");
                await Until(() => pond.Viewport.IsFollowing && hud.Inspector.IsVisible, () => $"Following {pond.Viewport.IsFollowing} · {hud.Notice.Text}", 5);
                var hybrid = session.LatestSnapshot.Organisms.First(c => session.LatestSnapshot.Species[(int)c.Species].Name == "Hybrid Strain");
                var actual = await session.ExportDnaAsync(hybrid.Slot, hybrid.Generation);
                Assert.Equal(b.ItemCount + 1, DnaStaticAnalyzer.ParseGenes(actual).Count);
                Click(pond, hud.PlayPause);
                await Until(() => hud.PlayLabel.Text == "Play");
                Capture(pond, "20-hybrid");
                var bestiary = await Visit<HallOfFameWindow>(hud.Bestiary);
                var prior = session.LatestSnapshot.Population;
                Capture(bestiary, "21-bestiary");
                Click(bestiary, Visual<Button>(bestiary, "ReleaseBestiaryBotButton"));
                await Until(() => !bestiary.IsVisible && session.LatestSnapshot.Population > prior);
                Assert.Equal("Play", hud.PlayLabel.Text);
                var arena = await Visit<LeagueArenaWindow>(hud.League);
                var matches = Visual<StackPanel>(arena, "LeagueMatchLogPanel");
                Capture(arena, "22-league");
                Click(arena, Visual<Button>(arena, "RunLeagueMatchButton"));
                var track = Visual<WorldViewport>(arena, "LeaguePond");
                var clock = Visual<TextBlock>(arena, "LeagueGameClock");
                var leagueStatus = Visual<TextBlock>(arena, "LeagueArenaStatus");
                await Until(() => track.IsVisible, () => leagueStatus.Text ?? "No league game");
                var leader = Visual<TextBlock>(arena, "LeagueLeader");
                Assert.True(leader.IsEffectivelyVisible);
                Assert.False(string.IsNullOrWhiteSpace(leader.Text));
                Capture(arena, "22-match");
                await Until(() => matches.Children.Count > 0, () => leagueStatus.Text ?? "No match results", 90);
                Assert.StartsWith("Final", clock.Text);
                Assert.Contains("wins", leagueStatus.Text);
                Assert.DoesNotContain("DRAW wins", leagueStatus.Text);
                Assert.True(matches.GetVisualDescendants().OfType<TextBlock>().Count(t => t.Text?.Contains('–') == true) >= 4);
                Capture(arena, "22-results");
                Assert.False(leader.IsEffectivelyVisible);
                var preMatchPond = session.LatestSnapshot;
                var bringHome = Visual<Button>(arena, "ReleaseLeagueWinner");
                RenderedSliderInput.Reveal(arena, bringHome);
                Click(arena, bringHome);
                await Until(() => !arena.IsVisible && session.LatestSnapshot.Population == preMatchPond.Population + 1,
                    () => hud.Notice.Text);
                Assert.Equal(preMatchPond.Tick, session.LatestSnapshot.Tick);
                var champion = Assert.IsType<LeagueEntrant>(arena.PickedWinner);
                Assert.StartsWith(champion.Name, session.LatestSnapshot.Species.Last().Name);
                Assert.True(hud.Inspector.IsVisible);
                Capture(pond, "22-champion");
                var rematch = await Visit<LeagueArenaWindow>(hud.League);
                var entries = Visual<ComboBox>(rematch, "LeagueChallengerSelector");
                Assert.Contains("1216", entries.SelectedItem?.ToString());
                var count = entries.ItemCount;
                Click(rematch, Visual<Button>(rematch, "AddPondBotToLeagueButton"));
                await Until(() => entries.ItemCount == count + 1);
                Click(rematch, Visual<Button>(rematch, "AddPondBotToLeagueButton"));
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                Assert.Equal(count + 1, entries.ItemCount);
                var play = Visual<Button>(rematch, "RunLeagueMatchButton");
                Click(rematch, play);
                await Until(() => Visual<WorldViewport>(rematch, "LeaguePond").IsVisible);
                Click(rematch, play);
                await Until(() => play.Content?.ToString() == "Play best of five");
                Assert.Empty(Visual<StackPanel>(rematch, "LeagueMatchLogPanel").Children);
                Click(rematch, Visual<Button>(rematch, "BackToPond"));
                await Until(() => !rematch.IsVisible);
                var history = await Visit<EvolutionObservatoryWindow>(hud.Observatory);
                var before = session.LatestSnapshot.Tick;
                var fast = Visual<Button>(history, "HyperWarpToggleButton");
                Visual<NumericUpDown>(history, "HyperWarpBatchSize").Value = 20;
                Click(history, fast);
                await Until(() => session.LatestSnapshot.Tick >= before + 20);
                Click(history, fast);
                Assert.False(history.IsWarping);
                await history.FinishStepAsync();
                Capture(history, "23-history");
                Click(history, Visual<Button>(history, "HistoryPopulation"));
                var plot = Visual<PondPlot>(history, "PondPlot");
                Assert.True(plot.IsEffectivelyVisible);
                history.MouseMove(plot.TranslatePoint(new Point(130, 105), history)!.Value);
                Capture(history, "24-charts");
                Click(history, Visual<Button>(history, "HistoryTurnover"));
                Assert.Equal(PondMeasure.Turnover, plot.MeasureKind);
                Click(history, Visual<Button>(history, "HistoryFamilies"));
                var follow = Visual<StackPanel>(history, "LineageTreePanel").GetVisualDescendants()
                    .OfType<Button>().First(b => b.Content?.ToString() == "Follow");
                Click(history, follow);
                Assert.NotNull(history.FollowTarget);
                await Until(() => !history.IsVisible && pond.Viewport.IsFollowing);
                Assert.Equal("Play", hud.PlayLabel.Text);
                var settings = await Visit<AdvancedSettingsWindow>(hud.PondSettings);
                Capture(settings, "25-live-settings");
                Click(settings, settings.CancelButton);
                await Until(() => !settings.IsVisible);
                Assert.Equal("Play", hud.PlayLabel.Text);
            }
            finally { Close(active); Close(home); }
        }, CancellationToken.None);

    [Fact]
    public Task LosingAFieldExperimentKeepsTheDraftAndLetsYouFixIt()
        => DesktopTestApplication.Session.Dispatch(async () =>
        {
            Window? active = null;
            var home = OpenHome(w => active = w);
            try
            {
                Click(home, home.MissionsButton);
                var lobby = Assert.Single(home.OwnedWindows.OfType<CampaignLobbyWindow>());
                for (var i = 0; i < 4; i++) RenderedSliderInput.Press(lobby, Key.Down, PhysicalKey.ArrowDown);
                Click(lobby, lobby.StartMission);
                var pond = Assert.IsType<MainWindow>(active);
                await Until(() => pond.OwnedWindows.OfType<BotWorkshopWindow>().Any());
                var draft = Assert.Single(pond.OwnedWindows.OfType<BotWorkshopWindow>());
                draft.FounderName.Text = "Red tide";
                Click(draft, draft.LeftTactic);
                var firstDna = draft.DnaPreview.Text;
                Click(draft, draft.ReleaseButton);
                await Until(() => !draft.IsVisible && pond.Hud.PlayLabel.Text == "Pause", () => draft.ErrorText.Text);
                var session = Session(pond);
                Assert.Equal("symbiosis", session.LatestSnapshot.CampaignProgress?.Scenario);
                for (var i = 0; i < 3; i++) Click(pond, pond.Hud.BioLabSpeedButton);
                await Until(() => session.LatestSnapshot.CampaignProgress?.IsFinished == true && !pond.Hud.PlayPause.IsEnabled);
                Assert.Equal("lost", session.LatestSnapshot.CampaignProgress?.Status);
                Assert.Contains("shar", pond.CampaignProgressObjective.Text);
                Assert.False(pond.Hud.PlayPause.IsEnabled);
                Capture(pond, "17-retry");
                Click(pond, pond.CampaignReviseButton);
                await Until(() => pond.OwnedWindows.OfType<BotWorkshopWindow>().Any());
                var retry = Assert.Single(pond.OwnedWindows.OfType<BotWorkshopWindow>());
                Assert.Equal("Red tide", retry.FounderName.Text);
                Assert.Equal(firstDna, retry.DnaPreview.Text);
                Click(retry, retry.RightTactic);
                Assert.NotEqual(firstDna, retry.DnaPreview.Text);
                Click(retry, retry.ReleaseButton);
                await Until(() => !retry.IsVisible && session.LatestSnapshot.CampaignProgress?.Status == "won",
                    () => $"{retry.ErrorText.Text} {pond.CampaignProgressObjective.Text}");
                Assert.True(session.LatestSnapshot.CampaignProgress?.PeakHardenedTies > 0);
                Capture(pond, "17-recovered");
            }
            finally { Close(active); Close(home); }
        }, CancellationToken.None);

    [Fact]
    public Task CustomPondEditsTheOpeningRosterAndStartsAFreshPond() =>
        DesktopTestApplication.Session.Dispatch(async () =>
        {
            Window? active = null;
            var home = OpenHome(w =>
            {
                active = w;
                w.WindowState = WindowState.Normal;
                w.Width = 1280;
                w.Height = 740;
            });
            try
            {
                Click(home, home.SettingsButton);
                var preferences = Assert.Single(home.OwnedWindows.OfType<GlobalSettingsWindow>());
                Assert.False(preferences.LeagueTab.IsVisible);
                Assert.False(preferences.EngineSettings.IsVisible);
                Capture(preferences, "13-settings");
                RenderedSliderInput.Press(preferences, Key.E, PhysicalKey.E);
                Assert.Same(preferences.AudioTab, preferences.Tabs.SelectedItem);
                RenderedSliderInput.Press(preferences, Key.Q, PhysicalKey.Q);
                Assert.Same(preferences.MainTab, preferences.Tabs.SelectedItem);
                preferences.Width = 740;
                preferences.Height = 500;
                Capture(preferences, "13-settings-small");
                Assert.False(preferences.SettingDetails.IsVisible);
                preferences.Tabs.SelectedItem = preferences.ControlsTab;
                Capture(preferences, "13-keys-small");
                Click(preferences, preferences.CancelButton);
                await Until(() => !preferences.IsVisible);
                Click(home, home.CustomButton);
                var setup = Assert.Single(home.OwnedWindows.OfType<SetupWindow>());
                Assert.False(setup.Backend.IsEffectivelyVisible);
                Assert.False(setup.RestartTab.IsVisible);
                Assert.False(setup.SetupMenus.IsVisible);
                Assert.True(setup.ResetPond.IsVisible);
                Assert.Equal(43, setup.Species.Sum(row => row.InitialCount));
                setup.Species[0].InitialCount = 11;
                setup.Species[0].MutationRate = 0;
                setup.Species[0].DisableMutations = true;
                Click(setup, setup.ResetPond);
                Assert.Equal(43, setup.Species.Sum(row => row.InitialCount));
                Assert.All(setup.Species, row =>
                {
                    Assert.Equal(1, row.MutationRate);
                    Assert.False(row.DisableMutations);
                });
                Capture(setup, "14-custom");
                setup.Width = 760;
                setup.Height = 520;
                Capture(setup, "14-custom-small");
                RenderedSliderInput.Press(setup, Key.Escape, PhysicalKey.Escape);
                await Until(() => !setup.IsVisible);
                Assert.Null(active);
                Click(home, home.CustomButton);
                setup = Assert.Single(home.OwnedWindows.OfType<SetupWindow>());
                setup.Species[0].InitialCount = 11;
                Click(setup, setup.CreateWorldButton);
                await Until(() => active is MainWindow, () => setup.SetupStatus.Text);
                var pond = Assert.IsType<MainWindow>(active);
                await Until(() => pond.Hud.PlayLabel.Text == "Pause" && Session(pond).LatestSnapshot.Tick > 0,
                    () => pond.Hud.Notice.Text);
                Assert.False(pond.Hud.Guide.IsVisible);
                Assert.True(Session(pond).LatestSnapshot.Population >= 48);
                Click(pond, pond.Hud.BioLabMenuButton);
                Click(pond, pond.Hud.NewPond);
                await Until(() => active is MainWindow && active != pond, () => pond.Hud.Notice.Text);
                var fresh = Assert.IsType<MainWindow>(active);
                await Until(() => fresh.Hud.PlayLabel.Text == "Pause");
                Assert.False(pond.IsVisible);
                Assert.False(fresh.IsPauseMenuOpen);
                Assert.False(fresh.HistoricMenuBar.IsEffectivelyVisible);
                Assert.True(fresh.Hud.Guide.IsVisible);
                Assert.InRange(Session(fresh).LatestSnapshot.Population, 43, 47);
                Capture(fresh, "15-reset");
            }
            finally { Close(active); Close(home); }
        }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PortalTransfersACellToItsMarkedExitAndCanBeUndone(bool gpu) =>
        DesktopTestApplication.Session.Dispatch(async () =>
        {
            var start = OpeningPond.Create(new());
            var options = start with
            {
                Seed = 72,
                Species = [start.Species.Last() with
                {
                    InitialCount = 1, MinimumPopulation = 0, Reseed = false,
                    Placement = new(SpeciesPlacementMode.Fixed, 2450, 1420),
                }],
            };
            var pond = new MainWindow([], options, NativeEngineClientFactory.Instance, new AuditStorageService())
            {
                WindowState = WindowState.Normal, Width = 1280, Height = 740,
            };
            pond.EnterPond(_ => { });
            pond.Show();
            try
            {
                var hud = pond.Hud;
                await Until(() => (bool)typeof(MainWindow).GetField("_startupComplete", Private)!.GetValue(pond)!, () => hud.Notice.Text);
                var session = Session(pond);
                if (gpu)
                {
                    Click(pond, hud.BioLabGpuTurboPondButton);
                    // Cold shader compilation on a Windows software adapter can take a minute.
                    var model = Assert.IsType<MainWindowViewModel>(pond.DataContext);
                    await Until(() => hud.BioLabGpuTurboPondButton.IsEnabled, () => model.Status, 120);
                    Assert.True(session.LatestSnapshot.GpuTurboActive, model.Status);
                }
                var cut = session.LatestSnapshot;
                var actor = Assert.Single(cut.Organisms, o => o.Exists && !o.IsHidden && !o.IsCorpse);
                var inlet = Screen(pond.Viewport, cut, actor.Position);
                var outlet = new Point(870, 273);
                string EditStatus(string action) =>
                    $"{action} · {cut.GpuTurboAdapter ?? "CPU"} · {pond.Viewport.ActiveDishTool} · " +
                    $"walls {session.LatestSnapshot.Obstacles.Count}, portals {session.LatestSnapshot.Teleporters.Count}, " +
                    $"undo {hud.UndoPlacement.IsEnabled} · {hud.Notice.Text}";
                Click(pond, hud.Barrier);
                Click(pond, hud.VerticalWall);
                ClickPond(pond, new Point(800, 376));
                await Until(() => session.LatestSnapshot.Obstacles.Count == 1 && hud.UndoPlacement.IsEnabled,
                    () => EditStatus("Place wall"), 20);
                var wall = Assert.Single(session.LatestSnapshot.Obstacles);
                Assert.True(wall.Maximum[1] - wall.Minimum[1] > wall.Maximum[0] - wall.Minimum[0]);
                Click(pond, hud.UndoPlacement);
                await Until(() => session.LatestSnapshot.Obstacles.Count == 0 && !hud.UndoPlacement.IsEnabled,
                    () => EditStatus("Undo wall"), 20);
                Click(pond, hud.Habitat);
                Click(pond, hud.Portal);
                ClickPond(pond, inlet);
                Assert.NotNull(pond.Viewport.PortalEntrance);
                ClickPond(pond, inlet + new Vector(10, 12));
                Assert.Empty(session.LatestSnapshot.Teleporters);
                Click(pond, hud.UndoPlacement);
                Assert.Null(pond.Viewport.PortalEntrance);
                Assert.False(hud.UndoPlacement.IsEnabled);
                ClickPond(pond, inlet);
                ClickPond(pond, outlet);
                await Until(() => session.LatestSnapshot.Teleporters.Count == 1 && pond.Viewport.PortalEntrance is null
                    && hud.UndoPlacement.IsEnabled, () => EditStatus("Link portal"), 25);
                var gate = Assert.Single(session.LatestSnapshot.Teleporters);
                Assert.True(((Vector)(outlet - Screen(pond.Viewport, cut, gate.Destination))).Length < 3);
                Capture(pond, gpu ? "29-portal-turbo" : "29-portal");
                Click(pond, hud.Step);
                await Until(() => session.LatestSnapshot.Tick > cut.Tick, () => EditStatus("Step through portal"));
                var moved = session.LatestSnapshot.Organisms.First(o => o.Slot == actor.Slot);
                var at = Screen(pond.Viewport, cut, moved.Position);
                Assert.True(((Vector)(outlet - at)).Length < 12, $"Expected {outlet}. Reached {at} from {inlet}.");
                Click(pond, hud.UndoPlacement);
                await Until(() => session.LatestSnapshot.Teleporters.Count == 0 && !hud.UndoPlacement.IsEnabled,
                    () => EditStatus("Undo portal"), 25);
                Assert.Equal(gpu, session.LatestSnapshot.GpuTurboActive);
            }
            finally { Close(pond); }
        }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ReturningFromAMissionRestoresTheOriginalPondAndTools(bool gpu) =>
        DesktopTestApplication.Session.Dispatch(async () =>
        {
            var storage = new AuditStorageService();
            var pond = new MainWindow([], OpeningPond.Create(new()) with { Seed = 1043 }, NativeEngineClientFactory.Instance, storage)
            {
                WindowState = WindowState.Normal, Width = 1280, Height = 740,
            };
            pond.EnterPond(_ => { }, guide: true, gpu: gpu);
            pond.Show();
            try
            {
                var hud = pond.Hud;
                await Until(() => hud.PlayLabel.Text == "Pause" && Session(pond).LatestSnapshot.Tick > 0, () => hud.Notice.Text, 65);
                Click(pond, hud.PlayPause);
                await Until(() => hud.PlayLabel.Text == "Play" && !(bool)typeof(MainWindow).GetField("_tickInFlight", Private)!.GetValue(pond)!);
                var session = Session(pond);
                Click(pond, hud.Barrier);
                ClickPond(pond, new(440, 211));
                await Until(() => session.LatestSnapshot.Obstacles.Count == 1, () => hud.Notice.Text, 45);
                Click(pond, hud.Inspect);
                var before = session.LatestSnapshot;
                Assert.Equal(gpu, before.GpuTurboActive);
                Assert.True(hud.Guide.IsVisible);
                Click(pond, hud.BioLabMenuButton);
                Click(pond, hud.Missions);
                var lobby = Assert.Single(pond.OwnedWindows.OfType<CampaignLobbyWindow>());
                Click(lobby, lobby.StartMission);
                await Until(() => pond.OwnedWindows.OfType<BotWorkshopWindow>().Any(), () => hud.Notice.Text);
                var draft = Assert.Single(pond.OwnedWindows.OfType<BotWorkshopWindow>());
                Click(draft, draft.LeftTactic);
                Click(draft, draft.ReleaseButton);
                await Until(() => !draft.IsVisible && hud.PlayLabel.Text == "Pause", () => draft.ErrorText.Text, 45);
                Assert.NotNull(session.LatestSnapshot.CampaignProgress);
                Click(pond, hud.BioLabMenuButton);
                Assert.True(hud.ReturnPond.IsEffectivelyVisible);
                Assert.False(hud.SavePond.IsEffectivelyVisible);
                Assert.False(hud.LoadPond.IsEffectivelyVisible);
                Assert.False(hud.NewPond.IsEffectivelyVisible);
                Assert.Equal("Mission paused", hud.PauseTitle.Text);
                Assert.DoesNotContain("Barrier placed", hud.Notice.Text ?? "");
                if (!gpu) Capture(pond, "28-mission-pause");
                Click(pond, hud.ReturnPond);
                await Until(() => session.LatestSnapshot.CampaignProgress is null && session.LatestSnapshot.GpuTurboActive == gpu
                    && hud.Guide.IsVisible && hud.PlayLabel.Text == "Play", () => hud.Notice.Text, 65);
                var after = session.LatestSnapshot;
                Assert.True(hud.SavePond.IsVisible && hud.LoadPond.IsVisible && hud.NewPond.IsVisible);
                Assert.Equal("Pond paused", hud.PauseTitle.Text);
                Assert.Equal(before.Tick, after.Tick);
                Assert.Equal(before.Population, after.Population);
                Assert.Equal(before.Species.Select(s => s.Name), after.Species.Select(s => s.Name));
                Assert.Equal(before.Organisms.Select(o => o.Energy).Order(), after.Organisms.Select(o => o.Energy).Order());
                Assert.Single(after.Obstacles);
                Click(pond, hud.Barrier);
                Assert.True(hud.UndoPlacement.IsEnabled);
                Click(pond, hud.UndoPlacement);
                await Until(() => session.LatestSnapshot.Obstacles.Count == 0, () => hud.Notice.Text, 45);
                Assert.Equal(gpu, session.LatestSnapshot.GpuTurboActive);
                Capture(pond, gpu ? "28-return-turbo" : "28-return-pond");
            }
            finally { Close(pond); }
        }, CancellationToken.None);

    [Fact]
    public Task OldFlagsAndMissingFilesKeepPlayersInTheGame() =>
        DesktopTestApplication.Session.Dispatch(async () =>
        {
            var storage = new AuditStorageService();
            var startup = typeof(App).GetMethod("CreatePlayerWindow", BindingFlags.NonPublic | BindingFlags.Static)!;
            foreach (var args in new[] { new[] { "--classic" }, new[] { "a-missing-test-pond.db3s" } })
            {
                var home = Assert.IsType<PondHomeWindow>(startup.Invoke(null, [args, storage, (Action<Window>)(_ => { })]));
                home.Show();
                if (args[0].EndsWith(".db3s")) Assert.Contains(args[0], home.HomeMessage.Text);
                home.Close();
                await Dispatcher.Yield(DispatcherPriority.Background);
            }
        }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task EditingLiveCellRejectsBadDnaAndMakesOneRealClone(bool gpu)
        => DesktopTestApplication.Session.Dispatch(async () =>
        {
            Window? active = null;
            PondHomeWindow? home = null;
            void Present(Window window)
            {
                active = window;
                window.WindowState = WindowState.Normal;
                window.Width = 1280;
                window.Height = 740;
            }
            if (gpu)
            {
                Present(Assert.IsType<MainWindow>(typeof(App).GetMethod("CreatePlayerWindow", BindingFlags.NonPublic | BindingFlags.Static)!
                    .Invoke(null, [new[] { "--gpu-turbo-pond" }, new AuditStorageService(), (Action<Window>)Present])));
                active!.Show();
            }
            else
            {
                home = OpenHome(Present);
                Click(home, home.DiveButton);
            }
            try
            {
                var pond = Assert.IsType<MainWindow>(active);
                var hud = pond.Hud;
                await Until(() => hud.PlayLabel.Text == "Pause" && Session(pond).LatestSnapshot.Tick > 0,
                    () => $"{hud.Notice.Text} · {hud.BioLabGpuTurboPondButton.Content}", 70);
                Click(pond, hud.PlayPause);
                await Until(() => hud.PlayLabel.Text == "Play" && !(bool)typeof(MainWindow).GetField("_tickInFlight", Private)!.GetValue(pond)!);
                var session = Session(pond);
                var cut = session.LatestSnapshot;
                Assert.Equal(gpu, cut.GpuTurboActive);
                Assert.Contains(cut.Organisms, cell => cell.Age > 0);
                var actor = cut.Organisms.Where(c => c.Exists && !c.IsCorpse && !c.IsHidden)
                    .OrderBy(c => ((Vector)(Screen(pond.Viewport, cut, c.Position) - new Point(640, 320))).Length).First();
                ClickPond(pond, Screen(pond.Viewport, cut, actor.Position));
                Assert.True(hud.Inspector.IsVisible);
                Assert.Equal(!gpu, hud.CellGenes.IsVisible);
                Assert.Equal(!gpu, hud.Eyes.IsEnabled);
                Capture(pond, gpu ? "26-turbo" : "26-cpu");
                Click(pond, hud.EditDna);
                await Until(() => pond.OwnedWindows.OfType<DnaEditorWindow>().Any());
                var edit = pond.OwnedWindows.OfType<DnaEditorWindow>().Single();
                await Until(() => edit.ApplyCloneButton.IsEnabled && edit.RpnIde.Text.Length > 0, () => edit.Status.Text, 20);
                Assert.DoesNotContain("#hash", edit.RpnIde.Text, StringComparison.OrdinalIgnoreCase);
                Capture(edit, "27-edit");
                edit.RpnIde.Text = "start 32768 .up store stop end";
                Click(edit, edit.ApplyCloneButton);
                await Until(() => edit.ApplyCloneButton.IsEnabled || !edit.IsVisible, () => edit.Status.Text, 24);
                Assert.True(edit.IsVisible, edit.Status.Text);
                Assert.Null(edit.EditedCell);
                Assert.Equal(cut.Population, session.LatestSnapshot.Population);
                Assert.Equal(gpu, session.LatestSnapshot.GpuTurboActive);
                edit.RpnIde.Text = "start 17 .up store stop end";
                Click(edit, edit.ApplyCloneButton);
                await Until(() => !edit.IsVisible && pond.Viewport.IsFollowing, () => $"{hud.Notice.Text} · {edit.Status.Text}", 50);
                Assert.Equal(cut.Tick, session.LatestSnapshot.Tick);
                Assert.Equal(cut.Population + 1, session.LatestSnapshot.Population);
                Assert.Equal(gpu, session.LatestSnapshot.GpuTurboActive);
                var clone = Assert.IsType<OrganismKey>(edit.EditedCell);
                var dna = await session.ExportDnaAsync(clone.Slot, clone.Generation);
                Assert.Contains("17", dna);
                Assert.Contains(".up", dna);
                if (gpu)
                {
                    Click(pond, hud.BioLabGpuTurboPondButton);
                    await Until(() => !session.LatestSnapshot.GpuTurboActive && hud.BioLabGpuTurboPondButton.IsEnabled,
                        () => hud.Notice.Text, 50);
                    Assert.Equal(cut.Population + 1, session.LatestSnapshot.Population);
                    var model = Assert.IsType<MainWindowViewModel>(pond.DataContext);
                    var onCpu = Assert.IsType<OrganismKey>(model.SelectedKey);
                    Assert.True(pond.Viewport.IsFollowing);
                    Assert.Contains("17", await session.ExportDnaAsync(onCpu.Slot, onCpu.Generation));
                    Assert.Equal(cut.Tick, session.LatestSnapshot.Tick);
                    Click(pond, hud.BioLabGpuTurboPondButton);
                    await Until(() => session.LatestSnapshot.GpuTurboActive && hud.BioLabGpuTurboPondButton.IsEnabled,
                        () => hud.Notice.Text, 50);
                    var backOnGpu = Assert.IsType<OrganismKey>(model.SelectedKey);
                    Assert.True(pond.Viewport.IsFollowing);
                    Assert.Contains("17", await session.ExportDnaAsync(backOnGpu.Slot, backOnGpu.Generation));
                }
                Click(pond, hud.Step);
                await Until(() => session.LatestSnapshot.Tick == cut.Tick + 1, () => hud.Notice.Text);
                Assert.Equal("Play", hud.PlayLabel.Text);
            }
            finally { Close(active); Close(home); }
        }, CancellationToken.None);

    [Theory]
    [InlineData(291, true)]
    [InlineData(17, false)]
    public Task BloomRewardSurvivesReturningToTheTitleAndGuideCanBeReplayed(int seed, bool withVent) =>
        DesktopTestApplication.Session.Dispatch(async () =>
        {
            var profile = Directory.CreateTempSubdirectory("bloom-play-");
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            Window? active = null;
            var pond = new MainWindow([], OpeningPond.Create(new()) with { Seed = (ulong)seed }, NativeEngineClientFactory.Instance, storage)
            {
                WindowState = WindowState.Normal, Width = 1280, Height = 740,
            };
            pond.EnterPond(w =>
            {
                active = w;
                w.WindowState = WindowState.Normal;
                w.Width = 1280;
                w.Height = 740;
            }, guide: true);
            pond.Show();
            try
            {
                var hud = pond.Hud;
                await Until(() => hud.PlayLabel.Text == "Pause", () => hud.Notice.Text);
                Click(pond, hud.PlayPause);
                await Until(() => hud.PlayLabel.Text == "Play" && !(bool)typeof(MainWindow).GetField("_tickInFlight", Private)!.GetValue(pond)!);
                var session = Session(pond);
                var tick = (ulong)(seed % 5 * 50 + 24);
                Assert.True(session.LatestSnapshot.Tick < tick);
                await session.StepAsync((uint)(tick - session.LatestSnapshot.Tick));
                await Dispatcher.Yield(DispatcherPriority.Background);
                if (withVent)
                {
                    var snapshot = session.LatestSnapshot;
                    var site = FounderPlacement.Find(snapshot);
                    Click(pond, hud.Habitat);
                    ClickPond(pond, Screen(pond.Viewport, snapshot, [site.X, site.Y]));
                    await Until(() => session.LatestSnapshot.Biomes.Count == 1, () => hud.Notice.Text);
                    Click(pond, hud.Inspect);
                }
                RenderedSliderInput.Press(pond, Key.D6, PhysicalKey.Digit6);
                await Until(() => pond.OwnedWindows.OfType<BotWorkshopWindow>().Any(), () => hud.Notice.Text);
                var workshop = Assert.Single(pond.OwnedWindows.OfType<BotWorkshopWindow>());
                workshop.ApplyRecipe(OpeningPond.BloomStarter(), "Sunburst");
                Click(workshop, workshop.ReleaseButton);
                await Until(() => !workshop.IsVisible, () => workshop.ErrorText.Text);
                for (var i = 0; i < 15 && hud.GuideTitle.Text != "First Bloom complete"; i++)
                {
                    await session.StepAsync(10);
                    await Dispatcher.Yield(DispatcherPriority.Background);
                }
                Assert.Equal("First Bloom complete", hud.GuideTitle.Text);
                Assert.Contains(withVent ? "spread" : "survived", hud.GuideHint.Text);
                Assert.True(new MissionJournal(storage).HasBloomed);
                Assert.Null(pond.Viewport.MarkedFamily);
                Capture(pond, withVent ? "06-bloom" : "06-survival");
                Click(pond, hud.GuideAction);
                var lobby = Assert.Single(pond.OwnedWindows.OfType<CampaignLobbyWindow>());
                lobby.Close();
                await Dispatcher.Yield(DispatcherPriority.Background);
                Click(pond, hud.BioLabMenuButton);
                Click(pond, hud.Home);
                var home = Assert.IsType<PondHomeWindow>(active);
                Assert.True(home.BloomMark.IsEffectivelyVisible);
                Click(home, home.DiveButton);
                var fresh = Assert.IsType<MainWindow>(active);
                await Until(() => fresh.Hud.PlayLabel.Text == "Pause");
                Assert.False(fresh.Hud.Guide.IsVisible);
                RenderedSliderInput.Press(fresh, Key.H, PhysicalKey.H);
                Assert.False(fresh.Hud.ControlsLayer.IsVisible);
                RenderedSliderInput.Press(fresh, Key.F1, PhysicalKey.F1);
                Assert.Empty(fresh.OwnedWindows);
                Assert.True(fresh.Hud.Guide.IsEffectivelyVisible,
                    $"Focused {fresh.FocusManager?.GetFocusedElement()}, guide {fresh.Hud.GuideTitle.Text}, binding {GamePreferences.KeyBindings.SingleOrDefault(k => k.Id == "field_guide")}");
                Assert.Equal("Meet the locals", fresh.Hud.GuideTitle.Text);
            }
            finally
            {
                Close(pond);
                Close(active);
                profile.Delete(recursive: true);
            }
        }, CancellationToken.None);

    [Fact]
    public Task FirstBloomUsesLiveCellsAndTargetedToolsAndReturnsHome() =>
        DesktopTestApplication.Session.Dispatch(async () =>
        {
            Window? active = null;
            var home = OpenHome(w =>
            {
                active = w;
                w.WindowState = WindowState.Normal;
                w.Width = 1280;
                w.Height = 740;
            });
            try
            {
                Capture(home, "01-home");
                home.Width = 760;
                home.Height = 520;
                Capture(home, "01-home-small");
                Click(home, home.DiveButton);
                var pond = Assert.IsType<MainWindow>(active);
                var hud = pond.Hud;
                await Until(() => hud.PlayLabel.Text == "Pause" && Session(pond).LatestSnapshot.Tick >= 2,
                    () => $"{hud.Notice.Text} · {pond.RecoveryPanel.IsVisible} · {pond.DataContext}");
                Click(pond, hud.PlayPause);
                await Until(() => hud.PlayLabel.Text == "Play" && !(bool)typeof(MainWindow).GetField("_tickInFlight", Private)!.GetValue(pond)!);
                var session = Session(pond);
                Assert.False(pond.HistoricMenuBar.IsEffectivelyVisible);
                Assert.True(hud.Guide.IsEffectivelyVisible);
                Assert.False(hud.Inspector.IsVisible);
                Assert.True(session.LatestSnapshot.Population > 0);
                Capture(pond, "02-first-bloom");
                var beforeStep = session.LatestSnapshot.Tick;
                Click(pond, hud.Step);
                await Until(() => session.LatestSnapshot.Tick == beforeStep + 1);
                var cut = session.LatestSnapshot;
                var actor = cut.Organisms.Where(c => c.Exists && !c.IsCorpse && !c.IsHidden)
                    .OrderBy(c => ((Vector)(Screen(pond.Viewport, cut, c.Position) - new Point(640, 300))).Length).First();
                var hit = Screen(pond.Viewport, cut, actor.Position);
                ClickPond(pond, hit);
                Assert.True(hud.Inspector.IsVisible);
                Assert.Equal("Feeding time", hud.GuideTitle.Text);
                Capture(pond, "03-inspect");
                Click(pond, hud.Eyes);
                Assert.True(hud.Sight.IsEffectivelyVisible);
                Assert.False(hud.Vitals.IsEffectivelyVisible);
                Assert.Empty(pond.OwnedWindows);
                Assert.True(hud.EyeSignals.IsVisible, hud.VisionDetail.Text);
                Click(pond, Assert.IsType<Button>(hud.EyeSignals.Children[2]));
                Assert.Contains("Eye 3", hud.VisionDetail.Text);
                Capture(pond, "03-vision");
                Click(pond, hud.Eyes);
                Assert.True(hud.Vitals.IsEffectivelyVisible);
                Click(pond, hud.GuideAction);
                ClickPond(pond, new(575, 285));
                await Until(() => hud.GuideTitle.Text == "Change a strain", () => hud.Notice.Text);
                Assert.True(session.LatestSnapshot.Population > cut.Population);
                Capture(pond, "03-feed");
                Click(pond, hud.Mutate);
                ClickPond(pond, hit);
                await Until(() => hud.GuideTitle.Text == "Shape the current", () => hud.Notice.Text);
                Click(pond, hud.Habitat);
                Capture(pond, "04-placement");
                ClickPond(pond, new(460, 342));
                await Until(() => hud.GuideTitle.Text == "Start a family", () => hud.Notice.Text);
                var vent = Assert.Single(session.LatestSnapshot.Biomes);
                Assert.Equal("thermal_vent", vent.Kind);
                Assert.True(((Vector)(Screen(pond.Viewport, session.LatestSnapshot, vent.Center) - new Point(460, 342))).Length < 2);
                Click(pond, hud.Habitat);
                Click(pond, hud.UndoPlacement);
                await Until(() => session.LatestSnapshot.Biomes.Count == 0);
                Click(pond, hud.Barrier);
                ClickPond(pond, new(470, 255));
                await Until(() => session.LatestSnapshot.Obstacles.Count == 1);
                Click(pond, hud.UndoPlacement);
                await Until(() => session.LatestSnapshot.Obstacles.Count == 0);
                RenderedSliderInput.Press(pond, Key.Escape, PhysicalKey.Escape);
                Assert.Equal(DishToolMode.None, pond.Viewport.ActiveDishTool);
                Assert.False(pond.IsPauseMenuOpen);
                Click(pond, hud.Build);
                await Until(() => pond.OwnedWindows.OfType<BotWorkshopWindow>().Any());
                var workshop = Assert.Single(pond.OwnedWindows.OfType<BotWorkshopWindow>());
                Assert.Equal((int)FounderStyle.SunCell, workshop.StyleSelector.SelectedIndex);
                Assert.Equal(50, workshop.OffspringShareSlider.Value);
                Assert.True(workshop.TurnBeforeDivision.IsChecked);
                Assert.Contains("470 .aimdx store", workshop.DnaPreview.Text);
                Capture(workshop, "05-workshop");
                var original = workshop.DnaPreview.Text;
                Click(workshop, workshop.JumpGenes);
                await Dispatcher.Yield(DispatcherPriority.Background);
                var rack = workshop.SnapInGenes;
                var family = Assert.Single(rack.GetVisualDescendants().OfType<CheckBox>(), c => c.Name == "FamilyInclude");
                var cruise = Assert.Single(rack.GetVisualDescendants().OfType<CheckBox>(), c => c.Name == "CruiseInclude");
                rack.Category.SelectedIndex = 2;
                await Dispatcher.Yield(DispatcherPriority.Background);
                Capture(workshop, "05-movement");
                Assert.True(cruise.IsEffectivelyVisible);
                Assert.False(family.IsEffectivelyVisible);
                Click(workshop, cruise);
                Assert.NotEqual(original, workshop.DnaPreview.Text);
                Capture(workshop, "05-genes");
                rack.Category.SelectedIndex = 1;
                await Dispatcher.Yield(DispatcherPriority.Background);
                Capture(workshop, "05-equipped");
                Assert.True(cruise.IsEffectivelyVisible);
                Assert.False(family.IsEffectivelyVisible);
                Click(workshop, cruise);
                Assert.False(cruise.IsEffectivelyVisible);
                Assert.Equal(original, workshop.DnaPreview.Text);
                Click(workshop, workshop.ReleaseButton);
                await Until(() => !workshop.IsVisible, () => workshop.ErrorText.Text);
                Assert.Contains("FAMILY", hud.GuideStage.Text);
                for (var i = 0; i < 12 && hud.GuideTitle.Text != "Family established"; i++)
                {
                    await session.StepAsync(1);
                    await Dispatcher.Yield(DispatcherPriority.Background);
                }
                await Until(() => hud.GuideTitle.Text == "Family established", () => hud.GuideTitle.Text);
                Assert.NotNull(pond.Viewport.MarkedFamily);
                Capture(pond, "06-family");
                pond.Width = 760;
                pond.Height = 520;
                Capture(pond, "07-compact");
                Click(pond, hud.BioLabMenuButton);
                Assert.True(pond.IsPauseMenuOpen);
                Capture(pond, "08-menu");
                Click(pond, hud.Home);
                Assert.IsType<PondHomeWindow>(active);
                Assert.False(pond.IsVisible);
            }
            finally { Close(active); Close(home); }
        }, CancellationToken.None);
}
