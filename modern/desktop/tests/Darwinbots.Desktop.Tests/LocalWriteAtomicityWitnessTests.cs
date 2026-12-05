using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public class LinuxDisposableTestHostFactAttribute : FactAttribute
{
    public LinuxDisposableTestHostFactAttribute()
    {
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.X64 ||
            Environment.GetEnvironmentVariable("DB2_QA_LOCAL_WRITE_LIMIT") != "isolated")
            Skip = "Requires dedicated Linux x64 testhost: DB2_QA_LOCAL_WRITE_LIMIT=isolated and filter LocalWriteAtomicityWitnessTests.";
    }
}

public sealed class LocalWriteAtomicityWitnessTests
{
    [StructLayout(LayoutKind.Sequential)] struct RLimit { public ulong Soft, Hard; }
    [DllImport("libc", SetLastError=true)] static extern int getrlimit(int resource, out RLimit limit);
    [DllImport("libc", SetLastError=true)] static extern int setrlimit(int resource, in RLimit limit);
    [DllImport("libc", SetLastError=true)] static extern nint signal(int signum, nint handler);

    [LinuxDisposableTestHostFact]
    public async Task KernelRejectsMidWriteButLastCompleteNativeWorldRemainsAndRetryReopens()
    {
        // Only alters this explicitly opted-in disposable testhost during one await; no disk quotas or mounts.
        const int fileSizeLimit = 1, signalFileSizeExceeded = 25;
        const ulong cap = 8192;
        const nint sigIgnore = 1, sigErr = -1;
        var folder = Directory.CreateTempSubdirectory("db2-qa-atomicity-");
        try
        {
            var path = Path.Combine(folder.FullName,"previous.db3s");
            var setup = new WorldSetupOptions { Backend="Cpu", Seed=281, PopulationCapacity=24 };
            using var native = new NativeEngineClient(setup);
            native.ImportSpecies(new("QA held world","start stop",false,0xff915823,4,2000,0,false,0));
            native.Tick(2);
            var old = native.Save();
            var before = native.Snapshot();
            native.Tick(9);
            var replacement = native.Save();
            var after = native.Snapshot();
            Assert.True((ulong)old.Length>cap && (ulong)replacement.Length>cap && before.Tick<after.Tick);
            await File.WriteAllBytesAsync(path,old);
            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                var window = new Window();
                var selected = StorageProxy.Create<IStorageFile>((m,_) => m.Name switch
                {
                    "get_Path" => new Uri(path),
                    "get_Name" => Path.GetFileName(path),
                    nameof(IStorageFile.OpenWriteAsync) => Task.FromResult<Stream>(
                        new FileStream(path,FileMode.Open,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete)),
                    _ => throw new NotSupportedException(m.Name)
                });
                var picker = StorageProxy.Create<IStorageProvider>((m,_) => m.Name switch
                {
                    nameof(IStorageProvider.SaveFilePickerAsync) => Task.FromResult<IStorageFile?>(selected),
                    _ => throw new NotSupportedException(m.Name)
                });
                typeof(TopLevel).GetField("_storageProvider",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(window,picker);
                var storage = new AvaloniaDesktopStorageService(folder.FullName);
                Assert.Equal(0,getrlimit(fileSizeLimit,out var priorLimit));
                Assert.True(priorLimit.Soft>cap && priorLimit.Hard>=cap);
                var bounded = new RLimit {Soft=cap, Hard=priorLimit.Hard};
                var prevHandler = signal(signalFileSizeExceeded,sigIgnore);
                Assert.NotEqual(sigErr,prevHandler);
                Exception? failure;
                try
                {
                    Assert.Equal(0,setrlimit(fileSizeLimit,in bounded));
                    failure = await Record.ExceptionAsync(async () => { await storage.SaveSimulationAsync(window,replacement); });
                }
                finally
                {
                    try { Assert.Equal(0,setrlimit(fileSizeLimit,in priorLimit)); }
                    finally { Assert.NotEqual(sigErr,signal(signalFileSizeExceeded,prevHandler)); }
                }
                Assert.NotNull(failure);
                Assert.True(failure is IOException || (failure is ArgumentOutOfRangeException && failure.StackTrace?.Contains("System.IO.") == true),failure.ToString());
                var protectedBytes=await File.ReadAllBytesAsync(path);
                Assert.True(old.AsSpan().SequenceEqual(protectedBytes),
                    $"Actual kernel-refused write at {cap} bytes damaged the prior {old.Length}-byte native save; now {protectedBytes.Length} bytes. Native writer: {failure.GetType().Name}: {failure.Message}");
                Assert.Equal(path, Assert.Single(Directory.GetFiles(folder.FullName)));
                using var reopened = new NativeEngineClient(setup);
                reopened.Load(protectedBytes);
                Assert.Equal(before.Tick,reopened.Snapshot().Tick);
                Assert.Equal(before.Population,reopened.Snapshot().Population);
                Assert.True(await storage.SaveSimulationAsync(window,replacement));
                var completed=await File.ReadAllBytesAsync(path);
                Assert.True(replacement.AsSpan().SequenceEqual(completed));
                reopened.Load(completed);
                Assert.Equal(after.Tick,reopened.Snapshot().Tick);
                Assert.Equal(after.Population,reopened.Snapshot().Population);
                Assert.Equal(path,Assert.Single(Directory.GetFiles(folder.FullName)));
            },CancellationToken.None);
        }
        finally { folder.Delete(recursive:true); }
    }
}
