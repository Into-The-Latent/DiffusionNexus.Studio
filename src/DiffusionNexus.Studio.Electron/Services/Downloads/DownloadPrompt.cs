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
}

/// <summary>
/// Which download dialog is open in this window (one per window, scoped). Every page opens the one dialog through it; the
/// layout renders it while <see cref="Current"/> is set. Used on the window's dispatcher only.
/// </summary>
public sealed class DownloadPrompt
{
    public DownloadAsk? Current { get; private set; }

    /// <summary><see cref="Current"/> changed.</summary>
    public event Action? Changed;

    /// <summary>A dialog added downloads: what it was opened for, and how many (Browse clears its selection, #44).</summary>
    public event Action<DownloadAsk, int>? Added;

    /// <summary>The layout says the open dialog added downloads, before it closes it.</summary>
    public void ReportAdded(DownloadAsk ask, int count)
    {
        ArgumentNullException.ThrowIfNull(ask);
        Added?.Invoke(ask, count);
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
    public void Ask(IReadOnlyList<ModelOffer> offers, string askedBy)
    {
        ArgumentNullException.ThrowIfNull(offers);
        ArgumentOutOfRangeException.ThrowIfZero(offers.Count);
        Set(new DownloadAsk(null, null, askedBy, [.. offers]));
    }

    public void Close() => Set(null);

    private void Set(DownloadAsk? ask)
    {
        Current = ask;
        Changed?.Invoke();
    }
}
