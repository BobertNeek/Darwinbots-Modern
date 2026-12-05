using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Core.LegacyMenus;
using Darwinbots.Desktop.Services;
using Darwinbots.Desktop.Views;
using Darwinbots.Desktop.ViewModels;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class LiveRecoveryFallbackTests
{
    private const BindingFlags WindowMembers = BindingFlags.Instance | BindingFlags.NonPublic;

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(true, false, false, true)]
    [InlineData(true, true, false, false)]
    [InlineData(true, true, true, false)]
    public async Task RecoverLastGoodNativeWorldOrLeaveTheLiveWorldUntouched(bool damageLatest, bool damagePrevious,
        bool damageProtected, bool unsupportedLatestVersion)
    {
        var profile = Directory.CreateTempSubdirectory("darwinbots-live-recovery-fallback-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            var setup = new WorldSetupOptions
            {
                Backend = "Cpu", Seed = 19, PopulationCapacity = 16,
                GlobalSettings = new GlobalSettings { Main = new GlobalMainSettings { SafeMode = true, MainDirectory = profile.FullName } },
            };
            var engine = new NativeEngineClient(setup);
            engine.ImportSpecies(new("Recovery colony", "start stop", false, 0xff123456, 1, 1234, 0, false, 0));
            engine.Tick(3);
            await storage.SaveAutosaveAsync(engine.Save());
            var intact = Assert.IsType<string>(storage.FindLatestAutosave());
            engine.Tick(4);
            await using var session = new SimulationSession(engine);
            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                var window = new MainWindow([], setup, new AuditEngineClientFactory(), storage);
                try
                {
                    DesktopTestApplication.UseSession(window, session);
                    window.Show();
                    var save = typeof(MainWindow).GetMethod("SaveAutomaticCheckpointAsync", WindowMembers)!;
                    await Assert.IsAssignableFrom<Task>(save.Invoke(window, []));
                    var selected = Assert.IsType<string>(storage.FindLatestAutosave());
                    Assert.NotEqual(intact, selected);
                    var diagnostic = Field<OfflineDiagnosticRecovery>(window, "_diagnostics");
                    Assert.Equal(selected, diagnostic.RecoveryArtifactPath);

                    var contents = await File.ReadAllBytesAsync(selected);
                    var latestBytes = contents;
                    if (damageLatest)
                    {
                        latestBytes = unsupportedLatestVersion ? (byte[])contents.Clone() : contents[..^1];
                        if (unsupportedLatestVersion)
                            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(latestBytes.AsSpan(4, 2), ushort.MaxValue);
                        await File.WriteAllBytesAsync(selected, latestBytes);
                        Assert.False(storage.CanUseRecoveryArtifact(selected));
                    }
                    if (damagePrevious)
                    {
                        var previous = await File.ReadAllBytesAsync(intact);
                        await File.WriteAllBytesAsync(intact, previous[..^1]);
                    }
                    var archive = Assert.Single(Directory.GetFiles(VerifiedAutosaveTests.ProtectedDirectory(profile), "*.db3s"));
                    var archiveBytes = await File.ReadAllBytesAsync(archive);
                    Assert.Equal(contents, archiveBytes);
                    if (damageProtected) await File.WriteAllBytesAsync(archive, archiveBytes[..^1]);
                    var expected = !damageLatest ? selected : !damagePrevious ? intact : !damageProtected ? archive : null;
                    Assert.Equal(expected, storage.FindLatestAutosave());
                    Assert.Null(storage.FindLastStart()); // no JSON recipe in this disposable native-save fixture

                    var commands = Field<LegacyCommandRouter>(window, "_legacyCommands");
                    var result = await commands.ExecuteAsync(LegacyCommandId.RecordingRecoverLatestAutosave);
                    if (expected is null)
                    {
                        Assert.False(commands.GetState(LegacyCommandId.RecordingRecoverLatestAutosave).Enabled);
                        Assert.Equal("No autosave recovery artifact is available.", result.Status);
                    }
                    else
                    {
                        Assert.True(commands.GetState(LegacyCommandId.RecordingRecoverLatestAutosave).Enabled);
                        var warning = damageLatest ? " · LATEST AUTOSAVE COULD NOT OPEN" : "";
                        Assert.Equal($"RECOVERED · {Path.GetFileName(expected)}{warning}", result.Status);
                    }
                    Assert.Equal(damageLatest && !damagePrevious ? 3ul : 7ul, session.LatestSnapshot.Tick);
                    Assert.Equal(1, session.LatestSnapshot.Population);
                    Assert.False(window.FindControl<Control>("RecoveryPanel")!.IsVisible);
                    Assert.Equal(latestBytes, await File.ReadAllBytesAsync(selected));
                    Assert.Equal(damageProtected ? archiveBytes[..^1] : archiveBytes, await File.ReadAllBytesAsync(archive));
                }
                finally
                {
                    typeof(MainWindow).GetField("_session", WindowMembers)!.SetValue(window, null);
                    window.Close();
                }
            }, CancellationToken.None);
        }
        finally { profile.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LiveExplicitRecoveryUsesLatestButAttachedFaultRetainsItsCheckpoint(bool attachedFault)
    {
        var profile = Directory.CreateTempSubdirectory("darwinbots-live-latest-choice-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            var setup = new WorldSetupOptions
            {
                Backend = "Cpu", Seed = 19, PopulationCapacity = 16, VegetablePopulationCap = 0,
                Recording = new(AutosaveInterval: 3),
                GlobalSettings = new() { Main = new() { SafeMode = true, NewSeedOnLoad = false, MainDirectory = profile.FullName } },
                Species = [new("Shared colony", "start stop", false, 0xff8750c1, 1, 1250, 0, false, 0)],
            };
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                var a = new MainWindow([], setup, NativeEngineClientFactory.Instance, storage);
                MainWindow? b = null;
                try
                {
                    a.Show();
                    await Until(() => Field<bool>(a, "_startupComplete"), "first actual window starts");
                    var sa = Field<SimulationSession>(a, "_session");
                    Assert.NotNull(sa.LatestSnapshot.NativeCycle);
                    while (sa.LatestSnapshot.Tick < 3) await Step(a, sa);
                    var old = Assert.IsType<string>(storage.FindLatestAutosave());
                    var original = await File.ReadAllBytesAsync(old);
                    var colony = Assert.Single(sa.LatestSnapshot.Organisms).UniqueId;
                    await Step(a, sa);
                    // One available save: identical ordinary behavior, no fallback warning.
                    await Recover(a, false, 3, old);
                    Assert.Equal("RECOVERED · " + Path.GetFileName(old), Status(a));
                    await Step(a, sa);

                    b = new MainWindow([], setup with { LoadSavePath = old, Species = [] },
                        NativeEngineClientFactory.Instance, new AvaloniaDesktopStorageService(profile.FullName));
                    b.Show();
                    await Until(() => Field<bool>(b, "_startupComplete"), "second actual window opens same checkpoint");
                    var sb = Field<SimulationSession>(b, "_session");
                    Assert.Equal(3ul, sb.LatestSnapshot.Tick);
                    Assert.Equal(colony, Assert.Single(sb.LatestSnapshot.Organisms).UniqueId);
                    while (sb.LatestSnapshot.Tick < 6) await Step(b, sb);
                    var latest = Assert.IsType<string>(storage.FindLatestAutosave());
                    var latestBytes = await File.ReadAllBytesAsync(latest);
                    Assert.NotEqual(old, latest);
                    Assert.False(original.SequenceEqual(latestBytes));
                    Assert.Equal(new[] { latest, old }, storage.EnumerateAutosaveRecoveryCandidates().Take(2));

                    if (attachedFault)
                    {
                        // Local deterministic error injection only; run the actual
                        // handler and click its real attached Recover button.
                        var report = typeof(MainWindow).GetMethod("HandleEngineErrorAsync", WindowMembers)!;
                        await Assert.IsAssignableFrom<Task>(report.Invoke(a,
                            [new IOException("Local test read failure."), false]));
                        Assert.True(a.FindControl<Control>("RecoveryPanel")!.IsVisible);
                        Assert.Contains(Path.GetFileName(old), a.FindControl<TextBlock>("RecoveryArtifactText")!.Text);
                    }
                    var expectedTick = attachedFault ? 3ul : 6ul;
                    var expectedFile = attachedFault ? old : latest;
                    await Recover(a, attachedFault, expectedTick, expectedFile);
                    Assert.Equal("RECOVERED · " + Path.GetFileName(expectedFile), Status(a));
                    Assert.Equal(colony, Assert.Single(sa.LatestSnapshot.Organisms).UniqueId);
                    Assert.False(a.FindControl<Control>("RecoveryPanel")!.IsVisible);
                    await Step(a, sa);
                    Assert.Equal(expectedTick + 1, sa.LatestSnapshot.Tick);
                    Assert.Equal(original, await File.ReadAllBytesAsync(old));
                    Assert.Equal(latestBytes, await File.ReadAllBytesAsync(latest));
                }
                finally
                {
                    foreach (var window in new[] { b, a })
                    {
                        if (window is not { IsVisible: true }) continue;
                        typeof(MainWindow).GetField("_skipLastExitCheckpoint", WindowMembers)!.SetValue(window, true);
                        window.Close();
                    }
                }
            }, timeout.Token);

            async Task Until(Func<bool> condition, string stage)
            {
                try { while (!condition()) await Task.Delay(10, timeout.Token); }
                catch (OperationCanceledException error) { throw new TimeoutException(stage, error); }
            }

            async Task Step(MainWindow window, SimulationSession session)
            {
                var tick = session.LatestSnapshot.Tick;
                var step = window.FindControl<Button>("StepButton")!;
                Assert.True(step.IsEnabled);
                step.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Until(() => session.LatestSnapshot.Tick > tick
                    && Field<SemaphoreSlim>(window, "_advanceGate").CurrentCount == 1, "actual Step/checkpoint settled");
                Assert.Equal(tick + 1, session.LatestSnapshot.Tick);
            }

            async Task Recover(MainWindow window, bool fromFault, ulong expectedTick, string expectedFile)
            {
                var epoch = Field<int>(window, "_worldLoadGeneration");
                if (fromFault)
                {
                    var button = window.FindControl<Button>("RecoveryRecoverButton")!;
                    Assert.True(button.IsVisible && button.IsEnabled);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                else
                {
                    var menu = window.FindControl<LegacyMenuBar>("HistoricMenuBar")!
                        .FindCommandItem(LegacyCommandId.RecordingRecoverLatestAutosave)!;
                    Assert.True(menu.IsEnabled && menu.IsVisible);
                    menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                }
                await Until(() => Field<int>(window, "_worldLoadGeneration") == epoch + 1
                    && Status(window).StartsWith("RECOVERED · ", StringComparison.Ordinal)
                    && !Field<bool>(window, "_loadingSimulation"), "real recovery settled");
                Assert.Equal(expectedTick, Field<SimulationSession>(window, "_session").LatestSnapshot.Tick);
                Assert.Equal(Path.GetFileName(expectedFile), window.FindControl<TextBlock>("OpenedWorldArchive")!.Text);
            }

            static string Status(MainWindow window) => ((MainWindowViewModel)window.DataContext!).Status;
        }
        finally { profile.Delete(recursive: true); }
    }

    private static T Field<T>(MainWindow window, string name) =>
        Assert.IsType<T>(typeof(MainWindow).GetField(name, WindowMembers)!.GetValue(window));
}
