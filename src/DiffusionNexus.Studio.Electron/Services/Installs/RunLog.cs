using System.Text.Json;
using DiffusionNexus.Studio.Electron.Services.Gallery;

namespace DiffusionNexus.Studio.Electron.Services.Installs;

/// <summary>The end of a run's log (#25). The file can be 20 MB; a run's last lines are the ones that say how it ended.</summary>
/// <param name="Text">The last lines, each ended by a line break but the last.</param>
/// <param name="Lines">How many lines are in <paramref name="Text"/>.</param>
/// <param name="All">How many the log has.</param>
public sealed record RunLogEnd(string Text, int Lines, int All)
{
    /// <summary>More lines than this are not drawn: each one goes over to the page.</summary>
    internal const int MostShown = 1000;

    public bool IsWhole => Lines == All;

    /// <summary>What the page shows of it.</summary>
    public static RunLogEnd ToShow(string log)
    {
        var lines = LinesOf(log);
        return Of(lines, Math.Min(lines.Length, MostShown));
    }

    /// <summary>What fits on the clipboard: a longer message ends the connection to Electron.</summary>
    public static RunLogEnd ToCopy(string log, int mostBytes = ElectronFileDrag.MostBytes)
    {
        var lines = LinesOf(log);
        var bytes = 0;
        var count = 0;
        while (count < lines.Length)
        {
            // As it is written on the way: a backslash takes two bytes there, a letter with an accent up to six.
            bytes += JsonSerializer.SerializeToUtf8Bytes(lines[^(count + 1)] + Environment.NewLine).Length;
            if (bytes > mostBytes) break;

            count++;
        }

        return Of(lines, count);
    }

    private static RunLogEnd Of(string[] lines, int count) => new(string.Join(Environment.NewLine, lines[^count..]), count, lines.Length);

    // The line break that ends the last line starts no further one.
    private static string[] LinesOf(string log) => log.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');
}
