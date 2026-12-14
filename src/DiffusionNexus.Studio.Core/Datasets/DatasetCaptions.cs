using System.Text;

namespace DiffusionNexus.Studio.Core.Datasets;

/// <summary>A picture's caption: the text file of the same name beside it.</summary>
public static class DatasetCaptions
{
    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// The caption with <c>\n</c> as its line end, as a text box has it; empty when there is no file. Throws when the file
    /// is there and cannot be read.
    /// </summary>
    internal static string Read(string mediaPath) => ToBox(ReadFile(DatasetFiles.CaptionPath(mediaPath)) ?? "");

    /// <summary>
    /// Saves the caption. Throws <see cref="DatasetFileException"/> and leaves the file as it is when it cannot be written.
    /// </summary>
    /// <param name="expected">What the caption was when the user began to change it.</param>
    /// <returns>
    /// The text that was in the file instead of the expected one: somebody else changed it meanwhile, and it is
    /// replaced now, so the caller must keep it for the user. Null when nobody did.
    /// </returns>
    public static string? Save(string mediaPath, string text, string expected)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(expected);

        var path = DatasetFiles.CaptionPath(mediaPath);
        try
        {
            var inFile = ReadFile(path);

            // A blank caption is an empty file, as in the old app; no file is made for one.
            var written = string.IsNullOrWhiteSpace(text) ? "" : ToBox(text);
            if (inFile is null && written.Length == 0) return null;

            var current = ToBox(inFile ?? "");
            if (inFile is null || current != written)
                AtomicFile.WriteAllText(path, inFile?.Contains("\r\n") == true ? written.Replace("\n", "\r\n") : written);

            return inFile is not null && current != expected && current != written && current.Length > 0 ? current : null;
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            throw new DatasetFileException($"The caption could not be saved: {ex.Message}", ex);
        }
    }

    private static string? ReadFile(string path) => File.Exists(path) ? Decode(File.ReadAllBytes(path)) : null;

    private static string ToBox(string text) => text.Replace("\r\n", "\n");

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
