using System.Buffers.Binary;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class SelectedSimulationIdentityTests
{
    [Theory]
    [InlineData("new")]
    [InlineData("existing")]
    [InlineData("moved-and-replaced")]
    [InlineData("moved-away")]
    [InlineData("equal-metadata-external-replacement")]
    public async Task DeferredSaveAsKeepsTheDestinationThePlayerDidNotApprove(string scenario)
    {
        var profile = Directory.CreateTempSubdirectory("db-selected-save-identity-");
        try
        {
            var path = Path.Combine(profile.FullName, "Twin colony.db3s");
            var moved = Path.Combine(profile.FullName, "Moved colony.db3s");
            var (old, first, second) = CreateWorlds();
            if (scenario != "new") await File.WriteAllBytesAsync(path, old);

            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                var storage = new AvaloniaDesktopStorageService(profile.FullName);
                var firstPickerReturned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var allowFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var a = WindowFor(path);
                var b = WindowFor(path);
                var originalStamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;
                var delayed = storage.SaveSimulationWithFormatAsync(a, async _ =>
                {
                    firstPickerReturned.TrySetResult();
                    await allowFirst.Task.WaitAsync(deadline.Token);
                    return first;
                }, profile.FullName);
                try
                {
                    await firstPickerReturned.Task.WaitAsync(deadline.Token);
                    if (scenario is "moved-and-replaced" or "moved-away") File.Move(path, moved);

                    byte[]? protectedBytes = null;
                    if (scenario == "equal-metadata-external-replacement")
                    {
                        // A different native checkpoint can share the same size and filesystem timestamp.
                        protectedBytes = ExactSize(second, old.Length);
                        await File.WriteAllBytesAsync(path, protectedBytes, deadline.Token);
                        File.SetLastWriteTimeUtc(path, originalStamp);
                        Assert.Equal(old.Length, new FileInfo(path).Length);
                        Assert.Equal(originalStamp, File.GetLastWriteTimeUtc(path));
                    }
                    else if (scenario != "moved-away")
                    {
                        Assert.Equal(SimulationSaveFormat.Modern, await storage.SaveSimulationWithFormatAsync(
                            b, _ => Task.FromResult(second), profile.FullName));
                        protectedBytes = second;
                    }

                    allowFirst.TrySetResult();
                    var rejected = await Assert.ThrowsAsync<IOException>(async () => { await delayed; });
                    Assert.Contains("Choose a name again", rejected.Message);
                    if (protectedBytes is null) Assert.False(File.Exists(path));
                    else
                    {
                        Assert.Equal(protectedBytes, await File.ReadAllBytesAsync(path, deadline.Token));
                        using var reopened = new NativeEngineClient(backend: "Cpu", capacity: 16, seed: 33);
                        reopened.Load(await File.ReadAllBytesAsync(path, deadline.Token));
                        Assert.Equal(9ul, reopened.Snapshot().Tick);
                    }

                    if (scenario is "moved-and-replaced" or "moved-away")
                        Assert.Equal(old, await File.ReadAllBytesAsync(moved, deadline.Token));
                    Assert.Empty(Directory.GetFiles(profile.FullName, "*.tmp"));

                    var alternate = Path.Combine(profile.FullName, "First colony retry.db3s");
                    var retryWindow = WindowFor(alternate);
                    try
                    {
                        Assert.Equal(SimulationSaveFormat.Modern, await storage.SaveSimulationWithFormatAsync(
                            retryWindow, _ => Task.FromResult(first), profile.FullName));
                        Assert.Equal(first, await File.ReadAllBytesAsync(alternate, deadline.Token));
                    }
                    finally { retryWindow.Close(); }
                }
                finally
                {
                    allowFirst.TrySetResult();
                    a.Close();
                    b.Close();
                }
            }, deadline.Token);
        }
        finally { profile.Delete(recursive: true); }
    }

    [Fact]
    public async Task ExistingDestinationPublishesOnlyOneSaveFromTheApprovedVersion()
    {
        var profile = Directory.CreateTempSubdirectory("db-selected-save-simultaneous-");
        try
        {
            var path = Path.Combine(profile.FullName, "Two windows.db3s");
            var (old, first, second) = CreateWorlds();
            await File.WriteAllBytesAsync(path, old);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var lockHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var allowPublication = new ManualResetEventSlim(false);
            var holder = Task.Factory.StartNew(() =>
            {
                var method = typeof(AvaloniaDesktopStorageService).GetMethod("LocalSimulationSaveMutexName",
                    BindingFlags.Static | BindingFlags.NonPublic)!;
                var name = (string)method.Invoke(null, [path])!;
                using var mutex = new Mutex(false, name);
                if (!mutex.WaitOne(TimeSpan.FromSeconds(4))) throw new TimeoutException("Test could not reserve the destination.");
                try
                {
                    lockHeld.TrySetResult();
                    allowPublication.Wait(deadline.Token);
                }
                finally { mutex.ReleaseMutex(); }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            try
            {
                await lockHeld.Task.WaitAsync(deadline.Token);
                await DesktopTestApplication.Session.Dispatch(async () =>
                {
                    var storage = new AvaloniaDesktopStorageService(profile.FullName);
                    var a = WindowFor(path);
                    var b = WindowFor(path);
                    var bothSelected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    var releaseCaptures = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    var selected = 0;
                    try
                    {
                        var firstResult = Save(a, first);
                        var secondResult = Save(b, second);
                        await bothSelected.Task.WaitAsync(deadline.Token);
                        releaseCaptures.TrySetResult();
                        using var ready = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
                        ready.CancelAfter(TimeSpan.FromSeconds(3)); // shorter than the product lock wait
                        while (Directory.GetFiles(profile.FullName, "*.tmp").Length != 2
                            && !firstResult.IsCompleted && !secondResult.IsCompleted)
                            await Task.Delay(10, ready.Token);
                        await Task.Delay(100, ready.Token);
                        Assert.False(firstResult.IsCompleted);
                        Assert.False(secondResult.IsCompleted);
                        Assert.Equal(old, await File.ReadAllBytesAsync(path, ready.Token));

                        allowPublication.Set();
                        var results = await Task.WhenAll(firstResult, secondResult);
                        var winner = Assert.Single(results, result => result.Error is null);
                        var loser = Assert.Single(results, result => result.Error is not null);
                        Assert.Contains("Choose a name again", loser.Error!.Message);
                        Assert.Equal(winner.Bytes, await File.ReadAllBytesAsync(path, deadline.Token));
                        Assert.Empty(Directory.GetFiles(profile.FullName, "*.tmp"));
                    }
                    finally
                    {
                        releaseCaptures.TrySetResult();
                        allowPublication.Set();
                        a.Close();
                        b.Close();
                    }

                    async Task<(byte[] Bytes, IOException? Error)> Save(Window owner, byte[] bytes)
                    {
                        try
                        {
                            await storage.SaveSimulationWithFormatAsync(owner, async _ =>
                            {
                                if (++selected == 2) bothSelected.TrySetResult();
                                await releaseCaptures.Task.WaitAsync(deadline.Token);
                                return bytes;
                            }, profile.FullName);
                            return (bytes, null);
                        }
                        catch (IOException error) { return (bytes, error); }
                    }
                }, deadline.Token);
            }
            finally
            {
                allowPublication.Set();
                await holder;
            }
        }
        finally { profile.Delete(recursive: true); }
    }

    private static Window WindowFor(string path)
    {
        var owner = new Window();
        var target = StorageProxy.Create<IStorageFile>((member, _) => member.Name switch
        {
            "get_Name" => Path.GetFileName(path),
            "get_Path" => new Uri(path),
            nameof(IStorageFile.OpenWriteAsync) => throw new InvalidOperationException("Local files use safe publication, not the provider stream."),
            "Dispose" => null,
            _ => throw new NotSupportedException(member.Name),
        });
        var picker = StorageProxy.Create<IStorageProvider>((member, _) => member.Name switch
        {
            nameof(IStorageProvider.SaveFilePickerAsync) => Task.FromResult<IStorageFile?>(target),
            _ => throw new NotSupportedException(member.Name),
        });
        typeof(TopLevel).GetField("_storageProvider", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(owner, picker);
        owner.Show();
        return owner;
    }

    private static (byte[] Old, byte[] First, byte[] Second) CreateWorlds()
    {
        using var engine = new NativeEngineClient(backend: "Cpu", capacity: 16, seed: 29);
        engine.ImportSpecies(new("File picker fixture", "start stop", false, 0xff123456, 1, 1234, 0, false, 0));
        engine.Tick(1);
        var old = engine.Save();
        engine.Tick(2);
        var first = engine.Save();
        engine.Tick(6);
        var second = engine.Save();
        return (ExactSize(old, Math.Max(old.Length, second.Length) + 8), first, second);
    }

    private static byte[] ExactSize(byte[] save, int size)
    {
        Assert.True(save.AsSpan().StartsWith("DB3S"u8));
        Assert.True(size >= save.Length);
        var padded = new byte[size];
        save.CopyTo(padded, 0);
        // DB3S JSON accepts trailing whitespace; keep an actual native-loadable save.
        padded.AsSpan(save.Length).Fill((byte)' ');
        BinaryPrimitives.WriteUInt32LittleEndian(padded.AsSpan(6, 4), (uint)(size - 10));
        return padded;
    }
}
