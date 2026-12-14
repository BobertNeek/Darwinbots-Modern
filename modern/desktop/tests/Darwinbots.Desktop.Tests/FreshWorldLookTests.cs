using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class FreshWorldLookTests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    [Theory]
    [InlineData("fresh", false, true)]
    [InlineData("returning", true, false)]
    [InlineData("recovery-only-profile", true, false)]
    [InlineData("explicit-classic", true, false)]
    [InlineData("explicit-remaster", false, false)]
    [InlineData("imported-recipe", true, false)]
    [InlineData("imported-dna", true, false)]
    [InlineData("positional-archive", true, false)]
    public async Task OnlyTheFreshUnconfiguredWorldGetsAnOptionalPresentationPreview(
        string route, bool expectedClassic, bool expectedControl)
    {
        var profile = Directory.CreateTempSubdirectory("darwinbots-fresh-look-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            if (route == "returning") await storage.MarkFirstRunCompleteAsync();
            if (route is "explicit-classic" or "explicit-remaster")
                await storage.SaveGlobalSettingsAsync(new() { Main = new() { OldColors = expectedClassic } });

            var archived = Path.Combine(profile.FullName, "Archive.db3s");
            var broken = Path.Combine(profile.FullName, "Broken.db3s");
            using (var engine = new NativeEngineClient(backend: "Cpu", capacity: 16, seed: 77))
            {
                engine.ImportSpecies(new("Archived species", "start stop", false, 0xff239ac0, 2, 1_000, 0, false, 0));
                await File.WriteAllBytesAsync(archived, engine.Save());
            }
            var archiveBytes = await File.ReadAllBytesAsync(archived);
            if (route == "recovery-only-profile") await storage.SaveAutosaveAsync(archiveBytes);
            await File.WriteAllBytesAsync(broken, archiveBytes[..12]);

            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                Window? active = null;
                var windows = new List<Window>();
                using var opened = Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) => windows.Add(window));
                var startup = typeof(App).GetMethod("CreateStartupWindow", BindingFlags.NonPublic | BindingFlags.Static)!;
                active = Assert.IsAssignableFrom<Window>(startup.Invoke(null,
                    [route == "positional-archive" ? new[] { archived } : Array.Empty<string>(),
                     storage, (Action<Window>)(next => active = next)]));
                try
                {
                    ShowCompact(active);
                    if (active is SetupWindow setup)
                    {
                        if (Control<Border>(setup, "OnboardingPanel").IsVisible)
                            RenderedSliderInput.Click(setup, Control<Button>(setup, "OnboardingGotItButton"));
                        // Exercise the native reference pair for the look and import checks.
                        RenderedSliderInput.Click(setup, Control<RadioButton>(setup, "StarterMode"));
                        if (route == "imported-recipe")
                        {
                            var recipe = Path.Combine(profile.FullName, "Original preset.json");
                            await File.WriteAllTextAsync(recipe,
                                new DesktopSettings
                                {
                                    Seed = 42,
                                    Species = [new("From imported recipe", "start stop", false, 0xff996611, 1, 1_000, 0, false, 0)],
                                }.ToJson());
                            InstallOpenPicker(setup, () => recipe);
                            RenderedSliderInput.Click(setup, Control<RadioButton>(setup, "CompactWorld"));
                            var load = Control<Button>(setup, "LoadSettingsButton");
                            var worldScroll = Assert.IsType<ScrollViewer>(Control<Border>(setup, "WorldSettingsPanel").Child);
                            CompactSetupRenderedTests.ScrollUntil(setup, worldScroll, load, -1);
                            CompactSetupRenderedTests.Click(setup, load);
                            await Until(() => Control<TextBlock>(setup, "SetupStatus").Text == "SETTINGS LOADED");
                        }
                        else if (route == "imported-dna")
                        {
                            var dna = Path.Combine(profile.FullName, "Imported bot.txt");
                            await File.WriteAllTextAsync(dna, "start\nstop");
                            InstallOpenPicker(setup, () => dna);
                            // The roster action starts below the fold at 720 px. Scroll the
                            // actual roster and verify the on-screen hit before clicking.
                            var add = Control<Button>(setup, "AddDnaButton");
                            CompactSetupRenderedTests.ScrollUntil(setup, Control<ScrollViewer>(setup, "SpeciesRosterScroll"), add, -1);
                            CompactSetupRenderedTests.Click(setup, add);
                            await Until(() => setup.Species.Count == 3);
                        }
                        RenderedSliderInput.Click(setup, Control<Button>(setup, "CreateWorldButton"));
                        await Until(() => active is MainWindow);
                        ShowCompact(active!);
                    }

                    var world = Assert.IsType<MainWindow>(active);
                    var model = Assert.IsType<MainWindowViewModel>(world.DataContext);
                    await Until(() => model.NativeCycle.HasValue &&
                        (model.Status.StartsWith("WORLD READY", StringComparison.Ordinal) || model.Status == "LOADED"));
                    var view = Control<WorldViewport>(world, "Viewport");
                    var look = Control<ToggleButton>(world, "FreshLookToggle");
                    Assert.True(view.RenderSkins);
                    Assert.Equal(expectedClassic, view.OldColors);
                    Assert.Equal(expectedControl, look.IsEffectivelyVisible);
                    if (!expectedControl) return;

                    var session = Assert.IsType<SimulationSession>(typeof(MainWindow).GetField("_session", PrivateInstance)!.GetValue(world));
                    var before = await session.SaveAsync();
                    var nativeCycle = session.LatestSnapshot.NativeCycle;
                    Assert.Equal(400, model.Population);
                    Assert.Equal("Look: Remaster", look.Content);
                    Capture(world, "fresh-native-default-remaster.png");
                    var zoom = Control<Button>(world, "ZoomInButton");
                    var zoomX = zoom.TranslatePoint(default, world)!.Value.X;
                    RenderedSliderInput.Click(world, look);
                    world.UpdateLayout();
                    // One logical pixel is ordinary render-measure rounding;
                    // A different label must not shift neighboring camera controls.
                    Assert.InRange(Math.Abs(zoom.TranslatePoint(default, world)!.Value.X - zoomX), 0, 1);
                    Assert.NotNull(Control<Border>(world, "FreshLookPlate").Background);
                    Assert.True(view.OldColors);
                    Assert.Equal("Look: Classic", look.Content);
                    Capture(world, "fresh-native-classic-preview.png");
                    Assert.True(look.Focus());
                    RenderedSliderInput.Press(world, Key.Space, PhysicalKey.Space);
                    Assert.False(view.OldColors);
                    Assert.Equal(before, await session.SaveAsync());
                    Assert.Equal(nativeCycle, session.LatestSnapshot.NativeCycle);
                    Assert.Null(storage.LoadOldColorsPreference());
                    Assert.True(Assert.IsType<bool>(typeof(MainWindow).GetField("_nativeOldColors", PrivateInstance)!.GetValue(world)));

                    // A real rejected open is still the current world's view.
                    var chosen = broken;
                    InstallOpenPicker(world, () => chosen);
                    var open = Assert.Single(Control<StackPanel>(world, "CompactWorldFiles").Children.OfType<Button>(),
                        button => Equals(button.Content, "Open"));
                    RenderedSliderInput.Click(world, open);
                    await Until(() => model.Status.StartsWith("LOAD FAILED", StringComparison.Ordinal));
                    Assert.False(view.OldColors);
                    Assert.True(look.IsEffectivelyVisible);
                    Assert.Equal(before, await session.SaveAsync());

                    // Successful native open is a different, previously saved world.
                    chosen = archived;
                    RenderedSliderInput.Click(world, open);
                    await Until(() => model.Status == "LOADED" && model.Population == 2);
                    Assert.True(view.OldColors);
                    Assert.False(look.IsEffectivelyVisible);
                    Assert.Equal(77ul, (await session.ReadConfigurationAsync())!.Seed);
                    Assert.Equal(archiveBytes, await File.ReadAllBytesAsync(archived));
                }
                finally
                {
                    foreach (var window in windows.AsEnumerable().Reverse().Where(window => window.IsVisible).ToArray())
                    {
                        if (window is MainWindow)
                            typeof(MainWindow).GetField("_skipLastExitCheckpoint", PrivateInstance)!.SetValue(window, true);
                        window.Close();
                    }
                }
            }, CancellationToken.None);
        }
        finally { profile.Delete(recursive: true); }
    }

    private static T Control<T>(Window window, string name) where T : Control =>
        Assert.IsType<T>(window.FindControl<T>(name));

    private static void ShowCompact(Window window)
    {
        window.WindowState = WindowState.Normal;
        window.Width = 720;
        window.Height = 520;
        if (!window.IsVisible) window.Show();
        window.UpdateLayout();
    }

    private static async Task Until(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        while (!condition()) await Task.Delay(8, timeout.Token);
    }

    private static void InstallOpenPicker(Window window, Func<string> path)
    {
        var provider = StorageProxy.Create<IStorageProvider>((method, _) =>
        {
            if (method.Name != nameof(IStorageProvider.OpenFilePickerAsync))
                throw new NotSupportedException(method.Name);
            var local = path();
            return Task.FromResult<IReadOnlyList<IStorageFile>>([StorageProxy.Create<IStorageFile>((fileMethod, _) => fileMethod.Name switch
            {
                "get_Path" => new Uri(local),
                "get_Name" => Path.GetFileName(local),
                nameof(IStorageFile.OpenReadAsync) => Task.FromResult<Stream>(File.OpenRead(local)),
                _ => throw new NotSupportedException(fileMethod.Name),
            })]);
        });
        typeof(TopLevel).GetField("_storageProvider", PrivateInstance)!.SetValue(window, provider);
    }

    private static void Capture(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("DARWINBOTS_GUI_AUDIT_DIR") is not { Length: > 0 } path) return;
        Directory.CreateDirectory(path);
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        using var frame = Assert.IsAssignableFrom<Bitmap>(window.CaptureRenderedFrame());
        frame.Save(Path.Combine(path, name));
    }
}
