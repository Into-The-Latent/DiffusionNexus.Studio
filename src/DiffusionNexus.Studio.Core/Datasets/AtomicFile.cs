using System.Text;

namespace DiffusionNexus.Studio.Core.Datasets;

/// <summary>
/// Something in a dataset's folder could not be read or written. The message is a whole sentence for the page. What it
/// speaks of was not changed.
/// </summary>
public sealed class DatasetFileException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Writes a small file whole or not at all: to a temporary file beside it, then moved into place.</summary>
internal static class AtomicFile
{
    private const int Attempts = 5;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(60);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Throws the original I/O error when it cannot; the file is then as it was and nothing is left beside it.</summary>
    public static void WriteAllText(string path, string text)
    {
        var temp = path + ".tmp";
        try
        {
            File.WriteAllText(temp, text, Utf8);
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    File.Move(temp, path, overwrite: true);
                    return;
                }
                catch (Exception ex) when (IsIo(ex) && attempt < Attempts)
                {
                    // Another program may hold the file for a moment (antivirus, the old app reading it).
                    Thread.Sleep(RetryDelay);
                }
            }
        }
        catch (Exception ex) when (IsIo(ex))
        {
            TryDelete(temp);
            throw;
        }
    }

    public static bool IsIo(Exception ex) => ex is IOException or UnauthorizedAccessException;

    public static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (IsIo(ex))
        {
            // A leftover that the next write replaces, or an old file nobody reads any more.
        }
    }
}
