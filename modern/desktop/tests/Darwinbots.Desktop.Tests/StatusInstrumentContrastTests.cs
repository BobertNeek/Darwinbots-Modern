using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class StatusInstrumentContrastTests
{
    [Theory]
    [InlineData(720, 520, DesktopUiTheme.Dark)]
    [InlineData(720, 520, DesktopUiTheme.Light)]
    [InlineData(1280, 820, DesktopUiTheme.Dark)]
    [InlineData(1280, 820, DesktopUiTheme.Light)]
    public async Task EveryVisibleLabReadingHasReadableContrastAtPlayerWindowSizes(int width, int height, DesktopUiTheme theme)
    {
        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var previous = DesktopUiPreferences.Theme;
            DesktopUiPreferences.ApplyTheme(theme);
            var window = new MainWindow([], new WorldSetupOptions(), new AuditEngineClientFactory(), new AuditStorageService())
                { WindowState = WindowState.Normal, Width = width, Height = height };
            try
            {
                window.Show();
                var vm = Assert.IsType<MainWindowViewModel>(window.DataContext);
                var deadline = System.Diagnostics.Stopwatch.StartNew();
                while (vm.StatusPanels.Count < 13 && deadline.Elapsed < TimeSpan.FromSeconds(5))
                    await Task.Delay(10);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                var strip = window.FindControl<Border>("LabStatusStrip")!;
                if (width == 720)
                {
                    // Compact opens in Play. A player deliberately chooses Lab to see these counters.
                    Assert.False(strip.IsEffectivelyVisible);
                    RenderedSliderInput.ShowLabDetails(window);
                    window.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                }
                Assert.True(strip.IsEffectivelyVisible);
                var bg = Luminance(strip.Background);
                var readings = strip.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).ToArray();
                Assert.True(readings.Length >= 26, $"Observed {readings.Length} visible counter labels or values.");
                foreach (var t in readings)
                {
                    var fg = Luminance(t.Foreground);
                    var contrast = (Math.Max(fg, bg) + 0.05) / (Math.Min(fg, bg) + 0.05);
                    Assert.True(contrast >= 4.5, $"{theme}, {t.Text}: {contrast:F2}:1 contrast.");
                    Assert.InRange(t.TranslatePoint(new(0, t.Bounds.Height), strip)!.Value.Y, 1, strip.Bounds.Height);
                }
                if (Environment.GetEnvironmentVariable("DARWINBOTS_GUI_AUDIT_DIR") is { Length: > 0 } path)
                {
                    using var frame = Assert.IsAssignableFrom<Bitmap>(window.CaptureRenderedFrame());
                    frame.Save(Path.Combine(path, $"lab-strip-{width}-{theme}.png"));
                }
            }
            finally { window.Close(); DesktopUiPreferences.ApplyTheme(previous); }
        }, CancellationToken.None);
    }

    private static double Luminance(IBrush? brush)
    {
        var c = Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;
        static double Linear(byte b) => b / 255d <= 0.04045 ? b / 255d / 12.92 : Math.Pow((b / 255d + 0.055) / 1.055, 2.4);
        return .2126 * Linear(c.R) + .7152 * Linear(c.G) + .0722 * Linear(c.B);
    }
}
