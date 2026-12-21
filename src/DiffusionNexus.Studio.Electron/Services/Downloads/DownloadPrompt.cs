using DiffusionNexus.Studio.Downloads.Civitai;

namespace DiffusionNexus.Studio.Electron.Services.Downloads;

/// <summary>What the download dialog was opened for: a link to look up, an offer a page already has, or several.</summary>
/// <param name="AskedBy">Who asked, for the panel's "from …" ("a link", "Browse", later "Recipe").</param>
/// <param name="Several">Several models at once, each with its newest version (Browse's selection, #44); null otherwise.</param>
public sealed record DownloadAsk(string? Link, ModelOffer? Offer, string AskedBy, IReadOnlyList<ModelOffer>? Several = null)
{
    /// <summary>
    /// The folder the dialog starts with, not sorted (the LoRA Viewer, #45: beside the version the user has); null for the
    /// settings' folder.
    /// </summary>
    public string? Folder { get; init; }

    /// <summary>
    /// The dialog of several shows an NSFW model also in SFW mode (#63): Browse's selection of a pasted link's model, which
    /// the page shows though it is NSFW (<c>BrowseVisibility.IsShownThoughNsfw</c>). Without it that dialog would list nothing.
    /// It neither leaves out nor unticks an NSFW row then, also when the mode is switched while it is open; it shows no
    /// picture, so nothing NSFW is seen.
    /// </summary>
    public bool ShowNsfw { get; init; }
}

/// <summary>
/// What a dialog's click added (review round 3 of #46): how many downloads, and the sentences of what it left out (files or
/// versions already there). The layout closes the dialog and says both; a page that only counts uses <see cref="Count"/>.
/// </summary>
public sealed record DownloadsAdded(int Count, IReadOnlyList<string> LeftOut);

/// <summary>
/// Which download dialog is open in this window (one per window, scoped). Every page opens the one dialog through it; the
/// layout renders it while <see cref="Current"/> is set. Used on the window's dispatcher only.
/// </summary>
public sealed class DownloadPrompt
{
    public DownloadAsk? Current { get; private set; }

    /// <summary><see cref="Current"/> changed.</summary>
    public event Action? Changed;

    /// <summary>A dialog added downloads: what it was opened for, and what it added (Browse clears its selection, #44).</summary>
    public event Action<DownloadAsk, DownloadsAdded>? Added;

    /// <summary>The layout says the open dialog added downloads, before it closes it.</summary>
    public void ReportAdded(DownloadAsk ask, DownloadsAdded added)
    {
        ArgumentNullException.ThrowIfNull(ask);
        ArgumentNullException.ThrowIfNull(added);
        Added?.Invoke(ask, added);
    }

    /// <summary>
    /// Looks the link up and shows what it offers: a Civitai model, or a Hugging Face file (#46; the dialog tells the two
    /// apart by the link).
    /// </summary>
    public void Ask(string link)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(link);
        Set(new DownloadAsk(link.Trim(), null, "a link"));
    }

    /// <summary>
    /// Shows an offer a page already has (Browse, the LoRA Viewer). <paramref name="folder"/> is where the dialog starts,
    /// not sorted (the LoRA Viewer: beside the version the user has, #45); null or blank for the settings' folder.
    /// </summary>
    public void Ask(ModelOffer offer, string askedBy, string? folder = null)
    {
        ArgumentNullException.ThrowIfNull(offer);
        Set(new DownloadAsk(null, offer, askedBy) { Folder = string.IsNullOrWhiteSpace(folder) ? null : folder });
    }

    /// <summary>
    /// A selection's models, each with its newest version: the dialog of several, also for one, so its additions can be told
    /// from a single card's (they clear the selection; review round 1 of #44).
    /// </summary>
    /// <param name="showNsfw">The page shows these models also in SFW mode (#63: a pasted link's): see <see cref="DownloadAsk.ShowNsfw"/>.</param>
    public void Ask(IReadOnlyList<ModelOffer> offers, string askedBy, bool showNsfw = false)
    {
        ArgumentNullException.ThrowIfNull(offers);
        ArgumentOutOfRangeException.ThrowIfZero(offers.Count);
        Set(new DownloadAsk(null, null, askedBy, [.. offers]) { ShowNsfw = showNsfw });
    }

    public void Close() => Set(null);

    private void Set(DownloadAsk? ask)
    {
        Current = ask;
        Changed?.Invoke();
    }
}
