using System.Globalization;

namespace DiffusionNexus.Studio.Core;

/// <summary>
/// File sizes as every page and message writes them, with the invariant culture whatever the PC's locale. Moved here from
/// the LoRA Viewer's <c>LibraryText</c> when the download messages needed it too (#43).
/// </summary>
public static class SizeText
{
    /// <summary>
    /// A file size in binary units: "812 B", "812 KB", then one decimal from megabytes on ("217.9 MB", "1.2 GB");
    /// "–" when it is unknown. The unit is picked after rounding, so 1,048,100 bytes (1,023.5 KB) are "1.0 MB", never
    /// "1,024 KB", and 1,023.95 MB are "1.0 GB", never "1024.0 MB".
    /// </summary>
    public static string Of(long? bytes)
    {
        if (bytes is not { } value)
            return "–";

        if (value < 1024)
            return $"{value.ToString("N0", CultureInfo.InvariantCulture)} B";

        var kilobytes = Math.Round(value / 1024.0, MidpointRounding.AwayFromZero);
        if (kilobytes < 1024)
            return $"{kilobytes.ToString("N0", CultureInfo.InvariantCulture)} KB";

        string[] units = ["MB", "GB", "TB"];
        var size = value / (1024.0 * 1024);
        var unit = 0;
        while (Shown(size) >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }

        return $"{Shown(size).ToString("F1", CultureInfo.InvariantCulture)} {units[unit]}";

        // What one decimal shows.
        static double Shown(double size) => Math.Round(size, 1, MidpointRounding.AwayFromZero);
    }
}
