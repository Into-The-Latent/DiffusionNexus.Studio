using DiffusionNexus.Studio.Downloads.Civitai;

namespace DiffusionNexus.Studio.Downloads.Waitlist;

/// <summary>The waitlist at one moment.</summary>
/// <param name="Entries">
/// As the clock sees them now (<see cref="WaitlistEntry.At"/>): the free ones first, then by <see cref="WaitlistEntry.FreeAt"/>
/// (no date last), then by <see cref="WaitlistEntry.AddedAt"/>.
/// </param>
/// <param name="Checking">"Check dates" runs.</param>
/// <param name="Problem">A sentence about the list itself (it could not be read or saved); null otherwise.</param>
public sealed record WaitlistSnapshot(IReadOnlyList<WaitlistEntry> Entries, bool Checking, string? Problem)
{
    public static WaitlistSnapshot Empty { get; } = new([], false, null);

    /// <summary>How many can be downloaded with a click now (free by the clock or by Civitai's last answer).</summary>
    public int FreeCount => Entries.Count(e => e.IsFree);

    public bool Has(int versionId) => Entries.Any(e => e.VersionId == versionId);
}

/// <summary>What became of an add.</summary>
public enum WaitlistAdd
{
    Added,
    AlreadyThere,

    /// <summary>For sale for good: it never becomes free, so it is not waited for.</summary>
    Paid,

    NotEarlyAccess,
}

/// <summary>What became of a "Download" on the list.</summary>
public enum WaitlistDownloadResult
{
    /// <summary>Its download was added to the queue, and the entry left the list.</summary>
    Queued,

    /// <summary>Civitai's answer shows the library has it already: the entry left the list, nothing was queued.</summary>
    AlreadyInLibrary,

    /// <summary>Civitai says it is still in early access (the creator moved the date): it stays, with the new date.</summary>
    StillEarlyAccess,

    Paid,
    Gone,

    /// <summary>Civitai could not be reached, or the download could not be added: it stays, nothing was queued.</summary>
    CouldNotCheck,

    NoLoraFolder,
}

/// <param name="Text">The sentence for the row.</param>
public sealed record WaitlistDownload(WaitlistDownloadResult Result, string Text, int VersionId);

/// <summary>
/// The waitlist for early-access LoRAs (#47): one for the whole app, with a small file of its own. The clock makes an entry
/// free; Civitai is asked only by <see cref="CheckDatesAsync"/> and before a download, never at start and never by a timer.
/// A download from the list is requests from <see cref="ICivitaiOffers"/> added through <see cref="IDownloads"/>; the list has
/// no transfer and no queue of its own, and nothing is downloaded from it without a click.
/// </summary>
public interface IWaitlist
{
    /// <summary>Safe from any thread; the clock applied now.</summary>
    WaitlistSnapshot Current { get; }

    /// <summary>The list changed (saved first), a check began or ended, or the clock made an entry free. Not on the UI thread.</summary>
    event Action? Changed;

    /// <summary>
    /// Every tick of the one-minute clock, whatever changed (review round 2): a "Wait 5 hours" for a version that is not on
    /// the list counts down on it. Not on the UI thread; it asks nobody and saves nothing.
    /// </summary>
    event Action? Ticked;

    /// <summary>
    /// Once, at app start: reads the file, and brings the old app's list over once. Asks Civitai nothing. A second call gets
    /// the first's task.
    /// </summary>
    Task StartAsync(CancellationToken ct = default);

    /// <summary>
    /// Puts a version of the offer on the list, from what the offer already holds: no call to Civitai. The version must be in
    /// the offer, and the offer a LoRA's.
    /// </summary>
    Task<WaitlistAdd> AddAsync(ModelOffer offer, int versionId, CancellationToken ct = default);

    /// <summary>Takes a version off the list; nothing when it is not on it. Asks nothing.</summary>
    Task RemoveAsync(int versionId, CancellationToken ct = default);

    /// <summary>
    /// Asks Civitai about every entry, at most three at once; one run at a time, a second call joins the first. Each entry
    /// ends with a state; a failed check keeps its date.
    /// </summary>
    Task CheckDatesAsync(CancellationToken ct = default);

    /// <summary>
    /// Asks Civitai whether the entry is really free, and when it is, adds its download to the queue and takes it off the
    /// list. One call per version at a time: a second one gets what the first returns.
    /// </summary>
    Task<WaitlistDownload> DownloadAsync(int versionId, CancellationToken ct = default);

    /// <summary>Every entry that is free by the clock, one after the other in the list's order; one result each.</summary>
    Task<IReadOnlyList<WaitlistDownload>> DownloadAllFreeAsync(CancellationToken ct = default);
}
