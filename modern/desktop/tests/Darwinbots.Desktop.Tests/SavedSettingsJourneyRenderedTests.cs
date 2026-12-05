using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class SavedSettingsJourneyRenderedTests
{
    [Fact]
    public async Task PointerSettingsRoundTripAndKeyboardExactEntry()
    {
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var original = new DesktopSettings
            {
                Backend = "Cpu", OrganismCapacity = 317, WorldWidth = 16001.5f, WorldHeight = 12001.5f,
                VegetablePopulationCap = 17, Seed = 731, TicksPerUpdate = 13,
                Species = [new("Reference", "start\nstop", false, 0xff116677, 2, 1000, 0, false, 0)],
            };
            var storage = new SettingsWorkflowStorage { SettingsToOpen = ThroughSetFile(original) };
            var setup = OpenSetup(storage);
            try
            {
                var width = Named<SettingSlider>(setup, "WorldWidth");
                var settings = Named<Border>(setup, "WorldSettingsPanel");
                var scroll = Assert.IsType<ScrollViewer>(settings.Child);
                var load = Named<Button>(setup, "LoadSettingsButton");
                var save = Named<Button>(setup, "SaveSettingsButton");
                ScrollUntil(setup, scroll, load, -1);
                Click(setup, load);
                Assert.Equal("SETTINGS LOADED", Named<TextBlock>(setup, "SetupStatus").Text);
                Assert.Equal(16001.5m, width.Value);

                var readout = Part<Button>(width, "SettingReadout");
                ScrollUntil(setup, scroll, readout, 1);
                Capture(setup, "settings-readout-pointer.png");
                Click(setup, readout);
                var entry = Part<TextBox>(width, "SettingEntry");
                Assert.Same(entry, setup.FocusManager.GetFocusedElement());
                setup.KeyTextInput("16384.25");
                Press(setup, Key.Enter, PhysicalKey.Enter);
                Assert.False(entry.IsVisible);
                Assert.Equal(16384.25m, width.Value);

                ScrollUntil(setup, scroll, save, -1);
                Click(setup, save);
                Assert.Equal("SETTINGS SAVED", Named<TextBlock>(setup, "SetupStatus").Text);
                var restored = ThroughSetFile(Assert.IsType<DesktopSettings>(storage.SavedSettings));
                Assert.Equal((16384.25f, 12001.5f, 317, 17, 731UL, 13u),
                    (restored.WorldWidth, restored.WorldHeight, restored.OrganismCapacity, restored.VegetablePopulationCap,
                     restored.Seed.GetValueOrDefault(), restored.TicksPerUpdate));
                Capture(setup, "saved-settings-pointer.png");

                var reopened = OpenSetup(new SettingsWorkflowStorage { SettingsToOpen = restored });
                try
                {
                    var reopenLoad = Named<Button>(reopened, "LoadSettingsButton");
                    ScrollUntil(reopened, Assert.IsType<ScrollViewer>(Named<Border>(reopened, "WorldSettingsPanel").Child), reopenLoad, -1);
                    Click(reopened, reopenLoad);
                    Assert.Equal(16384.25m, Named<SettingSlider>(reopened, "WorldWidth").Value);
                    Assert.Equal(13u, Named<PlaybackSlider>(reopened, "Speed").Ticks);
                }
                finally { reopened.Close(); }
            }
            finally { setup.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task NarrowRuntimeOffersKeyboardOnlyPlaybackAndFindCommand()
    {
        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var factory = new AuditEngineClientFactory();
            var window = new MainWindow([], new WorldSetupOptions { Backend = "Cpu", TicksPerUpdate = 13 },
                factory, new AuditStorageService()) { WindowState = WindowState.Normal, Width = 720, Height = 520 };
            try
            {
                window.Show();
                for (var attempt = 0; attempt < 250 && factory.Clients.IsEmpty; attempt++) await Task.Delay(10);
                Assert.Single(factory.Clients);
                Redraw(window);
                Assert.Equal(720, window.Bounds.Width);
                var details = Named<Avalonia.Controls.Primitives.ToggleButton>(window, "LabDetailsToggle");
                FocusWithTabs(window, details);
                Press(window, Key.Space, PhysicalKey.Space);
                Assert.True(details.IsChecked);
                var speed = Named<PlaybackSlider>(window, "RuntimeSpeed");
                Assert.Equal(13u, speed.Ticks);
                FocusWithTabs(window, speed);
                Press(window, Key.Left, PhysicalKey.ArrowLeft);
                Assert.Equal(5u, speed.Ticks);
                Press(window, Key.F9, PhysicalKey.F9);
                Assert.Equal(20u, speed.Ticks);
                Capture(window, "runtime-720-keyboard.png");

                Press(window, Key.P, PhysicalKey.P, RawInputModifiers.Control | RawInputModifiers.Shift);
                var finder = Assert.Single(window.OwnedWindows.OfType<LabCommandFinder>());
                Assert.True(Named<TextBox>(finder, "Query").IsFocused);
                finder.KeyTextInput("save simulation");
                Redraw(finder);
                Assert.NotEmpty(Named<ListBox>(finder, "Results").Items);
                Press(finder, Key.Escape, PhysicalKey.Escape);
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                Assert.Empty(window.OwnedWindows);
                Assert.Equal(20u, speed.Ticks);
            }
            finally
            {
                foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static SetupWindow OpenSetup(SettingsWorkflowStorage storage)
    {
        var window = new SetupWindow(storage) { WindowState = WindowState.Normal, Width = 1080, Height = 720 };
        window.Show();
        Redraw(window);
        return window;
    }

    private static DesktopSettings ThroughSetFile(DesktopSettings settings) =>
        Db2SettingsCodec.Decode(Db2SettingsCodec.Encode(settings));

    private static T Named<T>(Window window, string name) where T : Control => window.FindControl<T>(name)!;

    private static T Part<T>(Control owner, string name) where T : Control =>
        Assert.Single(owner.GetVisualDescendants().OfType<T>(), item => item.Name == name);

    private static void Press(Window window, Key key, PhysicalKey physical, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPress(key, modifiers, physical, null);
        if (window.IsVisible) window.KeyRelease(key, modifiers, physical, null);
        Dispatcher.UIThread.RunJobs();
    }

    private static void FocusWithTabs(Window window, Control target)
    {
        for (var attempt = 0; attempt < 80 && !target.IsFocused; attempt++)
            Press(window, Key.Tab, PhysicalKey.Tab);
        Assert.Same(target, window.FocusManager.GetFocusedElement());
    }

    private static Point Center(Control control, Window window) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;

    private static bool IsHit(Control control, Window window) =>
        window.InputHitTest(Center(control, window)) is Visual hit
        && (ReferenceEquals(hit, control) || control.IsVisualAncestorOf(hit));

    private static void ScrollUntil(Window window, ScrollViewer scroll, Control target, int direction)
    {
        for (var attempt = 0; attempt < 24 && !IsHit(target, window); attempt++)
        {
            window.MouseWheel(Center(scroll, window), new(0, direction), RawInputModifiers.None);
            Redraw(window);
        }
        Assert.True(IsHit(target, window), $"{target.Name} not reachable at offset {scroll.Offset}; point {Center(target, window)}; hit {window.InputHitTest(Center(target, window))}");
    }

    private static void Click(Window window, Control control)
    {
        Assert.True(IsHit(control, window), $"{control.Name} has no pointer target");
        var pos = Center(control, window);
        window.MouseDown(pos, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(pos, MouseButton.Left, RawInputModifiers.None);
        Redraw(window);
    }

    private static void Redraw(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    private static void Capture(Window window, string name)
    {
        Redraw(window);
        if (Environment.GetEnvironmentVariable("DARWINBOTS_GUI_AUDIT_DIR") is not { Length: > 0 } dir) return;
        using var frame = Assert.IsAssignableFrom<Bitmap>(window.CaptureRenderedFrame());
        frame.Save(Path.Combine(dir, name));
    }
}
