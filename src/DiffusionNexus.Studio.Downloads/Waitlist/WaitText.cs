using System.Globalization;
using DiffusionNexus.Studio.Core;

namespace DiffusionNexus.Studio.Downloads.Waitlist;

/// <summary>The waitlist's words (#47): the time left, the button and the row's state line, in one place so all say the same.</summary>
public static class WaitText
{
    /// <summary>"Early access, no end date named": a version in early access whose end Civitai does not name.</summary>
    public const string NoEndDate = "Early access, no end date named";

    /// <summary>The state line of a version for sale for good.</summary>
    public const string PaidText = "For sale for good. It will not become free.";

    /// <summary>The state line of a version that is gone, when it has no note of its own.</summary>
    public const string GoneText = "This version is no longer on Civitai.";

    /// <summary>The state line after a check that could not reach Civitai.</summary>
    public const string CheckFailedText = "Civitai could not be reached at the last check. The date may be old.";

    /// <summary>
    /// The time left, always rounded up, in the largest unit that fits: "3 days", "1 day", "5 hours", "1 minute". The
    /// minutes left (at least 1) under 60 are minutes; else the hours left under 24 are hours; else days. So 59 min 10 s is
    /// "1 hour" and 23 h 10 min is "1 day". Null without a date or when it has passed.
    /// </summary>
    public static string? Left(DateTimeOffset? freeAt, DateTimeOffset now)
    {
        if (freeAt is not { } date || date <= now)
            return null;

        var ticks = (date - now).Ticks;
        var minutes = Math.Max(1, Up(ticks, TimeSpan.TicksPerMinute));
        if (minutes < 60)
            return Count(minutes, "minute");

        var hours = Up(ticks, TimeSpan.TicksPerHour);
        if (hours < 24)
            return Count(hours, "hour");

        return Count(Up(ticks, TimeSpan.TicksPerDay), "day");
    }

    /// <summary>"Wait 3 days"; "Wait" without a date.</summary>
    public static string Button(DateTimeOffset? freeAt, DateTimeOffset now) =>
        Left(freeAt, now) is { } left ? $"Wait {left}" : "Wait";

    /// <summary>"Free in 3 days": the row of an entry that waits for a date ahead; null when there is none ahead.</summary>
    public static string? FreeIn(DateTimeOffset? freeAt, DateTimeOffset now) =>
        Left(freeAt, now) is { } left ? $"Free in {left}" : null;

    /// <summary>The row's state line, as the clock sees the entry now.</summary>
    public static string Row(WaitlistEntry entry, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var seen = entry.At(now);
        return seen.State switch
        {
            WaitState.Waiting => FreeIn(seen.FreeAt, now) ?? NoEndDate,
            WaitState.Free => seen.SizeBytes is { } size ? $"Free now · {SizeText.Of(size)}" : "Free now",
            WaitState.Paid => PaidText,
            WaitState.Gone => string.IsNullOrWhiteSpace(seen.Note) ? GoneText : seen.Note,
            WaitState.CheckFailed => CheckFailedText,
            _ => throw new ArgumentOutOfRangeException(nameof(entry), seen.State, "Unknown waitlist state."),
        };
    }

    private static long Up(long ticks, long unit) => (ticks + unit - 1) / unit;

    private static string Count(long count, string unit) =>
        $"{count.ToString(CultureInfo.InvariantCulture)} {unit}{(count == 1 ? "" : "s")}";
}
