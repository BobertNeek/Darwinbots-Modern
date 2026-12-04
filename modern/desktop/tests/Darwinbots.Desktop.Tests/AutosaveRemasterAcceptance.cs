using Darwinbots.Desktop.Services;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class AutosaveRemasterAcceptance
{
    // An autosave folder is configurable; matching a file extension is not proof of ownership.
    // None of these tests open the player's real profile or depend on a working display.
    [Fact]
    public async Task RetentionPreservesAnOlderNamedColonyButRotatesItsOwnFiles()
    {
        var profile = Directory.CreateTempSubdirectory("db2-qa-autosave-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            var dir = profile.CreateSubdirectory("Autosaves");
            var manual = Path.Combine(dir.FullName, "Saved colony.db3s");
            byte[] original = [0x51, 0x23, 0xee];
            await File.WriteAllBytesAsync(manual, original);
            File.SetLastWriteTimeUtc(manual, DateTime.UtcNow.AddDays(-2));

            await using var session = VerifiedAutosaveTests.Start();
            for (var i = 0; i < 7; i++)
            {
                await session.StepAsync();
                await storage.SaveCapturedAutosaveAsync(await session.CaptureAutosaveAsync());
            }
            Assert.True(File.Exists(manual), "Autosave rotation deleted an unrelated, manually named world.");
            Assert.Equal(original, await File.ReadAllBytesAsync(manual));
            Assert.Equal(5, dir.EnumerateFiles("autosave-*.db3s").Count());
        }
        finally { profile.Delete(true); }
    }

    [Fact]
    public async Task ArchiveCopiesLatestOwnedAutosaveRatherThanANewerNamedWorld()
    {
        var profile = Directory.CreateTempSubdirectory("db2-qa-archive-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            var automatic = CheckpointFrameTests.FramedPayload(0x51, 0x42);
            await storage.SaveAutosaveAsync(automatic);
            var manual = Path.Combine(profile.FullName, "Autosaves", "autosave-my-colony.db3s");
            await File.WriteAllBytesAsync(manual, new byte[] { 0x11, 0x77 });
            File.SetLastWriteTimeUtc(manual, DateTime.UtcNow.AddDays(2));
            var archive = await storage.ArchiveLatestAutosaveAsync(new DateTime(2026, 1, 1, 12, 0, 0), CancellationToken.None);
            Assert.NotNull(archive);
            Assert.Equal(automatic, await File.ReadAllBytesAsync(archive));
        }
        finally { profile.Delete(true); }
    }
}
