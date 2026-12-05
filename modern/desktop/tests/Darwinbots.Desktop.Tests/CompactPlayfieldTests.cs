using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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

public sealed class CompactPlayfieldTests
{
    [Theory]
    [InlineData(false, "Cell")]
    [InlineData(true, "Plant")]
    public async Task NewPlayerCanPlayPauseInspectAndFindLabDetailsWithoutLosingTheWorld(bool plant, string role)
    {
        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var setup = new WorldSetupOptions
            {
                Backend = "Cpu", Seed = 19, TicksPerUpdate = 1, PopulationCapacity = 12,
                Species = [new("Blue starter", "start stop", plant, 0xff239ac0, 1, 1000, 0, false, 0)
                {
                    Placement = new(SpeciesPlacementMode.Center),
                }],
            };
            var window = new MainWindow([], setup, NativeEngineClientFactory.Instance, new AuditStorageService())
                { WindowState = WindowState.Normal, Width = 720, Height = 520 };
            try
            {
                var model = Assert.IsType<MainWindowViewModel>(window.DataContext);
                var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var moved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                model.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(model.Status) && model.Status.StartsWith("WORLD READY", StringComparison.Ordinal))
                        ready.TrySetResult();
                    if (e.PropertyName == nameof(model.Tick) && model.Tick > 0)
                        moved.TrySetResult();
                };
                window.Show();
                await ready.Task.WaitAsync(TimeSpan.FromSeconds(12));
                var view = Named<WorldViewport>("Viewport");
                var details = Named<ToggleButton>("LabDetailsToggle");
                var deck = Named<Grid>("LabInstruments");
                var seed = Named<TextBlock>("OpenedWorldSeed");
                var backend = Named<TextBlock>("ActiveComputeBackend");
                var inspect = Named<Button>("InspectCellButton");
                var play = Named<Button>("RunButton");
                var pause = Named<Button>("PauseButton");
                window.UpdateLayout();
                var playHeight = view.Bounds.Height;
                Assert.InRange(playHeight, 340, 520);
                Assert.True(details.IsEffectivelyVisible);
                Assert.NotEqual(true, details.IsChecked);
                Assert.Equal("Lab details", AutomationProperties.GetName(details));
                Assert.False(seed.IsEffectivelyVisible || backend.IsEffectivelyVisible || deck.IsEffectivelyVisible);
                Assert.Equal("Play", play.Content);
                Assert.Equal("Pause", pause.Content);
                Assert.Equal(1, model.Population);
                RenderedSliderInput.Click(window, play);
                Assert.Equal("RUNNING", model.Status);
                await moved.Task.WaitAsync(TimeSpan.FromSeconds(12));
                RenderedSliderInput.Click(window, pause);
                Assert.Equal("PAUSED", model.Status);

                // Select an actual native actor through the viewport, then open
                // the existing inspector through the primary beginner control.
                Point InWorld(double x, double y) => view.TranslatePoint(
                    new Point(view.Bounds.Width * x, view.Bounds.Height * y), window)!.Value;
                void ClickWorld(Point point)
                {
                    Assert.Same(view, window.InputHitTest(point));
                    window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
                    window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
                    Dispatcher.UIThread.RunJobs();
                }
                ClickWorld(InWorld(.2, .42)); // Clear the engine's normal initial selection.
                Assert.False(inspect.IsEnabled);
                ClickWorld(InWorld(.5, .5));
                var caption = Named<TextBlock>("CompactPlayGuide");
                Assert.True(caption.IsEffectivelyVisible);
                Assert.Equal($"{role} · Blue starter", caption.Text);
                Assert.Equal(caption.Text, AutomationProperties.GetName(caption));
                Assert.NotNull(model.SelectedKey);
                Assert.True(inspect.IsEnabled);
                RenderedSliderInput.Click(window, inspect);
                await Until(() => window.OwnedWindows.OfType<RobotDetailsWindow>().Any(w => w.IsVisible));
                window.OwnedWindows.OfType<RobotDetailsWindow>().Single(w => w.IsVisible).Close();
                var selected = model.SelectedKey;

