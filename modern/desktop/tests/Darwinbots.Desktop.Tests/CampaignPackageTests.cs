using System.Collections;
using System.Security.Cryptography;
using System.Text.Json;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class CampaignPackageTests
{
    [Fact]
    public async Task PackagedCheckpointReopensNativelyAndAReplacementIsRejected()
    {
        var directory = Directory.CreateTempSubdirectory("db2-campaign-package-");
        var nursery = directory.CreateSubdirectory("nursery");
        var file = Path.Combine(nursery.FullName, "fixture.db3s");
        var manifest = Path.Combine(nursery.FullName, "mission.json");
        try
        {
            using var engine = new NativeEngineClient(new WorldSetupOptions { Backend = "Cpu", Seed = 751 });
            engine.ImportSpecies(new("Checkpoint colony", "start stop", false, 0xff52ab76, 1, 4_000, 0, false, 0));
            engine.Tick(3);
            var expectedCycle = engine.Snapshot().NativeCycle;
            var checkpoint = engine.Save();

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

            var catalog = typeof(CampaignLobbyWindow).Assembly.GetType("Darwinbots.Desktop.Services.CampaignCatalog")!;
            var missions = Assert.IsAssignableFrom<IEnumerable>(catalog.GetMethod("Read")!.Invoke(null, [directory.FullName]));
            var available = Assert.Single(missions.Cast<object>(), mission =>
                Equals(mission.GetType().GetProperty("CanStart")!.GetValue(mission), true));
            var readCheckpoint = available.GetType().GetMethod("ReadCheckpointAsync")!;
            Task<byte[]> ReadCheckpoint() =>
                (Task<byte[]>)readCheckpoint.Invoke(available, [CancellationToken.None])!;

            using var reopened = new NativeEngineClient(new WorldSetupOptions { Backend = "Cpu" });
            reopened.Load(await ReadCheckpoint());
            var reopenedWorld = reopened.Snapshot();
            Assert.Equal(expectedCycle, reopenedWorld.NativeCycle);
            var founder = Assert.Single(reopenedWorld.Organisms);
            Assert.Equal("Checkpoint colony", reopenedWorld.Species[checked((int)founder.Species)].Name);

            checkpoint[^1] ^= 1;
            await File.WriteAllBytesAsync(file, checkpoint);
            await Assert.ThrowsAsync<InvalidDataException>(ReadCheckpoint);
        }
        finally
        {
            File.Delete(manifest);
            File.Delete(file);
            nursery.Delete();
            directory.Delete();
        }
    }
}
