using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class BotWorkshopRenderedTests
{
    [Fact]
    public async Task BuildNamedSunCellFromCompactPondAndSeeItsRealOffspring()
    {
        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var profile = Directory.CreateTempSubdirectory("db2-workshop-");
            var world = new WorldSetupOptions
            {
                Backend = "Cpu", Seed = 484, WorldWidth = 1400, WorldHeight = 900,
                PopulationCapacity = 40, VegetablePopulationCap = 40,
                Species = [new("Starter", "start stop", false, 0xff45a3c0, 1, 4_000, 0, false, 0)],
            };
            var window = new MainWindow([], world, NativeEngineClientFactory.Instance,
                new AvaloniaDesktopStorageService(profile.FullName))
                { WindowState = WindowState.Normal, Width = 720, Height = 520 };
            var model = Assert.IsType<MainWindowViewModel>(window.DataContext);
            try
            {
                window.Show();
                await Until(() => model.Status.StartsWith("WORLD READY", StringComparison.Ordinal));
                var session = Assert.IsType<SimulationSession>(typeof(MainWindow)
                    .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window));
                var launcher = Named<Button>(window, "BuildFounderButton");
                RenderedSliderInput.Click(window, launcher);
                var workshop = Assert.Single(window.OwnedWindows.OfType<BotWorkshopWindow>());
                RenderedSliderInput.Click(workshop, Named<Button>(workshop, "CancelButton"));
                Assert.Equal(1, session.LatestSnapshot.Population);

                RenderedSliderInput.Click(window, launcher);
                workshop = Assert.Single(window.OwnedWindows.OfType<BotWorkshopWindow>());
                Named<ComboBox>(workshop, "StyleSelector").SelectedIndex = 2;
                Named<TextBox>(workshop, "FounderName").Text = "Lemon leaf";
                Named<Slider>(workshop, "EnergySlider").Value = 12_000;
                var release = Named<Button>(workshop, "ReleaseButton");
                Assert.False(Named<StackPanel>(workshop, "ThrustPanel").IsVisible);
                Assert.Contains(".mkchlr store", Named<TextBox>(workshop, "DnaPreview").Text);
                if (Environment.GetEnvironmentVariable("DB2_WORKSHOP_SHOT") is { Length: > 0 } png)
                {
                    workshop.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    using var frame = workshop.CaptureRenderedFrame() ?? throw new InvalidOperationException("No workshop frame.");
                    using var output = File.Create(png);
                    frame.Save(output, new PngBitmapEncoderOptions());
                }
                RenderedSliderInput.Click(workshop, release);
                await Until(() => model.Status.StartsWith("Released Lemon leaf", StringComparison.Ordinal),
                    () => Named<TextBlock>(workshop, "ErrorText").Text ?? model.Status);
                var released = session.LatestSnapshot;
                Assert.Equal(2, released.Population);
                Assert.Contains(released.Species, species => species.Name == "Lemon leaf" && species.Vegetable);
                var parent = Assert.Single(released.Organisms, bot => bot.Vegetable);
                Assert.Equal(12_000, parent.Energy);
                Assert.Equal(parent.Slot, model.SelectedSlot);

                RenderedSliderInput.Click(window, Named<Button>(window, "PauseButton"));
                await session.StepAsync(12);
                var after = session.LatestSnapshot;
                Assert.True(after.Stats.Births > released.Stats.Births);
                Assert.Contains(after.Organisms, bot => bot.Vegetable && bot.LineageGeneration > parent.LineageGeneration);
            }
            finally
            {
                foreach (var owned in window.OwnedWindows.ToArray()) owned.Close();
                typeof(MainWindow).GetField("_skipLastExitCheckpoint", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(window, true);
                window.Close();
                profile.Delete(recursive: true);
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(FounderStyle.Grazer)]
    [InlineData(FounderStyle.Roamer)]
    [InlineData(FounderStyle.SunCell)]
    public async Task EachWorkshopProgramRunsInTheNativeEngine(FounderStyle style)
    {
        var definition = BotWorkshop.Build("Custom starter", style, 25, 12_000, 6_000);
        var engine = NativeEngineClientFactory.Instance.Create(new WorldSetupOptions
        { Backend = "Cpu", Seed = 118, PopulationCapacity = 40, VegetablePopulationCap = 40 });
        await using var session = new SimulationSession(engine);
        var report = await session.ImportSpeciesAsync(definition);
        Assert.Empty(report.CompatibilityWarnings);
        var initial = Assert.Single(session.LatestSnapshot.Organisms);
        Assert.Equal(style == FounderStyle.SunCell, initial.Vegetable);
        await session.StepAsync(12);
        Assert.True(session.LatestSnapshot.Stats.Births >= 1);
    }

    private static T Named<T>(Window window, string name) where T : Control =>
        Assert.IsType<T>(window.FindControl<T>(name));

    private static async Task Until(Func<bool> condition, Func<string>? message = null)
    {
        for (var i = 0; i < 160 && !condition(); i++) await Task.Delay(25);
        Assert.True(condition(), message?.Invoke());
    }
}
