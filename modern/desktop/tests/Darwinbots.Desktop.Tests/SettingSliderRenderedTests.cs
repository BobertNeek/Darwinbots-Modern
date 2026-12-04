using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class SettingSliderRenderedTests
{
    [Theory]
    [InlineData(777, 999, 47)]
    [InlineData(16001.5, 33002.25, 1009)]
    public async Task ImportedWorldRemainsExactUntilItsSliderIsEdited(float width, float height, int population)
    {
        var storage = new SettingsWorkflowStorage { SettingsToOpen = new DesktopSettings
            { Backend = "Cpu", Seed = ulong.MaxValue, WorldWidth = width, WorldHeight = height, OrganismCapacity = population, TicksPerUpdate = 13 } };
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var window = new SetupWindow(storage) { WindowState = WindowState.Normal, Width = 1080, Height = 720 };
            try
            {
                window.Show();
                Press(window, "LoadSettingsButton");
                var size = window.FindControl<SettingSlider>("WorldWidth")!;
                var speed = window.FindControl<PlaybackSlider>("Speed")!;
                Assert.Equal((decimal)width, size.Value);
                Assert.Equal(13u, speed.Ticks);
                Redraw(window);
                if (width == 777 && Environment.GetEnvironmentVariable("DARWINBOTS_GUI_AUDIT_DIR") is { Length: > 0 } imageDir)
                {
                    using var image = Assert.IsAssignableFrom<Bitmap>(window.CaptureRenderedFrame());
                    image.Save(Path.Combine(imageDir, "world-setting-sliders.png"));
                }
                Assert.Equal("13×", speed.Caption);
                var display = Part<Button>(size, "SettingReadout");
                Assert.Equal(((decimal)width).ToString("0.################"), display.Content);
                Press(window, "SaveSettingsButton");
                Assert.Equal(width, storage.SavedSettings!.WorldWidth);
                Assert.Equal(height, storage.SavedSettings.WorldHeight);
                Assert.Equal(population, storage.SavedSettings.OrganismCapacity);
                Assert.Equal(13u, storage.SavedSettings.TicksPerUpdate);
                Assert.Equal(ulong.MaxValue, storage.SavedSettings.Seed);
                size.Focus();
                KeyStroke(window, Key.Right, PhysicalKey.ArrowRight);
                Assert.Equal((decimal)width + 1, size.Value);
                Press(window, "SaveSettingsButton");
                Assert.Equal(width + 1, storage.SavedSettings!.WorldWidth);
                Assert.Equal(height, storage.SavedSettings.WorldHeight);
                Assert.Equal(population, storage.SavedSettings.OrganismCapacity);
                Assert.Equal(13u, storage.SavedSettings.TicksPerUpdate);
                Assert.Equal(ulong.MaxValue, storage.SavedSettings.Seed);
                // Exercise a separate window's public load route, not a reference to the live draft.
                var reopened = new SetupWindow(new SettingsWorkflowStorage { SettingsToOpen = storage.SavedSettings });
                try
                {
                    reopened.Show();
                    Press(reopened, "LoadSettingsButton");
                    Assert.Equal((decimal)width + 1, reopened.FindControl<SettingSlider>("WorldWidth")!.Value);
                    Assert.Equal((decimal)height, reopened.FindControl<SettingSlider>("WorldHeight")!.Value);
                    Assert.Equal((decimal)population, reopened.FindControl<SettingSlider>("PopulationCap")!.Value);
                }
                finally { reopened.Close(); }
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task FounderSliderTakesPointerKeyboardAndPreciseEntryAndAppliesToLiveDraft()
    {
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var initial = new WorldSetupOptions { Species = [
                new SpeciesImport("Cobalt", "start\nstop", false, 0xff2385ae, 31, 1234, 0, false, 1)] };
            var window = new SetupWindow(new AuditStorageService(), speciesEditor: initial)
                { WindowState = WindowState.Normal, Width = 1280, Height = 820 };
            try
            {
                window.Show();
                Redraw(window);
                var count = Assert.Single(window.GetVisualDescendants().OfType<SettingSlider>(),
                    c => AutomationProperties.GetName(c) == "Initial count");
                var track = Part<Slider>(count, "SettingTrack");
                var thumb = Assert.Single(track.GetVisualDescendants().OfType<Thumb>(), item => item.IsEffectivelyVisible);
                var thumbOrigin = thumb.TranslatePoint(default, track)!.Value;
                Assert.InRange(thumbOrigin.Y, -0.5, track.Bounds.Height - thumb.Bounds.Height + .5);
                var pos = track.TranslatePoint(new Point(track.Bounds.Width * .66, track.Bounds.Height / 2), window)!.Value;
                var hit = Assert.IsAssignableFrom<Visual>(window.InputHitTest(pos));
                Assert.True(ReferenceEquals(track, hit) || track.IsVisualAncestorOf(hit));
                window.MouseDown(pos, MouseButton.Left, RawInputModifiers.None);
                window.MouseUp(pos, MouseButton.Left, RawInputModifiers.None);
                Assert.NotEqual(31m, count.Value);
                count.Focus();
                KeyStroke(window, Key.Home, PhysicalKey.Home);
                Assert.Equal(0m, count.Value);
                KeyStroke(window, Key.Right, PhysicalKey.ArrowRight);
                Assert.Equal(1m, count.Value);
                KeyStroke(window, Key.End, PhysicalKey.End);
                Assert.Equal(100000m, count.Value);
                KeyStroke(window, Key.F2, PhysicalKey.F2);
                var entry = Part<TextBox>(count,"SettingEntry");
                Assert.True(entry.IsVisible);
                entry.Text = "100001";
                KeyStroke(window, Key.Enter, PhysicalKey.Enter);
                Assert.True(entry.IsVisible);
                Assert.Equal(100000m, count.Value);
                entry.Text = "358";
                KeyStroke(window, Key.Enter, PhysicalKey.Enter);
                Assert.False(entry.IsVisible);
                Assert.Equal(358m, count.Value);
                var saved = Environment.GetEnvironmentVariable("DARWINBOTS_GUI_AUDIT_DIR");
                if (!string.IsNullOrEmpty(saved))
                {
                    Redraw(window);
                    using var frame = Assert.IsAssignableFrom<Bitmap>(window.CaptureRenderedFrame());
                    frame.Save(Path.Combine(saved, "founder-setting-sliders.png"));
                }
                Press(window,"SpeciesApplyButton");
                Assert.Equal(358, Assert.Single(window.EditedOptions!.Species).InitialCount);
                Assert.Equal(31, Assert.Single(initial.Species).InitialCount);
            }
            finally { if (window.IsVisible) window.Close(); }
        }, CancellationToken.None);
    }

    private static T Part<T>(Control control, string name) where T : Control =>
        Assert.Single(control.GetVisualDescendants().OfType<T>(), item => item.Name == name);
    private static void KeyStroke(Window window, Key key, PhysicalKey physical)
    {
        window.KeyPress(key, RawInputModifiers.None, physical, null);
        window.KeyRelease(key, RawInputModifiers.None, physical, null);
        Dispatcher.UIThread.RunJobs();
    }
    private static void Press(Window window, string button)
    {
        window.FindControl<Button>(button)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }
    private static void Redraw(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }
}
