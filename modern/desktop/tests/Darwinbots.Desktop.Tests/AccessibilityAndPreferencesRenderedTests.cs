using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Views;
using Darwinbots.Desktop.ViewModels;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class AccessibilityAndPreferencesRenderedTests
{
    [Fact]
    public async Task CompactHighDpiWindowKeepsPlayfieldVisibleAndAppliesThemeCultureAndNumericInput()
    {
        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var compactWindow = new MainWindow([], new WorldSetupOptions(), new AuditEngineClientFactory(), new AuditStorageService())
            {
                WindowState = WindowState.Normal,
                Width = 760,
                Height = 520,
            };

            try
            {
                compactWindow.Show();
                compactWindow.SetRenderScaling(1.5);
                compactWindow.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();

                var viewport = compactWindow.FindControl<WorldViewport>("Viewport")!;
                Assert.InRange(compactWindow.ClientSize.Width, 740, 780);
                Assert.True(viewport.Bounds.Width > 400);
                Assert.True(viewport.InputHitRadius < 14);

                var toolbar = compactWindow.FindControl<ScrollViewer>("LegacyToolbarScroller")!;
                Assert.True(toolbar.Extent.Width > toolbar.Viewport.Width);

                compactWindow.FindControl<ComboBox>("ThemeSelector")!.SelectedIndex = 2;
                Assert.Equal(ThemeVariant.Dark, Application.Current!.RequestedThemeVariant);

                compactWindow.FindControl<ComboBox>("CultureSelector")!.SelectedIndex = 1;
                Assert.Equal("OBERFLÄCHE", compactWindow.FindControl<TextBlock>("InterfaceTitle")!.Text);

                using var frame = Assert.IsAssignableFrom<Bitmap>(compactWindow.CaptureRenderedFrame());
                Assert.True(frame.PixelSize.Width >= 1_000);
                Assert.True(frame.PixelSize.Height >= 700);
                var directory = Environment.GetEnvironmentVariable("DARWINBOTS_GUI_AUDIT_DIR")
                    ?? Path.Combine(Path.GetTempPath(), "darwinbots-modern-control-audit");
                Directory.CreateDirectory(directory);
                using var stream = File.Create(Path.Combine(directory, "accessibility-preferences.png"));
                frame.Save(stream, new PngBitmapEncoderOptions());
            }
            finally
            {
                compactWindow.Close();
            }

            var factory = new AuditEngineClientFactory();
            var setup = new WorldSetupOptions
            {
                Vegetation = Db2VegetationOptions.Default with { FeedingToBody = 0.25f },
                Species = [new SpeciesImport("Feeding fixture", "start\nstop", false, 0xff239ac0, 1, 1_000, 0, false, 1)],
            };
            var inputWindow = new MainWindow([], setup, factory, new AuditStorageService())
            {
                WindowState = WindowState.Normal,
                Width = 940,
                Height = 650,
            };

            try
            {
                inputWindow.Show();
                inputWindow.SetRenderScaling(1.5);
                inputWindow.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Assert.True(inputWindow.FindControl<Border>("SpeciesPanel")!.IsVisible);

                var model = Assert.IsType<MainWindowViewModel>(inputWindow.DataContext);
                var readyDeadline = DateTime.UtcNow.AddSeconds(6);
                while (!model.Status.Contains("WORLD READY", StringComparison.Ordinal) && DateTime.UtcNow < readyDeadline)
                    await Task.Delay(10);
                Assert.Contains("WORLD READY", model.Status, StringComparison.Ordinal);
                var engine = Assert.Single(factory.Clients);
                inputWindow.FindControl<Expander>("EnergyExpander")!.IsExpanded = true;
                var numeric = inputWindow.FindControl<SettingSlider>("LiveFeedingToBody")!;
                var language = inputWindow.FindControl<ComboBox>("CultureSelector")!;
                language.SelectedIndex = 0;
                RenderedSliderInput.Reveal(inputWindow, numeric);
                var readout = RenderedSliderInput.Readout(numeric);
                Assert.Equal("0.25", readout.Content);
                language.SelectedIndex = 1;
                Assert.Equal("de-DE", DesktopUiPreferences.Culture.Name);
                Assert.Equal("0,25", readout.Content);
                var textBox = RenderedSliderInput.OpenExact(inputWindow, numeric);
                Assert.Equal("0,25", textBox.Text);
                inputWindow.KeyTextInput("0,75");
                RenderedSliderInput.Press(inputWindow, Key.Enter, PhysicalKey.Enter);
                Assert.False(textBox.IsVisible);
                Assert.Equal(0.75m, numeric.Value);
                Assert.Equal("0,75", readout.Content);

                var previous = engine.EnvironmentUpdates.Count;
                RenderedSliderInput.Click(inputWindow, inputWindow.FindControl<Button>("ApplyEnergyButton")!);
                var appliedDeadline = DateTime.UtcNow.AddSeconds(6);
                while (engine.EnvironmentUpdates.Count <= previous && DateTime.UtcNow < appliedDeadline) await Task.Delay(10);
                Assert.Equal(0.75f, Assert.Single(engine.EnvironmentUpdates.Skip(previous)).Vegetation.FeedingToBody);
            }
            finally
            {
                inputWindow.Close();
                DesktopUiPreferences.Reset();
            }
        }, CancellationToken.None);
    }
}
