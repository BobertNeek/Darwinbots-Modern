using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class CompactToolbarScrollTests
{
    [Theory]
    [InlineData(720)]
    [InlineData(1280)]
    public async Task RunningToolShelfSupportsAnOrdinaryMouseInCompactModeWithoutTakingOverOtherInput(int width)
    {
        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var setup = new WorldSetupOptions { TicksPerUpdate = 1,
                Species = [new("Toolbar colony", "start stop", false, 0xff239ac0, 1, 1000, 0, false, 0)] };
            var window = new MainWindow([], setup, new AuditEngineClientFactory(), new AuditStorageService())
                { WindowState = WindowState.Normal, Width = width, Height = 520 };
            try
            {
                var model = Assert.IsType<MainWindowViewModel>(window.DataContext);
                var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var advance = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var switchedSun = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                model.PropertyChanged += (_, change) =>
                {
                    if (change.PropertyName == nameof(MainWindowViewModel.Status) && model.Status.StartsWith("WORLD READY", StringComparison.Ordinal)) ready.TrySetResult();
                    if (change.PropertyName == nameof(MainWindowViewModel.Tick) && model.Tick > 0) advance.TrySetResult();
                    if (change.PropertyName == nameof(MainWindowViewModel.Status) && model.Status is "SUN OFF" or "SUN ON") switchedSun.TrySetResult();
                };
                window.Show();
                await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
                RenderedSliderInput.ShowLabDetails(window);
                T Find<T>(string name) where T : Control => Assert.IsType<T>(window.FindControl<T>(name));
                var run = Find<Button>("RunButton");
                var pause = Find<Button>("PauseButton");
                var worldJump = Find<Button>("JumpWorld");
                var reset = Find<Button>("ResetButton");
                var sun = Find<Button>("SunButton");
                var scroll = Find<ScrollViewer>("LegacyToolbarScroller");
                RenderedSliderInput.Click(window, run);
                await advance.Task.WaitAsync(TimeSpan.FromSeconds(10));

                var origin = RenderedSliderInput.LayoutOrigin(window, run);
                var compact = width == 720;
                bool FullyVisible(Control tool)
                {
                    var left = tool.TranslatePoint(default, scroll)!.Value.X;
                    return left >= -1 && left + tool.Bounds.Width <= scroll.Viewport.Width + 1;
                }
                void Wheel(Vector delta, RawInputModifiers modifiers = RawInputModifiers.None)
                {
                    var point = scroll.TranslatePoint(new(scroll.Viewport.Width * 0.75, 12), window)!.Value;
                    window.MouseMove(point);
                    Dispatcher.UIThread.RunJobs();
                    window.MouseWheel(point, delta, modifiers);
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                }

                RenderedSliderInput.Click(window, worldJump);
                Assert.InRange(scroll.Offset.X, 0, 1);
                if (compact)
                {
                    // Buttons can fit differently on each platform. Require real
                    // overflow at this width, not that Reset straddles the clip.
                    Assert.True(scroll.Extent.Width > scroll.Viewport.Width);
                    Assert.False(FullyVisible(Find<Button>("GraphsButton")));

                    // A user can linger on World before moving the mouse. Keep
                    // its real tooltip open instead of racing the hover timer.
                    ToolTip.SetIsOpen(worldJump, true);
                    Dispatcher.UIThread.RunJobs();
                    Capture(window, "running-tools-initial-720.png");
                    Assert.True(ToolTip.GetIsOpen(worldJump));
                    var overTools = scroll.TranslatePoint(new(scroll.Viewport.Width * .75, 12), window)!.Value;
                    var target = Assert.IsAssignableFrom<Visual>(window.InputHitTest(overTools));
                    Assert.True(target == scroll || scroll.IsVisualAncestorOf(target),
                        $"The open World hint covers the tool shelf: {target}.");
                }
                else
                {
                    Assert.True(FullyVisible(reset));
                    Assert.Equal(PlacementMode.Pointer, ToolTip.GetPlacement(worldJump));
                }
                Wheel(new(0, -1));
                Assert.Equal(compact, scroll.Offset.X > 0);
                Assert.True(FullyVisible(reset), "The ordinary mouse wheel did not uncover the complete Reset button.");
                Assert.Equal(!compact, scroll.AllowAutoHide);

                if (compact)
                {
                    Wheel(new(0, -1));
                    Assert.True(FullyVisible(sun));
                    var previous = sun.Content;
                    RenderedSliderInput.Click(window, sun);
                    await switchedSun.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    Assert.NotEqual(previous, sun.Content);
                    Capture(window, "running-tools-sun-720.png");
                }

                RenderedSliderInput.Click(window, worldJump);
                Wheel(new(0, -1), RawInputModifiers.Shift);
                var modifierScroll = scroll.Offset.X;
                Assert.True(modifierScroll > 0);
                RenderedSliderInput.Click(window, worldJump);
                Wheel(new(-1, 0));
                Assert.Equal(modifierScroll, scroll.Offset.X, precision: 3);
                RenderedSliderInput.Click(window, worldJump);
                for (var i = 0; i < 4; i++) RenderedSliderInput.Press(window, Key.Tab, PhysicalKey.Tab);
                Assert.Same(reset, window.FocusManager.GetFocusedElement());
                Assert.True(FullyVisible(reset));
                Assert.Equal(origin, RenderedSliderInput.LayoutOrigin(window, run));
                var offset = scroll.Offset.X;
                RenderedSliderInput.Click(window, pause);
                Assert.Equal(offset, scroll.Offset.X);
                Assert.Contains("PAUSED", model.Status, StringComparison.Ordinal);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    private static void Capture(Window window, string name)
    {
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        if (Environment.GetEnvironmentVariable("DARWINBOTS_GUI_AUDIT_DIR") is not { Length: > 0 } folder) return;
        using var frame = Assert.IsAssignableFrom<Bitmap>(window.CaptureRenderedFrame());
        frame.Save(Path.Combine(folder, name));
    }
}
