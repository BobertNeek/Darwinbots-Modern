using System.Buffers.Binary;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class AutosaveVersionRotationTests
{
    private static WorldSetupOptions World() => new() { Backend = "Cpu", Seed = 41, PopulationCapacity = 16 };

    [Fact]
    public async Task IncompatibleRollingFilesCannotEvictTheOnlyPreviousLoadableWorld()
    {
        var profile = Directory.CreateTempSubdirectory("db-remaster-version-rotation-");
        try
        {
            var setup = World();
            await using var session = VerifiedAutosaveTests.Start();
            await session.StepAsync(3);
            var original = await session.CaptureAutosaveAsync();
            var previousBytes = original.Bytes.ToArray();
            var rolling = profile.CreateSubdirectory("Autosaves").FullName;
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            var previous = Assert.IsType<string>(await storage.SaveCapturedAutosaveAsync(original));
            var futureBytes = WithVersion(previousBytes, ushort.MaxValue);
            using (var decoder = new NativeEngineClient(setup))
            {
                decoder.Load(previousBytes);
                Assert.Equal(3ul, decoder.Snapshot().Tick);
                var rejected = Assert.Throws<InvalidOperationException>(() => decoder.Load(futureBytes));
                Assert.Contains($"unsupported version {ushort.MaxValue}", rejected.Message);
            }
            var future = new List<string>();
            for (var i = 1; i <= 4; i++)
            {
                var path = Path.Combine(rolling, $"autosave-99990101-00000{i}-0000000.db3s");
                await File.WriteAllBytesAsync(path, futureBytes);
                future.Add(path);
            }
            // Exercise retention on both sides of the five compatible slots.
            var unknownOld = Path.Combine(rolling, "autosave-00010101-000000-0000000.db3s");
            await File.WriteAllBytesAsync(unknownOld, futureBytes);
            future.Add(unknownOld);
            var unknownLayout = Path.Combine(rolling, "autosave-00010101-000001-0000000.db3s");
            var unknownLayoutBytes = futureBytes[..6];
            await File.WriteAllBytesAsync(unknownLayout, unknownLayoutBytes);
            var incomplete = Path.Combine(rolling, "autosave-99990101-000005-0000000.db3s");
            var truncated = previousBytes[..^1]; // Supported version, incomplete on disk.
            await File.WriteAllBytesAsync(incomplete, truncated);

            await session.StepAsync(7);
            var next = await session.CaptureAutosaveAsync();
            var nextBytes = next.Bytes.ToArray();
            await storage.SaveCapturedAutosaveAsync(next);
            Console.WriteLine($"rotation: previous survived={File.Exists(previous)}; returned latest={Path.GetFileName(storage.FindLatestAutosave())}; on-disk entries={Directory.GetFiles(rolling).Length}");
            Assert.True(File.Exists(previous), "A successful autosave removed the only previous loadable world.");
            Assert.Equal(previousBytes, await File.ReadAllBytesAsync(previous));
            foreach (var path in future)
                Assert.Equal(futureBytes, await File.ReadAllBytesAsync(path));
            var newest = Assert.IsType<string>(storage.FindLatestAutosave());
            Assert.Equal(nextBytes, await File.ReadAllBytesAsync(newest));
            using var reopened = new NativeEngineClient(setup);
            reopened.Load(await File.ReadAllBytesAsync(previous));
            Assert.Equal(3ul, reopened.Snapshot().Tick);
            reopened.Load(await File.ReadAllBytesAsync(newest));
            Assert.Equal(10ul, reopened.Snapshot().Tick);

            var refused = await Assert.ThrowsAsync<InvalidDataException>(() => storage.SaveAutosaveAsync(futureBytes));
            Assert.Contains("unsupported DB3S version", refused.Message);
            Assert.False(storage.CanUseRecoveryArtifact(incomplete));
            Assert.Equal(truncated, await File.ReadAllBytesAsync(incomplete));

            for (var i = 0; i < 4; i++)
            {
                await session.StepAsync();
                await storage.SaveCapturedAutosaveAsync(await session.CaptureAutosaveAsync());
            }
            Assert.False(File.Exists(previous)); // Five newer verified rolling worlds now exist.
            Assert.Equal(previousBytes, await File.ReadAllBytesAsync(Assert.Single(Directory.GetFiles(VerifiedAutosaveTests.ProtectedDirectory(profile)))));
            Assert.Equal(5, Directory.GetFiles(rolling).Count(storage.CanUseRecoveryArtifact));
            foreach (var path in future)
                Assert.Equal(futureBytes, await File.ReadAllBytesAsync(path));
            Assert.Equal(unknownLayoutBytes, await File.ReadAllBytesAsync(unknownLayout));
            reopened.Load(await File.ReadAllBytesAsync(Assert.IsType<string>(storage.FindLatestAutosave())));
            Assert.Equal(14ul, reopened.Snapshot().Tick);
        }
        finally { profile.Delete(recursive: true); }
    }

    [Fact]
    public async Task BackupSkipsIncompatibleWorldWithoutReplacingTheOccupiedArchive()
    {
        var profile = Directory.CreateTempSubdirectory("db-remaster-version-archive-");
        try
        {
            var setup = World();
            using var engine = new NativeEngineClient(setup);
            engine.ImportSpecies(new("Archive Colony", "start stop", false, 0xff123456, 1, 1234, 0, false, 0));
            engine.Tick(7);
            var snapshot = engine.Save();
            var compatible = WithVersion(snapshot, 3); // Uses the same payload layout, checked by the actual engine.
            var incompatible = WithVersion(snapshot, ushort.MaxValue);
            using (var decoder = new NativeEngineClient(setup))
            {
                decoder.Load(compatible);
                Assert.Equal(7ul, decoder.Snapshot().Tick);
                var rejected = Assert.Throws<InvalidOperationException>(() => decoder.Load(incompatible));
                Assert.Contains($"unsupported version {ushort.MaxValue}", rejected.Message);
            }
            var rolling = profile.CreateSubdirectory("Autosaves").FullName;
            var archives = profile.CreateSubdirectory("Autosaves/Backups").FullName;
            var previous = Path.Combine(rolling, "autosave-20261201-060000-0000000.db3s");
            var newest = Path.Combine(rolling, "autosave-20261201-060001-0000000.db3s");
            var occupied = Path.Combine(archives, "autosave-20261201-120000.db3s");
            await File.WriteAllBytesAsync(previous, compatible);
            await File.WriteAllBytesAsync(newest, incompatible);
            await File.WriteAllBytesAsync(occupied, incompatible);
            var boundary = new DateTime(2026, 12, 1, 12, 0, 0);
            var storage = new AvaloniaDesktopStorageService(profile.FullName);

            using (var canceled = new CancellationTokenSource())
            {
                canceled.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(
                    () => storage.ArchiveLatestAutosaveAsync(boundary, canceled.Token));
                Assert.Single(Directory.GetFiles(archives));
                Assert.Equal(incompatible, await File.ReadAllBytesAsync(occupied));
            }

            var archive = Assert.IsType<string>(await storage.ArchiveLatestAutosaveAsync(boundary, CancellationToken.None));
            Console.WriteLine($"archive: occupied file reused={archive == occupied}; returned latest={Path.GetFileName(storage.FindLatestAutosave())}");
            Assert.NotEqual(occupied, archive);
            Assert.Equal(incompatible, await File.ReadAllBytesAsync(occupied));
            Assert.Equal(incompatible, await File.ReadAllBytesAsync(newest));
            Assert.False(storage.CanUseRecoveryArtifact(occupied));
            Assert.True(storage.CanUseRecoveryArtifact(previous));
            Assert.Equal(previous, storage.FindLatestAutosave());
            Assert.Equal(compatible, await File.ReadAllBytesAsync(archive));
            Assert.Equal(archive, await storage.ArchiveLatestAutosaveAsync(boundary, CancellationToken.None));
            Assert.Equal(2, Directory.GetFiles(archives).Length);
            using var reopened = new NativeEngineClient(setup);
            reopened.Load(await File.ReadAllBytesAsync(archive));
            Assert.Equal(7ul, reopened.Snapshot().Tick);
        }
        finally { profile.Delete(recursive: true); }
    }

    private static byte[] WithVersion(byte[] bytes, ushort version)
    {
        var copy = (byte[])bytes.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(copy.AsSpan(4), version);
        return copy;
    }
}
