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

    // The fixed sentences of a "Download" that did not queue (copy): a masked row (#65 review round 2) shows them, and
    // nothing else of an answer.

    /// <summary>The entry left the list meanwhile (another window).</summary>
    public const string NotListedText = "It is no longer on the waitlist.";

    /// <summary>Civitai did not answer the check before the download.</summary>
    public const string UnreachableText = "Civitai could not be reached. Nothing was downloaded.";

    /// <summary>No LoRA folder to download into.</summary>
    public const string NoLoraFolderText = "No LoRA folder is set. Add one in Settings.";

    /// <summary>Any other answer on a masked row: its text may quote a name (a reason from Civitai or the offers).</summary>
    public const string MaskedCouldNotDownload = "It could not be downloaded. Switch to NSFW mode to read why.";

    /// <summary>"It is still in early access: free in 3 days." (or "…: no end date named."), made from the date alone.</summary>
    public static string StillEarlyAccess(DateTimeOffset? freeAt, DateTimeOffset now) =>
        Left(freeAt, now) is { } left
            ? $"It is still in early access: free in {left}."
            : "It is still in early access: no end date named.";

    /// <summary>
    /// The sentence of a "Download" that did not queue as a masked row shows it (#65 review round 2): chosen by the
    /// answer's kind, never its text. Still in early access is made again from the entry's own date; the two fixed
    /// sentences of a failed check are recognised as the constants they are; anything else is
    /// <see cref="MaskedCouldNotDownload"/>.
    /// </summary>
    public static string MaskedSaid(WaitlistDownloadResult result, string text, WaitlistEntry entry, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return result switch
        {
            WaitlistDownloadResult.StillEarlyAccess => StillEarlyAccess(entry.FreeAt, now),
            WaitlistDownloadResult.NoLoraFolder => NoLoraFolderText,
            WaitlistDownloadResult.CouldNotCheck when text is NotListedText => NotListedText,
            WaitlistDownloadResult.CouldNotCheck when text is UnreachableText => UnreachableText,
            _ => MaskedCouldNotDownload,
        };
    }

    // The notes a check writes (copy). Here, beside their masked forms, so the two never drift apart (#65).
    internal const string FollowedPrefix = "The creator published this file again as ";
    internal const string OldAppFollowedPrefix = "This version is gone; the same file is now on Civitai as ";
    internal const string GoneTooSuffix = " That one is gone too.";
    internal const string HashFailedNote = "This version is no longer on Civitai, and looking for its file elsewhere failed.";
    internal const string AlreadyListedPrefix = "This version is gone. The same file is on Civitai as ";

    /// <summary>A followed file's note on a masked row (#65): the new names would name the model.</summary>
    public const string MaskedFollowedNote = "The creator published this file again under another name. Studio follows that one.";

    /// <summary>"Already on your waitlist" on a masked row (#65).</summary>
    public const string MaskedAlreadyListedNote =
        "This version is gone. The same file is on Civitai under another name, which is already on your waitlist.";

    /// <summary>
    /// A note as a masked row shows it (#65, the Downloads panel in SFW mode): a note that names no model as it is; a
    /// followed file's or an "already on your waitlist" one, which quote the new model's and version's names, in words of
    /// the same meaning without them. Null for a blank note and for one Studio did not write (the old app's list may hold
    /// any text): the row leaves it out.
    /// </summary>
    public static string? MaskedNote(string? note)
    {
        if (string.IsNullOrWhiteSpace(note))
            return null;

        if (note is GoneText or HashFailedNote)
            return note;

        if (note.StartsWith(FollowedPrefix, StringComparison.Ordinal) || note.StartsWith(OldAppFollowedPrefix, StringComparison.Ordinal))
            return MaskedFollowedNote + (note.EndsWith(GoneTooSuffix, StringComparison.Ordinal) ? GoneTooSuffix : "");

        return note.StartsWith(AlreadyListedPrefix, StringComparison.Ordinal) ? MaskedAlreadyListedNote : null;
    }

    /// <summary>
    /// The state line of a masked row (#65): a gone entry's note masked (<see cref="MaskedNote"/>), else
    /// <see cref="GoneText"/>; every other state's line names nothing and is the same.
    /// </summary>
    public static string Row(WaitlistEntry entry, DateTimeOffset now, bool masked)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return masked && entry.At(now).State == WaitState.Gone ? MaskedNote(entry.Note) ?? GoneText : Row(entry, now);
    }

    private static long Up(long ticks, long unit) => (ticks + unit - 1) / unit;

    private static string Count(long count, string unit) =>
        $"{count.ToString(CultureInfo.InvariantCulture)} {unit}{(count == 1 ? "" : "s")}";
}
