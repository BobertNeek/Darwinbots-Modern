using System.Reflection;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Core.LegacyMenus;
using Darwinbots.Desktop.Services;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class LocalSaveOverwriteTests
{
    private const BindingFlags WindowFields = BindingFlags.Instance | BindingFlags.NonPublic;

    [Theory]
    [InlineData(LegacyCommandId.FileSaveSimulation, false)]
    [InlineData(LegacyCommandId.FileSaveSimulation, true)]
    [InlineData(LegacyCommandId.FileSaveWithoutMutations, false)]
    [InlineData(LegacyCommandId.FileSaveNativeSimulation, true)]
    [InlineData(LegacyCommandId.FileSaveSimulation, false, true)]
    public async Task ExistingLocalWorldIsNotTruncatedByAProviderWriteFailure(
        LegacyCommandId command, bool legacy, bool denySafeReplacement = false)
    {
        var profile = Directory.CreateTempSubdirectory("darwinbots-local-save-overwrite-");
        try
        {
            var setup = new WorldSetupOptions
            {
                Backend = "Cpu", Seed = 55, PopulationCapacity = 16,
                GlobalSettings = new GlobalSettings { Main = new GlobalMainSettings { MainDirectory = profile.FullName } },
            };
            var engine = new NativeEngineClient(setup);
            engine.ImportSpecies(new("Protected colony", "start stop", false, 0xff123456, 1, 1234, 0, false, 0));
            engine.Tick(3);
            var preceding = engine.Snapshot();
            var original = legacy ? engine.SaveLegacy() : engine.Save();
            var path = Path.Combine(profile.FullName, legacy ? "Protected colony.sim" : "Protected colony.db3s");
            await File.WriteAllBytesAsync(path, original);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            engine.Tick(4);
            var expected = engine.Snapshot();
            await using var session = new SimulationSession(engine);

            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                var window = new MainWindow([], setup, new AuditEngineClientFactory(),
                    new AvaloniaDesktopStorageService(profile.FullName));
                try
                {
                    DesktopTestApplication.UseSession(window, session);
                    var selected = StorageProxy.Create<IStorageFile>((method, _) => method.Name switch
                    {
                        "get_Path" => new Uri(path),
                        "get_Name" => Path.GetFileName(path),
                        nameof(IStorageFile.OpenWriteAsync) => Task.FromResult<Stream>(new InterruptedWriteStream(path)),
                        _ => throw new NotSupportedException(method.Name),
                    });
                    var picker = StorageProxy.Create<IStorageProvider>((method, _) => method.Name switch
                    {
                        nameof(IStorageProvider.SaveFilePickerAsync) => Task.FromResult<IStorageFile?>(selected),
                        _ => throw new NotSupportedException(method.Name),
                    });
                    typeof(TopLevel).GetField("_storageProvider", WindowFields)!.SetValue(window, picker);
                    window.Show();
                    var commands = Assert.IsType<LegacyCommandRouter>(typeof(MainWindow).GetField("_legacyCommands", WindowFields)!.GetValue(window));
                    // Fail the new write itself, not just the obsolete provider-stream route.
                    using var readLock = denySafeReplacement && OperatingSystem.IsWindows()
                        ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)
                        : null;
                    if (denySafeReplacement && !OperatingSystem.IsWindows())
                        File.SetUnixFileMode(profile.FullName, UnixFileMode.UserRead | UnixFileMode.UserExecute);
                    LegacyCommandResult result;
                    try { result = await commands.ExecuteAsync(command); }
                    finally
                    {
                        if (denySafeReplacement && !OperatingSystem.IsWindows())
                            File.SetUnixFileMode(profile.FullName, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                    }
                    var onDisk = await File.ReadAllBytesAsync(path);

                    if (!result.Succeeded)
                        Assert.True(original.AsSpan().SequenceEqual(onDisk),
                            $"Interrupted overwrite destroyed the preceding readable world: {original.Length} → {onDisk.Length} bytes. {result.Status}");
                    Assert.True(result.Succeeded != denySafeReplacement, result.Status);
                    if (!OperatingSystem.IsWindows())
                        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
                    using var restored = new NativeEngineClient(setup);
                    restored.Load(onDisk);
                    Assert.Equal(denySafeReplacement ? preceding.NativeCycle : expected.NativeCycle, restored.Snapshot().NativeCycle);
                    Assert.Equal(expected.Population, restored.Snapshot().Population);
                    if (denySafeReplacement && OperatingSystem.IsWindows())
                    {
                        // Refused Windows replacements retain the complete staged new world.
                        var stage = Assert.Single(Directory.GetFiles(profile.FullName, "*.tmp"));
                        restored.Load(await File.ReadAllBytesAsync(stage));
                        Assert.Equal(expected.NativeCycle, restored.Snapshot().NativeCycle);
                        Assert.Equal(2, Directory.GetFiles(profile.FullName).Length);
                    }
                    else Assert.Equal(path, Assert.Single(Directory.GetFiles(profile.FullName)));
                }
                finally
                {
                    typeof(MainWindow).GetField("_session", WindowFields)!.SetValue(window, null);
                    window.Close();
                }
            }, CancellationToken.None);
        }
        finally { profile.Delete(recursive: true); }
    }

    private sealed class InterruptedWriteStream(string path) : FileStream(path, FileMode.Open, FileAccess.Write)
    {
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await base.WriteAsync(buffer[..Math.Min(12, buffer.Length)], cancellationToken);
            await FlushAsync(cancellationToken);
            throw new IOException("Injected interrupted save after writing the first twelve bytes.");
        }
    }
}
