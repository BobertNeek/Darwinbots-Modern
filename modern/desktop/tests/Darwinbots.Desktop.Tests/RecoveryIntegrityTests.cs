using Darwinbots.Desktop.Services;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class RecoveryIntegrityTests
{
    [Theory]
    [InlineData("rolling")]
    [InlineData("last-exit")]
    [InlineData("restart")]
    public async Task EmptySerializationCannotReplaceAnExistingWorld(string destination)
    {
        var profile = Directory.CreateTempSubdirectory("db-remaster-empty-write-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            Func<ReadOnlyMemory<byte>, Task> save = destination switch
            {
                "rolling" => storage.SaveAutosaveAsync,
                "last-exit" => storage.SaveLastExitSimulationAsync,
                _ => storage.SaveRestartContinuationAsync,
            };
            Func<string?> find = destination switch
            {
                "rolling" => storage.FindLatestAutosave,
                "last-exit" => storage.FindLastExitSimulation,
                _ => storage.FindRestartContinuation,
            };
            var original = CheckpointFrameTests.FramedPayload(11);
            await save(original);
            var previous = Assert.IsType<string>(find());
            await Assert.ThrowsAsync<InvalidDataException>(() => save(ReadOnlyMemory<byte>.Empty));
            Assert.Equal(previous, find());
            Assert.Equal(original, await File.ReadAllBytesAsync(previous));
            Assert.Single(profile.GetFiles("*", SearchOption.AllDirectories));
        }
        finally { profile.Delete(recursive: true); }
    }

    [Fact]
    public async Task RecoveryAndArchiveIgnoreAnEmptyNewestCheckpoint()
    {
        var profile = Directory.CreateTempSubdirectory("db-remaster-empty-read-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            var directory = profile.CreateSubdirectory("Autosaves");
            var good = Path.Combine(directory.FullName, "autosave-20261201-121500-0000000.db3s");
            var empty = Path.Combine(directory.FullName, "autosave-20261201-121501-0000000.db3s");
            var original = CheckpointFrameTests.FramedPayload(11);
            await File.WriteAllBytesAsync(good, original);
            await File.WriteAllBytesAsync(empty, []);
            Assert.Equal(good, storage.FindLatestAutosave());
            var archive = await storage.ArchiveLatestAutosaveAsync(new DateTime(2026, 12, 1, 18, 0, 0), CancellationToken.None);
            Assert.Equal(original, await File.ReadAllBytesAsync(Assert.IsType<string>(archive)));
            File.Delete(good);
            Assert.Null(storage.FindLatestAutosave());
            Assert.Null(await storage.ArchiveLatestAutosaveAsync(new DateTime(2026, 12, 2), CancellationToken.None));
        }
        finally { profile.Delete(recursive: true); }
    }

    [Fact]
    public async Task TruncatedBoundaryArchiveIsNotReportedAsACompletedBackup()
    {
        var profile = Directory.CreateTempSubdirectory("db-remaster-empty-archive-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            var original = CheckpointFrameTests.FramedPayload(13);
            await storage.SaveAutosaveAsync(original);
            var boundary = new DateTime(2026, 12, 1, 18, 0, 0);
            var truncated = Path.Combine(profile.CreateSubdirectory("Autosaves/Backups").FullName, "autosave-20261201-180000.db3s");
            await File.WriteAllBytesAsync(truncated, []);
            var recovered = await Task.WhenAll(Enumerable.Range(0, 4)
                .Select(_ => storage.ArchiveLatestAutosaveAsync(boundary, CancellationToken.None)));
            var restored = Assert.IsType<string>(Assert.Single(recovered.Distinct()));
            Assert.Equal(original, await File.ReadAllBytesAsync(restored));
            await storage.SaveAutosaveAsync(CheckpointFrameTests.FramedPayload(11));
            Assert.Equal(restored, await storage.ArchiveLatestAutosaveAsync(boundary, CancellationToken.None));
            Assert.Equal(original, await File.ReadAllBytesAsync(restored));
        }
        finally { profile.Delete(recursive: true); }
    }
}
