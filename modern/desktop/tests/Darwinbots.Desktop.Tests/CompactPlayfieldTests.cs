using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class CompactPlayfieldTests
{
    [Fact]
    public async Task NewPlayerCanPlayPauseInspectAndFindLabDetailsWithoutLosingTheWorld()
    {
        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var setup = new WorldSetupOptions
            {
                Backend = "Cpu", Seed = 19, TicksPerUpdate = 1, PopulationCapacity = 12,
                Species = [new("Blue starter", "start stop", false, 0xff239ac0, 1, 1000, 0, false, 0)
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
                Assert.False(inspect.IsEnabled);
                var cell = view.TranslatePoint(new Point(view.Bounds.Width / 2, view.Bounds.Height / 2), window)!.Value;
                window.MouseDown(cell, MouseButton.Left, RawInputModifiers.None);
                window.MouseUp(cell, MouseButton.Left, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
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

    private static async Task Until(Func<bool> completed)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        while (!completed()) await Task.Delay(8, timeout.Token);
    }
}
