using System.Reflection;
using System.Runtime.ExceptionServices;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class WindowsSelectedSaveReplacementTests
{
    [Theory]
    [InlineData(1176, false, false, false, false)]
    [InlineData(1177, true, false, false, false)]
    [InlineData(1177, true, true, false, false)]
    [InlineData(1177, true, false, true, false)]
    [InlineData(1176, true, false, false, false)]
    [InlineData(1176, false, false, false, true)]
    public void ReportedFailurePreservesRecoverableBytesWithoutClobberingALateDestination(
        int win32Error, bool relocateOriginal, bool destinationOccupied, bool publishRace, bool originalUnexpectedlyMissing)
    {
        var profile = Directory.CreateTempSubdirectory("darwinbots-windows-replace-fault-");
        try
        {
            var destination = Path.Combine(profile.FullName, "colony.db3s");
            var stage = Path.Combine(profile.FullName, "complete-new.tmp");
            byte[] original = [45, 47, 49];
            byte[] replacement = [12, 15, 18, 21];
            byte[] unrelated = [70, 71, 72];
            File.WriteAllBytes(destination, original);
            File.WriteAllBytes(stage, replacement);
            string? backupPath = null;
            string? copiedPath = null;
            var publishAttempts = 0;

            var error = Assert.Throws<IOException>(() => Invoke(stage, destination,
                (from, target, backup) =>
                {
                    Assert.Equal(stage, from);
                    Assert.Equal(destination, target);
                    Assert.Equal(profile.FullName, Path.GetDirectoryName(backup));
                    Assert.Equal(".db3s", Path.GetExtension(backup));
                    Assert.NotEqual(target, backup);
                    Assert.False(File.Exists(backup));
                    backupPath = backup;
                    if (relocateOriginal) File.Move(target, backup);
                    if (destinationOccupied) File.WriteAllBytes(target, unrelated);
                    if (originalUnexpectedlyMissing) File.Delete(target);
                    throw new IOException("Injected ReplaceFileW failure.", unchecked((int)(0x80070000u | (uint)win32Error)));
                },
                (restore, target) =>
                {
                    publishAttempts++;
                    copiedPath = restore;
                    Assert.Equal(destination, target);
                    Assert.Equal(original, File.ReadAllBytes(restore));
                    if (publishRace) File.WriteAllBytes(target, unrelated);
                    File.Move(restore, target, overwrite: false);
                }));

            Assert.NotNull(backupPath);
            if (originalUnexpectedlyMissing) Assert.DoesNotContain(backupPath, error.Message);
            else Assert.Contains(backupPath, error.Message);
            Assert.Contains(stage, error.Message);
            Assert.Equal(replacement, File.ReadAllBytes(stage));
            if (relocateOriginal) Assert.Equal(original, File.ReadAllBytes(backupPath!));
            else Assert.False(File.Exists(backupPath));

            if (originalUnexpectedlyMissing)
            {
                Assert.False(File.Exists(destination));
                Assert.Contains("Copy the staged save to a new filename ending in .db3s", error.Message);
                Assert.Contains("open the copy with F2", error.Message);
                Assert.Contains("Do not overwrite the original filename", error.Message);
            }
            else Assert.Equal(destinationOccupied || publishRace ? unrelated : original, File.ReadAllBytes(destination));
            Assert.Equal(relocateOriginal && !destinationOccupied ? 1 : 0, publishAttempts);
            if (publishRace)
            {
                Assert.Equal(original, File.ReadAllBytes(Assert.IsType<string>(copiedPath)));
                Assert.IsType<AggregateException>(error.InnerException);
            }
            else if (copiedPath is not null)
            {
                Assert.False(File.Exists(copiedPath));
                Assert.Contains("Restored the previous save", error.Message);
            }
        }
        finally { profile.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(SimulationSaveFormat.Modern, ".sim", ".db3s")]
    [InlineData(SimulationSaveFormat.Legacy, ".db3s", ".sim")]
    public void AStageOnlySaveCanBeRecoveredUsingItsActualFormat(
        SimulationSaveFormat format, string misleadingExtension, string recoveryExtension)
    {
        var profile = Directory.CreateTempSubdirectory("darwinbots-windows-stage-recovery-");
        try
        {
            var target = Path.Combine(profile.FullName, "colony" + misleadingExtension);
            var stage = target + ".tmp";
            var setup = new WorldSetupOptions { Backend = "Cpu", Seed = 55, PopulationCapacity = 16 };
            using var engine = new NativeEngineClient(setup);
            engine.ImportSpecies(new("Recoverable colony", "start stop", false, 0xff123456, 1, 1000, 0, false, 0));
            engine.Tick(7);
            var expected = engine.Snapshot();
            var bytes = format == SimulationSaveFormat.Legacy ? engine.SaveLegacy() : engine.Save();
            File.WriteAllBytes(target, [1]);
            File.WriteAllBytes(stage, bytes);

            var error = Assert.Throws<IOException>(() => Invoke(stage, target, (_, destination, _) =>
            {
                File.Delete(destination);
                throw new IOException("Injected failure with no reachable previous save.");
            }, format: format));

            Assert.Contains(stage, error.Message);
            Assert.Contains($"new filename ending in {recoveryExtension}", error.Message);
            Assert.DoesNotContain($"new filename ending in {misleadingExtension}", error.Message);
            Assert.Contains("Do not overwrite the original filename", error.Message);
            Assert.Equal(stage, Assert.Single(profile.GetFiles()).FullName);
            var copy = Path.Combine(profile.FullName, "recovered" + recoveryExtension);
            File.Copy(stage, copy, overwrite: false);
            using var reopened = new NativeEngineClient(setup);
            reopened.Load(File.ReadAllBytes(copy));
            Assert.Equal(expected.NativeCycle, reopened.Snapshot().NativeCycle);
            Assert.Equal(expected.Population, reopened.Snapshot().Population);
            Assert.Equal(bytes, File.ReadAllBytes(stage));
            Assert.False(File.Exists(target));
        }
        finally { profile.Delete(recursive: true); }
    }

    [Fact]
    public void SuccessfulBackedReplacePublishesTheNewFileAndRetiresItsPriorCopy()
    {
        var profile = Directory.CreateTempSubdirectory("darwinbots-windows-replace-success-");
        try
        {
            var stage = Path.Combine(profile.FullName, "complete.tmp");
            var target = Path.Combine(profile.FullName, "colony.sim");
            byte[] original = [1, 23, 4];
            byte[] replacement = [4, 56, 7, 8];
            File.WriteAllBytes(stage, replacement);
            File.WriteAllBytes(target, original);
            string? backupPath = null;

            Invoke(stage, target, (source, destination, backup) =>
            {
                backupPath = backup;
                File.Replace(source, destination, backup);
                Assert.Equal(original, File.ReadAllBytes(backup));
            }, format: SimulationSaveFormat.Legacy);

            Assert.NotNull(backupPath);
            Assert.False(File.Exists(backupPath));
            Assert.False(File.Exists(stage));
            Assert.Equal(replacement, File.ReadAllBytes(target));
            Assert.Equal(target, Assert.Single(profile.GetFiles()).FullName);
        }
        finally { profile.Delete(recursive: true); }
    }

    private static void Invoke(string stage, string destination,
        Action<string, string, string> replace, Action<string, string>? publish = null,
        SimulationSaveFormat format = SimulationSaveFormat.Modern)
    {
        var type = typeof(AvaloniaDesktopStorageService).Assembly.GetType(
            "Darwinbots.Desktop.Services.WindowsSelectedSaveReplacement", throwOnError: true)!;
        var method = type.GetMethod("Replace", BindingFlags.Static | BindingFlags.NonPublic)!;
        try { method.Invoke(null, [stage, destination, format, replace, publish]); }
        catch (TargetInvocationException error) when (error.InnerException is { } inner)
        {
            ExceptionDispatchInfo.Capture(inner).Throw();
            throw;
        }
    }
}
