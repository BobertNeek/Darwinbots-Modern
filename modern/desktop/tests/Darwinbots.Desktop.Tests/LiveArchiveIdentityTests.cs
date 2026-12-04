using System.Globalization;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.VisualTree;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class LiveArchiveIdentityTests
{
    // File-menu reseeding offers a new *restart metadata* seed even before the
    // chooser returns. Neither that nor a failed load changes which world opened.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFailedF2KeepsTheVisiblyOpenedSeedAndF7AdvancesTheRetainedWorld(bool newSeedOnLoad)
    {
        const ulong archivedSeed = ulong.MaxValue;
        byte[] saved;
        using (var source = new NativeEngineClient(backend: "Cpu", capacity: 16, seed: archivedSeed))
        {
            source.ImportSpecies(new("Archive two", "start stop", false, 0xff557799, 2, 1900, 0, false, 0));
            source.Tick(5);
            saved = source.Save();
        }
        var profile = Directory.CreateTempSubdirectory("darwinbots-opened-identity-");
        try
        {
            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                var storage = new AuditStorageService();
                var opts = new WorldSetupOptions
                {
                    Backend = "Cpu", Seed = 0, TicksPerUpdate = 1, PopulationCapacity = 16,
                    Species = [new("Initial one", "start stop", false, 0xff776644, 1, 1900, 0, false, 0)],
                    GlobalSettings = new() { Main = new() { MainDirectory = profile.FullName } },
                };
                var window = new MainWindow([], opts, NativeEngineClientFactory.Instance, storage, newSeedOnLoad: newSeedOnLoad)
                    { WindowState = WindowState.Normal, Width = 720, Height = 520 };
                var model = Assert.IsType<MainWindowViewModel>(window.DataContext);
                try
                {
                    window.Show();
                    await Until(() => model.Status.StartsWith("WORLD READY", StringComparison.Ordinal));
                    var session = Assert.IsType<SimulationSession>(
                        typeof(MainWindow).GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window));
                    CheckOpenedLabel(0);
                    Assert.Equal(1, session.LatestSnapshot.Population);

                    storage.OpenedSimulation = saved;
                    Press(Key.F2, PhysicalKey.F2);
                    await Until(() => model.Status == "LOADED");
                    CheckOpenedLabel(archivedSeed);
                    Assert.Equal(archivedSeed, (await session.ReadConfigurationAsync())!.Seed);
                    Assert.Equal(2, session.LatestSnapshot.Population);
                    var openedCycle = Assert.IsType<int>(session.LatestSnapshot.NativeCycle);

                    storage.OpenedSimulation = saved[..^12];
                    Press(Key.F2, PhysicalKey.F2);
                    await Until(() => model.Status.Contains("failed", StringComparison.OrdinalIgnoreCase));
                    Assert.Equal(openedCycle, session.LatestSnapshot.NativeCycle);
                    Assert.Equal(2, session.LatestSnapshot.Population);
                    CheckOpenedLabel(archivedSeed);
                    if (!newSeedOnLoad) Assert.Equal(archivedSeed, (await session.ReadConfigurationAsync())!.Seed);

                    Press(Key.F7, PhysicalKey.F7);
                    await Until(() => session.LatestSnapshot.NativeCycle == openedCycle + 1);
                    CheckOpenedLabel(archivedSeed);
                    Assert.Equal(2, session.LatestSnapshot.Population);
                }
                finally
                {
                    typeof(MainWindow).GetField("_skipLastExitCheckpoint", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .SetValue(window, true);
                    window.Close();
                }

                void CheckOpenedLabel(ulong seed)
                {
                    var label = Assert.IsType<TextBlock>(window.FindControl<TextBlock>("OpenedWorldSeed"));
                    Assert.True(label.IsEffectivelyVisible);
                    Assert.Equal($"Seed {seed.ToString(CultureInfo.InvariantCulture)}", label.Text);
                    window.UpdateLayout();
                    var origin = label.TranslatePoint(default, window)!.Value;
                    Assert.InRange(origin.X, 0, 720 - label.Bounds.Width);
                    Assert.InRange(origin.Y, 0, 520 - label.Bounds.Height);
                }
                void Press(Key key, PhysicalKey physical)
                {
                    window.KeyPress(key, RawInputModifiers.None, physical, null);
                    window.KeyRelease(key, RawInputModifiers.None, physical, null);
                }
                async Task Until(Func<bool> ready)
                {
                    var end = DateTime.UtcNow.AddSeconds(10);
                    while (!ready())
                    {
                        Assert.True(DateTime.UtcNow < end, "Unexpected live state: " + model.Status);
                        await Task.Delay(8);
                    }
                }
            }, CancellationToken.None);
        }
        finally { profile.Delete(true); }
    }
}
