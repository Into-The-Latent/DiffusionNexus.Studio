using System.Globalization;
using System.Text;
using System.Text.Json;
using DiffusionNexus.Studio.Core.Logging;

namespace DiffusionNexus.Studio.Electron.Services.Console;

/// <summary>The console's lines as text, for the clipboard and for an export (#99).</summary>
internal static class ConsoleText
{
    /// <summary>
    /// The lines for the clipboard, the newest that fit. Electron.NET's host takes messages of 1,000,000 bytes at most, and a longer one ends
    /// the connection, and with it everything Studio asks of Electron.
    /// </summary>
    /// <returns>The text, and how many lines are in it.</returns>
    public static (string Text, int Lines) ForClipboard(
        IReadOnlyList<LogLine> lines, bool withDetails, TimeZoneInfo zone, int mostBytes = Gallery.ElectronFileDrag.MostBytes)
    {
        var parts = new Stack<string>();
        var bytes = 0;
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            var part = new StringBuilder().AppendLogLine(lines[i], zone, withDetails).ToString();

            // As it is written on the way: a backslash takes two bytes there, a letter with an accent up to six.
            bytes += JsonSerializer.SerializeToUtf8Bytes(part).Length;
            if (bytes > mostBytes) break;

            parts.Push(part);
        }

        return (string.Concat(parts), parts.Count);
    }

    /// <summary>A header with the version and the local time, then every line with its details.</summary>
    public static string ForExport(IReadOnlyList<LogLine> lines, string version, DateTimeOffset local, TimeZoneInfo zone)
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"===== DiffusionNexus Studio {version}, log exported {local:yyyy-MM-dd HH:mm:ss zzz} =====");
        foreach (var line in lines)
            text.AppendLogLine(line, zone);
        return text.ToString();
    }

    public static string ExportName(DateTimeOffset local) =>
        string.Create(CultureInfo.InvariantCulture, $"DiffusionNexusStudio_Log_{local:yyyy-MM-dd_HHmmss}.txt");
}
