using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;
using Xunit.Abstractions;

namespace Darwinbots.Desktop.Tests;

public sealed class DividedFenRenderedTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("south")]
    [InlineData("north")]
    public async Task RouteExportsFourSamplesFromTwoLivingColonies(string route)
    {
        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var window = new MainWindow([], new WorldSetupOptions
            {
                Backend = "Cpu", Seed = 515, PreferPondView = true,
                Species = [new("Control", "start stop end", false, 0xff57b6df, 1, 4_000, 0, false, 0)],
            }, NativeEngineClientFactory.Instance, new AuditStorageService())
            {
                WindowState = WindowState.Normal, Width = 920, Height = 660,
            };
            try
            {
                window.EnterPond(_ => { });
                window.Show();
                var model = Assert.IsType<MainWindowViewModel>(window.DataContext);
                await WaitFor(() => model.Status.StartsWith("WORLD READY", StringComparison.Ordinal));
                var session = Assert.IsType<SimulationSession>(typeof(MainWindow)
                    .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window));
                RenderedSliderInput.Click(window, window.Hud.BioLabMenuButton);
                RenderedSliderInput.Click(window, window.Hud.Missions);
                var lobby = Assert.Single(window.OwnedWindows.OfType<CampaignLobbyWindow>());
                Assert.Equal("Back to pond", lobby.BackToPond.Content);
                for (var item = 1; item < Named<ListBox>(lobby, "MissionList").ItemCount; item++)
                    RenderedSliderInput.Press(lobby, Key.Down, PhysicalKey.ArrowDown);
                Assert.Equal("The Divided Fen", Named<TextBlock>(lobby, "MissionTitle").Text);
                await Click(lobby, "StartMission");
                await WaitFor(() => window.OwnedWindows.OfType<BotWorkshopWindow>().Any(w => w.IsVisible));
                var workshop = Assert.Single(window.OwnedWindows.OfType<BotWorkshopWindow>(), w => w.IsVisible);
                RenderedSliderInput.Click(workshop, workshop.RightTactic);
                Assert.Contains("chosen", workshop.RightTactic.Classes);
                Named<ComboBox>(workshop, "StyleSelector").SelectedIndex = (int)FounderStyle.Roamer;
                Named<Slider>(workshop, "SplitSlider").Value = 4650;
                Named<Slider>(workshop, "OffspringShareSlider").Value = 15;
                Assert.True(Assert.Single(workshop.GetVisualDescendants().OfType<CheckBox>(),
                    item => item.Name == "CruiseInclude").IsChecked);
                Assert.Single(workshop.GetVisualDescendants().OfType<SettingSlider>(),
                    item => item.Name == "CruiseThrust").Value = 30;
                await Click(workshop, "ReleaseButton");
                await WaitFor(() => session.LatestSnapshot.CampaignProgress?.Fen?.Phase == "source" && !workshop.IsVisible);

                var speed = Environment.GetEnvironmentVariable("DARWINBOTS_TIMED_FEN");
                var timed = speed == "1";
                var live = timed || speed is "5" or "20";
                var clock = Stopwatch.StartNew();
                await WaitFor(() => window.Hud.PlayLabel.Text == "Pause");
                var seen = new HashSet<string>();
                if (!live) RenderedSliderInput.Click(window, window.Hud.PlayPause);
                if (speed is "5" or "20") RenderedSliderInput.Click(window, window.Hud.BioLabSpeedButton);
                if (speed == "20") RenderedSliderInput.Click(window, window.Hud.BioLabSpeedButton);
                var actions = 0;
                double? previousDistance = null;
                var lastLampChange = 0UL;
                Point? treatmentPosition = null;
                for (var sample = 0; sample < 440; sample++)
                {
                    var snapshot = session.LatestSnapshot;
                    var progress = Assert.IsType<CampaignProgress>(snapshot.CampaignProgress);
                    var fen = Assert.IsType<DividedFenProgress>(progress.Fen);
                    if (seen.Add(fen.Phase))
                        PondPlayRenderedTests.Capture(window, $"16-fen-{route}-{fen.Phase}");
                    if (fen.Phase == "cultivate" && fen.WestCrates + fen.EastCrates > 0 && seen.Add("shipped"))
                        PondPlayRenderedTests.Capture(window, $"16-fen-{route}-shipped");
                    if (fen.Phase is "crossing" or "station" or "final_reach")
                    {
                        Assert.Equal(route, fen.Route);
                        Assert.InRange(fen.StationX, fen.WestEdge + 1, fen.EastEdge - 1);
                        Assert.Contains(snapshot.Organisms, c => c.Slot == fen.MigrantSlot && c.Generation == fen.MigrantGeneration);
                    }
                    if (progress.IsFinished)
                    {
                        Assert.True(progress.Status == "won", $"{fen.Phase} at {snapshot.Tick}: {progress.Reason}");
                        Assert.Equal(2, fen.WestCrates);
                        Assert.Equal(2, fen.EastCrates);
                        Assert.True(fen.WestLiving >= 3 && fen.EastLiving >= 2 && fen.LocalBirth);
                        Assert.InRange(snapshot.Tick, 3000UL, 18000UL);
                        Assert.True(actions >= 10);
                        output.WriteLine($"{route} cleared in {snapshot.Tick} cycles with {actions} field controls."
                            + (timed ? $" Normal play time {clock.Elapsed.TotalSeconds:0.0}s." : ""));
                        if (timed && Environment.GetEnvironmentVariable("DARWINBOTS_SHOWCASE_DIR") is { Length: > 0 } folder)
                            File.WriteAllText(Path.Combine(folder, $"timed-fen-{route}.txt"),
                                $"{route} cleared in {snapshot.Tick} cycles with {actions} field controls, {clock.Elapsed.TotalSeconds:F1}s.");
                        if (timed) Assert.InRange(clock.Elapsed, TimeSpan.FromMinutes(10), TimeSpan.FromHours(1));
                        await Click(window, "CampaignListButton");
                        var next = Assert.Single(window.OwnedWindows.OfType<CampaignLobbyWindow>());
                        Assert.Equal("Back to results", next.BackToPond.Content);
                        Assert.Equal("The Nursery", next.MissionTitle.Text);
                        await Click(next, "BackToPond");
                        Assert.True(window.CampaignListButton.IsEffectivelyVisible);
                        return;
                    }

                    async Task Act(string name)
                    {
                        try
                        {
                            await Click(window, name);
                        }
                        catch (OperationCanceledException)
                        {
                            var button = Named<Button>(window, name);
                            var point = new Rect(RenderedSliderInput.LayoutOrigin(window, button), button.Bounds.Size).Center;
                            var hit = window.InputHitTest(point) as Visual;
                            var path = hit?.GetSelfAndVisualAncestors().OfType<Control>().Select(c => c.Name ?? c.GetType().Name) ?? [];
                            PondPlayRenderedTests.Capture(window, $"16-fen-{route}-blocked");
                            Assert.Fail($"At {snapshot.Tick}, {name} ({button.Content}) visible={button.IsEffectivelyVisible} "
                                + $"enabled={button.IsEffectivelyEnabled} at {point} hit {string.Join("/", path)}. "
                                + $"{model.Status} · {window.Hud.Notice.Text} · {session.LatestSnapshot.CampaignProgress}");
                        }
                        actions++;
                    }

                    switch (fen.Phase)
                    {
                        case "launch":
                            await WaitFor(() => Named<ComboBox>(window, "FenDonorSelector").ItemCount >= 2);
                            await Act(route == "south" ? "FenSecondaryButton" : "FenPrimaryButton");
                            await WaitFor(() => session.LatestSnapshot.CampaignProgress?.Fen?.Phase == "crossing");
                            previousDistance = null;
                            break;
                        case "station":
                            if (fen.RefuelAvailable)
                            {
                                await Act("FenPrimaryButton");
                                await WaitFor(() => session.LatestSnapshot.CampaignProgress?.Fen?.RefuelAvailable == false);
                            }
                            await Act("CampaignContinueButton");
                            await WaitFor(() => session.LatestSnapshot.CampaignProgress?.Fen?.Phase == "final_reach");
                            previousDistance = null;
                            break;
                        case "arrival":
                            await Act("CampaignContinueButton");
                            await WaitFor(() => session.LatestSnapshot.CampaignProgress?.Fen?.Phase == "cultivate");
                            break;
                        case "crossing" or "final_reach":
                            if (previousDistance is { } previous && previous - fen.Distance < 28 && fen.Trims > 0)
                            {
                                await Act("FenPrimaryButton");
                                await WaitFor(() => session.LatestSnapshot.CampaignProgress?.Fen?.Trims < fen.Trims);
                            }
                            previousDistance = fen.Distance;
                            break;
                        case "cultivate":
                            // The collector fills while players are aiming. Its state must never
                            // shift Treat, even when a bank runs out of cartridges.
                            await WaitFor(() => window.FenActions.IsEffectivelyVisible);
                            window.UpdateLayout();
                            Assert.Equal(fen.LampEast, window.FenPrimaryButton.IsEnabled);
                            Assert.NotEqual(fen.LampEast, window.FenSecondaryButton.IsEnabled);
                            var position = RenderedSliderInput.LayoutOrigin(window, window.FenTreatButton);
                            if (treatmentPosition is { } original)
                                Assert.Equal(original, position);
                            else
                                treatmentPosition = position;
                            var charge = fen.LampEast ? fen.EastCharge : fen.WestCharge;
                            var available = fen.LampEast ? fen.EastAvailable : fen.WestAvailable;
                            var living = fen.LampEast ? fen.EastLiving : fen.WestLiving;
                            var shipped = fen.LampEast ? fen.EastCrates : fen.WestCrates;
                            var draw = fen.LampEast ? fen.EastDrawSize : fen.WestDrawSize;
                            var pigment = fen.LampEast ? fen.EastPigment : fen.WestPigment;
                            var doses = fen.LampEast ? fen.EastTreatments : fen.WestTreatments;
                            if (pigment < 280 && doses < fen.TreatmentLimit && available >= fen.TreatmentCost)
                            {
                                await Act("FenTreatButton");
                                try
                                {
                                    await WaitFor(() => session.LatestSnapshot.CampaignProgress?.Fen is { } updated
                                        && (fen.LampEast ? updated.EastTreatments > fen.EastTreatments
                                            : updated.WestTreatments > fen.WestTreatments));
                                }
                                catch (OperationCanceledException)
                                {
                                    Assert.Fail($"Treatment at {snapshot.Tick} on {(fen.LampEast ? "east" : "west")} failed. "
                                        + $"{window.Hud.Notice.Text} · {model.Status} · {session.LatestSnapshot.CampaignProgress}");
                                }
                                break;
                            }
                            if (shipped < fen.CratesPerBank && draw > 0 && charge >= draw
                                && available >= draw
                                && (!fen.LampEast || fen.LocalBirth && living >= 2))
                            {
                                await Act("FenExportButton");
                                await WaitFor(() => session.LatestSnapshot.CampaignProgress?.Fen is { } updated
                                    && (updated.WestCharge < fen.WestCharge || updated.EastCharge < fen.EastCharge));
                                break;
                            }
                            var lightWest = fen.EastCrates == fen.CratesPerBank && fen.WestCrates < fen.CratesPerBank;
                            if (fen.WestCrates < fen.CratesPerBank && fen.EastCrates < fen.CratesPerBank)
                                lightWest = (snapshot.Tick / 120) % 2 == 0;
                            if (fen.WestCrates == fen.CratesPerBank && fen.WestReserve < 2700) lightWest = true;
                            if (fen.EastCrates == fen.CratesPerBank && fen.EastReserve < 2200) lightWest = false;
                            if (lightWest == fen.LampEast && snapshot.Tick >= lastLampChange + 60)
                            {
                                await Act(lightWest ? "FenPrimaryButton" : "FenSecondaryButton");
                                await WaitFor(() => session.LatestSnapshot.CampaignProgress?.Fen?.LampEast == !lightWest);
                                lastLampChange = snapshot.Tick;
                            }
                            break;
                    }

                    var before = session.LatestSnapshot.Tick;
                    if (live)
                    {
                        await WaitFor(() => session.LatestSnapshot.Tick >= before + 40
                            || session.LatestSnapshot.CampaignProgress is { Status: not "running" }, TimeSpan.FromSeconds(24));
                    }
                    else
                    {
                        if (window.Hud.PlayLabel.Text == "Pause" && window.Hud.PlayPause.IsEnabled)
                            RenderedSliderInput.Click(window, window.Hud.PlayPause);
                        await session.StepAsync(40);
                    }
                }
                Assert.Fail("The Divided Fen did not reach a terminal result.");
            }
            finally
            {
                foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
                typeof(MainWindow).GetField("_skipLastExitCheckpoint", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(window, true);
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static async Task Click(Window window, string name)
    {
        var button = Named<Button>(window, name);
        Point point = default;
        await WaitFor(() =>
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            if (!button.IsEffectivelyVisible || !button.IsEffectivelyEnabled) return false;
            point = new Rect(RenderedSliderInput.LayoutOrigin(window, button), button.Bounds.Size).Center;
            window.MouseMove(point, RawInputModifiers.None);
            return window.InputHitTest(point) is Visual hit
                && (ReferenceEquals(button, hit) || button.IsVisualAncestorOf(hit));
        });
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task WaitFor(Func<bool> predicate, TimeSpan? limit = null)
    {
        using var timeout = new CancellationTokenSource(limit ?? TimeSpan.FromSeconds(12));
        while (!predicate()) await Task.Delay(20, timeout.Token);
    }

    private static T Named<T>(Window window, string name) where T : Control =>
        Assert.IsType<T>(window.FindControl<T>(name));
}
