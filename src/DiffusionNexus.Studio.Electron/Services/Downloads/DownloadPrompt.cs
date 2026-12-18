using DiffusionNexus.Studio.Downloads.Civitai;

namespace DiffusionNexus.Studio.Electron.Services.Downloads;

/// <summary>What the download dialog was opened for: a link to look up, or an offer a page already has.</summary>
/// <param name="AskedBy">Who asked, for the panel's "from …" ("a link", later "Browse", "Recipe").</param>
public sealed record DownloadAsk(string? Link, ModelOffer? Offer, string AskedBy);

/// <summary>
/// Which download dialog is open in this window (one per window, scoped). Every page opens the one dialog through it; the
/// layout renders it while <see cref="Current"/> is set. Used on the window's dispatcher only.
/// </summary>
public sealed class DownloadPrompt
{
    public DownloadAsk? Current { get; private set; }

    /// <summary><see cref="Current"/> changed.</summary>
    public event Action? Changed;

    /// <summary>Looks the link up and shows what Civitai offers for it.</summary>
    public void Ask(string link)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(link);
        Set(new DownloadAsk(link.Trim(), null, "a link"));
    }

    /// <summary>Shows an offer a page already has (Browse, later).</summary>
    public void Ask(ModelOffer offer, string askedBy)
    {
        ArgumentNullException.ThrowIfNull(offer);
        Set(new DownloadAsk(null, offer, askedBy));
    }

    public void Close() => Set(null);

    private void Set(DownloadAsk? ask)
    {
        Current = ask;
        Changed?.Invoke();
    }
}
