using System.Text;

namespace DiffusionNexus.Studio.Core.Datasets;

/// <summary>A picture's caption: the text file of the same name beside it.</summary>
public static class DatasetCaptions
{
    private static readonly UTF8Encoding Strict8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly Encoding Western = CodePagesEncodingProvider.Instance.GetEncoding(1252) ?? Encoding.Latin1;

    /// <summary>
    /// The caption with <c>\n</c> as its line end, as a text box has it; empty when there is no file. Throws when the file
    /// is there and cannot be read.
    /// </summary>
    public static string Read(string mediaPath) => ToBox(ReadFile(DatasetFiles.CaptionPath(mediaPath)) ?? "");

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

        // Moved or deleted outside: the text would belong to nothing, and the caller still has it.
        if (!File.Exists(mediaPath))
            throw new DatasetFileException($"{Path.GetFileName(mediaPath)} is no longer there, so its caption was not saved.");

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

    /// <summary>
    /// Saves the caption only when the file still holds the expected text, and else writes nothing: for a text no person typed (#117). What was
    /// typed meanwhile, or deleted, stays. Throws like <see cref="Save"/>.
    /// </summary>
    /// <returns>False: the file holds another text.</returns>
    public static bool SaveIfStill(string mediaPath, string text, string expected)
    {
        ArgumentNullException.ThrowIfNull(expected);

        try
        {
            // Without its picture the save below says why nothing is written.
            if (File.Exists(mediaPath) && Read(mediaPath) != ToBox(expected)) return false;
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            throw new DatasetFileException($"The caption could not be saved: {ex.Message}", ex);
        }

        Save(mediaPath, text, expected);
        return true;
    }

    /// <summary>
    /// Whether a caption file has words in it: the one rule behind every number of captions. Only a tiny file needs a look
    /// inside; nobody writes a page of spaces.
    /// </summary>
    internal static bool HasText(FileInfo file)
    {
        const int Tiny = 64;
        if (!file.Exists || file.Length == 0) return false;
        if (file.Length > Tiny) return true;

        try
        {
            return !string.IsNullOrWhiteSpace(Decode(AtomicFile.ReadAllBytes(file.FullName)));
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            return true;
        }
    }

    /// <summary>The caption as trainers read it: UTF-8 without a mark, words and line ends as they are.</summary>
    internal static byte[] ReadAsUtf8(string mediaPath) => new UTF8Encoding(false).GetBytes(Decode(AtomicFile.ReadAllBytes(DatasetFiles.CaptionPath(mediaPath))));

    private static string? ReadFile(string path) => File.Exists(path) ? Decode(AtomicFile.ReadAllBytes(path)) : null;

    private static string ToBox(string text) => text.Replace("\r\n", "\n");

    // UTF-8 or UTF-16 (Notepad's "Unicode"), with or without a mark, else Windows' Western encoding. Read as UTF-8 the
    // umlauts and quotes of the last two would turn into garbage, and the next save would make that permanent.
    private static string Decode(byte[] bytes)
    {
        foreach (var marked in new[] { Encoding.UTF8, Encoding.Unicode, Encoding.BigEndianUnicode })
        {
            var mark = marked.Preamble.Length;
            if (bytes.AsSpan().StartsWith(marked.Preamble)) return marked.GetString(bytes, mark, bytes.Length - mark);
        }

        // UTF-16 without its mark: of ordinary letters every other byte is a zero. A single one in a text means nothing.
        if (bytes.Length % 2 == 0 && bytes.AsSpan().Contains((byte)0))
        {
            var (even, odd) = (0, 0);
            for (var i = 0; i < bytes.Length; i++)
            {
                if (bytes[i] == 0) _ = i % 2 == 0 ? even++ : odd++;
            }

            if (Math.Min(even, odd) == 0 && Math.Max(even, odd) * 4 >= bytes.Length)
                return (odd > 0 ? Encoding.Unicode : Encoding.BigEndianUnicode).GetString(bytes);
        }

        try
        {
            return Strict8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Western.GetString(bytes);
        }
    }
}
