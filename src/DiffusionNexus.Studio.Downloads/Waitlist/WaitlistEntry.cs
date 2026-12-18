using System.Text.Json.Serialization;

namespace DiffusionNexus.Studio.Downloads.Waitlist;

/// <summary>
/// Where a waitlisted version stands (#47). Waiting and Free flip by the clock from the stored date; the other three are set
/// only by a check with Civitai, and Paid and Gone never change by the clock (a port of the old app's
/// <c>WaitlistEntryStatus</c>). The file stores the names: new states are appended, never renamed.
/// </summary>
public enum WaitState
{
    /// <summary>In early access: free at <see cref="WaitlistEntry.FreeAt"/>, or at a date Civitai did not name.</summary>
    Waiting,

    /// <summary>Free by the clock, or by Civitai's last answer: "Download" asks Civitai once more before it queues anything.</summary>
    Free,

    /// <summary>For sale for good: it will never become free. Stays until the user removes it.</summary>
    Paid,

    /// <summary>The version is no longer on Civitai, and its file was not found under another version.</summary>
    Gone,

    /// <summary>The last check could not reach Civitai; the date and the last good check are kept.</summary>
    CheckFailed,
}

/// <summary>
/// One early-access version the user waits for (#47): everything needed to ask Civitai about it again and to download it
/// later without browsing, plus the date captured when it was added or last checked. A port of the old app's
/// <c>CivitaiWaitlistEntry</c>. It holds no download address and no key: the download is asked of the offers when it is
/// clicked.
/// </summary>
/// <param name="ModelId">The Civitai page; changes when a check followed the file to a republished version.</param>
/// <param name="VersionId">The version; changes when a check followed the file to a republished version.</param>
/// <param name="ModelName">The name the user added it under; it stays when the file is followed.</param>
/// <param name="VersionName">The version's name the user added it under; it stays when the file is followed.</param>
/// <param name="FileName">The version's primary file when it was added, or the file a check followed.</param>
/// <param name="SizeBytes">Its size; null when Civitai named none.</param>
/// <param name="Sha256">The file's SHA-256 when it was added: how a republished file is found (#617 of the old app).</param>
/// <param name="PictureUrl">
/// The rule of <see cref="DownloadRequest.PictureUrl"/>: the NSFW picture only for an NSFW entry, else the safe one.
/// </param>
/// <param name="IsNsfw">Whether SFW mode hides it. Only ever raised by a check, never lowered.</param>
/// <param name="FreeAt">When early access ends (UTC); null when Civitai named no end date, or confirmed it free without one.</param>
/// <param name="LastCheckedAt">The last check Civitai answered; kept as it was when a check failed.</param>
/// <param name="Note">
/// What the last check found to say: a followed file ("The creator published this file again as …") or why it is gone.
/// </param>
public sealed record WaitlistEntry(
    int ModelId,
    int VersionId,
    string ModelName,
    string VersionName,
    string? BaseModel,
    string? Category,
    string FileName,
    long? SizeBytes,
    string? Sha256,
    string? PictureUrl,
    bool IsNsfw,
    DateTimeOffset AddedAt,
    DateTimeOffset? FreeAt,
    DateTimeOffset? LastCheckedAt,
    WaitState State,
    string? Note)
{
    /// <summary>
    /// What the clock makes of it: Waiting with a date that has passed is Free; Free with a date in the future is Waiting
    /// again; CheckFailed with a date that has passed is Free; Paid and Gone never change by the clock. Civitai's dates are
    /// UTC, so the comparison needs no offset handling. Free by the clock is a promise to check, not a fact: the click on
    /// "Download" asks Civitai first.
    /// </summary>
    public WaitlistEntry At(DateTimeOffset now)
    {
        var state = State switch
        {
            // Only a check assigns or clears these two.
            WaitState.Paid or WaitState.Gone => State,

            // A failed check must not pin the entry: once the old date has passed, the click checks again anyway.
            WaitState.CheckFailed => FreeAt is { } date && date <= now ? WaitState.Free : WaitState.CheckFailed,

            // Without a date, Free means a check confirmed it; anything else is early access without a named end.
            _ => FreeAt is { } freeAt ? (freeAt <= now ? WaitState.Free : WaitState.Waiting) : State,
        };

        return state == State ? this : this with { State = state };
    }

    /// <summary>Free (as the clock or Civitai sees it): it can be downloaded with a click.</summary>
    [JsonIgnore]
    public bool IsFree => State == WaitState.Free;
}
