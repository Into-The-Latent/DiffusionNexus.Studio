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

    // Safety limits, far above any real workflow (review round 1 of #78): a picture under 1 MB may hold a compressed text of
    // gigabytes, and two million chunks. A text over its limit is left out whole, never cut.
    internal const int MaxTextBytes = 8 * 1024 * 1024;
    internal const int MaxTextBytesOfAFile = 32 * 1024 * 1024;
    internal const int MaxTextChunks = 1024;

    /// <summary>
    /// Extracts all tEXt, iTXt and zTXt text chunks from a PNG file. A chunk whose length cannot be true ends the
    /// reading, and so do too many texts (<see cref="MaxTextChunks"/>, <see cref="MaxTextBytesOfAFile"/>); what was read before counts.
    /// </summary>
    public static Dictionary<string, string> ReadTextChunks(string filePath)
    {
        ArgumentNullException.ThrowIfNull(filePath);

        var result = new Dictionary<string, string>(StringComparer.Ordinal);

        using var stream = AtomicFile.OpenRead(filePath);
        using var reader = new BinaryReader(stream);

        // Validate PNG signature (8 bytes)
        var sig = reader.ReadBytes(PngSignature.Length);
        if (sig.Length < PngSignature.Length || !sig.AsSpan().SequenceEqual(PngSignature))
        {
            return result;
        }

        var chunks = 0;

        // What may still be read or inflated. Also what is inflated in vain counts: it takes the same time.
        var left = MaxTextBytesOfAFile;

        while (stream.Position < stream.Length - 8)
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
            if (length < 0 || stream.Position + length > stream.Length) break;

            var isText = length > 0 && type is "tEXt" or "iTXt" or "zTXt";
            if (isText && ++chunks > MaxTextChunks) break;

            if (isText && length <= MaxTextBytes)
            {
                if (length > left) break;

                left -= length;
                var data = reader.ReadBytes(length);
                if (data.Length == length)
                {
                    ParseTextChunk(type, data, result, ref left);
                }
            }
            else
            {
                // Skip data we don't need, and a text that is too long
                stream.Seek(length, SeekOrigin.Current);
            }

            // Skip CRC (4 bytes)
            if (stream.Position + 4 > stream.Length) break;
            stream.Seek(4, SeekOrigin.Current);
        }

        return result;
    }

    private static void ParseTextChunk(string type, byte[] data, Dictionary<string, string> result, ref int left)
    {
        if (type == "tEXt")
        {
            int nullIdx = Array.IndexOf(data, (byte)0);
            if (nullIdx < 0) return;

            var key = Encoding.Latin1.GetString(data, 0, nullIdx);
            var val = Encoding.Latin1.GetString(data, nullIdx + 1, data.Length - nullIdx - 1);
            result[key] = val;
        }
        else if (type == "iTXt")
        {
            int nullIdx = Array.IndexOf(data, (byte)0);
            if (nullIdx < 0) return;

            var key = Encoding.UTF8.GetString(data, 0, nullIdx);
            int pos = nullIdx + 1;

            // Compression flag + compression method (2 bytes; the only method is 0 = zlib)
            if (pos + 2 > data.Length) return;
            var isCompressed = data[pos] == 1;
            pos += 2;

            // Skip language tag (null-terminated)
            int langEnd = Array.IndexOf(data, (byte)0, pos);
            if (langEnd < 0) return;
            pos = langEnd + 1;

            // Skip translated keyword (null-terminated)
            int transEnd = Array.IndexOf(data, (byte)0, pos);
            if (transEnd < 0) return;
            pos = transEnd + 1;

            // Only the text is compressed, never the language tag and the translated keyword (#78). Some writer sets the flag before a
            // plain text: what does not even begin as a zlib stream is taken as it is.
            var text = isCompressed && IsZlib(data, pos) ? Inflate(data, pos, ref left) : data[pos..];
            if (text is not null) result[key] = Encoding.UTF8.GetString(text);
        }
        else if (type == "zTXt")
        {
            int nullIdx = Array.IndexOf(data, (byte)0);
            if (nullIdx < 0) return;

            var key = Encoding.Latin1.GetString(data, 0, nullIdx);

            // data[nullIdx+1] = compression method (0 = zlib). Compressed stream follows.
            int pos = nullIdx + 2;
            if (pos >= data.Length) return;

            if (Inflate(data, pos, ref left) is { } text) result[key] = Encoding.Latin1.GetString(text);
        }
    }

    /// <summary>The two bytes a zlib stream begins with: method 8, a window of at most 32 KB, and a check sum.</summary>
    private static bool IsZlib(byte[] data, int start) =>
        start + 2 <= data.Length && (data[start] & 0x0F) == 8 && data[start] >> 4 <= 7 && ((data[start] << 8) | data[start + 1]) % 31 == 0;

    /// <summary>
    /// The zlib stream from <paramref name="start"/> on, inflated; null when it is corrupt or longer than a text may be: that chunk is
    /// skipped, the rest is read.
    /// </summary>
    private static byte[]? Inflate(byte[] data, int start, ref int left)
    {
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
                if (outMs.Length + read > most) return null;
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
