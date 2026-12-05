using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Darwinbots.Desktop.Services;

// Receipts are a separate namespace from saves. Unknown, unreadable, replaced
// or unreceipted files are not recovery-slot count or deletion candidates.
internal static class VerifiedAutosaveLedger
{
    private const string ReceiptDirectory = ".verified-receipts";
    private const int HashLength = 32;
    private const int HashOffset = 12;
    private const int ReceiptLength = HashOffset + 2 * HashLength;
    private const long MaxPruneBytes = 128 * 1024 * 1024;
    private const int MaxReceiptsPerPrune = 64;

    internal sealed record Receipt(long Length, byte[] Sha256);

    internal static string ReceiptPath(string path) =>
        Path.Combine(Path.GetDirectoryName(path)!, ReceiptDirectory, Path.GetFileName(path) + ".bin");

    private static byte[] NameHash(string path) => SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFileName(path)));

    internal static Task PublishAsync(string path, Receipt receipt)
    {
        var bytes = new byte[ReceiptLength];
        "DBA1"u8.CopyTo(bytes);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(4), receipt.Length);
        receipt.Sha256.CopyTo(bytes, HashOffset);
        NameHash(path).CopyTo(bytes, HashOffset + HashLength);
        return AvaloniaDesktopStorageService.WriteProfileFileAsync(ReceiptPath(path), bytes, overwrite: false);
    }

    internal static Receipt? ReadReceipt(string path)
    {
        try
        {
            var receiptPath = ReceiptPath(path);
            if (new FileInfo(receiptPath).LinkTarget is not null) return null;
            using var stream = new FileStream(receiptPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            Span<byte> bytes = stackalloc byte[ReceiptLength];
            if (stream.Length != ReceiptLength || stream.ReadAtLeast(bytes, bytes.Length, false) != ReceiptLength
                || !bytes.StartsWith("DBA1"u8)
                || !bytes[(HashOffset + HashLength)..].SequenceEqual(NameHash(path)))
                return null;
            var length = BinaryPrimitives.ReadInt64LittleEndian(bytes[4..]);
            return length <= 10 ? null : new(length, bytes.Slice(HashOffset, HashLength).ToArray());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static async Task PruneAsync(IEnumerable<string> newestFirst, int keep,
        Func<string, Receipt, bool>? eligible = null, bool distinctDigests = false)
    {
        var candidates = newestFirst.Select(path => (Path: path, Receipt: ReadReceipt(path)))
            .Where(candidate => candidate.Receipt is { } receipt && (eligible is null || eligible(candidate.Path, receipt)))
            .Take(MaxReceiptsPerPrune)
            .ToArray();
        if (candidates.Length <= keep && (!distinctDigests || candidates.Length < 2)) return;

        // Protected recovery slots are different usable worlds, not different
        // timestamped names. Count a digest only after checking its actual bytes.
        HashSet<string>? retainedDigests = distinctDigests ? new(StringComparer.Ordinal) : null;
        var budget = MaxPruneBytes;
        foreach (var (path, receipt) in candidates)
        {
            if (receipt!.Length > budget) break;
            try
            {
                var info = new FileInfo(path);
                if (info.LinkTarget is not null || !info.Exists || info.Length != receipt.Length) continue;
                var modified = info.LastWriteTimeUtc;
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                    bufferSize: 65536, useAsync: true);
                if (stream.Length != receipt.Length) continue;
                budget -= receipt.Length;
                if (!await MatchesAsync(stream, receipt)) continue;
                info.Refresh();
                if (info.LinkTarget is not null || !info.Exists || info.Length != receipt.Length
                    || modified != info.LastWriteTimeUtc)
                    continue;
                if (keep > 0 && (retainedDigests?.Add(Convert.ToHexString(receipt.Sha256)) ?? true))
                {
                    keep--;
                    continue;
                }

                // This exact verified owned file is old or redundant. Never
                // move it to a player-visible name or reinterpret an unknown file.
                File.Delete(path);
                File.Delete(ReceiptPath(path));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // An unavailable candidate is not evidence for evicting another.
            }
        }
    }

    internal static async Task<bool> HasVerifiedBytesAsync(string path, Receipt receipt)
    {
        try
        {
            if (new FileInfo(path).LinkTarget is not null) return false;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                bufferSize: 65536, useAsync: true);
            return stream.Length == receipt.Length && await MatchesAsync(stream, receipt);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static async Task<bool> MatchesAsync(Stream stream, Receipt receipt)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(65536);
        try
        {
            for (var remaining = receipt.Length; remaining > 0;)
            {
                var count = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(remaining, buffer.Length)));
                if (count == 0) return false;
                hash.AppendData(buffer, 0, count);
                remaining -= count;
            }
            return stream.ReadByte() == -1 && hash.GetHashAndReset().AsSpan().SequenceEqual(receipt.Sha256);
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }
}
