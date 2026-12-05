using System.Buffers.Binary;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class VerifiedAutosaveTests
{
    internal static readonly WorldSetupOptions Setup = new() { Backend = "Cpu", Seed = 41, PopulationCapacity = 16 };

    internal static SimulationSession Start()
    {
        var engine = new NativeEngineClient(Setup);
        engine.ImportSpecies(new("Rollback Colony", "start stop", false, 0xff123456, 1, 1234, 0, false, 0));
        return new(engine);
    }

    [Fact]
    public async Task InteriorCorruptUnacknowledgedCopiesNeverDisplaceTheLastGoodRollback()
    {
        var profile = Directory.CreateTempSubdirectory("db-verified-recovery-rotation-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            await using var session = Start();
            await session.StepAsync(3);
            var original = await session.CaptureAutosaveAsync();
            Assert.True(original.IsNative);
            var previous = Assert.IsType<string>(await storage.SaveCapturedAutosaveAsync(original));
            var protectedPath = Assert.Single(Directory.GetFiles(ProtectedDirectory(profile)));
            var broken = CorruptBody(original.Bytes);
            using (var loader = new NativeEngineClient(Setup))
            {
                loader.Load(original.Bytes.ToArray());
                Assert.Equal(3ul, loader.Snapshot().Tick);
                Assert.Contains("serialization failed", Assert.Throws<InvalidOperationException>(() => loader.Load(broken)).Message);
            }
            var rolling = Path.GetDirectoryName(previous)!;
            for (var i = 1; i <= 4; i++)
            {
                var foreign = Path.Combine(rolling, $"autosave-99990101-00000{i}-0000000.db3s");
                await File.WriteAllBytesAsync(foreign, broken);
                // Even an existing receipt moved to this name is not evidence of ownership.
                File.Copy(ReceiptPath(previous), ReceiptPath(foreign));
            }
            await session.StepAsync(4);
            var newer = Assert.IsType<string>(await storage.SaveCapturedAutosaveAsync(await session.CaptureAutosaveAsync()));
            Assert.Equal(original.Bytes.ToArray(), await File.ReadAllBytesAsync(previous));
            Assert.Equal(original.Bytes.ToArray(), await File.ReadAllBytesAsync(protectedPath));

            // Simulate a new process with only the protected copy usable. A
            // missing receipt must not strand the protected native bytes.
            File.Delete(ReceiptPath(protectedPath));
            await File.WriteAllBytesAsync(previous, broken);
            File.Delete(newer);
            var cold = new AvaloniaDesktopStorageService(profile.FullName);
            var loaded = await ReopenFirstAsync(cold);
            Assert.Equal(protectedPath, loaded.Path);
            Assert.Equal(3ul, loaded.Tick);
            Assert.Equal(broken, await File.ReadAllBytesAsync(previous));
            for (var i = 1; i <= 4; i++)
            {
                var foreign = Path.Combine(rolling, $"autosave-99990101-00000{i}-0000000.db3s");
                Assert.Equal(broken, await File.ReadAllBytesAsync(foreign));
                Assert.True(File.Exists(ReceiptPath(foreign)));
            }
        }
        finally { profile.Delete(recursive: true); }
    }

    [Fact]
    public async Task ManagedRotationStaysBoundedWithoutCountingReplacedOrUnreadableReceipts()
    {
        var profile = Directory.CreateTempSubdirectory("db-verified-recovery-prune-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            await using var session = Start();
            var paths = new List<string>();
            for (var i = 0; i < 6; i++)
            {
                await session.StepAsync();
                paths.Add(Assert.IsType<string>(await storage.SaveCapturedAutosaveAsync(await session.CaptureAutosaveAsync())));
            }
            Assert.False(File.Exists(paths[0])); // Six genuine writes, five managed rolling slots.
            var unreadable = ReceiptPath(paths[1]);
            await File.WriteAllBytesAsync(unreadable, [0x44, 0x42, 0x41]); // Interrupted/partial record.
            var replaced = paths[3];
            var stamp = File.GetLastWriteTimeUtc(replaced);
            var corrupted = CorruptBody(await File.ReadAllBytesAsync(replaced));
            await File.WriteAllBytesAsync(replaced, corrupted);
            File.SetLastWriteTimeUtc(replaced, stamp); // Metadata alone is not integrity.
            var healthy = new List<string>(paths.Where(p => p != paths[0] && p != paths[1] && p != replaced));
            for (var i = 0; i < 5; i++)
            {
                await session.StepAsync();
                healthy.Add(Assert.IsType<string>(await storage.SaveCapturedAutosaveAsync(await session.CaptureAutosaveAsync())));
            }
            Assert.Equal(5, healthy.Count(File.Exists));
            foreach (var deleted in healthy.Take(healthy.Count - 5))
                Assert.False(File.Exists(ReceiptPath(deleted)));
            Assert.True(File.Exists(paths[1]));
            Assert.Equal(new byte[] { 0x44, 0x42, 0x41 }, await File.ReadAllBytesAsync(unreadable));
            Assert.Equal(corrupted, await File.ReadAllBytesAsync(replaced));
            Assert.True(File.Exists(ReceiptPath(replaced)));
            var failure = await Assert.ThrowsAsync<IOException>(() =>
                storage.ReadAutosaveRecoveryCandidateAsync(replaced, CancellationToken.None));
            Assert.Contains("checksum", failure.Message);
            var pinned = Assert.Single(Directory.GetFiles(ProtectedDirectory(profile)));
            using var restored = new NativeEngineClient(Setup);
            restored.Load(await storage.ReadAutosaveRecoveryCandidateAsync(pinned, CancellationToken.None));
            Assert.Equal(1ul, restored.Snapshot().Tick);
        }
        finally { profile.Delete(recursive: true); }
    }

    [Fact]
    public async Task FailedAcknowledgementKeepsOlderTrustedArchiveAndAllowsColdRepair()
    {
        var profile = Directory.CreateTempSubdirectory("db-verified-recovery-ack-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            await using var session = Start();
            await session.StepAsync(3);
            var initial = await session.CaptureAutosaveAsync();
            var rolling = Assert.IsType<string>(await storage.SaveCapturedAutosaveAsync(initial));
            var prior = Assert.Single(Directory.GetFiles(ProtectedDirectory(profile)));
            var receiptFolder = Path.GetDirectoryName(ReceiptPath(prior))!;
            var receiptStash = receiptFolder + "-saved";
            Directory.Move(receiptFolder, receiptStash);
            await File.WriteAllTextAsync(receiptFolder, "a physical file blocks receipt directory creation");
            await session.StepAsync(4);
            var native = await session.SaveAsync();
            var acknowledged = Assert.IsType<AutosaveCapture>(
                await session.LoadRecoveryArtifactAsync(native, _ => null, CancellationToken.None));
            await Assert.ThrowsAnyAsync<IOException>(() => storage.AcknowledgeReopenedAutosaveAsync(acknowledged));
            Assert.Equal(initial.Bytes.ToArray(), await File.ReadAllBytesAsync(prior));
            var pending = Assert.Single(Directory.GetFiles(ProtectedDirectory(profile), "*.db3s").Where(path => path != prior));
            Assert.Equal(native, await File.ReadAllBytesAsync(pending)); // Complete but unacknowledged new copy.
            File.Delete(receiptFolder);
            Directory.Move(receiptStash, receiptFolder);
            File.Delete(rolling);
            var cold = new AvaloniaDesktopStorageService(profile.FullName);
            Assert.Equal((prior, 3ul), await ReopenFirstAsync(cold));

            // Advance protection on genuine successful read after repairing I/O.
            await cold.AcknowledgeReopenedAutosaveAsync(acknowledged);
            Assert.Equal((pending, 7ul), await ReopenFirstAsync(new(profile.FullName)));
            Assert.Equal(2, Directory.GetFiles(ProtectedDirectory(profile), "*.db3s").Length);
            var latest = Assert.IsType<string>(cold.FindLatestAutosave());
            File.Delete(ReceiptPath(latest));
            Assert.Equal((prior, 3ul), await ReopenFirstAsync(new(profile.FullName)));
            File.Delete(ReceiptPath(prior));
            Assert.Equal(7ul, (await ReopenFirstAsync(new(profile.FullName))).Tick);
            Assert.Equal(initial.Bytes.ToArray(), await File.ReadAllBytesAsync(prior));
        }
        finally { profile.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GenuineCaptureReestablishesCorruptProtectionWithoutRemovingItsOnlyPriorBytes(bool blockAcknowledgement)
    {
        var profile = Directory.CreateTempSubdirectory("db-verified-recovery-reseed-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            await using var session = Start();
            await session.StepAsync(3);
            var original = await session.CaptureAutosaveAsync();
            await storage.SaveCapturedAutosaveAsync(original);
            var prior = Assert.Single(Directory.GetFiles(ProtectedDirectory(profile), "*.db3s"));
            var originalReceipt = await File.ReadAllBytesAsync(ReceiptPath(prior));
            var timestamp = File.GetLastWriteTimeUtc(prior);
            var damaged = CorruptBody(original.Bytes);
            await File.WriteAllBytesAsync(prior, damaged);
            File.SetLastWriteTimeUtc(prior, timestamp);

            await session.StepAsync(4);
            var current = await session.CaptureAutosaveAsync();
            string? pending = null;
            if (blockAcknowledgement)
            {
                var receipts = Path.GetDirectoryName(ReceiptPath(prior))!;
                // A directory at the future timestamp-named receipt is not
                // predictable. Deny the whole protected receipt directory.
                var parked = receipts + "-parked";
                Directory.Move(receipts, parked);
                await File.WriteAllTextAsync(receipts, "protective receipt path occupied");
                await Assert.ThrowsAnyAsync<IOException>(() => storage.SaveCapturedAutosaveAsync(current));
                var failed = Assert.IsType<string>(storage.FindLatestAutosave());
                Assert.Equal(current.Bytes.ToArray(), await storage.ReadAutosaveRecoveryCandidateAsync(failed, CancellationToken.None));
                pending = Assert.Single(Directory.GetFiles(ProtectedDirectory(profile), "*.db3s"), path => path != prior);
                Assert.Equal(current.Bytes.ToArray(), await File.ReadAllBytesAsync(pending));
                Assert.Equal(damaged, await File.ReadAllBytesAsync(prior));
                File.Delete(receipts);
                Directory.Move(parked, receipts);
            }

            var repairedRolling = Assert.IsType<string>(await storage.SaveCapturedAutosaveAsync(current));
            var repaired = Assert.Single(Directory.GetFiles(ProtectedDirectory(profile), "*.db3s"), path => path != prior);
            if (pending is not null) Assert.Equal(pending, repaired);
            Assert.Equal(current.Bytes.ToArray(), await File.ReadAllBytesAsync(repaired));
            Assert.Equal(current.Bytes.ToArray(), await File.ReadAllBytesAsync(repairedRolling));
            Assert.True(File.Exists(ReceiptPath(repaired)));

            var rollingDirectory = Path.GetDirectoryName(repairedRolling)!;
            for (var i = 0; i < 6; i++)
            {
                await session.StepAsync();
                await storage.SaveCapturedAutosaveAsync(await session.CaptureAutosaveAsync());
            }
            var retained = Directory.GetFiles(rollingDirectory, "*.db3s");
            Assert.Equal(5, retained.Length);
            foreach (var path in retained) File.Delete(path); // Isolate the protected tier of this disposable profile.
            Assert.Equal((repaired, 7ul), await ReopenFirstAsync(new(profile.FullName)));
            Assert.Equal(2, Directory.GetFiles(ProtectedDirectory(profile), "*.db3s").Length);
            Assert.Equal(damaged, await File.ReadAllBytesAsync(prior));
            Assert.Equal(originalReceipt, await File.ReadAllBytesAsync(ReceiptPath(prior)));
            Assert.Equal(timestamp, File.GetLastWriteTimeUtc(prior));
        }
        finally { profile.Delete(recursive: true); }
    }

    [Fact]
    public async Task AHealthyProtectedPredecessorAvoidsChurnWhenNewestProtectedBytesAreCorrupt()
    {
        var profile = Directory.CreateTempSubdirectory("db-verified-recovery-predecessor-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            await using var session = Start();
            await session.StepAsync(3);
            var rolling = Assert.IsType<string>(await storage.SaveCapturedAutosaveAsync(await session.CaptureAutosaveAsync()));
            var prior = Assert.Single(Directory.GetFiles(ProtectedDirectory(profile), "*.db3s"));

            await session.StepAsync(4);
            var later = await session.SaveAsync();
            var acknowledgement = Assert.IsType<AutosaveCapture>(
                await session.LoadRecoveryArtifactAsync(later, _ => null, CancellationToken.None));
            await storage.AcknowledgeReopenedAutosaveAsync(acknowledgement);
            var recent = Assert.Single(Directory.GetFiles(ProtectedDirectory(profile), "*.db3s"), path => path != prior);
            var damage = CorruptBody(later);
            await File.WriteAllBytesAsync(recent, damage);

            await session.StepAsync(4);
            var current = Assert.IsType<string>(await storage.SaveCapturedAutosaveAsync(await session.CaptureAutosaveAsync()));
            File.Delete(rolling);
            File.Delete(current);
            Assert.Equal((prior, 3ul), await ReopenFirstAsync(new(profile.FullName)));
            Assert.Equal(damage, await File.ReadAllBytesAsync(recent));
            Assert.Equal(2, Directory.GetFiles(ProtectedDirectory(profile), "*.db3s").Length);

            // If the user's restore repair restores the actual old bytes, the
            // original receipt becomes valid again, not grounds for a new write.
            await File.WriteAllBytesAsync(recent, later);
            await session.StepAsync();
            File.Delete((await storage.SaveCapturedAutosaveAsync(await session.CaptureAutosaveAsync()))!);
            Assert.Equal((recent, 7ul), await ReopenFirstAsync(new(profile.FullName)));
            Assert.Equal(2, Directory.GetFiles(ProtectedDirectory(profile), "*.db3s").Length);
        }
        finally { profile.Delete(recursive: true); }
    }

    [Fact]
    public async Task TwoNativeWindowsRestoringTheSameBytesDoNotEvictADistinctVerifiedPredecessor()
    {
        var profile = Directory.CreateTempSubdirectory("db-verified-recovery-concurrent-reopen-");
        try
        {
            var firstStorage = new AvaloniaDesktopStorageService(profile.FullName);
            var secondStorage = new AvaloniaDesktopStorageService(profile.FullName);
            await using var first = Start();
            await using var second = Start();
            await first.StepAsync(3);
            var previous = await first.CaptureAutosaveAsync();
            await firstStorage.SaveCapturedAutosaveAsync(previous);
            var older = Assert.Single(Directory.GetFiles(ProtectedDirectory(profile), "*.db3s"));
            var previousReceipt = await File.ReadAllBytesAsync(ReceiptPath(older));

            await first.StepAsync(4);
            var latest = await first.SaveAsync();
            var loaded = await Task.WhenAll(
                first.LoadRecoveryArtifactAsync(latest, _ => null, CancellationToken.None),
                second.LoadRecoveryArtifactAsync(latest, _ => null, CancellationToken.None));
            Assert.Equal(7ul, first.LatestSnapshot.Tick);
            Assert.Equal(7ul, second.LatestSnapshot.Tick);
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var publishA = PublishAsync(firstStorage, Assert.IsType<AutosaveCapture>(loaded[0]));
            var publishB = PublishAsync(secondStorage, Assert.IsType<AutosaveCapture>(loaded[1]));
            ready.SetResult();
            await Task.WhenAll(publishA, publishB);

            Assert.Equal(previous.Bytes.ToArray(), await File.ReadAllBytesAsync(older));
            Assert.Equal(previousReceipt, await File.ReadAllBytesAsync(ReceiptPath(older)));
            var recent = Assert.Single(Directory.GetFiles(ProtectedDirectory(profile), "*.db3s"), path => path != older);
            Assert.Equal(latest, await File.ReadAllBytesAsync(recent));
            Assert.True(File.Exists(ReceiptPath(recent)));
            using var cold = new NativeEngineClient(Setup);
            cold.Load(await secondStorage.ReadAutosaveRecoveryCandidateAsync(older, CancellationToken.None));
            Assert.Equal(3ul, cold.Snapshot().Tick);
            cold.Load(await firstStorage.ReadAutosaveRecoveryCandidateAsync(recent, CancellationToken.None));
            Assert.Equal(7ul, cold.Snapshot().Tick);

            async Task PublishAsync(AvaloniaDesktopStorageService storage, AutosaveCapture capture)
            {
                await ready.Task;
                await storage.AcknowledgeReopenedAutosaveAsync(capture);
            }
        }
        finally { profile.Delete(recursive: true); }
    }

    [Fact]
    public async Task LengthMismatchInAnOwnedNativeAutosaveFallsBackWithoutTouchingEitherFile()
    {
        var profile = Directory.CreateTempSubdirectory("db-verified-recovery-length-mismatch-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            await using var valid = Start();
            await valid.StepAsync(3);
            var previous = await valid.CaptureAutosaveAsync();
            var older = Assert.IsType<string>(await storage.SaveCapturedAutosaveAsync(previous));
            await valid.StepAsync(4);
            var newer = Assert.IsType<string>(await storage.SaveCapturedAutosaveAsync(await valid.CaptureAutosaveAsync()));

            var oldReceipt = await File.ReadAllBytesAsync(ReceiptPath(newer));
            var replaced = (await File.ReadAllBytesAsync(newer)).Concat(new byte[16]).ToArray();
            BinaryPrimitives.WriteUInt32LittleEndian(replaced.AsSpan(6, 4), (uint)replaced.Length - 10);
            await File.WriteAllBytesAsync(newer, replaced);
            Assert.True(storage.CanUseRecoveryArtifact(newer)); // Frame alone appears loadable.
            var failure = await Assert.ThrowsAsync<IOException>(
                () => storage.ReadAutosaveRecoveryCandidateAsync(newer, CancellationToken.None));
            Assert.Contains("recorded checksum length", failure.Message);
            Assert.Equal((older, 3ul), await ReopenFirstAsync(new(profile.FullName)));
            Assert.Equal(previous.Bytes.ToArray(), await File.ReadAllBytesAsync(older));
            Assert.Equal(replaced, await File.ReadAllBytesAsync(newer));
            Assert.Equal(oldReceipt, await File.ReadAllBytesAsync(ReceiptPath(newer)));
        }
        finally { profile.Delete(recursive: true); }
    }

    [Theory]
    [InlineData("intact")]
    [InlineData("missing")]
    [InlineData("unknown")]
    public async Task AcknowledgingAnEarlierProtectedSourceKeepsTheOriginalPath(string receiptState)
    {
        var profile = Directory.CreateTempSubdirectory("db-verified-recovery-source-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            await using var world = Start();
            await world.StepAsync(3);
            var rolling = Assert.IsType<string>(
                await storage.SaveCapturedAutosaveAsync(await world.CaptureAutosaveAsync()));
            var earlier = Assert.Single(Directory.GetFiles(ProtectedDirectory(profile), "*.db3s"));
            var exact = await File.ReadAllBytesAsync(earlier);
            var earlierReceipt = ReceiptPath(earlier);
            var exactReceipt = await File.ReadAllBytesAsync(earlierReceipt);
            await world.StepAsync(2);
            var recent = await world.SaveAsync();
            var newerAcknowledgment = Assert.IsType<AutosaveCapture>(
                await world.LoadRecoveryArtifactAsync(recent, _ => null, CancellationToken.None));
            await storage.AcknowledgeReopenedAutosaveAsync(newerAcknowledgment);
            var newer = Assert.Single(Directory.GetFiles(ProtectedDirectory(profile), "*.db3s"), path => path != earlier);
            var broken = CorruptBody(recent);
            await File.WriteAllBytesAsync(newer, broken);
            File.Delete(rolling);

            if (receiptState == "missing") File.Delete(earlierReceipt);
            var unknownReceipt = new byte[] { 0x11, 0x42, 0x42 };
            if (receiptState == "unknown") await File.WriteAllBytesAsync(earlierReceipt, unknownReceipt);
            var cold = new AvaloniaDesktopStorageService(profile.FullName);
            Assert.Equal((earlier, 3ul), await ReopenFirstAsync(cold));
            var opened = await cold.ReadAutosaveRecoveryCandidateAsync(earlier, CancellationToken.None);
            var acknowledgment = Assert.IsType<AutosaveCapture>(
                await world.LoadRecoveryArtifactAsync(opened, _ => null, CancellationToken.None));
            await cold.AcknowledgeReopenedAutosaveAsync(acknowledgment, earlier);

            Assert.Equal(exact, await File.ReadAllBytesAsync(earlier));
            Assert.Equal(receiptState == "unknown" ? unknownReceipt : exactReceipt, await File.ReadAllBytesAsync(earlierReceipt));
            Assert.Equal(broken, await File.ReadAllBytesAsync(newer));
            Assert.Equal(2, Directory.GetFiles(ProtectedDirectory(profile), "*.db3s").Length);
            Assert.Equal((earlier, 3ul), await ReopenFirstAsync(new(profile.FullName)));
        }
        finally { profile.Delete(recursive: true); }
    }

    [Theory]
    [InlineData("removed")]
    [InlineData("replaced")]
    [InlineData("blocked")]
    public async Task AcknowledgementReportsOnlyASurvivingCopyOfTheLoadedNativeBytes(string changed)
    {
        var profile = Directory.CreateTempSubdirectory("db-verified-recovery-source-race-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            await using var world = Start();
            await world.StepAsync(5);
            await storage.SaveAutosaveAsync(await world.SaveAsync());
            var original = Assert.IsType<string>(storage.FindLatestAutosave());
            var admitted = await storage.ReadAutosaveRecoveryCandidateAsync(original, CancellationToken.None);

            await world.StepAsync(4);
            var unrelated = await world.SaveAsync();
            if (changed == "removed") File.Delete(original);
            else await File.WriteAllBytesAsync(original, unrelated);
            if (changed == "blocked")
            {
                var directory = ProtectedDirectory(profile);
                Directory.CreateDirectory(Path.GetDirectoryName(directory)!);
                await File.WriteAllTextAsync(directory, "not an archive directory");
            }

            var capture = Assert.IsType<AutosaveCapture>(
                await world.LoadRecoveryArtifactAsync(admitted, _ => null, CancellationToken.None));
            var durable = await storage.AcknowledgeReopenedAutosaveAsync(capture, original);
            Assert.Equal(5ul, world.LatestSnapshot.Tick);
            if (changed == "blocked") Assert.Null(durable);
            else
            {
                Assert.NotNull(durable);
                Assert.NotEqual(original, durable);
                Assert.Equal(admitted, await storage.ReadAutosaveRecoveryCandidateAsync(durable, CancellationToken.None));
                using var fresh = new NativeEngineClient(Setup);
                fresh.Load(await File.ReadAllBytesAsync(durable));
                Assert.Equal(5ul, fresh.Snapshot().Tick);
            }
            if (changed == "removed") Assert.False(File.Exists(original));
            else Assert.Equal(unrelated, await File.ReadAllBytesAsync(original));
        }
        finally { profile.Delete(recursive: true); }
    }

    private static string ReceiptPath(string path) =>
        Path.Combine(Path.GetDirectoryName(path)!, ".verified-receipts", Path.GetFileName(path) + ".bin");

    internal static string ProtectedDirectory(DirectoryInfo profile) =>
        Path.Combine(profile.FullName, "Autosaves", "Backups", "Verified Rollback");

    private static async Task<(string Path, ulong Tick)> ReopenFirstAsync(AvaloniaDesktopStorageService storage)
    {
        await using var reopened = Start();
        foreach (var path in storage.EnumerateAutosaveRecoveryCandidates())
        {
            try
            {
                var data = await storage.ReadAutosaveRecoveryCandidateAsync(path, CancellationToken.None);
                var witness = await reopened.LoadRecoveryArtifactAsync(data, _ => null, CancellationToken.None);
                Assert.NotNull(witness);
                return (path, reopened.LatestSnapshot.Tick);
            }
            catch (Exception failure) when (failure is IOException or RecoveryArtifactRejectedException) { }
        }
        throw new InvalidOperationException("Native recovery found no usable candidate.");
    }

    private static byte[] CorruptBody(ReadOnlyMemory<byte> original)
    {
        var broken = original.ToArray();
        var field = "\"tick\":"u8;
        var offset = broken.AsSpan(10).IndexOf(field);
        Assert.True(offset > 100);
        broken[10 + offset + field.Length] = (byte)'?';
        Assert.True(original.Span[..10].SequenceEqual(broken.AsSpan()[..10]));
        Assert.Equal((uint)broken.Length - 10, BinaryPrimitives.ReadUInt32LittleEndian(broken.AsSpan(6, 4)));
        return broken;
    }
}
