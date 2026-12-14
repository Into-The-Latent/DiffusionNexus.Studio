using System.Text;

namespace DiffusionNexus.Studio.Core.Datasets;

/// <summary>A picture's caption: the text file of the same name beside it.</summary>
public static class DatasetCaptions
{
    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>The caption; empty when there is no file. Throws when the file is there and cannot be read.</summary>
    internal static string Read(string mediaPath)
    {
        var path = DatasetFiles.CaptionPath(mediaPath);
        return File.Exists(path) ? Decode(File.ReadAllBytes(path)) : "";
    }

    // UTF-8 with or without a mark. A file from an old tool in a Western encoding is not valid UTF-8: read as UTF-8 its
    // umlauts would turn into "�", and the next save would make that permanent.
    private static string Decode(byte[] bytes)
    {
        var start = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
        try
        {
            return Strict.GetString(bytes, start, bytes.Length - start);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }
}
