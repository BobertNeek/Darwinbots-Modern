using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Services;

public sealed class AvaloniaDesktopStorageService : IDesktopStorageService
{
    public static AvaloniaDesktopStorageService Instance { get; } = new();

    internal const string ProfileDirectoryVariable = "DARWINBOTS_PROFILE_DIRECTORY";
    internal const string AutosaveDirectoryVariable = "DARWINBOTS_AUTOSAVE_DIRECTORY";
    private const string GraphClosePreferenceKey = "keepGraphsUpdatingOnClose";
    private const string OldColorsPreferenceKey = "oldColors";
    private readonly string? _profileDirectory;

    public bool IsFirstRun => !File.Exists(FirstRunMarkerPath());

    private AvaloniaDesktopStorageService()
    {
    }

    public AvaloniaDesktopStorageService(string profileDirectory)
    {
        _profileDirectory = Path.GetFullPath(profileDirectory);
    }

    public async Task<IReadOnlyList<DesktopTextFile>> OpenDnaFilesAsync(TopLevel owner, string? mainDirectory = null, bool allowMultiple = true)
    {
        var storage = owner.StorageProvider;
        using var folder = mainDirectory is null ? null : await NativeRobotFolderAsync(storage, mainDirectory);
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import Darwinbots robot DNA",
            SuggestedStartLocation = folder,
            AllowMultiple = allowMultiple,
            FileTypeFilter = [RobotFileType()],
        });
        var result = new List<DesktopTextFile>(files.Count);
        foreach (var file in files)
        {
            var dna = await ReadDnaAsync(file);
            var path = LocalPath(file);
            var profile = path is null ? null : await Db2RobotFileStorage.ReadMutationProfileAsync(path);
            result.Add(new DesktopTextFile(file.Name, dna, path, profile));
        }
        return result;
    }

    public async Task<DesktopTextFile?> OpenNativeRepopulationSourceAsync(TopLevel owner, NativeRestartSource source)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = $"Find original Darwinbots DNA for {source.Filename}",
            AllowMultiple = false,
            FileTypeFilter = [RobotFileType()],
        });
        if (files.FirstOrDefault() is not { } file) return null;
        return new DesktopTextFile(file.Name, await ReadDnaAsync(file), file.Path.IsUnc ? null : LocalPath(file));
    }

    private static async Task<string> ReadDnaAsync(IStorageFile file)
    {
        await using var stream = await file.OpenReadAsync();
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory);
        return LegacyDnaText.Decode(memory.ToArray());
    }

    public async Task<byte[]?> OpenOrganismAsync(TopLevel owner, string? mainDirectory = null)
    {
        using var folder = await NativeRobotFolderAsync(owner.StorageProvider, mainDirectory);
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import Darwinbots organism",
            SuggestedStartLocation = folder,
            AllowMultiple = false,
            FileTypeFilter = [OrganismFileType()],
        });
        if (files.FirstOrDefault() is not { } file) return null;
        await using var stream = await file.OpenReadAsync();
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory);
        return memory.ToArray();
    }

    public async Task<byte[]?> OpenRgbMonitorPresetAsync(TopLevel owner)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Load RGB monitor preset",
            AllowMultiple = false,
            FileTypeFilter = [RgbMonitorPresetFileType()],
        });
        if (files.FirstOrDefault() is not { } file) return null;
        await using var stream = await file.OpenReadAsync();
        var bytes = new byte[Db2RgbMonitorPresetCodec.ByteCount];
        await stream.ReadExactlyAsync(bytes);
        return bytes;
    }

    public async Task<bool> SaveRgbMonitorPresetAsync(TopLevel owner, ReadOnlyMemory<byte> preset)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save RGB monitor preset",
            SuggestedFileName = "monitor.mtrp",
            DefaultExtension = "mtrp",
            FileTypeChoices = [RgbMonitorPresetFileType()],
        });
        if (file is null) return false;
        await using var stream = await file.OpenWriteAsync();
        stream.SetLength(0);
        await stream.WriteAsync(preset);
        return true;
    }

    public async Task<DesktopSettings?> OpenSettingsAsync(TopLevel owner, string? mainDirectory = null)
    {
        var storage = owner.StorageProvider;
        using var folder = await NativeSettingsFolderAsync(storage, mainDirectory);
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Load Darwinbots settings",
            SuggestedStartLocation = folder,
            AllowMultiple = false,
            FileTypeFilter = [SettingsFileType()],
        });
        if (files.FirstOrDefault() is not { } file) return null;
        await using var stream = await file.OpenReadAsync();
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory);
        return SetupStorageService.DecodeSettings(LocalPath(file) ?? file.Name, memory.ToArray());
    }

    public async Task<DesktopBackgroundPicture?> OpenBackgroundPictureAsync(TopLevel owner)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import Darwinbots background picture",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Images") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp"] }],
        });
        if (files.FirstOrDefault() is not { } file) return null;
        using (file)
        {
            await using var stream = await file.OpenReadAsync();
            using var memory = new MemoryStream();
            await stream.CopyToAsync(memory);
            return new DesktopBackgroundPicture(file.Name, memory.ToArray(), LocalPath(file));
        }
    }

    public async Task<string?> PickSimulationPathAsync(TopLevel owner)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(SimulationOpenOptions(
            "Open Darwinbots Modern save", SimulationFileType(), LegacySimulationFileType()));
        return files.FirstOrDefault() is { } file ? LocalPath(file) : null;
    }

    public async Task<byte[]?> OpenSimulationAsync(TopLevel owner, string? mainDirectory = null) =>
        (await OpenSimulationWithSourceAsync(owner, mainDirectory))?.Data;

    public async Task<DesktopSimulationFile?> OpenSimulationWithSourceAsync(TopLevel owner, string? mainDirectory = null)
    {
        using var folder = await NativeSimulationFolderAsync(owner.StorageProvider, mainDirectory);
        var options = SimulationOpenOptions("Load Darwinbots simulation", LegacySimulationFileType(), SimulationFileType());
        options.SuggestedStartLocation = folder;
        var files = await owner.StorageProvider.OpenFilePickerAsync(options);
        if (files.FirstOrDefault() is not { } file) return null;
        await using var stream = await file.OpenReadAsync();
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory);
        return new(memory.ToArray(), LocalPath(file));
    }

    public async Task<bool> SaveSimulationAsync(TopLevel owner, ReadOnlyMemory<byte> save)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save Darwinbots simulation",
            SuggestedFileName = "simulation.db3s",
            FileTypeChoices = [SimulationFileType()],
        });
        if (file is null) return false;
        await WriteSelectedSimulationAsync(file, save, SimulationSaveFormat.Modern);
        return true;
    }

    public async Task<bool> SaveLegacySimulationAsync(TopLevel owner, ReadOnlyMemory<byte> save)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save legacy Darwinbots simulation",
            SuggestedFileName = "simulation.sim",
            DefaultExtension = "sim",
            FileTypeChoices = [LegacySimulationFileType()],
        });
        if (file is null) return false;
        await WriteSelectedSimulationAsync(file, save, SimulationSaveFormat.Legacy);
        return true;
    }

    public Task<SimulationSaveFormat?> SaveSimulationWithFormatAsync(
        TopLevel owner, Func<SimulationSaveFormat, Task<byte[]>> createSave, string? mainDirectory = null) =>
        PickAndSaveSimulationAsync(owner, createSave, "Save Darwinbots simulation",
            [LegacySimulationFileType(), SimulationFileType()], mainDirectory);

    public Task<SimulationSaveFormat?> SaveSimulationWithMutationOptionsAsync(
        TopLevel owner, Func<SimulationSaveFormat, Task<byte[]>> createSave, string? mainDirectory = null) =>
        PickAndSaveSimulationAsync(owner, createSave, "Save Darwinbots simulation without mutations",
            [
                new("Darwinbots 2 simulation without mutation details") { Patterns = ["*.sim"] },
                new("Darwinbots Modern save with mutations disabled") { Patterns = ["*.db3s"] },
            ], mainDirectory);

    private static async Task<SimulationSaveFormat?> PickAndSaveSimulationAsync(
        TopLevel owner,
        Func<SimulationSaveFormat, Task<byte[]>> createSave,
        string title,
        IReadOnlyList<FilePickerFileType> fileTypes,
        string? mainDirectory)
    {
        using var folder = await NativeSimulationFolderAsync(owner.StorageProvider, mainDirectory);
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedStartLocation = folder,
            SuggestedFileName = "simulation.sim",
            SuggestedFileType = fileTypes[0],
            DefaultExtension = "sim",
            FileTypeChoices = fileTypes,
        });
        if (file is null) return null;
        var format = Path.GetExtension(file.Name).ToLowerInvariant() switch
        {
            ".sim" => SimulationSaveFormat.Legacy,
            ".db3s" => SimulationSaveFormat.Modern,
            _ => throw new InvalidDataException("Use .sim or .db3s for the simulation file."),
        };
        // This is the destination the player just confirmed. Do not infer
        // permission to overwrite a later file after native serialization.
        var selected = await ObserveSelectedSimulationAsync(file, format);
        var save = await createSave(format);
        await WriteSelectedSimulationAsync(file, save, format, selected);
        return format;
    }

    private sealed record LocalSaveSelection(string Path, LocalSaveVersion? Original);
    private sealed record LocalSaveVersion(byte[] Digest, UnixFileMode? Mode);

    private static async Task<LocalSaveSelection?> ObserveSelectedSimulationAsync(IStorageFile file, SimulationSaveFormat format)
    {
        var path = file.TryGetLocalPath();
        var expected = format == SimulationSaveFormat.Legacy ? ".sim" : ".db3s";
        // Picker filters are a hint, not a guarantee about the selected filename.
        if (!string.Equals(Path.GetExtension(path ?? file.Name), expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Choose a {expected} filename for this save format.");
        return path is null ? null : new(path, await ReadLocalSimulationVersionAsync(path));
    }

    private static FileStream? OpenLocalSimulationVersion(string path, FileOptions options, out UnixFileMode? mode)
    {
        mode = null;
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & (FileAttributes.ReadOnly | FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                throw new IOException("Select a writable simulation file, not a directory or link.");
            if (!OperatingSystem.IsWindows()) mode = File.GetUnixFileMode(path);
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                65_536, options | FileOptions.SequentialScan);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private static async Task<LocalSaveVersion?> ReadLocalSimulationVersionAsync(string path)
    {
        await using var stream = OpenLocalSimulationVersion(path, FileOptions.Asynchronous, out var mode);
        return stream is null ? null : new(await SHA256.HashDataAsync(stream), mode);
    }

    private static LocalSaveVersion? ReadLocalSimulationVersion(string path)
    {
        using var stream = OpenLocalSimulationVersion(path, FileOptions.None, out var mode);
        return stream is null ? null : new(SHA256.HashData(stream), mode);
    }

    internal static string LocalSimulationSaveMutexName(string path)
    {
        var key = Path.GetFullPath(path);
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
            key = key.ToUpperInvariant();
        var digest = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key));
        return $"DarwinbotsModern.SaveAs.{Convert.ToHexString(digest)}";
    }

    private static void SerializeLocalSimulationReplacement(string path, Action replace)
    {
        // A named OS mutex coordinates cooperating app processes without adding
        // lock files beside every saved world. No live native work is under it.
        using var gate = new Mutex(false, LocalSimulationSaveMutexName(path));
        bool acquired;
        try { acquired = gate.WaitOne(TimeSpan.FromSeconds(5)); }
        catch (AbandonedMutexException) { acquired = true; }
        if (!acquired)
            throw new IOException("Another save is finishing at that name. It was not overwritten. Choose a name again to retry.");
        try { replace(); }
        finally { gate.ReleaseMutex(); }
    }

    private static async Task WriteSelectedSimulationAsync(IStorageFile file, ReadOnlyMemory<byte> save, SimulationSaveFormat format)
    {
        var selected = await ObserveSelectedSimulationAsync(file, format);
        await WriteSelectedSimulationAsync(file, save, format, selected);
    }

    private static async Task WriteSelectedSimulationAsync(IStorageFile file, ReadOnlyMemory<byte> save,
        SimulationSaveFormat format, LocalSaveSelection? selected)
    {
        RequireWorldBytes(save);
        if (selected is not null)
        {
            await ReplaceLocalSimulationAsync(selected, save, format);
            return;
        }

        // A virtual picker URI only grants a provider stream, not a filesystem sibling.
        await using var stream = await file.OpenWriteAsync();
        stream.SetLength(0);
        await stream.WriteAsync(save);
    }

    private static IOException DestinationChanged(Exception? cause = null) =>
        new("The selected save file changed after you chose it. It was not overwritten. Choose a name again to retry.", cause);

    private static async Task ReplaceLocalSimulationAsync(LocalSaveSelection selected, ReadOnlyMemory<byte> save, SimulationSaveFormat format)
    {
        var path = selected.Path;
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            Options = FileOptions.Asynchronous,
        };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

        // Stage on the same volume and never truncate the player's current world.
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var staged = false;
        try
        {
            await using (var stream = new FileStream(temporary, options))
            {
                staged = true;
                await stream.WriteAsync(save);
            }

            if (selected.Original is not { } original)
            {
                // The picker did not confirm overwrite. Use the filesystem's
                // no-replace move even if a later file now occupies the name.
                try { File.Move(temporary, path); }
                catch (IOException error) when (File.Exists(path) || Directory.Exists(path))
                { throw DestinationChanged(error); }
                return;
            }

            // Acquire/release the thread-affine mutex on one worker thread.
            // Compare exact bytes in the same guarded region as replacement
            // for official saves of this path; external writers don't join it.
            await Task.Run(() => SerializeLocalSimulationReplacement(path, () =>
            {
                var current = ReadLocalSimulationVersion(path);
                if (current is null || !original.Digest.AsSpan().SequenceEqual(current.Digest))
                    throw DestinationChanged();

                if (!OperatingSystem.IsWindows() && current.Mode is { } mode)
                    File.SetUnixFileMode(temporary, mode);
                if (OperatingSystem.IsWindows())
                {
                    // The Windows replacement owns the complete stage and failure recovery.
                    staged = false;
                    WindowsSelectedSaveReplacement.Replace(temporary, path, format);
                }
                else File.Replace(temporary, path, null);
            }));
        }
        finally { if (staged) File.Delete(temporary); }
    }

    private static async Task<IStorageFolder?> NativeSimulationFolderAsync(IStorageProvider storage, string? mainDirectory)
    {
        var root = string.IsNullOrWhiteSpace(mainDirectory) ? AppContext.BaseDirectory : mainDirectory;
        foreach (var name in new[] { "saves", "Saves" })
        {
            var path = Path.Combine(root, name);
            if (Directory.Exists(path))
                return await storage.TryGetFolderFromPathAsync(new Uri(Path.GetFullPath(path)));
        }
        return null;
    }

    public async Task<bool> SaveSettingsAsync(TopLevel owner, DesktopSettings settings, string? mainDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var storage = owner.StorageProvider;
        using var folder = await NativeSettingsFolderAsync(storage, mainDirectory);
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save Darwinbots settings",
            SuggestedStartLocation = folder,
            SuggestedFileName = "darwinbots-settings.set",
            DefaultExtension = "set",
            FileTypeChoices = [SettingsFileType()],
        });
        if (file is null) return false;
        var bytes = SetupStorageService.EncodeSettings(LocalPath(file) ?? file.Name, settings);
        await using var stream = await file.OpenWriteAsync();
        stream.SetLength(0);
        await stream.WriteAsync(bytes);
        return true;
    }

    public async Task<bool> SaveDnaAsync(TopLevel owner, string suggestedFileName, string dna, MutationProfileUpdate? mutationProfile,
        string? mainDirectory = null) =>
        await SaveDnaWithNameAsync(owner, suggestedFileName, dna, mutationProfile, mainDirectory) is not null;

    public async Task<SavedRobotDna?> SaveDnaWithNameAsync(TopLevel owner, string suggestedFileName, string dna,
        MutationProfileUpdate? mutationProfile, string? mainDirectory = null)
    {
        using var folder = mainDirectory is null ? null : await NativeRobotFolderAsync(owner.StorageProvider, mainDirectory);
        using var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export Darwinbots robot DNA",
            SuggestedStartLocation = folder,
            SuggestedFileName = suggestedFileName,
            FileTypeChoices = [RobotFileType()],
        });
        if (file is null) return null;
        await WriteDnaFileAsync(file, dna, mutationProfile);
        return new(Path.GetFileName(LocalPath(file)) ?? file.Name);
    }

    public static async Task WriteDnaFileAsync(
        IStorageFile file, string dna, MutationProfileUpdate? mutationProfile, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        cancellationToken.ThrowIfCancellationRequested();
        await WriteDnaFileAsync(LocalPath(file), file.OpenWriteAsync, dna, mutationProfile, cancellationToken);
    }

    public static async Task WriteDnaFileAsync(
        string? localPath, Func<Task<Stream>> openWriteAsync, string dna,
        MutationProfileUpdate? mutationProfile, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(openWriteAsync);
        cancellationToken.ThrowIfCancellationRequested();
        var bytes = LegacyDnaText.Encode(dna);
        if (mutationProfile is not null) _ = Db2MutationRateCodec.Encode(mutationProfile);
        if (localPath is not null)
        {
            await Db2RobotFileStorage.WriteAsync(localPath, dna, mutationProfile, cancellationToken);
            return;
        }
        if (mutationProfile is not null)
            throw new NotSupportedException("Saving robot DNA with mutation settings requires a local file.");
        await using var stream = await openWriteAsync();
        stream.SetLength(0);
        await stream.WriteAsync(bytes, cancellationToken);
    }

    public async Task<string?> PickPopulationSeedDirectoryAsync(TopLevel owner)
    {
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose a directory for DNA export",
            AllowMultiple = false,
        });
        if (folders.FirstOrDefault() is not { } folder) return null;
        return LocalPath(folder)
            ?? throw new NotSupportedException("Population seed export requires a local directory.");
    }

    public async Task<bool> SaveOrganismAsync(
        TopLevel owner,
        string suggestedFileName,
        Func<Stream, Task> writeAsync,
        string? mainDirectory = null)
    {
        using var folder = await NativeRobotFolderAsync(owner.StorageProvider, mainDirectory);
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save entire organism",
            SuggestedStartLocation = folder,
            SuggestedFileName = suggestedFileName,
            DefaultExtension = "dbo",
            FileTypeChoices = [OrganismSaveFileType()],
        });
        if (file is null) return false;
        await using var stream = await file.OpenWriteAsync();
        stream.SetLength(0);
        await writeAsync(stream);
        return true;
    }

    private static async Task<IStorageFolder?> NativeRobotFolderAsync(IStorageProvider storage, string? mainDirectory)
    {
        var root = string.IsNullOrWhiteSpace(mainDirectory) ? AppContext.BaseDirectory : mainDirectory;
        foreach (var name in new[] { "robots", "Robots" })
        {
            var path = Path.Combine(root, name);
            if (Directory.Exists(path))
                return await storage.TryGetFolderFromPathAsync(new Uri(Path.GetFullPath(path)));
        }
        return null;
    }

    public async Task<bool> SaveLivingSnapshotAsync(
        TopLevel owner,
        string suggestedFileName,
        byte[] snapshot,
        Func<Task<byte[]?>> chooseMutationHistoryAsync)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save snapshot of the living",
            SuggestedFileName = suggestedFileName,
            DefaultExtension = "snp",
            FileTypeChoices = [SnapshotFileType()],
        });
        if (file is null) return false;
        var history = await chooseMutationHistoryAsync();
        if (history is not null)
        {
            var path = LocalPath(file) ??
                throw new NotSupportedException("Saving mutation history requires a local snapshot file.");
            await Db2GenomeRecordFile.WriteWithMutationHistoryAsync(path, snapshot, history);
            return true;
        }

        await using var stream = await file.OpenWriteAsync();
        stream.SetLength(0);
        await stream.WriteAsync(snapshot);
        return true;
    }

    public async Task<bool> AppendDeadSnapshotAsync(Func<Stream, Task> writeAsync, Func<Stream, Task>? writeMutationHistoryAsync)
    {
        var path = DeadSnapshotPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var history = writeMutationHistoryAsync is null ? null : OpenRecording(Db2GenomeRecordFile.MutationHistoryPath(path));
        await using var stream = OpenRecording(path);
        var start = stream.Seek(0, SeekOrigin.End);
        var historyStart = history?.Seek(0, SeekOrigin.End);
        try
        {
            await writeAsync(stream);
            if (history is not null)
            {
                await writeMutationHistoryAsync!(history);
                await history.FlushAsync();
            }
            await stream.FlushAsync();
            return true;
        }
        catch (Exception error)
        {
            try
            {
                stream.SetLength(start);
                if (historyStart is { } length) history!.SetLength(length);
            }
            catch (Exception rollback)
            {
                throw new IOException("Unable to restore dead recording files after a failed write.", new AggregateException(error, rollback));
            }
            throw;
        }
    }

    private static FileStream OpenRecording(string path) =>
        new(
            path,
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.Read,
            bufferSize: 4096,
            options: FileOptions.Asynchronous);

    private const int ProtectedRollbackSlots = 2;
    private const string CheckpointFileFormat = "'autosave-'yyyyMMdd-HHmmss-fffffff'.db3s'";

    // The autosave folder may also hold named player saves; neither recovery nor rotation owns them.
    private static IEnumerable<string> RollingCheckpoints(string directory) =>
        Directory.EnumerateFiles(directory, "autosave-*.db3s")
            .Where(path => DateTime.TryParseExact(Path.GetFileName(path), CheckpointFileFormat,
                CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            .OrderByDescending(path => path, StringComparer.Ordinal);

    // An interrupted older save may have a valid name but no world for the engine to reopen.
    private static bool ContainsWorldBytes(string path) => new FileInfo(path) is { Exists: true, Length: > 0 };

    private static void RequireWorldBytes(ReadOnlyMemory<byte> save)
    {
        if (save.IsEmpty) throw new InvalidDataException("Cannot save an empty simulation.");
    }

    // Match the DB3S framing and accepted versions in modern/engine/src/persistence.rs.
    // This is a cheap eligibility check, not a validation of the complete payload.
    private const int CheckpointVersionEnd = 6;
    private const int CheckpointHeaderLength = 10;

    private enum CheckpointFrame { Incomplete, Compatible, UnsupportedVersion }

    private static CheckpointFrame InspectCheckpointFrame(ReadOnlySpan<byte> header, long length)
    {
        if (header.Length < CheckpointVersionEnd || !header.StartsWith("DB3S"u8))
            return CheckpointFrame.Incomplete;
        if (BinaryPrimitives.ReadUInt16LittleEndian(header[4..]) is not (2 or 3 or 4))
            return CheckpointFrame.UnsupportedVersion;
        if (header.Length < CheckpointHeaderLength
            || length <= CheckpointHeaderLength
            || BinaryPrimitives.ReadUInt32LittleEndian(header[CheckpointVersionEnd..]) != length - CheckpointHeaderLength)
            return CheckpointFrame.Incomplete;

        return CheckpointFrame.Compatible;
    }

    private static CheckpointFrame InspectCheckpointFrame(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            Span<byte> header = stackalloc byte[CheckpointHeaderLength];
            var bytesRead = file.ReadAtLeast(header, header.Length, false);
            return InspectCheckpointFrame(header[..bytesRead], file.Length);
        }
        catch (FileNotFoundException) { return CheckpointFrame.Incomplete; } // Another window may have rotated this file.
        catch (DirectoryNotFoundException) { return CheckpointFrame.Incomplete; }
    }

    private static bool HasCompatibleCheckpointFrame(string path) =>
        InspectCheckpointFrame(path) == CheckpointFrame.Compatible;

    public bool CanUseRecoveryArtifact(string path)
    {
        try
        {
            return Path.GetExtension(path).Equals(".db3s", StringComparison.OrdinalIgnoreCase)
                ? HasCompatibleCheckpointFrame(path)
                : File.Exists(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public string? FindLatestAutosave() => EnumerateAutosaveRecoveryCandidates().FirstOrDefault();

    public (string? Path, bool SkippedNewer) FindLatestAutosaveForRecovery()
    {
        var skippedNewer = false;
        foreach (var candidate in RollingRecoveryFiles())
        {
            if (CanUseRecoveryArtifact(candidate)) return (candidate, skippedNewer);
            skippedNewer = true;
        }

        return (OrderedProtectedRecoveryCandidates().FirstOrDefault(), skippedNewer);
    }

    public IEnumerable<string> EnumerateAutosaveRecoveryCandidates() =>
        RollingRecoveryFiles().Where(CanUseRecoveryArtifact).Concat(OrderedProtectedRecoveryCandidates());

    private IEnumerable<string> RollingRecoveryFiles()
    {
        var directory = AutosaveDirectory();
        return Directory.Exists(directory) ? RollingCheckpoints(directory) : [];
    }

    private IEnumerable<string> OrderedProtectedRecoveryCandidates() =>
        ProtectedAutosaves().Where(CanUseRecoveryArtifact).OrderByDescending(IsAcknowledgedRollback);

    public async Task SaveAutosaveAsync(ReadOnlyMemory<byte> save) => await WriteRollingAutosaveAsync(save);

    public async Task<string?> SaveCapturedAutosaveAsync(AutosaveCapture capture)
    {
        var path = await WriteRollingAutosaveAsync(capture.Bytes);
        if (!capture.IsNative) return path;

        var receipt = CaptureReceipt(capture);
        await VerifiedAutosaveLedger.PublishAsync(path, receipt);
        // An acknowledgement describes which bytes should exist, not whether
        // they still do. Heal a lost protected tier without changing a good one.
        if (!await HasPersistedRollbackAsync())
            await ProtectAutosaveAsync(capture, receipt);
        await VerifiedAutosaveLedger.PruneAsync(RollingCheckpoints(AutosaveDirectory()).Where(CanUseRecoveryArtifact), keep: 5);
        return path;
    }

    public async Task<byte[]> ReadAutosaveRecoveryCandidateAsync(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var protectedHash = ProtectedHashInProfile(path);
        // Protected files carry their checksum independently of the pruning
        // receipt, which can be missing or damaged after an interrupted update.
        var receipt = protectedHash is null ? VerifiedAutosaveLedger.ReadReceipt(path) : null;
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
            bufferSize: 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var length = stream.Length;
        // Do not allocate up to a corrupt replacement's declared size before
        // checking its old receipt. Use the same file handle for size and bytes.
        if (receipt is not null && receipt.Length != length)
            throw new IOException("Autosave bytes do not match the recorded checksum length.");
        if (length > Array.MaxLength)
            throw new IOException("This autosave is larger than this process can reopen.");

        byte[] save;
        try { save = GC.AllocateUninitializedArray<byte>((int)length); }
        catch (OutOfMemoryException error)
        {
            // An oversized otherwise eligible candidate must not strand earlier
            // recovery files or be mistaken for disk corruption.
            throw new IOException("Not enough memory to reopen this autosave.", error);
        }
        await stream.ReadExactlyAsync(save, cancellationToken);
        if (stream.Length != length)
            throw new IOException("The autosave changed length while it was being opened.");
        if ((protectedHash ?? receipt?.Sha256) is { } expected
            && !SHA256.HashData(save).AsSpan().SequenceEqual(expected))
            throw new IOException("Autosave bytes do not match the recorded checksum.");
        return save;
    }

    public async Task<string?> AcknowledgeReopenedAutosaveAsync(AutosaveCapture capture, string? reopenedPath = null)
    {
        if (!capture.IsNative) return reopenedPath;
        var receipt = CaptureReceipt(capture);
        if (reopenedPath is null) return await ProtectAutosaveAsync(capture, receipt);

        var protection = await TryProtectAsync(reopenedPath);
        if (await VerifiedAutosaveLedger.HasVerifiedBytesAsync(reopenedPath, receipt))
            return reopenedPath;
        // The exact older file may disappear while we finish its acknowledgement.
        // Retain the already admitted bytes rather than returning that stale name.
        if (string.Equals(protection, reopenedPath, StringComparison.Ordinal))
            protection = await TryProtectAsync(source: null);
        return protection is not null && await VerifiedAutosaveLedger.HasVerifiedBytesAsync(protection, receipt)
            ? protection : null;

        async Task<string?> TryProtectAsync(string? source)
        {
            try { return await ProtectAutosaveAsync(capture, receipt, source); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // The native world is already committed. A storage error cannot
                // cause another native load or pass off a changed source as valid.
                System.Diagnostics.Trace.TraceWarning($"Verified rollback was not updated: {error.Message}");
                return null;
            }
        }
    }

    private static VerifiedAutosaveLedger.Receipt CaptureReceipt(AutosaveCapture capture) =>
        new(capture.Bytes.Length, SHA256.HashData(capture.Bytes.Span));

    private string ProtectedAutosaveDirectory() => Path.Combine(AutosaveDirectory(), "Backups", "Verified Rollback");

    private byte[]? ProtectedHashInProfile(string path) =>
        string.Equals(Path.GetDirectoryName(path), ProtectedAutosaveDirectory(),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
            ? ProtectedAutosaveHash(path)
            : null;

    private IEnumerable<string> ProtectedAutosaves()
    {
        var directory = ProtectedAutosaveDirectory();
        return Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, "verified-*.db3s")
                .Where(path => ProtectedAutosaveHash(path) is not null)
                .OrderByDescending(path => path, StringComparer.Ordinal)
            : [];
    }

    private static byte[]? ProtectedAutosaveHash(string path)
    {
        const string prefix = "verified-";
        var name = Path.GetFileNameWithoutExtension(path);
        if (!name.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var hashStart = name.LastIndexOf('-') + 1;
        if (name.Length - hashStart != 64
            || hashStart <= prefix.Length
            || !DateTime.TryParseExact(name.AsSpan(prefix.Length, hashStart - prefix.Length - 1),
                "yyyyMMdd-HHmmss-fffffff", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            return null;
        try { return Convert.FromHexString(name.AsSpan(hashStart)); }
        catch (FormatException) { return null; }
    }

    private static VerifiedAutosaveLedger.Receipt? ReadAcknowledgedRollback(string path) =>
        VerifiedAutosaveLedger.ReadReceipt(path) is { } receipt
        && ProtectedAutosaveHash(path) is { } expected && expected.AsSpan().SequenceEqual(receipt.Sha256) ? receipt : null;

    private static bool IsAcknowledgedRollback(string path) => ReadAcknowledgedRollback(path) is not null;

    private async Task<bool> HasPersistedRollbackAsync()
    {
        // Read at most the normal number of acknowledged generations. Never
        // infer payload integrity from timestamps, or decode DB3S on autosave.
        var recent = ProtectedAutosaves()
            .Select(path => (Path: path, Receipt: ReadAcknowledgedRollback(path)))
            .Where(candidate => candidate.Receipt is not null)
            .Take(ProtectedRollbackSlots);
        foreach (var (path, receipt) in recent)
            if (await VerifiedAutosaveLedger.HasVerifiedBytesAsync(path, receipt!))
                return true;
        return false;
    }

    private async Task<string?> ProtectAutosaveAsync(AutosaveCapture capture, VerifiedAutosaveLedger.Receipt receipt,
        string? reopenedPath = null)
    {
        // Only a real native capture or checked reopen can arrive here.
        if (InspectCheckpointFrame(capture.Bytes.Span, capture.Bytes.Length) != CheckpointFrame.Compatible)
            return null;
        if (reopenedPath is not null && ProtectedHashInProfile(reopenedPath) is { } digestAtPath
            && digestAtPath.AsSpan().SequenceEqual(receipt.Sha256)
            && await VerifiedAutosaveLedger.HasVerifiedBytesAsync(reopenedPath, receipt))
        {
            // The caller is about to present this exact archive. Copying it to
            // a new timestamp and deduplicating could delete the selected path.
            if (!File.Exists(VerifiedAutosaveLedger.ReceiptPath(reopenedPath)))
                await PublishProtectedReceiptAsync(reopenedPath, receipt, prune: false);
            return reopenedPath;
        }
        var prior = ProtectedAutosaves().FirstOrDefault();
        if (prior is not null
            && ProtectedAutosaveHash(prior)!.AsSpan().SequenceEqual(receipt.Sha256)
            && await VerifiedAutosaveLedger.HasVerifiedBytesAsync(prior, receipt))
        {
            if (IsAcknowledgedRollback(prior)) return prior;
            // An interrupted receipt write may have left these same bytes.
            // After fresh native evidence, finish publication in place; never
            // replace an occupied or unreadable receipt to claim ownership.
            if (!File.Exists(VerifiedAutosaveLedger.ReceiptPath(prior)))
            {
                await PublishProtectedReceiptAsync(prior, receipt);
                return prior;
            }
        }

        var stamp = DateTime.UtcNow;
        var digest = Convert.ToHexString(receipt.Sha256);
        var directory = ProtectedAutosaveDirectory();
        string path;
        while (true)
        {
            path = Path.Combine(directory, FormattableString.Invariant($"verified-{stamp:yyyyMMdd-HHmmss-fffffff}-{digest}.db3s"));
            try
            {
                await WriteProfileFileAsync(path, capture.Bytes, overwrite: false);
                break;
            }
            catch (IOException) when (File.Exists(path))
            {
                stamp = stamp.AddTicks(1);
            }
        }
        await PublishProtectedReceiptAsync(path, receipt);
        return path;
    }

    private async Task PublishProtectedReceiptAsync(string path, VerifiedAutosaveLedger.Receipt receipt, bool prune = true)
    {
        // A failure before the receipt leaves a complete but unmanaged file.
        // It cannot evict the older, committed rollback.
        try { await VerifiedAutosaveLedger.PublishAsync(path, receipt); }
        catch (IOException) when (IsAcknowledgedRollback(path)) { } // Another window completed this exact publication.
        // One acknowledged predecessor remains protected even after a new
        // archive is committed. Unknown files do not count towards these slots.
        if (prune)
            await VerifiedAutosaveLedger.PruneAsync(ProtectedAutosaves().Where(CanUseRecoveryArtifact), keep: ProtectedRollbackSlots,
                (path, recorded) => ProtectedAutosaveHash(path) is { } expected && expected.AsSpan().SequenceEqual(recorded.Sha256),
                distinctDigests: true);
    }

    private async Task<string> WriteRollingAutosaveAsync(ReadOnlyMemory<byte> save)
    {
        var frame = InspectCheckpointFrame(save.Span, save.Length);
        if (frame == CheckpointFrame.Incomplete)
            throw new InvalidDataException("Cannot autosave an incomplete DB3S simulation.");
        if (frame == CheckpointFrame.UnsupportedVersion)
            throw new InvalidDataException("Cannot autosave an unsupported DB3S version.");
        var directory = AutosaveDirectory();
        var stamp = DateTime.UtcNow;
        while (true)
        {
            var path = Path.Combine(directory, stamp.ToString(CheckpointFileFormat, CultureInfo.InvariantCulture));
            try
            {
                await WriteProfileFileAsync(path, save, overwrite: false);
                return path;
            }
            catch (IOException) when (File.Exists(path))
            {
                // Two windows can request a checkpoint on the same clock tick.
                stamp = stamp.AddTicks(1);
            }
        }

    }

    public async Task<string?> ArchiveLatestAutosaveAsync(DateTime localBoundary, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var directory = Path.Combine(AutosaveDirectory(), "Backups");
        var stamp = localBoundary.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        // Do not overwrite an older archive (or one being published by another helper).
        // If the expected file is incomplete or incompatible, publish beside it and reuse that file on retry.
        string path;
        for (var attempt = 0; ; attempt++)
        {
            var suffix = attempt == 0 ? "" : $"-recovered-{attempt}";
            path = Path.Combine(directory, $"autosave-{stamp}{suffix}.db3s");
            if (!File.Exists(path)) break;
            if (HasCompatibleCheckpointFrame(path)) return path;
        }
        if (FindLatestAutosave() is not { } sourcePath) return null;

        await using var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
            bufferSize: 81920, useAsync: true);
        Directory.CreateDirectory(directory);
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var copy = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 81920, useAsync: true))
                await source.CopyToAsync(copy, cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            if (!HasCompatibleCheckpointFrame(temporary))
                throw new InvalidDataException("The autosave changed while it was being archived.");
            try { File.Move(temporary, path); }
            catch (IOException) when (HasCompatibleCheckpointFrame(path)) { /* Another window already archived this boundary. */ }
            return path;
        }
        finally { File.Delete(temporary); }
    }

    public bool SupportsLastExitSimulation => true;

    public string? FindLastExitSimulation()
    {
        var path = LastExitSimulationPath();
        return ContainsWorldBytes(path) ? path : null;
    }

    public Task SaveLastExitSimulationAsync(ReadOnlyMemory<byte> save) =>
        WriteRecoveryWorldAsync(LastExitSimulationPath(), save);

    public string? FindRestartContinuation()
    {
        var path = RestartContinuationPath();
        return ContainsWorldBytes(path) ? path : null;
    }

    public Task SaveRestartContinuationAsync(ReadOnlyMemory<byte> save) =>
        WriteRecoveryWorldAsync(RestartContinuationPath(), save);

    private static Task WriteRecoveryWorldAsync(string path, ReadOnlyMemory<byte> save)
    {
        RequireWorldBytes(save);
        return WriteProfileFileAsync(path, save);
    }

    public void ClearRestartContinuation()
    {
        try { File.Delete(RestartContinuationPath()); }
        catch (DirectoryNotFoundException) { }
    }

    public bool SupportsLastExitSettings => true;

    public bool HasLastExitSettings => File.Exists(LastExitSettingsPath());

    public DesktopSettings? LoadLastExitSettings()
    {
        try { return DesktopSettings.FromJson(File.ReadAllText(LastExitSettingsPath())); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    public Task SaveLastExitSettingsAsync(DesktopSettings settings) =>
        WriteProfileFileAsync(LastExitSettingsPath(), System.Text.Encoding.UTF8.GetBytes(settings.ToJson()));

    internal static async Task WriteProfileFileAsync(string path, ReadOnlyMemory<byte> bytes, bool overwrite = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes);
            File.Move(temporary, path, overwrite);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public string? FindLastStart()
    {
        var path = LastStartPath();
        return File.Exists(path) ? path : null;
    }

    public async Task SaveLastStartAsync(ReadOnlyMemory<byte> settings)
    {
        var path = LastStartPath();
        using var gate = await AcquireLastStartWriterAsync(path);
        await WriteProfileFileAsync(path, settings);
    }

    // The persistent lock has no payload. Do not unlink it: another desktop process may
    // already be waiting on the same inode. Recipe copies are still published by rename.
    private static async Task<FileStream> AcquireLastStartWriterAsync(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        for (var attempt = 0; ; attempt++)
        {
            try { return new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (attempt < 40) { await Task.Delay(25); }
        }
    }

    public async Task<bool> RepairLastStartRecoverySourceAsync(string startupId, string admittedPath, string? verifiedPath)
    {
        var path = LastStartPath();
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (string.Equals(admittedPath, verifiedPath, comparison)) return true;
        try
        {
            using var gate = await AcquireLastStartWriterAsync(path);
            JsonObject recipe;
            using (var file = File.OpenRead(path))
            {
                // An unrecognized or excessively large *diagnostic recipe* must not be
                // rewritten. This limit never applies to world/backup file reads.
                if (file.Length > 8 * 1024 * 1024
                    || await JsonNode.ParseAsync(file) is not JsonObject value) return false;
                recipe = value;
            }
            if (recipe["StartupId"]?.GetValue<string>() != startupId
                || !string.Equals(recipe["LoadSavePath"]?.GetValue<string>(), admittedPath, comparison))
                return true; // A different startup owns the recipe, even if it used the same save name.
            recipe["LoadSavePath"] = verifiedPath;
            await WriteProfileFileAsync(path, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(recipe));
            return true;
        }
        catch (FileNotFoundException) { return true; } // nothing there still points at a stale source
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
            or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            System.Diagnostics.Trace.TraceWarning($"Last-start source was not updated: {error.Message}");
            return false;
        }
    }

    public async Task MarkFirstRunCompleteAsync()
    {
        var directory = AutosaveDirectory();
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(FirstRunMarkerPath(), "completed");
    }

    internal bool LoadAlwaysShowButtonLabels()
    {
        try { return bool.TryParse(File.ReadAllText(ButtonLabelsPreferencePath()), out var enabled) && enabled; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    internal Task SaveAlwaysShowButtonLabelsAsync(bool enabled) =>
        WriteProfileFileAsync(ButtonLabelsPreferencePath(), enabled ? "true"u8.ToArray() : "false"u8.ToArray());

    internal string WorkshopDraftDirectory() => Path.Combine(ProfileDirectory(), "WorkshopDrafts");

    private string ButtonLabelsPreferencePath() => Path.Combine(ProfileDirectory(), "ui-button-labels.txt");

    public bool? LoadGraphClosePreference() => LoadGlobalBooleanPreference(GraphClosePreferenceKey, 50);

    public bool? LoadOldColorsPreference() => LoadGlobalBooleanPreference(OldColorsPreferenceKey, 7);

    private bool? LoadGlobalBooleanPreference(string key, int legacyRecord)
    {
        var main = ReadGlobalProfile()["main"] as JsonObject;
        if (main?[key] is JsonValue preference && preference.TryGetValue<bool>(out var value))
            return value;
        var directory = main?["mainDirectory"] is JsonValue path && path.TryGetValue<string>(out var configured)
            && !string.IsNullOrWhiteSpace(configured) ? configured : AppContext.BaseDirectory;
        return SetupStorageService.ReadNativeGlobalBoolean(directory, legacyRecord);
    }

    public Task SaveGraphClosePreferenceAsync(bool? keepUpdating) =>
        SaveGlobalBooleanPreferenceAsync(GraphClosePreferenceKey, keepUpdating);

    private async Task SaveGlobalBooleanPreferenceAsync(string key, bool? value)
    {
        var profile = ReadGlobalProfile();
        var main = profile["main"] as JsonObject;
        if (main is null)
        {
            if (profile["main"] is not null) throw new InvalidDataException("Global settings main section must be an object.");
            profile["main"] = main = new JsonObject();
        }
        if (value is { } enabled) main[key] = enabled;
        else main.Remove(key);

        var path = GlobalSettingsPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, profile.ToJsonString());
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    private JsonObject ReadGlobalProfile()
    {
        try
        {
            return JsonNode.Parse(File.ReadAllText(GlobalSettingsPath())) as JsonObject
                ?? throw new InvalidDataException("Global settings profile must be an object.");
        }
        catch (FileNotFoundException) { return new JsonObject(); }
        catch (DirectoryNotFoundException) { return new JsonObject(); }
    }

    public GlobalSettings? LoadGlobalSettings()
    {
        try
        {
            var settings = GlobalSettings.FromJson(File.ReadAllText(GlobalSettingsPath()));
            if (settings.Main.StartChloroplasts is null
                && SetupStorageService.ReadNativeStartingChloroplasts(settings.Main.MainDirectory) is { } amount)
                settings = settings with { Main = settings.Main with { StartChloroplasts = amount } };
            var main = settings.Main;
            if (main.NewSeedOnLoad is null && ReadLegacyNewSeedOnLoad(main.MainDirectory) is { } newSeedOnLoad)
                settings = settings with { Main = main with { NewSeedOnLoad = newSeedOnLoad } };
            return settings;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private static bool? ReadLegacyNewSeedOnLoad(string mainDirectory)
    {
        if (string.IsNullOrWhiteSpace(mainDirectory) || !Path.IsPathFullyQualified(mainDirectory)
            || mainDirectory.StartsWith("//", StringComparison.Ordinal)
            || mainDirectory.StartsWith(@"\\", StringComparison.Ordinal)) return null;
        try
        {
            // frmGset writes a separate Boolean for Load Simulation after Start New.
            return File.ReadLines(Path.Combine(mainDirectory, "Global.gset")).ElementAtOrDefault(4)?.Trim().ToUpperInvariant() switch
            {
                "#TRUE#" => true,
                "#FALSE#" => false,
                _ => null,
            };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    public async Task SaveGlobalSettingsAsync(GlobalSettings settings)
    {
        var json = settings.ToJson();
        Directory.CreateDirectory(ProfileDirectory());
        var path = GlobalSettingsPath();
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, json);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static async Task<IStorageFolder?> NativeSettingsFolderAsync(IStorageProvider storage, string? mainDirectory)
    {
        var root = string.IsNullOrWhiteSpace(mainDirectory) ? AppContext.BaseDirectory : mainDirectory;
        foreach (var name in new[] { "settings", "Settings" })
        {
            var path = Path.Combine(root, name);
            if (Directory.Exists(path))
                return await storage.TryGetFolderFromPathAsync(new Uri(Path.GetFullPath(path)));
        }
        return null;
    }

    private static FilePickerOpenOptions SimulationOpenOptions(string title, params FilePickerFileType[] filters) => new()
    {
        Title = title,
        AllowMultiple = false,
        FileTypeFilter = filters,
    };

    private static FilePickerFileType RobotFileType() =>
        new("Darwinbots robot") { Patterns = ["*.txt"] };

    private static FilePickerFileType SimulationFileType() =>
        new("Darwinbots Modern save") { Patterns = ["*.db3s"] };

    private static FilePickerFileType LegacySimulationFileType() =>
        new("Darwinbots legacy simulation") { Patterns = ["*.sim"] };

    private static FilePickerFileType OrganismFileType() =>
        new("Darwinbots organism") { Patterns = ["*.json", "*.dbo"] };

    private static FilePickerFileType OrganismSaveFileType() =>
        new("Darwinbots DB2 organism") { Patterns = ["*.dbo"] };

    private static FilePickerFileType SnapshotFileType() =>
        new("Darwinbots DB2 genome records") { Patterns = ["*.snp"] };

    private static FilePickerFileType SettingsFileType() =>
        new("Darwinbots settings") { Patterns = ["*.set", "*.json"] };

    private static FilePickerFileType RgbMonitorPresetFileType() =>
        new("Darwinbots RGB monitor preset") { Patterns = ["*.mtrp"] };

    private static string? LocalPath(IStorageItem item) => item.Path.IsFile ? item.Path.LocalPath : null;

    internal string GraphDirectory(string mainDirectory) =>
        string.IsNullOrWhiteSpace(mainDirectory) ? ProfileDirectory() : mainDirectory;

    private string ProfileDirectory() => _profileDirectory ?? DefaultProfileDirectory();

    internal static string DefaultProfileDirectory() =>
        Environment.GetEnvironmentVariable(ProfileDirectoryVariable) is { Length: > 0 } configured
            ? Path.GetFullPath(configured)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Darwinbots Modern");

    internal string MissionJournalPath => Path.Combine(ProfileDirectory(), "missions.json");
    internal string SurvivalJournalPath => Path.Combine(ProfileDirectory(), "survival-records.json");

    internal string AutosaveDirectory() =>
        _profileDirectory is null && Environment.GetEnvironmentVariable(AutosaveDirectoryVariable) is { Length: > 0 } configured
            ? Path.GetFullPath(configured)
            : Path.Combine(ProfileDirectory(), "Autosaves");

    public string DeadSnapshotPath => Path.Combine(ProfileDirectory(), "records", "DeadRobots.snp");

    private string LastStartPath() => Path.Combine(AutosaveDirectory(), "last-start.json");

    private string LastExitSimulationPath() => Path.Combine(AutosaveDirectory(), "Resume", "last-exit.db3s");

    private string RestartContinuationPath() => Path.Combine(AutosaveDirectory(), "Resume", "restart-mode.db3s");

    private string LastExitSettingsPath() => Path.Combine(ProfileDirectory(), "last-exit-settings.json");

    private string FirstRunMarkerPath() => Path.Combine(AutosaveDirectory(), "first-run.complete");

    private string GlobalSettingsPath() => Path.Combine(ProfileDirectory(), "global-settings.json");
}
