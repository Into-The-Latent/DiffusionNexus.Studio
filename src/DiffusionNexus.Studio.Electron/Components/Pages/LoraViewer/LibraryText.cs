using System.Globalization;
using DiffusionNexus.Studio.Core;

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

    /// <summary>A file size in binary units; "–" when it is unknown. <see cref="SizeText.Of"/>, shared with the download messages.</summary>
    public static string Size(long? bytes) => SizeText.Of(bytes);
}
