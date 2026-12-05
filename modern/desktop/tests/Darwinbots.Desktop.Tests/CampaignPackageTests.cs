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
    public async Task PackagedNurseryAcceptsAStarterAndStopsAtTheCycleBudget()
    {
        var package = Path.Combine(AppContext.BaseDirectory, "Campaign", "m1", "nursery");
        using var manifest = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(package, "mission.json")));
        var mission = manifest.RootElement;
        Assert.Equal("qualified", mission.GetProperty("qualification").GetString());
        Assert.Equal("nursery.db3s", mission.GetProperty("checkpoint").GetString());
        var checkpoint = await File.ReadAllBytesAsync(Path.Combine(package, "nursery.db3s"));
        await using var session = new SimulationSession(new NativeEngineClient(new WorldSetupOptions { Backend = "Cpu" }));

        await session.LoadNurseryAttemptAsync(checkpoint, mission.GetProperty("sha256").GetString()!, "start stop end");
        var started = session.LatestSnapshot;
        Assert.Equal(0UL, started.Tick);
        Assert.Equal("running", started.CampaignProgress?.Status);
        Assert.Equal(4400, Assert.Single(started.Organisms).Energy);

        await session.StepAsync(300);
        var finished = session.LatestSnapshot;
        Assert.Equal(240UL, finished.Tick);
        var progress = Assert.IsType<CampaignProgress>(finished.CampaignProgress);
        Assert.Equal("lost", progress.Status);
        Assert.Equal("did_not_swim_into_moving_light", progress.Reason);
    }

    [Fact]
    public async Task CampaignStartChecksTheDigestAndNativeAdmissionBeforeReplacingThePond()
    {
        var directory = Directory.CreateTempSubdirectory("db2-campaign-package-");
        var nursery = directory.CreateSubdirectory("nursery");
        var file = Path.Combine(nursery.FullName, "fixture.db3s");
        var manifest = Path.Combine(nursery.FullName, "mission.json");
        try
        {
            byte[] checkpoint;
            using (var engine = new NativeEngineClient(new WorldSetupOptions { Backend = "Cpu", Seed = 751 }))
            {
                engine.ImportSpecies(new("Checkpoint colony", "start stop", false, 0xff52ab76, 1, 4_000, 0, false, 0));
                engine.Tick(3);
                checkpoint = engine.Save();
            }

            await File.WriteAllBytesAsync(file, checkpoint);
            await File.WriteAllTextAsync(manifest, JsonSerializer.Serialize(new
            {
                version = 1,
                id = "nursery",
                qualification = "qualified",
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

                    var starting = StartMission();
                    await Until(() => window.OwnedWindows.OfType<BotWorkshopWindow>().Any(draft => draft.IsVisible));
                    var workshop = Assert.Single(window.OwnedWindows.OfType<BotWorkshopWindow>(), draft => draft.IsVisible);
                    Assert.Equal("Original colony", Colony(session.LatestSnapshot));
                    var run = Assert.IsType<Button>(workshop.FindControl<Button>("ReleaseButton"));
                    RenderedSliderInput.Click(workshop, run);
                    var error = Assert.IsType<TextBlock>(workshop.FindControl<TextBlock>("ErrorText"));
                    await Until(() => error.Text?.Contains("Nursery", StringComparison.OrdinalIgnoreCase) == true);
                    Assert.Equal("Original colony", Colony(session.LatestSnapshot));
                    Assert.Null(session.LatestSnapshot.CampaignProgress);
                    workshop.Close(false);
                    await starting;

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

    private static async Task Until(Func<bool> predicate)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!predicate()) await Task.Delay(15, timeout.Token);
    }

    private static string Colony(EngineSnapshot snapshot)
    {
        var founder = Assert.Single(snapshot.Organisms);
        return snapshot.Species[checked((int)founder.Species)].Name;
    }
}
