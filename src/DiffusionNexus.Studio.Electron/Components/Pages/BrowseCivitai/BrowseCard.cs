using System.Globalization;
using DiffusionNexus.Studio.Core;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Downloads;
using DiffusionNexus.Studio.Downloads.Civitai;
using DiffusionNexus.Studio.Downloads.Civitai.Browse;
using DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;
using DiffusionNexus.Studio.Electron.Services.Downloads;

namespace DiffusionNexus.Studio.Electron.Components.Pages.BrowseCivitai;

/// <summary>What the left part of a card's button does, by its newest version's state.</summary>
public enum CardAction
{
    Download,
    Installed,
    Downloading,
    InTheQueue,
    EarlyAccess,
    Buy,
    NoFile,

    /// <summary>
    /// Neither a LoRA nor a model Studio downloads (a textual inversion, …; checkpoints and VAEs download since #46); "▾" and
    /// the dialog say why.
    /// </summary>
    NotALora,

    /// <summary>What is installed is not known yet (the library opens): nothing is offered on a guess.</summary>
    Checking,
}

/// <summary>
/// One card of Browse Civitai: a loaded model, its offer (the versions as the download dialog lists them) and what the
/// card shows of them. The page keeps one instance per model while nothing it shows changes (<see cref="Shows"/>): the
/// grid keys tiles by instance, and a card renders only for a new one.
/// </summary>
public sealed class BrowseCard
{
    /// <summary>The same model is the same card, whatever the instance: the selection survives a rebuild.</summary>
    public static IEqualityComparer<BrowseCard> ById { get; } = EqualityComparer<BrowseCard>.Create((a, b) => a?.ModelId == b?.ModelId, c => c.ModelId);

    private BrowseCard(BrowseResult result, ModelOffer offer, CardAction action, int installedVersions, bool isActive, bool libraryUnavailable)
    {
        Result = result;
        Offer = offer;
        Action = action;
        InstalledVersions = installedVersions;
        IsActive = isActive;
        LibraryUnavailable = libraryUnavailable;
    }

    /// <summary>What is installed cannot be known (the library could not be opened, or reading it kept failing): the page says so, and no card offers a download.</summary>
    public bool LibraryUnavailable { get; }

    public int ModelId => Result.Model.Id;

    public string Name => Result.Model.Name;

    public BrowseResult Result { get; }

    public ModelOffer Offer { get; }

    /// <summary>The newest version; null for a page without one (a search never keeps such a page).</summary>
    public VersionOffer? Newest => Offer.Versions.Count > 0 ? Offer.Versions[0] : null;

    public CardAction Action { get; }

    /// <summary>How many of its versions are installed: the ones the dialog's rows say "Installed" for (#63).</summary>
    public int InstalledVersions { get; }

    /// <summary>
    /// The one badge for what is installed (#63): "Installed" when the newest is the only installed version, else
    /// "1 version installed" / "N versions installed"; null when none is. Never "older": the other version is often for
    /// another base model (owner, 2026-12-21).
    /// </summary>
    public string? InstalledBadge =>
        InstalledVersions == 0 ? null
        : InstalledVersions == 1 && Newest?.State == OfferState.Installed ? "Installed"
        : LibraryText.Count(InstalledVersions, "version", "versions") + " installed";

    /// <summary>
    /// SFW mode shows it though it is NSFW (#63): a pasted link's model. Its card has the "NSFW" badge and a safe picture,
    /// else its picture blurred. The rule is <see cref="BrowseVisibility.IsShownThoughNsfw"/>.
    /// </summary>
    public bool IsShownThoughNsfw(ContentMode mode) => BrowseVisibility.IsShownThoughNsfw(Result, mode);

    /// <summary>
    /// Its picture is shown blurred in <paramref name="mode"/> (#63): shown though it is NSFW, without a safe picture to show
    /// instead. The only way an NSFW picture is on screen in SFW mode, and never sharp.
    /// </summary>
    public bool IsBlurredIn(ContentMode mode) => IsShownThoughNsfw(mode) && Offer.SafePictureUrl is null && Offer.PictureUrl is not null;

    /// <summary>One of its versions is in the queue, running or waiting: the bar at the picture's foot.</summary>
    public bool IsActive { get; }

    /// <summary>
    /// The one click downloads it: a LoRA whose newest version is free, and what is installed is known; or a model (#46)
    /// whose newest version is free (what is installed of a model is the queue's, never the library's).
    /// </summary>
    public bool CanDownload => Action == CardAction.Download && !LibraryUnavailable;

