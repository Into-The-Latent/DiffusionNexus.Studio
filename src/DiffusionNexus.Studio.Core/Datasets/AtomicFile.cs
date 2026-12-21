using System.Text;

namespace DiffusionNexus.Studio.Core.Datasets;

/// <summary>
/// Something in a dataset's folder could not be read or written. The message is a whole sentence for the page. What it
/// speaks of was not changed.
/// </summary>
public sealed class DatasetFileException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Writes a small file whole or not at all: to a temporary file beside it, then moved into place. Reads so that others can
/// write meanwhile: the old app drops a change it cannot save at once.
/// </summary>
internal static class AtomicFile
{
    private const int Attempts = 5;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(60);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Throws the original I/O error when it cannot; the file is then as it was and nothing is left beside it.</summary>
    /// <param name="durable">Flush the new file to the disk before it takes the name (the downloads' list); the dataset files
    /// keep the faster default.</param>
    public static void WriteAllText(string path, string text, bool durable = false)
    {
        var temp = path + ".tmp";
        try
        {
            if (durable)
            {
                using var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough);
                stream.Write(Utf8.GetBytes(text));
                stream.Flush(flushToDisk: true);
            }
            else
            {
                File.WriteAllText(temp, text, Utf8);
            }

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

    public static FileStream OpenRead(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    public static byte[] ReadAllBytes(string path)
    {
        using var stream = OpenRead(path);
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    public static string ReadAllText(string path)
    {
        using var reader = new StreamReader(OpenRead(path), Utf8);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// Reads and parses a JSON file. The old app writes in place, so a look in that moment finds half a file: a file that
    /// cannot be parsed is read again before it counts as damaged.
    /// </summary>
    public static T Parse<T>(string path, Func<string, T> parse)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return parse(ReadAllText(path));
            }
            catch (System.Text.Json.JsonException) when (attempt < 3)
            {
                Thread.Sleep(RetryDelay);
            }
        }
    }

    /// <summary>
    /// Copies a file. The copy can always be changed and deleted, also when the original is read-only (a camera's card, a
    /// folder somebody protected).
    /// </summary>
    public static void Copy(string source, string target, bool overwrite = false)
    {
        File.Copy(source, target, overwrite);
        MakeWritable(new FileInfo(target));
    }

    public static void MakeWritable(FileInfo file)
    {
        if (file.IsReadOnly) file.IsReadOnly = false;
    }

    /// <summary>
    /// Does something again for a moment when it fails: a virus scanner or the search index opens files right after they are
    /// written, and Windows renames no folder with an open file in it. Throws the last error.
    /// </summary>
    public static void Patiently(Action action, int attempts = Attempts)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception ex) when (IsIo(ex) && attempt < attempts)
            {
                Thread.Sleep(RetryDelay);
            }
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
            // Also for a folder that is not there. A leftover that the next write replaces, or an old file nobody reads any more.
        }
    }
}
