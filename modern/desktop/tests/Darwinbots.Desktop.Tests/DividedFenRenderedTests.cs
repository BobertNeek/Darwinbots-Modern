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
    [Fact]
    public async Task SouthRouteExportsFourSamplesFromTwoLivingColonies()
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
                window.Show();
                var model = Assert.IsType<MainWindowViewModel>(window.DataContext);
                await WaitFor(() => model.Status.StartsWith("WORLD READY", StringComparison.Ordinal));
                var session = Assert.IsType<SimulationSession>(typeof(MainWindow)
                    .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window));
                await Click(window, "CampaignPondButton");
                var lobby = Assert.Single(window.OwnedWindows.OfType<CampaignLobbyWindow>());
                for (var item = 0; item < 3; item++)
                    RenderedSliderInput.Press(lobby, Key.Down, PhysicalKey.ArrowDown);
                Assert.Equal("The Divided Fen", Named<TextBlock>(lobby, "MissionTitle").Text);
                await Click(lobby, "StartMission");
                await WaitFor(() => window.OwnedWindows.OfType<BotWorkshopWindow>().Any(w => w.IsVisible));
                var workshop = Assert.Single(window.OwnedWindows.OfType<BotWorkshopWindow>(), w => w.IsVisible);
                Named<ComboBox>(workshop, "StyleSelector").SelectedIndex = (int)FounderStyle.Roamer;
                Named<Slider>(workshop, "SplitSlider").Value = 4650;
                Named<Slider>(workshop, "OffspringShareSlider").Value = 15;
                RenderedSliderInput.Click(workshop, Assert.Single(
                    workshop.GetVisualDescendants().OfType<CheckBox>(), item => item.Name == "CruiseInclude"));
                Assert.Single(workshop.GetVisualDescendants().OfType<SettingSlider>(),
                    item => item.Name == "CruiseThrust").Value = 30;
                await Click(workshop, "ReleaseButton");
                await WaitFor(() => session.LatestSnapshot.CampaignProgress?.Fen?.Phase == "source" && !workshop.IsVisible);

                var timed = Environment.GetEnvironmentVariable("DARWINBOTS_TIMED_FEN") == "1";
                var clock = Stopwatch.StartNew();
                if (timed) await Click(window, "RunButton");
                var actions = 0;
                double? previousDistance = null;
                var lastLampChange = 0UL;
                for (var sample = 0; sample < 440; sample++)
                {
                    var snapshot = session.LatestSnapshot;
                    var progress = Assert.IsType<CampaignProgress>(snapshot.CampaignProgress);
                    var fen = Assert.IsType<DividedFenProgress>(progress.Fen);
                    if (progress.IsFinished)
                    {
                        Assert.True(progress.Status == "won", $"{fen.Phase} at {snapshot.Tick}: {progress.Reason}");
                        Assert.Equal(2, fen.WestCrates);
                        Assert.Equal(2, fen.EastCrates);
                        Assert.True(fen.WestLiving >= 3 && fen.EastLiving >= 2 && fen.LocalBirth);
                        Assert.InRange(snapshot.Tick, 3000UL, 18000UL);
                        Assert.True(actions >= 10);
                        output.WriteLine($"South cleared in {snapshot.Tick} cycles with {actions} field controls."
                            + (timed ? $" Normal play time {clock.Elapsed.TotalSeconds:0.0}s." : ""));
                        if (timed) Assert.InRange(clock.Elapsed, TimeSpan.FromMinutes(10), TimeSpan.FromHours(1));
                        return;
                    }

                    async Task Act(string name)
                    {
                        await Click(window, name);
                        actions++;
                    }

                    switch (fen.Phase)
                    {
                        case "launch":
                            await WaitFor(() => Named<ComboBox>(window, "FenDonorSelector").ItemCount >= 2);
                            await Act("FenSecondaryButton");
                            await WaitFor(() => session.LatestSnapshot.CampaignProgress?.Fen?.Phase == "crossing");
                            previousDistance = null;
                            break;
                        case "station":
                            await Act("FenPrimaryButton");
                            await WaitFor(() => session.LatestSnapshot.CampaignProgress?.Fen?.RefuelAvailable == false);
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
                            var charge = fen.LampEast ? fen.EastCharge : fen.WestCharge;
                            var reserve = fen.LampEast ? fen.EastReserve : fen.WestReserve;
                            var living = fen.LampEast ? fen.EastLiving : fen.WestLiving;
                            var shipped = fen.LampEast ? fen.EastCrates : fen.WestCrates;
                            var draw = fen.LampEast ? fen.EastDrawSize : fen.WestDrawSize;
                            var pigment = fen.LampEast ? fen.EastPigment : fen.WestPigment;
                            var doses = fen.LampEast ? fen.EastTreatments : fen.WestTreatments;
                            if (pigment < 280 && doses < fen.TreatmentLimit && reserve >= fen.TreatmentCost + (ulong)living * 240)
                            {
                                await Act("FenTreatButton");
                                await WaitFor(() => session.LatestSnapshot.CampaignProgress?.Fen is { } updated
                                    && (updated.WestTreatments > fen.WestTreatments || updated.EastTreatments > fen.EastTreatments));
                                break;
                            }
                            if (shipped < fen.CratesPerBank && draw > 0 && charge >= draw
                                && reserve >= charge + (ulong)living * 240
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
                    if (timed)
                    {
                        await WaitFor(() => session.LatestSnapshot.Tick >= before + 40
                            || session.LatestSnapshot.CampaignProgress is { Status: not "running" }, TimeSpan.FromSeconds(24));
                    }
                    else
                    {
                        if (session.LatestSnapshot.CampaignProgress?.Status == "running" && sample > 7)
                            await Click(window, "PauseButton");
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
            if (!button.IsEffectivelyVisible) return false;
            point = new Rect(RenderedSliderInput.LayoutOrigin(window, button), button.Bounds.Size).Center;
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