                Assert.True(details.Focus());
                RenderedSliderInput.Press(window, Key.Space, PhysicalKey.Space);
                window.UpdateLayout();
                Assert.True(details.IsChecked);
                Assert.True(seed.IsEffectivelyVisible && backend.IsEffectivelyVisible && deck.IsEffectivelyVisible);
                Assert.Equal("Seed 19", seed.Text);
                Assert.Contains("CPU", backend.Text, StringComparison.Ordinal);
                Assert.InRange(playHeight - view.Bounds.Height, 232, 280);
                RenderedSliderInput.Click(window, details);
                window.UpdateLayout();
                Assert.False(deck.IsEffectivelyVisible);
                Assert.Equal(playHeight, view.Bounds.Height, precision: 2);
                Assert.Equal(selected, model.SelectedKey);
                Assert.Equal(1, model.Population);
            }
            finally
            {
                foreach (var owned in window.OwnedWindows.ToArray()) owned.Close();
                window.Close();
            }

            T Named<T>(string name) where T : Control => Assert.IsType<T>(window.FindControl<T>(name));
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NativeAutosaveRecoveryIsReachableInPlayAndLabAtMinimumSize(bool lab)
    {
        var profile = Directory.CreateTempSubdirectory("darwinbots-compact-recovery-");
        try
        {
            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                var storage = new AvaloniaDesktopStorageService(profile.FullName);
                var setup = new WorldSetupOptions
                {
                    Backend = "Cpu", Seed = 17, TicksPerUpdate = 1, PopulationCapacity = 12,
                    Species = [new("Recovery colony", "start stop", false, 0xff239ac0, 1, 1000, 0, false, 0)],
                    GlobalSettings = new() { Main = new() { SafeMode = true } },
                };
                var window = new MainWindow([], setup, NativeEngineClientFactory.Instance, storage)
                    { WindowState = WindowState.Normal, Width = 720, Height = 520 };
                try
                {
                    var model = Assert.IsType<MainWindowViewModel>(window.DataContext);
                    window.Show();
                    await Until(() => model.Status.StartsWith("WORLD READY", StringComparison.Ordinal));
                    if (lab) RenderedSliderInput.ShowLabDetails(window);
                    var session = Assert.IsType<SimulationSession>(typeof(MainWindow)
                        .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window));
                    await session.StepAsync(3);
                    var saved = await session.SaveAsync();
                    await storage.SaveAutosaveAsync(saved);
                    var path = Assert.IsType<string>(storage.FindLatestAutosave());
                    var savedCycle = session.LatestSnapshot.NativeCycle;
                    await session.StepAsync(2);
                    Assert.NotEqual(savedCycle, session.LatestSnapshot.NativeCycle);

                    // Start with real native bytes/state, inject only the
                    // condition which opens the existing recovery decision.
                    await (Task)typeof(MainWindow).GetMethod("HandleEngineErrorAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(window, [new IOException("Controlled recovery condition"), false])!;
                    // Hit testing reads committed visual state. Finish rendering the
                    // newly shown overlay before checking either input route.
                    window.UpdateLayout();
                    using var recoveryFrame = Assert.IsAssignableFrom<Bitmap>(window.CaptureRenderedFrame());
                    var restore = Assert.IsType<Button>(window.FindControl<Button>("RecoveryRecoverButton"));
                    var ignore = Assert.IsType<Button>(window.FindControl<Button>("RecoveryIgnoreButton"));
                    foreach (var button in new[] { restore, ignore })
                    {
                        RenderedSliderInput.Reveal(window, button);
                        var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
                        var hit = Assert.IsAssignableFrom<Visual>(window.InputHitTest(center));
                        Assert.True(ReferenceEquals(button, hit) || button.IsVisualAncestorOf(hit),
                            $"The recovery window or its parent clipped {button.Name}; got {hit}.");
                    }

                    Assert.Same(restore, window.FocusManager?.GetFocusedElement());
                    if (lab) RenderedSliderInput.Press(window, Key.Space, PhysicalKey.Space);
                    else RenderedSliderInput.Click(window, restore);
                    await Until(() => model.Status.StartsWith("RECOVERED", StringComparison.Ordinal));
                    Assert.Equal(savedCycle, model.NativeCycle);
                    Assert.False(restore.IsEffectivelyVisible);
                    Assert.Equal(saved, await File.ReadAllBytesAsync(path));
                    Assert.Equal(lab, window.FindControl<ToggleButton>("LabDetailsToggle")!.IsChecked == true);
                }
                finally
                {
                    typeof(MainWindow).GetField("_skipLastExitCheckpoint", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .SetValue(window, true);
                    window.Close();
                }
            }, CancellationToken.None);
        }
        finally { profile.Delete(recursive: true); }
    }

    private static async Task Until(Func<bool> completed)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        while (!completed()) await Task.Delay(8, timeout.Token);
    }
}
