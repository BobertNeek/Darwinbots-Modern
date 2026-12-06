using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace Darwinbots.Desktop.Core;

public sealed record GeneCardPayload(
    string SpeciesName,
    string Archetype,
    string FounderName,
    bool IsVegetable,
    uint ColorArgb,
    int Energy,
    int Body,
    int Shell,
    int Slime,
    int DnaLength,
    int GeneCount,
    uint Generation,
    ulong Mutations,
    string Dna,
    string? Notes = null)
{
    public const int SchemaVersion = 1;
}

/// <summary>
/// Embeds and extracts Darwinbots Gene Card DNA + lineage metadata inside standard PNG tEXt chunks.
/// Spore-style shareable PNGs remain 100% valid PNG images in any viewer, browser, or chat app.
/// </summary>
public static class PngGeneCardCodec
{
    public const string ChunkKeyword = "DarwinbotsGeneCard";
    private static readonly byte[] PngSignature = [137, 80, 78, 71, 13, 10, 26, 10];
    private static readonly uint[] CrcTable = BuildCrcTable();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    public static byte[] EmbedMetadata(byte[] pngBytes, GeneCardPayload payload)
    {
        ArgumentNullException.ThrowIfNull(pngBytes);
        ArgumentNullException.ThrowIfNull(payload);
        ValidatePngSignature(pngBytes);

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        var encodedText = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
        var keywordBytes = Encoding.Latin1.GetBytes(ChunkKeyword);
        var valueBytes = Encoding.Latin1.GetBytes(encodedText);

        var chunkData = new byte[keywordBytes.Length + 1 + valueBytes.Length];
        keywordBytes.CopyTo(chunkData, 0);
        chunkData[keywordBytes.Length] = 0; // null separator per PNG tEXt spec
        valueBytes.CopyTo(chunkData, keywordBytes.Length + 1);

        var textChunk = BuildChunk("tEXt"u8, chunkData);

        using var output = new MemoryStream(pngBytes.Length + textChunk.Length);
        output.Write(PngSignature, 0, PngSignature.Length);

        var offset = PngSignature.Length;
        var inserted = false;
        while (offset + 12 <= pngBytes.Length)
        {
            var dataLen = BinaryPrimitives.ReadUInt32BigEndian(pngBytes.AsSpan(offset, 4));
            var totalLen = checked((int)(12L + dataLen));
            if (offset + totalLen > pngBytes.Length)
                throw new InvalidDataException("PNG chunk length extends past end of file.");

            var typeSpan = pngBytes.AsSpan(offset + 4, 4);
            var isExistingCard = typeSpan.SequenceEqual("tEXt"u8)
                && dataLen > keywordBytes.Length
                && pngBytes.AsSpan(offset + 8, keywordBytes.Length).SequenceEqual(keywordBytes)
                && pngBytes[offset + 8 + keywordBytes.Length] == 0;

            if (typeSpan.SequenceEqual("IEND"u8) && !inserted)
            {
                output.Write(textChunk, 0, textChunk.Length);
                inserted = true;
            }

            if (!isExistingCard)
            {
                output.Write(pngBytes, offset, totalLen);
            }
            offset += totalLen;
        }

        if (!inserted)
            throw new InvalidDataException("PNG stream ended without an IEND chunk.");

        return output.ToArray();
    }

    public static GeneCardPayload? TryExtractMetadata(byte[] pngBytes)
    {
        if (pngBytes is null || pngBytes.Length < PngSignature.Length + 12) return null;
        if (!pngBytes.AsSpan(0, PngSignature.Length).SequenceEqual(PngSignature)) return null;

        var keywordBytes = Encoding.Latin1.GetBytes(ChunkKeyword);
        var offset = PngSignature.Length;
        while (offset + 12 <= pngBytes.Length)
        {
            var dataLen = BinaryPrimitives.ReadUInt32BigEndian(pngBytes.AsSpan(offset, 4));
            var totalLen = (long)12 + dataLen;
            if (offset + totalLen > pngBytes.Length) return null;

            var typeSpan = pngBytes.AsSpan(offset + 4, 4);
            if (typeSpan.SequenceEqual("tEXt"u8)
                && dataLen > keywordBytes.Length + 1
                && pngBytes.AsSpan(offset + 8, keywordBytes.Length).SequenceEqual(keywordBytes)
                && pngBytes[offset + 8 + keywordBytes.Length] == 0)
            {
                var valueOffset = offset + 8 + keywordBytes.Length + 1;
                var valueLen = (int)dataLen - keywordBytes.Length - 1;
                var b64 = Encoding.Latin1.GetString(pngBytes, valueOffset, valueLen);
                var jsonBytes = Convert.FromBase64String(b64);
                return JsonSerializer.Deserialize<GeneCardPayload>(jsonBytes, JsonOptions);
            }
            offset += (int)totalLen;
        }
        return null;
    }

    private static void ValidatePngSignature(byte[] bytes)
    {
        if (bytes.Length < PngSignature.Length + 12 || !bytes.AsSpan(0, PngSignature.Length).SequenceEqual(PngSignature))
            throw new InvalidDataException("Input bytes are not a valid PNG file.");
    }

    private static byte[] BuildChunk(ReadOnlySpan<byte> chunkType, byte[] data)
    {
        var chunk = new byte[12 + data.Length];
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(0, 4), (uint)data.Length);
        chunkType.CopyTo(chunk.AsSpan(4, 4));
        data.CopyTo(chunk, 8);
        var crc = ComputeCrc32(chunk.AsSpan(4, 4 + data.Length));
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8 + data.Length, 4), crc);
        return chunk;
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> span)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in span)
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }
}
