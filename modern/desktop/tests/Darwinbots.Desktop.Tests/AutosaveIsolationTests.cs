using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class AutosaveIsolationTests
{
    [Fact]
    public async Task RotationOnlyDeletesGeneratedCheckpointsAndPreservesPersonalWorlds()
    {
        var profile = Directory.CreateTempSubdirectory("db-remaster-rotation-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            var autosaves = profile.CreateSubdirectory("Autosaves");
            string[] manual = ["Tournament winner.db3s", "autosave-favourite.db3s", "autosave-20261299-000000-0000000.db3s"];
            byte[] original = [54, 27, 18];
            foreach (var name in manual)
            {
                var file = Path.Combine(autosaves.FullName, name);
                await File.WriteAllBytesAsync(file, original);
                File.SetLastWriteTimeUtc(file, DateTime.UnixEpoch);
            }

            Assert.Null(storage.FindLatestAutosave());
            Assert.Null(await storage.ArchiveLatestAutosaveAsync(new DateTime(2026, 11, 20, 6, 0, 0), CancellationToken.None));

            await using var session = VerifiedAutosaveTests.Start();
            var saves = new List<byte[]>();
            for (var i = 0; i < 7; i++)
            {
                await session.StepAsync();
                var captured = await session.CaptureAutosaveAsync();
                saves.Add(captured.Bytes.ToArray());
                await storage.SaveCapturedAutosaveAsync(captured);
            }

            foreach (var name in manual)
            {
                var file = Path.Combine(autosaves.FullName, name);
                Assert.True(File.Exists(file), $"Autosave rotation deleted unrelated file {name}");
                Assert.Equal(original, await File.ReadAllBytesAsync(file));
            }
            var generated = autosaves.GetFiles("*.db3s").Where(f => !manual.Contains(f.Name)).ToArray();
            Assert.Equal(5, generated.Length);
            foreach (var expected in saves.Skip(2))
                Assert.Contains(generated, file => File.ReadAllBytes(file.FullName).AsSpan().SequenceEqual(expected));
            Assert.Equal(saves[^1], await File.ReadAllBytesAsync(storage.FindLatestAutosave()!));
        }
        finally { profile.Delete(recursive: true); }
    }

    [Fact]
    public async Task OverlappingWorldsPublishFiveWholeDistinctRecoveryCheckpoints()
    {
        var profile = Directory.CreateTempSubdirectory("db-remaster-overlap-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            await using var session = VerifiedAutosaveTests.Start();
            var saves = new List<AutosaveCapture>();
            for (var i = 0; i < 12; i++)
            {
                await session.StepAsync();
                saves.Add(await session.CaptureAutosaveAsync());
            }
            await Task.WhenAll(saves.Select(save => new AvaloniaDesktopStorageService(profile.FullName).SaveCapturedAutosaveAsync(save)));
            var files = profile.GetDirectories().Single().GetFiles();
            Assert.Equal(5, files.Length);
            var recovered = files.Select(f => File.ReadAllBytes(f.FullName)).ToArray();
            Assert.All(recovered, bytes => Assert.Contains(saves, save => save.Bytes.Span.SequenceEqual(bytes)));
            Assert.Equal(recovered.Length, recovered.Select(Convert.ToBase64String).Distinct().Count());
        }
        finally { profile.Delete(recursive: true); }
    }

    [Fact]
    public async Task LastStartNeverOverwritesOrMovesAnotherWritersStagingFile()
    {
        var profile = Directory.CreateTempSubdirectory("db-remaster-last-start-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(profile.FullName);
            var dir = profile.CreateSubdirectory("Autosaves");
            var other = Path.Combine(dir.FullName, "last-start.json.tmp");
            await File.WriteAllTextAsync(other, "another writer is staging this");
            await storage.SaveLastStartAsync("""{"profile":"fresh"}"""u8.ToArray());
            Assert.Equal("""{"profile":"fresh"}""", await File.ReadAllTextAsync(storage.FindLastStart()!));
            Assert.True(File.Exists(other), "This save consumed another writer's staging file");
            Assert.Equal("another writer is staging this", await File.ReadAllTextAsync(other));
        }
        finally { profile.Delete(recursive: true); }
    }
}
