using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Good.Puzzles.Content;

/// <summary>
/// Reads the small subset of ZIP that .goodpuzzle packages use, in memory and with hard limits. Everything else a ZIP
/// can contain is refused: other methods, encryption, links, folders, ZIP64, comments, hidden or overlapping data.
/// </summary>
public static class PackageArchive
{
    public const int MaxArchiveBytes = 8 * 1024 * 1024;
    public const int MaxExpandedBytes = 7 * 1024 * 1024;
    public const string Manifest = "manifest.json";
    public const string Image = "image.jpg";
    public const string Thumbnail = "thumbnail.jpg";

    private const int EndSize = 22;
    private const int CentralSize = 46;
    private const int LocalSize = 30;

    public static IReadOnlyDictionary<string, byte[]> Read(ReadOnlyMemory<byte> archive, CancellationToken cancellationToken = default)
    {
        var zip = archive.Span;
        StrictJson.Check(zip.Length is >= EndSize and <= MaxArchiveBytes, "The package size is not supported.");
        var endStart = zip.Length - EndSize;
        var end = zip[endStart..];
        StrictJson.Check(U32(end, 0) == 0x06054b50 && U16(end, 20) == 0, "The package is not complete.");
        var count = U16(end, 10);
        var directorySize = U32(end, 12);
        var directoryStart = U32(end, 16);
        StrictJson.Check(U16(end, 4) == 0 && U16(end, 6) == 0 && U16(end, 8) == count && count == 3, "The number of entries is not supported.");
        StrictJson.Check((long)directoryStart + directorySize == endStart, "The package directory is not valid.");

        var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var position = (int)directoryStart;
        var expectedOffset = 0L;
        var total = 0L;
        for (var i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            StrictJson.Check(endStart - position >= CentralSize && U32(zip, position) == 0x02014b50, "The package directory is not valid.");
            var header = zip[position..];
            var flags = U16(header, 8);
            var method = U16(header, 10);
            var crc = U32(header, 16);
            var packed = U32(header, 20);
            var size = U32(header, 24);
            var nameLength = U16(header, 28);
            var attributes = U32(header, 38);
            var offset = U32(header, 42);
            StrictJson.Check(U16(header, 30) == 0 && U16(header, 32) == 0 && U16(header, 34) == 0, "The entry has unsupported data.");
            // Bits 1 and 2 describe the compression level and bit 11 UTF-8 names. Encryption and trailing sizes are not used.
            StrictJson.Check((flags & ~0x0806) == 0 && method is 0 or 8, "The entry is stored in an unsupported way.");
            StrictJson.Check((attributes >> 16 & 0xF000) is 0 or 0x8000 && (attributes & 0x10) == 0, "Only ordinary files are allowed.");
            StrictJson.Check(size is > 0 and <= MaxExpandedBytes && packed <= MaxArchiveBytes, "The entry size is not supported.");
            total += size;
            StrictJson.Check(total <= MaxExpandedBytes, "The package is too large.");
            StrictJson.Check(endStart - position - CentralSize >= nameLength, "The package directory is not valid.");
            var rawName = header.Slice(CentralSize, nameLength);
            var name = Encoding.Latin1.GetString(rawName);
            // Three different names out of three are exactly the expected files.
            var limit = name switch { Manifest => 16 * 1024, Image => 6 * 1024 * 1024, Thumbnail => 512 * 1024, _ => 0 };
            StrictJson.Check(limit > 0 && !entries.ContainsKey(name), "The entry name is not allowed.");
            StrictJson.Check(size <= limit, "The entry is too large.");

            // Entries lie directly after each other, so nothing can hide between them or be used twice.
            StrictJson.Check(offset == expectedOffset && directoryStart - offset >= LocalSize + nameLength + (long)packed, "The entry position is not valid.");
            var local = zip[(int)offset..];
            StrictJson.Check(
                U32(local, 0) == 0x04034b50 && U16(local, 6) == flags && U16(local, 8) == method && U32(local, 14) == crc && U32(local, 18) == packed
                && U32(local, 22) == size && U16(local, 26) == nameLength && U16(local, 28) == 0 && local.Slice(LocalSize, nameLength).SequenceEqual(rawName),
                "The two descriptions of an entry differ.");
            var data = Expand(archive.Slice((int)offset + LocalSize + nameLength, (int)packed), method, (int)size);
            StrictJson.Check(Crc32(data) == crc, "The entry is damaged.");
            entries.Add(name, data);
            expectedOffset = offset + LocalSize + nameLength + (long)packed;
            position += CentralSize + nameLength;
        }

        StrictJson.Check(position == endStart && expectedOffset == directoryStart, "The package has unexpected data.");
        return entries;
    }

    private static byte[] Expand(ReadOnlyMemory<byte> packed, int method, int size)
    {
        if (method == 0)
        {
            StrictJson.Check(packed.Length == size, "The entry length does not match.");
            return packed.ToArray();
        }

        // One byte more than declared shows whether the data continues; it is never expanded further.
        var data = new byte[size + 1];
        int read;
        try
        {
            using var stream = new DeflateStream(new MemoryStream(packed.ToArray(), writable: false), CompressionMode.Decompress);
            read = stream.ReadAtLeast(data, data.Length, throwOnEndOfStream: false);
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataFormatException("The entry is damaged.", ex);
        }

        StrictJson.Check(read == size, "The entry length does not match.");
        return data[..size];
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = uint.MaxValue;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc >> 1) ^ (0xEDB88320u & (uint)-(int)(crc & 1));
            }
        }

        return ~crc;
    }

    private static ushort U16(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);

    private static uint U32(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);
}
