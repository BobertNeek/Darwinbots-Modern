using System.Reflection;
using Avalonia;
using Avalonia.Input;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class EvolutionPondRenderedTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SetupOpensAWorkingPondAndRunUsesActualSimulation(bool blank)
    {
        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var profile = Directory.CreateTempSubdirectory("db2-evolution-opening-");
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            Window? active = null;
            var setup = Assert.IsType<SetupWindow>(typeof(App)
                .GetMethod("CreateStartupWindow", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, [Array.Empty<string>(), storage, (Action<Window>)(window =>
                {
                    active = window;
                    window.WindowState = WindowState.Normal;
                    window.Width = 1000;
                    window.Height = 720;
                })]));
            setup.Width = 1000;
            setup.Height = 720;
            try
            {
                setup.Show();
                RenderedSliderInput.Click(setup, Named<RadioButton>(setup, blank ? "ZerobotMode" : "EvolutionMode"));
                var create = setup.FindControl<Button>("CreateWorldButton")
                    ?? throw new InvalidOperationException("Create button not found.");
                RenderedSliderInput.Click(setup, create);
                await Until(() => active is MainWindow, () => setup.FindControl<TextBlock>("SetupStatus")?.Text);
                var pond = Assert.IsType<MainWindow>(active);
                var model = Assert.IsType<MainWindowViewModel>(pond.DataContext);
                await Until(() => Named<Button>(pond, "RunButton").IsEnabled && model.Population > 0,
                    () => model.Status);
                var session = Assert.IsType<SimulationSession>(typeof(MainWindow)
                    .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(pond));
                if (blank)
                    await Until(() => session.LatestSnapshot.LocalMode is
                        { Kind: LocalModeKind.Zerobot, Status: LocalModeStatus.Running, CurrentRound: 1, MaximumCycles: 15_000 }
                        || Named<Border>(pond, "RecoveryPanel").IsVisible, () => model.Status);
                Assert.False(Named<Border>(pond, "RecoveryPanel").IsVisible, model.Status);
                Assert.Equal(blank ? 100 : 43, session.LatestSnapshot.Population);

                if (!blank)
                {
                    Assert.True(Named<ToggleButton>(pond, "LabDetailsToggle").IsEffectivelyVisible);
                    Assert.False(Named<Grid>(pond, "LabInstruments").IsEffectivelyVisible);
                    Assert.Contains("0 natural births", model.EvolutionSummary);
                }
                var start = session.LatestSnapshot.Tick;
                ClickDuringPlayback(pond, Named<Button>(pond, "RunButton"));
                await Until(() => session.LatestSnapshot.Tick > start && (blank
                    || (session.LatestSnapshot.Stats.SelfReproductions > 0
                        && session.LatestSnapshot.Organisms.Any(bot => bot.LineageGeneration > 0))),
                    () => $"{model.Status} · {model.EvolutionSummary}");
                ClickDuringPlayback(pond, Named<Button>(pond, "PauseButton"));
                Assert.False(Named<Border>(pond, "RecoveryPanel").IsVisible, model.Status);

                if (!blank)
                {
                    // One last batch can publish new children after the pause click.
                    await Until(() => model.Status == "PAUSED" && model.Tick == session.LatestSnapshot.Tick,
                        () => $"{model.Status} · displayed {model.Tick}, committed {session.LatestSnapshot.Tick}");
                    var current = session.LatestSnapshot;
                    model.ClearSelection();
                    var find = Named<Button>(pond, "FindOffspringButton");
                    Assert.Equal("Find newborn", find.Content);
                    var newborn = PhylogenyModel.LatestLivingChild(current);
                    Assert.NotNull(newborn);
                    RenderedSliderInput.Click(pond, find);
                    Assert.Equal(newborn, model.SelectedKey);
                    var parent = current.Organisms.First(bot =>
                        bot.Exists && !bot.IsCorpse && bot.Offspring > 0 && PhylogenyModel.LatestLivingChild(current, bot) is not null);
                    var child = PhylogenyModel.LatestLivingChild(current, parent);
                    model.Select(new OrganismKey(parent.Slot, parent.Generation));
                    Assert.Equal("Find offspring", find.Content);
                    Assert.True(model.CanFindOffspring);
                    SaveImage(pond, "evolution-pond.png");
                    RenderedSliderInput.Click(pond, find);
                    Assert.Equal(child, model.SelectedKey);
                    Assert.Contains("generation", model.EvolutionCell);
                }
                else SaveImage(pond, "zerobot-clean.png");
            }
            finally
            {
                if (active is MainWindow pond)
                {
                    typeof(MainWindow).GetField("_skipLastExitCheckpoint", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .SetValue(pond, true);
                    pond.Close();
                }
                if (setup.IsVisible) setup.Close();
                profile.Delete(recursive: true);
            }
        }, CancellationToken.None);
    }

    private static void ClickDuringPlayback(Window window, Button button)
    {
        window.UpdateLayout();
        var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
    }

    private static void SaveImage(Window pond, string name)
    {
        if (Environment.GetEnvironmentVariable("DB2_EVOLUTION_SHOTS") is not { Length: > 0 } directory) return;
        pond.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        using var frame = pond.CaptureRenderedFrame() ?? throw new InvalidOperationException("No pond frame.");
        using var output = File.Create(Path.Combine(directory, name));
        frame.Save(output, new PngBitmapEncoderOptions());
    }

    private static T Named<T>(Window window, string name) where T : Control =>
        Assert.IsType<T>(window.FindControl<T>(name));

    private static async Task Until(Func<bool> predicate, Func<string?> label)
    {
        for (var i = 0; i < 240 && !predicate(); ++i) await Task.Delay(25);
        Assert.True(predicate(), label());
    }
}
