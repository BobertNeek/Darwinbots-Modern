using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class RecoverableWorldAcceptanceTests
{
    // Prove recovery with an actual disposable one-bot world, not a nonempty sentinel.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task TwoBackupRequestsReopenTheHealthyWorldDespiteDamage(bool damagePriorArchive, bool truncate)
    {
        var profile = Directory.CreateTempSubdirectory("db2-r2-qa-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            var opts = new WorldSetupOptions { Backend = "Cpu", Seed = 42, PopulationCapacity = 16,
                VegetablePopulationCap = 0, WorldWidth = 3000, WorldHeight = 2000 };
            using var world = new NativeEngineClient(opts);
            world.ImportSpecies(new("QA scout", "start stop", false, 0xff123456, 1, 1234, 0, false, 0));
            world.Tick(7);
            var state = world.Snapshot();
            var good = world.Save();
            await storage.SaveAutosaveAsync(good);
            var folder = Path.GetDirectoryName(storage.FindLatestAutosave())!;
            var boundary = new DateTime(2026, 3, 4, 12, 30, 0);
            byte[] damaged = truncate ? good[..^1] : [];
            if (damagePriorArchive)
            {
                var backups = Directory.CreateDirectory(Path.Combine(folder, "Backups"));
                await File.WriteAllBytesAsync(Path.Combine(backups.FullName, "autosave-20260304-123000.db3s"), damaged);
            }
            else
            {
                await File.WriteAllBytesAsync(Path.Combine(folder, "autosave-20990304-123000-0000000.db3s"), damaged);
            }

            var results = await Task.WhenAll(
                storage.ArchiveLatestAutosaveAsync(boundary, CancellationToken.None),
                storage.ArchiveLatestAutosaveAsync(boundary, CancellationToken.None));
            var path = Assert.IsType<string>(results[0]);
            Assert.Equal(path, results[1]);
            var archived = await File.ReadAllBytesAsync(path);
            Assert.Equal(good, archived);
            using var reopened = new NativeEngineClient(opts);
            reopened.Load(archived);
            Assert.Equal(state.NativeCycle, reopened.Snapshot().NativeCycle);
            Assert.Equal(state.Population, reopened.Snapshot().Population);
            reopened.Tick(1);
            Assert.Equal(state.NativeCycle + 1, reopened.Snapshot().NativeCycle);
        }
        finally { profile.Delete(recursive: true); }
    }
}
