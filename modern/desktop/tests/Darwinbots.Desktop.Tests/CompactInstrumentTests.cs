using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class CompactInstrumentTests
{
    [Fact]
    public void SmallCountsAreExactAndLargeCountsHaveStableUnitsAcrossRoundingBoundaries()
    {
        var formatter = new CompactCountConverter();
        string Display(object n, string? units = null, string language = "en-US")
            => Assert.IsType<string>(formatter.Convert(n, typeof(string), units, CultureInfo.GetCultureInfo(language)));
        Assert.Equal("1 organism", Display(1, "organisms"));
        Assert.Equal("0 organisms", Display(0, "organisms"));
        Assert.Equal("999", Display(999));
        Assert.Equal("1.2k", Display(1250UL - 1));
        Assert.Equal("1,3k", Display(1250L, language: "fr-CA"));
        Assert.Equal("999k", Display(999499));
        Assert.Equal("1M", Display(999500));
        Assert.Equal("-1.5k total", Display(-1500L, "total"));
        Assert.Equal("18Qi", Display(ulong.MaxValue));
    }

    [Theory]
    [InlineData(720, 520, DesktopUiTheme.Dark)]
    [InlineData(760, 900, DesktopUiTheme.Light)]
    [InlineData(1280, 820, DesktopUiTheme.Dark)]
    public async Task AllLiveReadoutsFitTheirOwnCardAndRetainExactCounts(int width, int height, DesktopUiTheme theme)
    {
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var previous = DesktopUiPreferences.Theme;
            DesktopUiPreferences.ApplyTheme(theme);
            var window = new MainWindow([], new WorldSetupOptions(), new AuditEngineClientFactory(), new AuditStorageService())
            { WindowState = WindowState.Normal, Width = width, Height = height };
            try
            {
                window.Show();
                RenderedSliderInput.ShowLabDetails(window);
                Dispatcher.UIThread.RunJobs();
                var model = new MainWindowViewModel();
                window.DataContext = model;
                var snapshot = EngineSnapshot.Empty with
                {
                    Tick = 193,
                    Population = 12580,
                    Stats = SimulationStatsSnapshot.Empty with
                    {
                        Births = 14047, Deaths = 1467, TotalEnergy = 6_304_850, ShotsFired = 38_052,
                        ProjectileImpacts = 4_607, PlantEnergyGenerated = 2_809_163_944
                    },
                    History = Enumerable.Range(0, 32).Select(i =>
                        new HistorySampleSnapshot((ulong)i * 6, 10740 + i * 59 + i % 3 * 141,
                            4_150_671 + i * 60452 + i % 4 * 94000, 0, 0, 0, 0)).ToArray()
                };
                model.Update(snapshot);
                foreach (var kind in new[] { "Population", "Energy" })
                {
                    var chart = window.FindControl<HistoryChart>(kind + "Chart")!;
                    chart.SetSnapshot(snapshot);
                }
                window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                foreach (var kind in new[] { "Population", "Energy" })
                {
                    var card = window.FindControl<Border>(kind + "Instrument")!;
                    Assert.InRange(card.TranslatePoint(new Point(0, card.Bounds.Height), window)!.Value.Y, 1, height);
                    var chart = window.FindControl<HistoryChart>(kind + "Chart")!;
                    Assert.True(chart.Bounds.Height >= 40);
                    foreach (var text in card.GetVisualDescendants().OfType<TextBlock>())
                    {
                        var origin = text.TranslatePoint(default, card)!.Value;
                        Assert.True(text.TextLayout.Width <= text.Bounds.Width + 1,
                            $"{width}px {text.Text} overflows its {text.Bounds.Width}-wide cell by {text.TextLayout.Width - text.Bounds.Width}.");
                        Assert.InRange(origin.X, 0, card.Bounds.Width);
                        Assert.InRange(origin.X + text.Bounds.Width, 0, card.Bounds.Width + 1);
                        Assert.InRange(origin.Y + text.Bounds.Height, 1, card.Bounds.Height + 1);
                    }
                }
                Assert.Equal("13k organisms", window.FindControl<TextBlock>("PopulationHeadline")!.Text);
                Assert.Equal("6.3M total", window.FindControl<TextBlock>("EnergyHeadline")!.Text);
                var plant = window.FindControl<TextBlock>("PlantEnergyGeneratedReadout")!;
                Assert.Equal("2.8B", plant.Text);
                Assert.Equal("Plant energy generated: 2,809,163,944", ToolTip.GetTip(plant));
                Assert.Equal(ToolTip.GetTip(plant), AutomationProperties.GetName(plant));
                if (Environment.GetEnvironmentVariable("DARWINBOTS_GUI_AUDIT_DIR") is { Length: > 0 } output)
                {
                    Directory.CreateDirectory(output);
                    using var frame = Assert.IsAssignableFrom<Bitmap>(window.CaptureRenderedFrame());
                    frame.Save(Path.Combine(output, $"instruments-{width}-{theme}.png"));
                }
                model.Update(snapshot with { Population = 1, Stats = SimulationStatsSnapshot.Empty });
                Assert.Equal("1 organism", window.FindControl<TextBlock>("PopulationHeadline")!.Text);
                Assert.Equal("0", plant.Text);
            }
            finally { window.Close(); DesktopUiPreferences.ApplyTheme(previous); }
        }, CancellationToken.None);
    }
}
