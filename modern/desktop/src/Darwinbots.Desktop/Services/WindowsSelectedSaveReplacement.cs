namespace Darwinbots.Desktop.Services;

internal static class WindowsSelectedSaveReplacement
{
    internal static void Replace(string staged, string destination, SimulationSaveFormat format,
        Action<string, string, string>? replace = null, Action<string, string>? publishRecoveredCopy = null)
    {
        replace ??= File.Replace;
        publishRecoveredCopy ??= static (source, target) => File.Move(source, target, overwrite: false);
        var backup = Sibling(destination, "prior", Path.GetExtension(destination));
        try { replace(staged, destination, backup); }
        catch (Exception error) when (IsFileError(error))
        {
            // ReplaceFileW can report failure after relocating the original (1176/1177).
            // Never clean up the only complete old or new world after a failed replacement.
            var retained = DescribeRetainedFiles(staged, destination, backup, format);
            if (!File.Exists(backup) || File.Exists(destination) || Directory.Exists(destination))
                throw new IOException($"Could not replace the simulation. {retained}", error);

            var recovered = Sibling(destination, "restore", ".tmp");
            try
            {
                if ((File.GetAttributes(backup) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("The recovery backup is a link.");
                File.Copy(backup, recovered, overwrite: false);
                // Do not overwrite even a destination that appeared after copying started.
                publishRecoveredCopy(recovered, destination);
            }
            catch (Exception rollback) when (IsFileError(rollback))
            {
                throw new IOException(
                    $"Could not replace or restore the simulation. The previous save remains at '{backup}'. "
                    + $"Recovery copy, if created: '{recovered}'. Staged new save, if present: '{staged}'.",
                    new AggregateException(error, rollback));
            }

            throw new IOException($"Could not replace the simulation. Restored the previous save; {retained}", error);
        }

        if (!File.Exists(destination))
            throw new IOException($"The replacement path is missing. {DescribeRetainedFiles(staged, destination, backup, format)}");
        try { File.Delete(backup); }
        catch (Exception error) when (IsFileError(error))
        {
            // A successfully published world is not a failed save just because cleanup was denied.
        }
    }

    private static string DescribeRetainedFiles(string staged, string destination, string backup, SimulationSaveFormat format)
    {
        if (!File.Exists(destination) && !Directory.Exists(destination) && !File.Exists(backup) && File.Exists(staged))
        {
            // F2 normally hides .tmp files. Preserve the only known copy and avoid racing the original name.
            var extension = format == SimulationSaveFormat.Legacy ? ".sim" : ".db3s";
            return $"Copy the staged save to a new filename ending in {extension}, then open the copy with F2. "
                + $"Do not overwrite the original filename. Staged save: '{staged}'.";
        }
        return $"Previous-save backup, if created: '{backup}'. Staged new save, if present: '{staged}'.";
    }

    private static bool IsFileError(Exception error) => error is IOException or UnauthorizedAccessException;

    private static string Sibling(string destination, string kind, string extension) =>
        Path.Combine(Path.GetDirectoryName(destination)!, $"db2-{kind}-{Guid.NewGuid():N}{extension}");
}
