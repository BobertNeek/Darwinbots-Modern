using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class PlaySelectionRenderedTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NativeCellAndPlantStaySelectedWhilePlayHidesOnlyTheLabReadouts(bool classic)
    {
        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var profile = Directory.CreateTempSubdirectory("db2-play-selection-");
            var setup = new WorldSetupOptions
            {
                Backend = "Cpu", Seed = 113, WorldWidth = 1600, WorldHeight = 1000,
                PopulationCapacity = 12, FixedBotRadii = true, BrownianMotion = 0,
                GlobalSettings = new() { Main = new() { OldColors = classic } },
                Species =
                [
                    new("Blue starter", "start stop", false, 0xff239ac0, 1, 1000, 0, false, 0)
                    { Placement = new(SpeciesPlacementMode.Fixed, 480, 500) },
                    new("Green starter", "start stop", true, 0xff75b57c, 1, 1000, 0, false, 0)
                    { Placement = new(SpeciesPlacementMode.Fixed, 1120, 500) },
                ],
            };
            var window = new MainWindow([], setup, NativeEngineClientFactory.Instance, new AvaloniaDesktopStorageService(profile.FullName))
                { WindowState = WindowState.Normal, Width = 720, Height = 520 };
            var model = Assert.IsType<MainWindowViewModel>(window.DataContext);
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            model.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(model.Status) && model.Status.StartsWith("WORLD READY", StringComparison.Ordinal))
                    ready.TrySetResult();
            };
            try
            {
                window.Show();
                await ready.Task.WaitAsync(TimeSpan.FromSeconds(12));
                var viewport = Named<WorldViewport>("Viewport");
                var lab = Named<ToggleButton>("LabDetailsToggle");
                var caption = Named<TextBlock>("CompactPlayGuide");
                var session = Assert.IsType<SimulationSession>(typeof(MainWindow)
                    .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window));
                var initial = session.LatestSnapshot;
                var originalBytes = await session.SaveAsync();
                var style = classic ? "classic" : "remaster";
                Assert.Equal(2, initial.Population);
                Assert.NotNull(initial.NativeCycle);
                Assert.Equal(classic, viewport.OldColors);
                SetReadouts(true, true, true);
                window.UpdateLayout();
                Assert.InRange(viewport.Bounds.Height, 340, 520);
                Assert.NotEqual(true, lab.IsChecked);
                Click(.5, .24);
                Assert.Null(model.SelectedKey);
                var unselected = Capture();

                Click(.30, .50);
                var animal = Assert.IsType<OrganismSnapshot>(model.SelectedOrganism);
                Assert.False(animal.Vegetable);
                Assert.Equal("Cell · Blue starter", caption.Text);
                var playAnimal = Capture($"{style}-play-animal.png");
                Assert.True(Changed(unselected, playAnimal) >= 15, "The actually selected animal lost its visible rim.");
                AssertPlayReadoutsHidden(playAnimal);

                Click(.70, .50);
                var plant = Assert.IsType<OrganismSnapshot>(model.SelectedOrganism);
                Assert.True(plant.Vegetable);
                Assert.Equal("Plant · Green starter", caption.Text);
                var selected = model.SelectedKey;
                var playPlant = Capture($"{style}-play-plant.png");
                Assert.True(Changed(unselected, playPlant) >= 15, "The actually selected plant lost its visible rim.");
                AssertPlayReadoutsHidden(playPlant);

                // Exercise the actual optional panel; no automatic mode switch
                // is substituted for pressing the visible keyboard control.
                Assert.True(lab.Focus());
                RenderedSliderInput.Press(window, Key.Space, PhysicalKey.Space);
                Assert.True(lab.IsChecked);
                Assert.False(caption.IsEffectivelyVisible);
                Assert.Equal(selected, model.SelectedKey);
                var labPlant = Capture($"{style}-lab-plant.png");
                AssertReadoutsStillRender(labPlant);

                // A narrower Play view must not overwrite deliberate Lab choices.
                SetReadouts(false, true, false);
                RenderedSliderInput.Click(window, lab);
                Assert.False(viewport.ShowSelectedVision || viewport.ShowResourceGauges);
                Assert.True(viewport.ShowMovementVectors);
                Assert.Equal("Plant · Green starter", caption.Text);
                Assert.Equal(0, Changed(playPlant, Capture($"{style}-play-return.png")));

                // Resizing the same live paused world restores the complete wide
                // visualization without losing either the selected cell or style.
                window.Width = 1080;
                window.UpdateLayout();
                await Until(() => !lab.IsEffectivelyVisible);
                Assert.Equal(selected, model.SelectedKey);
                Assert.Equal(classic, viewport.OldColors);
                Assert.False(viewport.ShowSelectedVision || viewport.ShowResourceGauges);
                SetReadouts(true, true, true);
                AssertReadoutsStillRender(Capture($"{style}-wide-plant.png"));
                Assert.Equal(initial.NativeCycle, session.LatestSnapshot.NativeCycle);
                Assert.Equal(originalBytes, await session.SaveAsync());
            }
            finally
            {
                typeof(MainWindow).GetField("_skipLastExitCheckpoint", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(window, true);
                window.Close();
                profile.Delete(recursive: true);
            }

            T Named<T>(string name) where T : Control => Assert.IsType<T>(window.FindControl<T>(name));

            void Click(double x, double y)
            {
                var viewport = Named<WorldViewport>("Viewport");
                var target = viewport.TranslatePoint(new Point(viewport.Bounds.Width * x, viewport.Bounds.Height * y), window)!.Value;
                Assert.Same(viewport, window.InputHitTest(target));
                window.MouseDown(target, MouseButton.Left, RawInputModifiers.None);
                window.MouseUp(target, MouseButton.Left, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
            }

            void SetReadouts(bool vision, bool movement, bool gauges)
            {
                var viewport = Named<WorldViewport>("Viewport");
                viewport.ShowSelectedVision = vision;
                viewport.ShowMovementVectors = movement;
                viewport.ShowResourceGauges = gauges;
            }

            void AssertPlayReadoutsHidden(Pixels play)
            {
                SetReadouts(false, false, false);
                Assert.Equal(0, Changed(play, Capture()));
                SetReadouts(true, true, true);
            }

            void AssertReadoutsStillRender(Pixels withReadouts)
            {
                SetReadouts(false, false, false);
                var quiet = Capture();
                Assert.True(Changed(withReadouts, quiet) > 100, "The existing inspector no longer draws.");
                SetReadouts(true, false, false);
                Assert.True(Changed(quiet, Capture()) > 70, "Lab vision sectors stopped rendering.");
                SetReadouts(false, false, true);
                Assert.True(Changed(quiet, Capture()) > 25, "Lab resource gauges stopped rendering.");
                SetReadouts(true, true, true);
            }

            Pixels Capture(string? name = null)
            {
                var viewport = Named<WorldViewport>("Viewport");
                window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                using var frame = Assert.IsAssignableFrom<Bitmap>(window.CaptureRenderedFrame());
                if (name is not null && Environment.GetEnvironmentVariable("DARWINBOTS_GUI_AUDIT_DIR") is { Length: > 0 } folder)
                {
                    Directory.CreateDirectory(folder);
                    frame.Save(Path.Combine(folder, name), new PngBitmapEncoderOptions());
                }
                var origin = viewport.TranslatePoint(default, window)!.Value;
                // Exclude the surrounding chrome and top-right camera controls.
                var x = (int)origin.X + 28;
                var y = (int)origin.Y + 47;
                var width = (int)viewport.Bounds.Width - 56;
                var height = (int)viewport.Bounds.Height - 55;
                using var rgba = new WriteableBitmap(frame.PixelSize, frame.Dpi, PixelFormat.Rgba8888, AlphaFormat.Unpremul);
                using var locked = rgba.Lock();
                frame.CopyPixels(locked);
                var crop = new byte[width * height * 4];
                for (var row = 0; row < height; row++)
                    Marshal.Copy(locked.Address + (y + row) * locked.RowBytes + x * 4, crop, row * width * 4, width * 4);
                return new(crop);
            }
        }, CancellationToken.None);
    }

    private sealed record Pixels(byte[] Crop);

    private static int Changed(Pixels a, Pixels b)
    {
        Assert.Equal(a.Crop.Length, b.Crop.Length);
        var changed = 0;
        for (var i = 0; i < a.Crop.Length; i += 4)
            if (!a.Crop.AsSpan(i, 3).SequenceEqual(b.Crop.AsSpan(i, 3))) changed++;
        return changed;
    }

    private static async Task Until(Func<bool> predicate)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        while (!predicate()) await Task.Delay(8, timeout.Token);
    }
}
