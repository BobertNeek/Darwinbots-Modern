using System.Buffers.Binary;
using System.Reflection;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Darwinbots.Desktop;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Core.LegacyMenus;
using Darwinbots.Desktop.Services;
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class Db3sBodyRecoveryTests
{
    private const BindingFlags WindowMembers = BindingFlags.Instance | BindingFlags.NonPublic;

    [Theory]
    [InlineData("previous")]
    [InlineData("all invalid")]
    [InlineData("canceled")]
    [InlineData("superseded")]
    public async Task LiveRecoveryLoadsOlderWorldAfterNativeBodyRejection(string scenario)
    {
        var profile = Directory.CreateTempSubdirectory("db-body-recovery-live-");
        try
        {
            var (storage, good, bad, intact, broken) = await CreateSaves(profile.FullName);
            var previous = scenario == "all invalid" ? ReframeCorruptBody(intact) : intact;
            await File.WriteAllBytesAsync(good, previous);
            var config = World(profile.FullName);
            var engine = new NativeEngineClient(config);
            engine.Load(intact);
            engine.Tick(8);
            var before = engine.Save();
            await using var session = new SimulationSession(engine);
            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                var window = new MainWindow([], config, NativeEngineClientFactory.Instance, storage);
                try
                {
                    DesktopTestApplication.UseSession(window, session);
                    window.Show();
                    Field<OfflineDiagnosticRecovery>(window, "_diagnostics").RecordCheckpoint(7, bad);
                    var commands = Field<LegacyCommandRouter>(window, "_legacyCommands");
                    const LegacyCommandId recover = LegacyCommandId.RecordingRecoverLatestAutosave;
                    using var caller = new CancellationTokenSource();
                    Task<LegacyCommandResult> recovery;
                    Task<LegacyCommandResult>? superseded = null;
                    var gate = Field<SemaphoreSlim>(window, "_advanceGate");
                    await gate.WaitAsync();
                    try
                    {
                        recovery = commands.ExecuteAsync(recover, caller.Token);
                        Assert.False(recovery.IsCompleted);
                        if (scenario == "canceled") caller.Cancel();
                        if (scenario == "superseded") superseded = commands.ExecuteAsync(recover);
                    }
                    finally { gate.Release(); }
                    var result = await recovery;
                    Console.WriteLine($"live: status={result.Status}; tick={session.LatestSnapshot.Tick}");
                    Assert.Equal(previous, await File.ReadAllBytesAsync(good));
                    Assert.Equal(broken, await File.ReadAllBytesAsync(bad));
                    if (scenario == "canceled")
                    {
                        Assert.True(result.Canceled);
                        Assert.Equal(before, await session.SaveAsync());
                    }
                    else if (scenario == "all invalid")
                    {
                        Assert.StartsWith("AUTOSAVE RECOVERY FAILED · No usable autosave.", result.Status);
                        Assert.Contains("serialization failed", result.Status);
                        Assert.Equal(before, await session.SaveAsync());
                    }
                    else
                    {
                        Assert.Equal($"RECOVERED · {Path.GetFileName(good)} · LATEST AUTOSAVE COULD NOT OPEN", result.Status);
                        Assert.Equal(3ul, session.LatestSnapshot.Tick);
                    }
                    if (superseded is not null) Assert.True((await superseded).Canceled);
                    Assert.Equal(1, session.LatestSnapshot.Population);
                    Assert.False(window.FindControl<Control>("RecoveryPanel")!.IsVisible);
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
    public async Task SetupRecoveryOpensOlderWorldAfterNativeBodyRejection(bool manualResume)
    {
        var profile = Directory.CreateTempSubdirectory("db-body-recovery-cold-");
        try
        {
            var (storage, good, bad, intact, broken) = await CreateSaves(profile.FullName);
            if (manualResume) await storage.SaveLastExitSimulationAsync(broken);
            var status = $"AUTOSAVE RECOVERED · {Path.GetFileName(good)}";
            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                Window? active = null;
                var created = new List<Window>();
                var setup = Assert.IsType<SetupWindow>(typeof(App).GetMethod("CreateStartupWindow",
                    BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null,
                    [Array.Empty<string>(), storage, (Action<Window>)(window => { active = window; created.Add(window); })]));
                try
                {
                    setup.Show();
                    setup.FindControl<MenuItem>(manualResume ? "ResumeMenuItem" : "RecoverMenuItem")!
                        .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    while (active is not SetupWindow { IsVisible: true }
                        && !(active is MainWindow { IsVisible: true, DataContext: MainWindowViewModel viewModel }
                            && viewModel.Status == status))
                        await Task.Delay(10, timeout.Token);
                    Console.WriteLine($"cold: actual={active.GetType().Name}; status=" +
                        (active is SetupWindow fallback ? fallback.FindControl<TextBlock>("SetupStatus")!.Text : "AUTOSAVE RECOVERED"));
                    Assert.Equal(intact, await File.ReadAllBytesAsync(good));
                    Assert.Equal(broken, await File.ReadAllBytesAsync(bad));
                    if (manualResume)
                    {
                        var fallbackSetup = Assert.IsType<SetupWindow>(active);
                        var failure = fallbackSetup.FindControl<TextBlock>("SetupStatus")!.Text;
                        Assert.StartsWith("STARTUP LOAD FAILED · Last saved world could not be resumed", failure);
                        Assert.Contains("serialization failed", failure);
                        Assert.Equal(broken, await File.ReadAllBytesAsync(Assert.IsType<string>(storage.FindLastExitSimulation())));
                        return;
                    }
                    var recovered = Assert.IsType<MainWindow>(active);
                    using var recipe = JsonDocument.Parse(await File.ReadAllBytesAsync(Assert.IsType<string>(storage.FindLastStart())));
                    Assert.Equal(good, recipe.RootElement.GetProperty("LoadSavePath").GetString());
                    var session = Field<SimulationSession>(recovered, "_session");
                    Assert.Equal(3ul, session.LatestSnapshot.Tick);
                    Assert.Equal(1, session.LatestSnapshot.Population);
                }
                finally
                {
                    foreach (var current in created)
                    {
                        if (!current.IsVisible) continue;
                        if (current is MainWindow runtime)
                            typeof(MainWindow).GetField("_skipLastExitCheckpoint", WindowMembers)!.SetValue(runtime, true);
                        current.Close();
                    }
                    if (setup.IsVisible) setup.Close();
                }
            }, CancellationToken.None);
        }
        finally { profile.Delete(recursive: true); }
    }

    private static async Task<(AvaloniaDesktopStorageService, string, string, byte[], byte[])> CreateSaves(string profile)
    {
        var config = World(profile);
        using var engine = new NativeEngineClient(config);
        engine.ImportSpecies(new("Body integrity colony", "start stop", false, 0xff123456, 1, 1234, 0, false, 0));
        engine.Tick(3);
        var intact = engine.Save();
        engine.Tick(4);
        var validNew = engine.Save();
        var broken = ReframeCorruptBody(validNew);
        Assert.Equal(validNew[..10], broken[..10]);
        Assert.Equal(validNew.Length, broken.Length);
        Assert.Equal((uint)broken.Length - 10, BinaryPrimitives.ReadUInt32LittleEndian(broken.AsSpan(6, 4)));
        using var decoder = new NativeEngineClient(config);
        decoder.Load(validNew);
        Assert.Equal(7ul, decoder.Snapshot().Tick);
        var rejected = Assert.Throws<InvalidOperationException>(() => decoder.Load(broken));
        Assert.Contains("serialization failed:", rejected.Message);
        Assert.Equal(7ul, decoder.Snapshot().Tick); // Rejected replacement does not publish a partial world.
        decoder.Load(intact);
        Assert.Equal(3ul, decoder.Snapshot().Tick);

        var rolling = Directory.CreateDirectory(Path.Combine(profile, "Autosaves")).FullName;
        var good = Path.Combine(rolling, "autosave-20000101-000000-0000000.db3s");
        var bad = Path.Combine(rolling, "autosave-99990101-000001-0000000.db3s");
        await File.WriteAllBytesAsync(good, intact);
        await File.WriteAllBytesAsync(bad, broken);
        return (new AvaloniaDesktopStorageService(profile), good, bad, intact, broken);
    }

    private static byte[] ReframeCorruptBody(byte[] saved)
    {
        var broken = (byte[])saved.Clone();
        var tickKey = "\"tick\":"u8;
        var tickOffset = broken.AsSpan(10).IndexOf(tickKey);
        Assert.True(tickOffset > 100, "Use a real interior native payload field, not an edge magic-byte change.");
        broken[10 + tickOffset + tickKey.Length] = (byte)'?';
        return broken;
    }

    private static WorldSetupOptions World(string profile) => new()
    {
        Backend = "Cpu", Seed = 19, PopulationCapacity = 16,
        GlobalSettings = new GlobalSettings { Main = new GlobalMainSettings { SafeMode = true, MainDirectory = profile } },
    };

    private static T Field<T>(MainWindow window, string name) =>
        Assert.IsType<T>(typeof(MainWindow).GetField(name, WindowMembers)!.GetValue(window));
}
