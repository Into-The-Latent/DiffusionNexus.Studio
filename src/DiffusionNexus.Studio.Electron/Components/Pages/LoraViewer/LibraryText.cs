using System.Globalization;

namespace DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;

/// <summary>
/// Numbers on the library pages. Always the invariant culture with thousands separators (3,190), whatever the PC's
/// locale: the owner's PC runs German, which would write 3.190, and the page's copy is English.
/// </summary>
internal static class LibraryText
{
    public static string Number(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>"1 file", "3,190 files".</summary>
    public static string Count(int value, string one, string many) => $"{Number(value)} {(value == 1 ? one : many)}";
}
