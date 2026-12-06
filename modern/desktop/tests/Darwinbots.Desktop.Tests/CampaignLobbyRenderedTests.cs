using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;
using Xunit.Abstractions;

namespace Darwinbots.Desktop.Tests;

public sealed class CampaignLobbyRenderedTests(ITestOutputHelper output)
{
    [Fact]
    public async Task NurseryUsesPondTimeAndLetsThePlayerRunTheBlackoutAndRecovery()
    {
        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var options = new WorldSetupOptions
            {
                Backend = "Cpu", Seed = 515, PreferPondView = true,
                Species = [new("Control", "start stop end", false, 0xff57b6df, 1, 4_000, 0, false, 0)],
            };
            var window = new MainWindow([], options, NativeEngineClientFactory.Instance, new AuditStorageService())
            {
                WindowState = WindowState.Normal, Width = 720, Height = 520,
            };
            try
            {
                window.Show();
                var model = Assert.IsType<MainWindowViewModel>(window.DataContext);
                await WaitFor(() => model.Status.StartsWith("WORLD READY", StringComparison.Ordinal));
                var session = Assert.IsType<SimulationSession>(typeof(MainWindow)
                    .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window));
                RenderedSliderInput.Click(window, Named<Button>(window, "CampaignPondButton"));
                var lobby = Assert.Single(window.OwnedWindows.OfType<CampaignLobbyWindow>());
                RenderedSliderInput.Click(lobby, Named<Button>(lobby, "StartMission"));
                await WaitFor(() => window.OwnedWindows.OfType<BotWorkshopWindow>().Any(draft => draft.IsVisible));
                var workshop = Assert.Single(window.OwnedWindows.OfType<BotWorkshopWindow>(), draft => draft.IsVisible);
                Named<ComboBox>(workshop, "StyleSelector").SelectedIndex = (int)FounderStyle.Roamer;
                Named<Slider>(workshop, "SplitSlider").Value = 4_650;
                Named<Slider>(workshop, "OffspringShareSlider").Value = 15;
                var cruise = Assert.Single(workshop.GetVisualDescendants().OfType<CheckBox>(), control => control.Name == "CruiseInclude");
                RenderedSliderInput.Click(workshop, cruise);
                Assert.Single(workshop.GetVisualDescendants().OfType<SettingSlider>(), control => control.Name == "CruiseThrust").Value = 30;
                RenderedSliderInput.Click(workshop, Named<Button>(workshop, "ReleaseButton"));
                await WaitFor(() => session.LatestSnapshot.CampaignProgress?.Culture?.Phase == "establish" && !workshop.IsVisible);

                var timed = Environment.GetEnvironmentVariable("DARWINBOTS_TIMED_CAMPAIGN") == "1";
                var elapsed = Stopwatch.StartNew();
                RenderedSliderInput.Click(window, Named<Button>(window, "RunButton"));
                await WaitFor(() => session.LatestSnapshot.Tick > 0);
                var before = session.LatestSnapshot.Tick;
                await Task.Delay(440);
                Assert.InRange(session.LatestSnapshot.Tick - before, 0UL, 4UL);

                async Task FinishStage(Func<bool> done)
                {
                    if (timed)
                        await WaitFor(done, TimeSpan.FromMinutes(3));
                    else
                    {
                        RenderedSliderInput.Click(window, Named<Button>(window, "PauseButton"));
                        for (var batch = 0; batch < 40 && !done() && session.LatestSnapshot.CampaignProgress?.IsFinished != true; batch++)
                            await session.StepAsync(30);
                        await WaitFor(done);
                    }
                }

                async Task ClickStageAction(Button button)
                {
                    Point position = default;
                    await WaitFor(() =>
                    {
                        Dispatcher.UIThread.RunJobs();
                        window.UpdateLayout();
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                        position = new Rect(RenderedSliderInput.LayoutOrigin(window, button), button.Bounds.Size).Center;
                        return window.InputHitTest(position) is Visual hit
                            && (ReferenceEquals(button, hit) || button.IsVisualAncestorOf(hit));
                    });
                    window.MouseDown(position, MouseButton.Left, RawInputModifiers.None);
                    window.MouseUp(position, MouseButton.Left, RawInputModifiers.None);
                    Dispatcher.UIThread.RunJobs();
                }

                var begin = Named<Button>(window, "CampaignContinueButton");
                await FinishStage(() => Equals(begin.Content, "Begin blackout") && begin.IsVisible);
                await ClickStageAction(begin);
                await WaitFor(() => session.LatestSnapshot.CampaignProgress?.Culture?.Phase == "blackout");
                await FinishStage(() => Equals(begin.Content, "Restore the light") && begin.IsVisible);
                await ClickStageAction(begin);
                await WaitFor(() => session.LatestSnapshot.CampaignProgress?.Culture?.Phase == "recovery");
                await FinishStage(() => session.LatestSnapshot.CampaignProgress?.IsFinished == true);
                Assert.Equal("won", session.LatestSnapshot.CampaignProgress?.Status);
                if (timed)
                {
                    output.WriteLine($"Nursery victory after {elapsed.Elapsed.TotalSeconds:0.0}s at the live pond speed.");
                    Assert.InRange(elapsed.Elapsed, TimeSpan.FromMinutes(1.8), TimeSpan.FromMinutes(4));
                }
                await ClickStageAction(Named<Button>(window, "CampaignReviseButton"));
                await WaitFor(() => window.OwnedWindows.OfType<BotWorkshopWindow>().Any(draft => draft.IsVisible));
                var refit = Assert.Single(window.OwnedWindows.OfType<BotWorkshopWindow>(), draft => draft.IsVisible);
                Assert.Equal(4_650, Named<Slider>(refit, "SplitSlider").Value);
                Assert.Equal(15, Named<Slider>(refit, "OffspringShareSlider").Value);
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

    private static async Task WaitFor(Func<bool> condition, TimeSpan? limit = null)
    {
        using var timeout = new CancellationTokenSource(limit ?? TimeSpan.FromSeconds(12));
        while (!condition()) await Task.Delay(20, timeout.Token);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    public async Task BrowseCampaignFromCompactPondAndReturnWithFocus(double scale)
    {
        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var setup = new WorldSetupOptions
            {
                Backend = "Cpu", Seed = 515, PreferPondView = true, PopulationCapacity = 12,
                Species = [new("Control colony", "start stop", false, 0xff57b6df, 1, 4_000, 0, false, 0)],
            };
            var window = new MainWindow([], setup, NativeEngineClientFactory.Instance, new AuditStorageService())
            {
                WindowState = WindowState.Normal,
                Width = 720,
                Height = 520,
            };
            try
            {
                window.SetRenderScaling(scale);
                window.Show();
                var model = Assert.IsType<MainWindowViewModel>(window.DataContext);
                for (var i = 0; i < 300 && !model.Status.StartsWith("WORLD READY", StringComparison.Ordinal); i++)
                    await Task.Delay(15);
                Assert.StartsWith("WORLD READY", model.Status);
                var entry = Named<Button>(window, "CampaignPondButton");
                RenderedSliderInput.Click(window, entry);
                var lobby = Assert.Single(window.OwnedWindows.OfType<CampaignLobbyWindow>());
                lobby.SetRenderScaling(scale);
                lobby.UpdateLayout();
                var list = Named<ListBox>(lobby, "MissionList");
                Assert.Equal(6, list.ItemCount);
                var startMission = Named<Button>(lobby, "StartMission");
                Assert.Equal("The Nursery", Named<TextBlock>(lobby, "MissionTitle").Text);
                Assert.True(startMission.IsEnabled);
                Assert.Same(list.SelectedItem, lobby.FocusManager!.GetFocusedElement());

                RenderedSliderInput.Press(lobby, Key.Down, PhysicalKey.ArrowDown);
                Assert.Equal("The Cannibal Problem", Named<TextBlock>(lobby, "MissionTitle").Text);
                Assert.True(startMission.IsEnabled);
                RenderedSliderInput.Press(lobby, Key.Down, PhysicalKey.ArrowDown);
                Assert.Equal("The Armored Leviathan", Named<TextBlock>(lobby, "MissionTitle").Text);
                Assert.True(startMission.IsEnabled);
                RenderedSliderInput.Press(lobby, Key.Down, PhysicalKey.ArrowDown);
                Assert.Equal("Pandemic", Named<TextBlock>(lobby, "MissionTitle").Text);
                Assert.True(startMission.IsEnabled);
                RenderedSliderInput.Press(lobby, Key.Down, PhysicalKey.ArrowDown);
                Assert.Equal("Symbiosis (Multibot)", Named<TextBlock>(lobby, "MissionTitle").Text);
                Assert.True(startMission.IsEnabled);
                RenderedSliderInput.Press(lobby, Key.Down, PhysicalKey.ArrowDown);
                Assert.Equal("The Divided Fen", Named<TextBlock>(lobby, "MissionTitle").Text);
                Assert.True(startMission.IsEnabled);

                if (Environment.GetEnvironmentVariable("DARWINBOTS_GUI_AUDIT_DIR") is { Length: > 0 } directory)
                {
                    Directory.CreateDirectory(directory);
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    using var frame = Assert.IsAssignableFrom<Bitmap>(lobby.CaptureRenderedFrame());
                    frame.Save(Path.Combine(directory, scale == 1.0 ? "campaign-100.png" : "campaign-150.png"),
                        new PngBitmapEncoderOptions());
                }

                RenderedSliderInput.Press(lobby, Key.Escape, PhysicalKey.Escape);
                Assert.False(lobby.IsVisible);
                Assert.Same(entry, window.FocusManager?.GetFocusedElement());
            }
            finally
            {
                foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static T Named<T>(Window window, string name) where T : Control =>
        Assert.IsType<T>(window.FindControl<T>(name));
}
