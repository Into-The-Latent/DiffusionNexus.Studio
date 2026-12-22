using System.Text;
using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Downloads.Recipes;

/// <summary>
/// Reads PNG tEXt, iTXt and zTXt chunks without any image processing library.
/// PNG spec: each chunk = 4-byte length (big-endian) + 4-byte type + data + 4-byte CRC.
/// </summary>
internal static class PngChunkReader
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    // Safety limits, far above any real workflow (review rounds 1 and 2 of #78): a picture under 1 MB may hold a compressed text of
    // gigabytes, or two million chunks. A text over its limit is left out whole, never cut.
    internal const int MaxTextBytes = 8 * 1024 * 1024;
    internal const int MaxTextBytesOfAFile = 32 * 1024 * 1024;
    internal const int MaxTextChunks = 1024;

    /// <summary>The most a compressed text may take in the file: a stream can be made so that its size alone costs seconds.</summary>
    internal const int MaxCompressedBytes = 2 * 1024 * 1024;

    /// <summary>Chunks of any type.</summary>
    internal const int MaxChunks = 1_000_000;

    /// <summary>
    /// Extracts all tEXt, iTXt and zTXt text chunks from a PNG file. A chunk whose length cannot be true ends the
    /// reading; what was read before counts.
    /// </summary>
    public static Dictionary<string, string> ReadTextChunks(string filePath) => ReadTextChunks(filePath, out _);

    /// <param name="leftOut">A text the recipe's readers use (<c>prompt</c>, <c>parameters</c>) is there and was over a limit, or was no text.</param>
    internal static Dictionary<string, string> ReadTextChunks(string filePath, out bool leftOut, int maxChunks = MaxChunks)
    {
        ArgumentNullException.ThrowIfNull(filePath);

        leftOut = false;
        var result = new Dictionary<string, string>(StringComparer.Ordinal);

        using var stream = AtomicFile.OpenRead(filePath);
        using var reader = new BinaryReader(stream);

        // Validate PNG signature (8 bytes)
        var sig = reader.ReadBytes(PngSignature.Length);
        if (sig.Length < PngSignature.Length || !sig.AsSpan().SequenceEqual(PngSignature))
        {
            return result;
        }

        // Asked once: of a file that is shared for writing it is a call to Windows each time, and several for each chunk took seconds.
        // One that grows meanwhile is read up to here.
        var end = stream.Length;
        var texts = 0;

        // What may still be read or inflated. Also what is inflated in vain counts: it takes the same time.
        var left = MaxTextBytesOfAFile;

        for (var chunks = 0; chunks < maxChunks && stream.Position < end - 8; chunks++)
        {
            var lengthBytes = reader.ReadBytes(4);
            if (lengthBytes.Length < 4) break;

            if (BitConverter.IsLittleEndian) Array.Reverse(lengthBytes);
            int length = BitConverter.ToInt32(lengthBytes, 0);

            var typeBytes = reader.ReadBytes(4);
            if (typeBytes.Length < 4) break;

            var type = Encoding.ASCII.GetString(typeBytes);

            // Stop at IEND chunk
            if (type == "IEND") break;

            // A broken length (#78): a negative one would step back and read the same chunk for ever, one past the
            // file's end has no chunk behind it (and would ask for up to 2 GB of memory).
            var next = stream.Position + length;
            if (length < 0 || next > end) break;

            if (length > 0 && type is "tEXt" or "iTXt" or "zTXt")
            {
                // The first text that does not fit ends the reading of texts. Those behind it are only asked for their key.
                if (texts <= MaxTextChunks) texts++;
                var isRead = texts <= MaxTextChunks && length <= (type == "zTXt" ? MaxCompressedBytes : MaxTextBytes);
                if (isRead && length > left) (isRead, texts) = (false, MaxTextChunks + 1);

                if (isRead)
                {
                    left -= length;
                    var data = reader.ReadBytes(length);
                    if (data.Length == length) leftOut |= !ParseTextChunk(type, data, result, ref left);
                }
                else
                {
                    leftOut |= IsUsed(reader.ReadBytes(Math.Min(length, LongestUsedKey + 1)));
                }
            }

            // Skip data we don't need, and the CRC (4 bytes)
            if (next + 4 > end) break;
            stream.Seek(next + 4, SeekOrigin.Begin);
        }

        return result;
    }

    private const int LongestUsedKey = 10;

    /// <summary>Whether a chunk that begins like this holds a text the recipe's readers use.</summary>
    private static bool IsUsed(ReadOnlySpan<byte> start) => start.StartsWith("prompt\0"u8) || start.StartsWith("parameters\0"u8);

    /// <returns>False: a text the recipe's readers use was over a limit, or was no text.</returns>
    private static bool ParseTextChunk(string type, byte[] data, Dictionary<string, string> result, ref int left)
    {
        if (type == "tEXt")
        {
            int nullIdx = Array.IndexOf(data, (byte)0);
            if (nullIdx < 0) return true;

            var key = Encoding.Latin1.GetString(data, 0, nullIdx);
            var val = Encoding.Latin1.GetString(data, nullIdx + 1, data.Length - nullIdx - 1);
            result[key] = val;
        }
        else if (type == "iTXt")
        {
            int nullIdx = Array.IndexOf(data, (byte)0);
            if (nullIdx < 0) return true;

            var key = Encoding.UTF8.GetString(data, 0, nullIdx);
            int pos = nullIdx + 1;

            // Compression flag + compression method (2 bytes; the only method is 0 = zlib)
            if (pos + 2 > data.Length) return true;
            var isCompressed = data[pos] == 1;
            pos += 2;

            // Skip language tag (null-terminated)
            int langEnd = Array.IndexOf(data, (byte)0, pos);
            if (langEnd < 0) return true;
            pos = langEnd + 1;

            // Skip translated keyword (null-terminated)
            int transEnd = Array.IndexOf(data, (byte)0, pos);
            if (transEnd < 0) return true;
            pos = transEnd + 1;

            // Only the text is compressed, never the language tag and the translated keyword (#78). Some writer sets the flag before a
            // plain text, so that is asked first: "(realistic" and "80s" begin like a zlib stream, and the inflating does not tell, because
            // a stream that is cut off is inflated without an error. What is neither (gzip, raw deflate) is left out, never shown as a
            // text, and takes the place of nothing that was read before.
            var bytes = data.AsSpan(pos);
            if (!isCompressed) result[key] = Encoding.UTF8.GetString(bytes);
            else if (AsText(bytes) is { } plain) result[key] = plain;
            else if (BeginsLikeZlib(bytes) && data.Length <= MaxCompressedBytes && Inflate(data, pos, ref left, out _) is { } text) result[key] = Encoding.UTF8.GetString(text);
            else return !IsUsed(data);
        }
        else if (type == "zTXt")
        {
            int nullIdx = Array.IndexOf(data, (byte)0);
            if (nullIdx < 0) return true;

            var key = Encoding.Latin1.GetString(data, 0, nullIdx);

            // data[nullIdx+1] = compression method (0 = zlib). Compressed stream follows.
            int pos = nullIdx + 2;
            if (pos >= data.Length) return true;

            if (Inflate(data, pos, ref left, out var isTooLong) is { } text) result[key] = Encoding.Latin1.GetString(text);
            else if (isTooLong) return !IsUsed(data);
        }

        return true;
    }

    /// <summary>The two bytes in front of a zlib stream: method 8, a window of at most 32 KB, and a check sum.</summary>
    private static bool BeginsLikeZlib(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 2 && (bytes[0] & 0x0F) == 8 && bytes[0] >> 4 <= 7 && ((bytes[0] << 8) | bytes[1]) % 31 == 0;

    /// <summary>
    /// The text these bytes are, without the zeros at its end: UTF-8, or else Latin-1, with no control character but tab and line ends.
    /// Null: they are none.
    /// </summary>
    private static string? AsText(ReadOnlySpan<byte> bytes)
    {
        bytes = bytes.TrimEnd((byte)0);
        if (bytes.ContainsAny(ControlCharacters)) return null;

        var text = (System.Text.Unicode.Utf8.IsValid(bytes) ? Encoding.UTF8 : Encoding.Latin1).GetString(bytes);

        // The other control characters, which take a byte of their own in Latin-1 only: every other compressed stream has some.
        return text.AsSpan().ContainsAnyInRange('\u0080', '\u009F') ? null : text;
    }

    private static readonly System.Buffers.SearchValues<byte> ControlCharacters =
        System.Buffers.SearchValues.Create([.. Enumerable.Range(0, 0x20).Where(c => c is not ('\t' or '\n' or '\r')).Select(c => (byte)c), 0x7F]);

    /// <summary>
    /// The zlib stream from <paramref name="start"/> on, inflated; null when it is corrupt or longer than a text may be: that chunk is
    /// skipped, the rest is read.
    /// </summary>
    private static byte[]? Inflate(byte[] data, int start, ref int left, out bool isTooLong)
    {
        isTooLong = false;
        var most = Math.Min(MaxTextBytes, left);
        try
        {
            using var compressed = new MemoryStream(data, start, data.Length - start);
            using var zlib = new System.IO.Compression.ZLibStream(compressed, System.IO.Compression.CompressionMode.Decompress);
            using var outMs = new MemoryStream();
            var block = new byte[64 * 1024];
            while (zlib.Read(block) is > 0 and var read)
            {
                left -= Math.Min(left, read);
                if (outMs.Length + read > most)
                {
                    isTooLong = true;
                    return null;
                }

                outMs.Write(block, 0, read);
            }

            return outMs.ToArray();
        }
        catch
        {
            return null;
        }
    }
}
