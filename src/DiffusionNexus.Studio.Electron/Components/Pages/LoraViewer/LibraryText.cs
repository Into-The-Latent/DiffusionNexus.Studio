using System.Globalization;

namespace DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;

/// <summary>
/// Numbers on the library pages. Always the invariant culture with thousands separators (3,190), whatever the PC's
/// locale: the owner's PC runs German, which would write 3.190, and the page's copy is English.
/// </summary>
internal static class LibraryText
{
    public static string Number(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>
    /// A moment as "2026-12-01 11:05" in <paramref name="zone"/> (default: the PC's own), year first and with the
    /// invariant culture, whatever the locale.
    /// </summary>
    public static string Moment(DateTimeOffset at, TimeZoneInfo? zone = null) =>
        TimeZoneInfo.ConvertTime(at, zone ?? TimeZoneInfo.Local).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>"1 file", "3,190 files".</summary>
    public static string Count(int value, string one, string many) => $"{Number(value)} {(value == 1 ? one : many)}";

    /// <summary>
    /// A file size in binary units: "812 B", "812 KB", then one decimal from megabytes on ("217.9 MB", "1.2 GB");
    /// "–" when it is unknown.
    /// </summary>
    public static string Size(long? bytes)
    {
        if (bytes is not { } value)
            return "–";

        if (value < 1024)
            return $"{value.ToString("N0", CultureInfo.InvariantCulture)} B";

        if (value < 1024L * 1024)
            return $"{(value / 1024.0).ToString("N0", CultureInfo.InvariantCulture)} KB";

        string[] units = ["MB", "GB", "TB"];
        var size = value / (1024.0 * 1024);
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }

        return $"{size.ToString("F1", CultureInfo.InvariantCulture)} {units[unit]}";
    }
}
