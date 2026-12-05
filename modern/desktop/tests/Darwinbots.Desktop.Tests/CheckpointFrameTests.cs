using System.Buffers.Binary;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class CheckpointFrameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecoveryAndBackupsFallPastAFileTruncatedAfterTheHeader(bool archiveAlreadyTruncated)
    {
        var profile = Directory.CreateTempSubdirectory("db-remaster-truncated-world-");
        try
        {
            var seed = new WorldSetupOptions { Backend = "Cpu", Seed = 41, PopulationCapacity = 16 };
            using var engine = new NativeEngineClient(seed);
            engine.ImportSpecies(new("Archive Colony", "start stop", false, 0xff123456, 1, 1234, 0, false, 0));
            engine.Tick(3);
            var complete = engine.Save();
            var expected = engine.Snapshot();
            var truncated = complete[..^1];
            var rejected = Assert.Throws<InvalidOperationException>(() => engine.Load(truncated));
            Assert.Contains("payload length does not match header", rejected.Message);

            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            var rolling = profile.CreateSubdirectory("Autosaves").FullName;
            var previous = Path.Combine(rolling, "autosave-20261201-121500-0000000.db3s");
            var latest = Path.Combine(rolling, "autosave-20261201-121501-0000000.db3s");
            await File.WriteAllBytesAsync(previous, complete);
            await File.WriteAllBytesAsync(latest, truncated);
            var boundary = new DateTime(2026, 12, 1, 18, 0, 0);
            if (archiveAlreadyTruncated)
            {
                var archiveDirectory = profile.CreateSubdirectory("Autosaves/Backups").FullName;
                await File.WriteAllBytesAsync(Path.Combine(archiveDirectory, "autosave-20261201-180000.db3s"), truncated);
            }

            // Exercise the archive independently so a bad recovery selection cannot hide a bad copy.
            var archive = Assert.IsType<string>(await storage.ArchiveLatestAutosaveAsync(boundary, CancellationToken.None));
            Assert.Equal(complete, await File.ReadAllBytesAsync(archive));
            Assert.Equal(previous, storage.FindLatestAutosave());
            Assert.Equal(truncated, await File.ReadAllBytesAsync(latest));
            using var reopened = new NativeEngineClient(seed);
            reopened.Load(await File.ReadAllBytesAsync(archive));
            Assert.Equal(expected.Tick, reopened.Snapshot().Tick);
            Assert.Equal(expected.Population, reopened.Snapshot().Population);
        }
        finally { profile.Delete(recursive: true); }
    }

    [Fact]
    public async Task BrokenFramesCannotPublishOrEvictAnOlderRollingWorld()
    {
        var profile = Directory.CreateTempSubdirectory("db-remaster-frame-retention-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            var older = CheckpointFrameTests.FramedPayload(1);
            var directory = profile.CreateSubdirectory("Autosaves");
            var previous = Path.Combine(directory.FullName, "autosave-20261201-121500-0000000.db3s");
            await File.WriteAllBytesAsync(previous, older);
            var truncated = FramedPayload(2, 3)[..^1];
            await Assert.ThrowsAsync<InvalidDataException>(() => storage.SaveAutosaveAsync(truncated));
            Assert.Equal(previous, storage.FindLatestAutosave());
            Assert.Single(directory.GetFiles());

            // Newer, externally truncated checkpoints must not consume the five usable slots.
            for (var i = 1; i <= 5; i++)
            {
                var path = Path.Combine(directory.FullName, $"autosave-99990101-00000{i}-0000000.db3s");
                await File.WriteAllBytesAsync(path, truncated);
            }
            await storage.SaveAutosaveAsync(FramedPayload(4));
            Assert.Equal(older, await File.ReadAllBytesAsync(previous));
            Assert.Equal(FramedPayload(4), await File.ReadAllBytesAsync(Assert.IsType<string>(storage.FindLatestAutosave())));
        }
        finally { profile.Delete(recursive: true); }
    }

    // A framed sentinel, not a native-loadable world. Storage-only retention tests check provenance.
    internal static byte[] FramedPayload(params byte[] payload)
    {
        var bytes = new byte[10 + payload.Length];
        "DB3S"u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 4);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(6), (uint)payload.Length);
        payload.CopyTo(bytes, 10);
        return bytes;
    }
}
