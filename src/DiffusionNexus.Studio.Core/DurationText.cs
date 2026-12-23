using System.Globalization;

namespace DiffusionNexus.Studio.Core;

/// <summary>How long something took, as every line of the log writes it (#99), whatever the PC's locale.</summary>
public static class DurationText
{
    /// <summary>
    /// "2.1 s" under 10 seconds, then "42 s", then "3 min 20 s", and from an hour on "1 h 15 min". The unit is picked after
    /// rounding: 9.96 seconds are "10 s", 59.6 are "1 min 0 s".
    /// </summary>
    public static string Of(TimeSpan duration)
    {
        var seconds = Math.Max(0, duration.TotalSeconds);
        var tenths = Math.Round(seconds, 1, MidpointRounding.AwayFromZero);
        if (tenths < 10)
            return $"{tenths.ToString("F1", CultureInfo.InvariantCulture)} s";

        var whole = (long)Math.Round(seconds, MidpointRounding.AwayFromZero);
        return whole switch
        {
            < 60 => $"{whole} s",
            < 3600 => $"{whole / 60} min {whole % 60} s",
            _ => $"{whole / 3600} h {whole % 3600 / 60} min",
        };
    }
}
