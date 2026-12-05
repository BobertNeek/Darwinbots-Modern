using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class PositionalStartupSaveTests
{
    [Theory]
    [InlineData(true, false, null)]
    [InlineData(true, false, 7280)]
    [InlineData(true, true, 7280)]
    [InlineData(false, false, 7280)]
    [InlineData(true, true, 7280, "saves")]
    [InlineData(false, true, 7280, "saves")]
    public async Task APositionalSaveStartsInTheLoadedSimulation(bool legacyFormat, bool useLegacySaveDirectory,
        int? globalStartChloroplasts, string saveDirectory = "Saves")
    {
        var profile = Directory.CreateTempSubdirectory("darwinbots-positional-save-");
        try
        {
            var legacyDirectory = Path.Combine(profile.FullName, "Legacy Main Directory");
            var saves = Directory.CreateDirectory(Path.Combine(legacyDirectory, saveDirectory));
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            await storage.SaveGlobalSettingsAsync(new GlobalSettings
            {
                Main = new GlobalMainSettings { MainDirectory = legacyDirectory, StartChloroplasts = globalStartChloroplasts },
            });
            var name = $"Startup World {Guid.NewGuid():N}" + (legacyFormat ? ".SIM" : ".db3s");
            var path = Path.Combine(saves.FullName, name);
            using var engine = new NativeEngineClient(new WorldSetupOptions
            {
                Backend = "Cpu", Seed = 42, PopulationCapacity = 16, VegetablePopulationCap = 0,
                WorldWidth = 3000, WorldHeight = 2000, BrownianMotion = 0,
                Vegetation = Db2VegetationOptions.Default with { StartChloroplasts = 1234 },
            });
            engine.ImportSpecies(new("Startup Bot", "start stop", false, 0xff123456, 1, 1234, 0, false, 0));
            engine.Tick(3);
            var expected = engine.Snapshot();
            await File.WriteAllBytesAsync(path, legacyFormat ? engine.SaveLegacy() : engine.Save());

            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                var opened = new List<Window>();
                var closed = new List<Window>();
                using var openedHandler = Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) => opened.Add(window));
                using var closedHandler = Window.WindowClosedEvent.AddClassHandler<Window>((window, _) => closed.Add(window));
                var runtime = Assert.IsType<MainWindow>(CreateStartupWindow([useLegacySaveDirectory ? name : path], storage));
                try
                {
                    Assert.False(runtime.IsVisible);
                    Assert.Empty(closed);
                    runtime.Show();
                    var model = Assert.IsType<MainWindowViewModel>(runtime.DataContext);
                    await WaitFor(() => model.Status == "LOADED");
                    Assert.Equal(expected.NativeCycle, model.NativeCycle);
                    Assert.Equal(expected.Population, model.Population);
                    var session = Assert.IsType<SimulationSession>(typeof(MainWindow)
                        .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime));
                    var configuration = Assert.IsType<WorldConfiguration>(await session.ReadConfigurationAsync());
                    Assert.Equal(legacyFormat ? globalStartChloroplasts ?? 0 : 1234,
                        configuration.Environment.Vegetation.StartChloroplasts);
                    Assert.Same(runtime, Assert.Single(opened));
                }
                finally
                {
                    await LastExitResumeRenderedTests.CloseRuntimeAsync(runtime);
                }
            }, CancellationToken.None);
        }
        finally { profile.Delete(recursive: true); }
    }

    [Fact]
    public async Task FailedStartupDoesNotReplaceLastWorkingRecoveryArtifacts()
    {
        var profile = Directory.CreateTempSubdirectory("darwinbots-failed-start-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            var priorSetup = new WorldSetupOptions { Backend = "Cpu", Seed = 42, PopulationCapacity = 16 };
            var priorSettings = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(priorSetup);
            await storage.SaveLastStartAsync(priorSettings);
            byte[] priorSave;
            using (var engine = new NativeEngineClient(priorSetup))
            {
                engine.ImportSpecies(new("Surviving colony", "start stop", false, 0xff123456, 1, 1234, 0, false, 0));
                engine.Tick(3);
                priorSave = engine.Save();
            }
            await storage.SaveAutosaveAsync(priorSave);
            var priorCheckpoint = storage.FindLatestAutosave();
            var badPath = Path.Combine(profile.FullName, "truncated.db3s");
            await File.WriteAllBytesAsync(badPath, "DB3S"u8.ToArray());

            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                var failed = new MainWindow([], priorSetup with { Seed = 99, LoadSavePath = badPath },
                    NativeEngineClientFactory.Instance, storage);
                try
                {
                    failed.Show();
                    var model = Assert.IsType<MainWindowViewModel>(failed.DataContext);
                    await WaitFor(() => model.Status.StartsWith("ENGINE ERROR", StringComparison.Ordinal));
                }
                finally { await LastExitResumeRenderedTests.CloseRuntimeAsync(failed); }
            }, CancellationToken.None);

            Assert.Equal(priorCheckpoint, storage.FindLatestAutosave());
            Assert.Equal(priorSave, await File.ReadAllBytesAsync(priorCheckpoint!));
            Assert.Equal(priorSettings, await File.ReadAllBytesAsync(storage.FindLastStart()!));
        }
        finally { profile.Delete(recursive: true); }
    }

    [Fact]
    public async Task SetupStaysAvailableForExistingStartupOptionsOrAnUnresolvableSave()
    {
        var profile = Directory.CreateTempSubdirectory("darwinbots-positional-errors-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            await storage.SaveGlobalSettingsAsync(new GlobalSettings { Main = new GlobalMainSettings { MainDirectory = profile.FullName } });
            await storage.SaveLastExitSimulationAsync(new byte[] { 1 });
            var saves = profile.CreateSubdirectory("Saves");
            File.WriteAllText(Path.Combine(saves.FullName, "Bot Parameter.sim"), "start\nstop");
            var missingPath = Path.Combine(profile.FullName, "missing", "Bot Parameter.sim");
            await DesktopTestApplication.Session.Dispatch(() =>
            {
                var resume = Assert.IsType<SetupWindow>(CreateStartupWindow([], storage));
                Assert.True(resume.FindControl<MenuItem>("ResumeMenuItem")!.IsVisible);
                resume.Close();

                var startupBot = Assert.IsType<SetupWindow>(CreateStartupWindow(["--BOT", "Bot Parameter.sim"], storage));
                Assert.False(startupBot.FindControl<MenuItem>("ResumeMenuItem")!.IsVisible);
                Assert.DoesNotContain("STARTUP LOAD FAILED", startupBot.FindControl<TextBlock>("SetupStatus")!.Text ?? string.Empty);
                startupBot.Close();

                var missing = Assert.IsType<SetupWindow>(CreateStartupWindow([missingPath], storage));
                Assert.Contains(missingPath, missing.FindControl<TextBlock>("SetupStatus")!.Text);
                missing.Close();

                var ambiguous = Assert.IsType<SetupWindow>(CreateStartupWindow(["a.sim", "b.db3s"], storage));
                Assert.Contains("Pass one simulation file", ambiguous.FindControl<TextBlock>("SetupStatus")!.Text);
                ambiguous.Close();
            }, CancellationToken.None);
        }
        finally { profile.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RejectedColdOpenReturnsToSetupWithReasonAndCanRetry(bool positional)
    {
        var profile = Directory.CreateTempSubdirectory("darwinbots-cold-save-retry-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            var setup = new WorldSetupOptions { Backend = "Cpu", Seed = 44, PopulationCapacity = 16 };
            var lastStart = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(setup);
            await storage.SaveLastStartAsync(lastStart);
            using var engine = new NativeEngineClient(setup);
            engine.ImportSpecies(new("Recoverable colony", "start stop", false, 0xff123456, 1, 1200, 0, false, 0));
            engine.Tick(3);
            var healthy = engine.Save();
            await storage.SaveLastExitSimulationAsync(healthy);
            var lastExit = Assert.IsType<string>(storage.FindLastExitSimulation());
            var broken = healthy[..^1];
            var rejectedPath = Path.Combine(profile.FullName, "Incompatible colony.db3s");
            var acceptedPath = Path.Combine(profile.FullName, "Healthy colony.db3s");
            await File.WriteAllBytesAsync(rejectedPath, broken);
            await File.WriteAllBytesAsync(acceptedPath, healthy);

            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                var windows = new List<Window>();
                var initial = CreateStartupWindow(positional ? [rejectedPath] : [], storage, windows.Add);
                windows.Add(initial);
                try
                {
                    if (initial is SetupWindow first) Pick(first, rejectedPath);
                    initial.Show();
                    if (initial is SetupWindow firstSetup) Open(firstSetup);
                    await WaitFor(() => windows[^1] is SetupWindow { IsVisible: true } ready
                            && ready.FindControl<TextBlock>("SetupStatus")?.Text?.StartsWith("STARTUP LOAD FAILED", StringComparison.Ordinal) == true
                        || windows[^1] is MainWindow { DataContext: MainWindowViewModel model }
                            && model.Status.StartsWith("ENGINE ERROR", StringComparison.Ordinal));
                    var restored = Assert.IsType<SetupWindow>(windows[^1]);
                    var message = restored.FindControl<TextBlock>("SetupStatus")!.Text;
                    Assert.Contains("Incompatible colony.db3s", message);
                    Assert.Contains("payload length does not match header", message);
                    Assert.DoesNotContain(windows.OfType<MainWindow>(), window => window.IsVisible);
                    Assert.Equal(broken, await File.ReadAllBytesAsync(rejectedPath));
                    Assert.Equal(healthy, await File.ReadAllBytesAsync(lastExit));
                    Assert.Equal(lastStart, await File.ReadAllBytesAsync(storage.FindLastStart()!));

                    Pick(restored, acceptedPath);
                    Open(restored);
                    await WaitFor(() => windows[^1] is MainWindow { DataContext: MainWindowViewModel { Status: "LOADED" } });
                    var reopened = Assert.IsType<MainWindowViewModel>(Assert.IsType<MainWindow>(windows[^1]).DataContext);
                    Assert.Equal(engine.Snapshot().NativeCycle, reopened.NativeCycle);
                    Assert.Equal(1, reopened.Population);
                    Assert.Equal(healthy, await File.ReadAllBytesAsync(acceptedPath));
                }
                finally
                {
                    foreach (var window in windows.Where(value => value.IsVisible).ToArray())
                    {
                        if (window is MainWindow runtime) await LastExitResumeRenderedTests.CloseRuntimeAsync(runtime);
                        else window.Close();
                    }
                }
            }, CancellationToken.None);
        }
        finally { profile.Delete(recursive: true); }

        static void Open(SetupWindow window) => window.FindControl<MenuItem>("OpenSaveMenuItem")!
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

        static void Pick(SetupWindow window, string path)
        {
            var file = StorageProxy.Create<IStorageFile>((method, _) => method.Name == "get_Path"
                ? new Uri(path)
                : throw new NotSupportedException(method.Name));
            var picker = StorageProxy.Create<IStorageProvider>((method, _) => method.Name == nameof(IStorageProvider.OpenFilePickerAsync)
                ? Task.FromResult<IReadOnlyList<IStorageFile>>([file])
                : throw new NotSupportedException(method.Name));
            typeof(TopLevel).GetField("_storageProvider", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, picker);
        }
    }

    [Theory]
    [InlineData("resume", false)]
    [InlineData("open", false)]
    [InlineData("new", false)]
    [InlineData("resume", true)]
    public async Task OrdinaryColdWorldOnlyFailsForWorldErrorsNotUnavailableRecipe(string route, bool rejectSave)
    {
        var profile = Directory.CreateTempSubdirectory("darwinbots-cold-metadata-write-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            var setup = new WorldSetupOptions { Backend = "Cpu", Seed = 63, PopulationCapacity = 16 };
            var priorRecipe = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(setup);
            await storage.SaveLastStartAsync(priorRecipe);
            var recipePath = Assert.IsType<string>(storage.FindLastStart());
            // A directory at the diagnostic-only writer lock produces a real, isolated I/O denial.
            // The native archive and all other profile paths are still ordinary writable files.
            File.Delete(recipePath + ".lock");
            Directory.CreateDirectory(recipePath + ".lock");
            const ulong expectedTick = 3;
            byte[] fileBytes = [];
            string? path = null;
            if (route != "new")
            {
                using var engine = new NativeEngineClient(setup);
                engine.ImportSpecies(new("Saved colony", "start stop", false, 0xff123456, 1, 1200, 0, false, 0));
                engine.Tick((uint)expectedTick);
                var healthy = engine.Save();
                fileBytes = rejectSave ? healthy[..^1] : healthy;
                if (route == "resume")
                {
                    await storage.SaveLastExitSimulationAsync(fileBytes);
                    path = Assert.IsType<string>(storage.FindLastExitSimulation());
                }
                else
                {
                    path = Path.Combine(profile.FullName, "Saved colony.db3s");
                    await File.WriteAllBytesAsync(path, fileBytes);
                }
            }

            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var startupComplete = typeof(MainWindow).GetField("_startupComplete", flags)!;
                var skipExitCheckpoint = typeof(MainWindow).GetField("_skipLastExitCheckpoint", flags)!;
                var sessionField = typeof(MainWindow).GetField("_session", flags)!;
                var all = new List<Window>();
                var initial = Assert.IsType<SetupWindow>(CreateStartupWindow([], storage, window =>
                {
                    if (window is MainWindow game) skipExitCheckpoint.SetValue(game, true);
                    all.Add(window);
                }));
                all.Add(initial);
                try
                {
                    if (route == "open")
                    {
                        var file = StorageProxy.Create<IStorageFile>((method, _) => method.Name == "get_Path"
                            ? new Uri(path!) : throw new NotSupportedException(method.Name));
                        var chooser = StorageProxy.Create<IStorageProvider>((method, _) =>
                            method.Name == nameof(IStorageProvider.OpenFilePickerAsync)
                                ? Task.FromResult<IReadOnlyList<IStorageFile>>([file])
                                : throw new NotSupportedException(method.Name));
                        typeof(TopLevel).GetField("_storageProvider", flags)!.SetValue(initial, chooser);
                    }
                    initial.Show();
                    if (route == "new")
                        initial.FindControl<Button>("CreateWorldButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    else
                        initial.FindControl<MenuItem>(route == "resume" ? "ResumeMenuItem" : "OpenSaveMenuItem")!
                            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

                    await WaitFor(() => all[^1] is SetupWindow { IsVisible: true } returned && returned != initial
                        || all[^1] is MainWindow { IsVisible: true, DataContext: MainWindowViewModel model } active
                        && (startupComplete.GetValue(active) is true || model.Status.StartsWith("ENGINE ERROR", StringComparison.Ordinal)));
                    if (rejectSave)
                    {
                        var fallback = Assert.IsType<SetupWindow>(all[^1]);
                        var status = fallback.FindControl<TextBlock>("SetupStatus")!.Text;
                        Assert.Contains("payload length does not match header", status);
                        Assert.DoesNotContain("last-start.json.lock", status);
                        Assert.DoesNotContain(all.OfType<MainWindow>(), game => game.IsVisible);
                    }
                    else
                    {
                        var active = Assert.IsType<MainWindow>(all[^1]);
                        Assert.True(startupComplete.GetValue(active) is true);
                        var status = Assert.IsType<MainWindowViewModel>(active.DataContext).Status;
                        Assert.Contains("LAST START SETTINGS COULD NOT BE UPDATED", status);
                        var session = Assert.IsType<SimulationSession>(sessionField.GetValue(active));
                        if (route != "new")
                            Assert.Equal(expectedTick, session.LatestSnapshot.Tick);
                        var prior = session.LatestSnapshot.Tick;
                        Assert.True(session.LatestSnapshot.Population > 0);
                        active.FindControl<Button>("StepButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        await WaitFor(() => session.LatestSnapshot.Tick == prior + 1);
                    }
                }
                finally
                {
                    foreach (var window in all.Where(w => w.IsVisible).Reverse().ToArray())
                        window.Close();
                }
            }, CancellationToken.None);

            Assert.Equal(priorRecipe, await File.ReadAllBytesAsync(recipePath));
            if (path is not null) Assert.Equal(fileBytes, await File.ReadAllBytesAsync(path));
        }
        finally { profile.Delete(recursive: true); }
    }

    private static Window CreateStartupWindow(string[] arguments, IDesktopStorageService storage, Action<Window>? changed = null) =>
        Assert.IsAssignableFrom<Window>(typeof(App).GetMethod("CreateStartupWindow", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [arguments, storage, changed ?? (_ => { })]));

    private static async Task WaitFor(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(10);
        Assert.True(condition(), "Timed out waiting for the startup simulation workflow.");
    }
}
