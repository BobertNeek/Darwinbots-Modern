using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class CampaignPackageTests
{
    [Fact]
    public async Task CampaignStartLoadsTheVerifiedPondAndRejectsAChangedCheckpoint()
    {
        var directory = Directory.CreateTempSubdirectory("db2-campaign-package-");
        var nursery = directory.CreateSubdirectory("nursery");
        var file = Path.Combine(nursery.FullName, "fixture.db3s");
        var manifest = Path.Combine(nursery.FullName, "mission.json");
        try
        {
            byte[] checkpoint;
            int? expectedCycle;
            using (var engine = new NativeEngineClient(new WorldSetupOptions { Backend = "Cpu", Seed = 751 }))
            {
                engine.ImportSpecies(new("Checkpoint colony", "start stop", false, 0xff52ab76, 1, 4_000, 0, false, 0));
                engine.Tick(3);
                expectedCycle = engine.Snapshot().NativeCycle;
                checkpoint = engine.Save();
            }

            await File.WriteAllBytesAsync(file, checkpoint);
            await File.WriteAllTextAsync(manifest, JsonSerializer.Serialize(new
            {
                version = 1,
                id = "nursery",
                checkpoint = "fixture.db3s",
                sha256 = Convert.ToHexString(SHA256.HashData(checkpoint)),
                objective = "Open the qualification fixture.",
                restrictions = "Verification fixture",
            }));

            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                var setup = new WorldSetupOptions
                {
                    Backend = "Cpu", Seed = 77, PreferPondView = true,
                    Species = [new("Original colony", "start stop", false, 0xff57b6df, 1, 4_000, 0, false, 0)],
                };
                var window = new MainWindow([], setup, NativeEngineClientFactory.Instance, new AuditStorageService())
                {
                    WindowState = WindowState.Normal,
                    Width = 720,
                    Height = 520,
                };
                try
                {
                    window.Show();
                    var model = Assert.IsType<MainWindowViewModel>(window.DataContext);
                    for (var i = 0; i < 300 && !model.Status.StartsWith("WORLD READY", StringComparison.Ordinal); i++)
                        await Task.Delay(15);
                    Assert.StartsWith("WORLD READY", model.Status);
                    var session = Assert.IsType<SimulationSession>(typeof(MainWindow)
                        .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window));
                    Assert.Equal("Original colony", Colony(session.LatestSnapshot));

                    var openCampaign = typeof(MainWindow)
                        .GetMethod("OpenCampaignAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    Task StartMission()
                    {
                        var opening = Assert.IsAssignableFrom<Task>(openCampaign.Invoke(window, [directory.FullName, null]));
                        var lobby = Assert.Single(window.OwnedWindows.OfType<CampaignLobbyWindow>());
                        var start = Assert.IsType<Button>(lobby.FindControl<Button>("StartMission"));
                        Assert.True(start.IsEnabled);
                        RenderedSliderInput.Click(lobby, start);
                        return opening.WaitAsync(TimeSpan.FromSeconds(10));
                    }

                    await StartMission();
                    Assert.Equal("CAMPAIGN · The Nursery", model.Status);
                    Assert.Equal(expectedCycle, session.LatestSnapshot.NativeCycle);
                    Assert.Equal("Checkpoint colony", Colony(session.LatestSnapshot));

                    checkpoint[^1] ^= 1;
                    await File.WriteAllBytesAsync(file, checkpoint);
                    var runningWorld = session.LatestSnapshot;
                    await StartMission();
                    Assert.Contains("campaign checkpoint failed verification", model.Status, StringComparison.OrdinalIgnoreCase);
                    Assert.Same(runningWorld, session.LatestSnapshot);
                }
                finally
                {
                    foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
                    window.Close();
                }
            }, CancellationToken.None);
        }
        finally
        {
            File.Delete(manifest);
            File.Delete(file);
            nursery.Delete();
            directory.Delete();
        }
    }

    private static string Colony(EngineSnapshot snapshot)
    {
        var founder = Assert.Single(snapshot.Organisms);
        return snapshot.Species[checked((int)founder.Species)].Name;
    }
}
