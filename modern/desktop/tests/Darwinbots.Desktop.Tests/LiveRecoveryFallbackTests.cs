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

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public async Task RecoverLastGoodNativeWorldOrLeaveTheLiveWorldUntouched(bool damageLatest, bool damagePrevious, bool damageProtected)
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
                    if (damageLatest) await File.WriteAllBytesAsync(selected, contents[..^1]);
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
                        Assert.Equal($"RECOVERED · {Path.GetFileName(expected)}", result.Status);
                    }
                    Assert.Equal(damageLatest && !damagePrevious ? 3ul : 7ul, session.LatestSnapshot.Tick);
                    Assert.Equal(1, session.LatestSnapshot.Population);
                    Assert.False(window.FindControl<Control>("RecoveryPanel")!.IsVisible);
                    Assert.Equal(damageLatest ? contents[..^1] : contents, await File.ReadAllBytesAsync(selected));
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

    private static T Field<T>(MainWindow window, string name) =>
        Assert.IsType<T>(typeof(MainWindow).GetField(name, WindowMembers)!.GetValue(window));
}
