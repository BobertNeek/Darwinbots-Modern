using System.Reflection;
using Avalonia.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Core.LegacyMenus;
using Darwinbots.Desktop.Services;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class LiveRecoveryFallbackTests
{
    private const BindingFlags WindowMembers = BindingFlags.Instance | BindingFlags.NonPublic;

    [Fact]
    public async Task SafemodeRejectsARememberedTruncatedCheckpointInsteadOfRetryingItForever()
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
                    await File.WriteAllBytesAsync(selected, contents[..^1]);
                    Assert.Equal(intact, storage.FindLatestAutosave());

                    var commands = Field<LegacyCommandRouter>(window, "_legacyCommands");
                    var result = await commands.ExecuteAsync(LegacyCommandId.RecordingRecoverLatestAutosave);
                    Assert.Equal($"RECOVERED · {Path.GetFileName(intact)}", result.Status);
                    Assert.Equal(3ul, session.LatestSnapshot.Tick);
                    Assert.Equal(1, session.LatestSnapshot.Population);
                    Assert.False(window.FindControl<Control>("RecoveryPanel")!.IsVisible);
                    Assert.Equal(contents[..^1], await File.ReadAllBytesAsync(selected));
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

    private static T Field<T>(MainWindow window, string name) =>
        Assert.IsType<T>(typeof(MainWindow).GetField(name, WindowMembers)!.GetValue(window));
}