    /// <summary>
    /// "Download {n}" counts it: it can be downloaded, and a model's kind is known (one without a proposal is opened alone to
    /// choose it; the dialog of several cannot tick it).
    /// </summary>
    public bool CanDownloadWithOthers => CanDownload && (Offer.IsLora || Offer.ProposedKind is not null);

    /// <param name="running">Model ids with a job that is running now.</param>
    /// <param name="installed">
    /// Whether what is installed is known (review round 1): never offered on a guess. It concerns LoRAs only: a model (#46)
    /// never waits for the library.
    /// </param>
    public static BrowseCard Of(BrowseResult result, ModelOffer offer, IReadOnlySet<int> running, InstalledKnowledge installed = InstalledKnowledge.Known)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(offer);

        var newest = offer.Versions.Count > 0 ? offer.Versions[0] : null;
        var queued = offer.Versions.Any(v => v.State == OfferState.InQueue);
        var action = newest?.State switch
        {
            _ when !offer.IsLora && !offer.IsModel => CardAction.NotALora,
            _ when installed == InstalledKnowledge.NotYet && offer.IsLora => CardAction.Checking,
            OfferState.Free => CardAction.Download,
            OfferState.Installed => CardAction.Installed,
            OfferState.InQueue => running.Contains(result.Model.Id) ? CardAction.Downloading : CardAction.InTheQueue,
            OfferState.EarlyAccess => CardAction.EarlyAccess,
            OfferState.Paid => CardAction.Buy,
            _ => CardAction.NoFile,
        };

        var installedVersions = offer.Versions.Count(v => v.State == OfferState.Installed);
        return new BrowseCard(
            result, offer, action, installedVersions, queued, offer.IsLora && installed is InstalledKnowledge.Unavailable or InstalledKnowledge.Unreadable);
    }

    /// <summary>Whether the two show the same: the same answer from Civitai, the same flags and the same button.</summary>
    public bool Shows(BrowseCard other) =>
        ReferenceEquals(Result.Model, other.Result.Model)
        && Result == other.Result
        && Action == other.Action
        && InstalledVersions == other.InstalledVersions
        && IsActive == other.IsActive
        && LibraryUnavailable == other.LibraryUnavailable
        && Offer.Versions.Select(v => v.State).SequenceEqual(other.Offer.Versions.Select(v => v.State));

    /// <summary>The left part's words.</summary>
    public string ButtonText => Action switch
    {
        CardAction.Download => $"Download {Newest!.Name} · {SizeText.Of(Newest.SizeBytes)}",
        CardAction.Installed => "Installed",
        CardAction.Downloading => "Downloading…",
        CardAction.InTheQueue => "In the queue",
        CardAction.EarlyAccess => "Early access",
        CardAction.Buy => "Buy on Civitai",
        CardAction.NotALora => "Not a LoRA",
        CardAction.Checking => "Checking your library",
        _ => "No file",
    };

    /// <summary>The right part: "▾", with the number of versions when there are several.</summary>
    public string MoreText => Offer.Versions.Count > 1 ? $"{Offer.Versions.Count} ▾" : "▾";

    /// <summary>"{creator} · {category}", or the part there is.</summary>
    public string Byline => string.Join(" · ", new[] { Offer.Creator, Offer.Category }.Where(s => !string.IsNullOrWhiteSpace(s)));

    /// <summary>The page on Civitai, on its newest version: civitai.red for an NSFW model, as the dialog decides.</summary>
    public string CivitaiUrl
    {
        get
        {
            var host = Offer.IsNsfw ? "civitai.red" : "civitai.com";
            return Newest is { } newest
                ? string.Create(CultureInfo.InvariantCulture, $"https://{host}/models/{ModelId}?modelVersionId={newest.VersionId}")
                : string.Create(CultureInfo.InvariantCulture, $"https://{host}/models/{ModelId}");
        }
    }

    /// <summary>"1.2k", "3.4M": the card's short numbers.</summary>
    public static string Short(int n) => n switch
    {
        >= 1_000_000 => Trim(n / 1_000_000.0) + "M",
        >= 1_000 => Trim(n / 1_000.0) + "k",
        _ => n.ToString(CultureInfo.InvariantCulture),
    };

    private static string Trim(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);
}
