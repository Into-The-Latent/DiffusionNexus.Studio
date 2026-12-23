using System.Globalization;
using System.Text;

namespace DiffusionNexus.Studio.Core.Logging;

/// <summary>A line of the log as text: in the log file, in an export and on the clipboard alike (#99).</summary>
public static class LogText
{
    private const string Indent = "    ";

    /// <summary>"DBG", "INF", "WRN", "ERR".</summary>
    public static string Short(LineLevel level) => level switch
    {
        LineLevel.Error => "ERR",
        LineLevel.Warning => "WRN",
        LineLevel.Info => "INF",
        _ => "DBG",
    };

    /// <summary>
    /// <c>2026-12-23 14:02:11.123 INF [GalleryList] Message</c>, with the detail's lines under it, indented by four blanks, so that nothing in a
    /// detail can look like a line of its own.
    /// </summary>
    /// <param name="zone">Whose time is written.</param>
    public static StringBuilder AppendLogLine(this StringBuilder text, LogLine line, TimeZoneInfo zone, bool withDetail = true)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(line);

        var local = TimeZoneInfo.ConvertTime(line.Time, zone);
        text.Append(local.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)).Append(' ')
            .Append(Short(line.Level)).Append(" [").Append(line.Source).Append("] ").Append(line.Message).AppendLine();

        if (withDetail && line.Detail is { } detail)
        {
            foreach (var part in detail.AsSpan().TrimEnd().EnumerateLines())
                text.Append(Indent).Append(part.TrimEnd()).AppendLine();
        }

        return text;
    }

    /// <summary>
    /// Names for a detail, one per line. A long list ends in "… and 4,980 more": a line of the log is not the place for 5,000 paths.
    /// </summary>
    public static string? List(IEnumerable<string> names, int most = 50)
    {
        ArgumentNullException.ThrowIfNull(names);

        var shown = new List<string>();
        var more = 0;
        foreach (var name in names)
        {
            if (shown.Count < most) shown.Add(name);
            else more++;
        }

        if (more > 0) shown.Add(string.Create(CultureInfo.InvariantCulture, $"… and {more:N0} more"));
        return shown.Count == 0 ? null : string.Join('\n', shown);
    }

    /// <summary>"1 file", "5,300 files", whatever the PC's locale.</summary>
    public static string Count(int count, string one, string many) =>
        count == 1 ? $"1 {one}" : $"{count.ToString("N0", CultureInfo.InvariantCulture)} {many}";
}
