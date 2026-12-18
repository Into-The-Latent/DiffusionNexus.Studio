using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Library;

namespace DiffusionNexus.Studio.Downloads.Civitai;

/// <summary>What a version on a Civitai page is to the user right now.</summary>
public enum OfferState
{
    Free,
    Installed,
    InQueue,
    EarlyAccess,
    Paid,
    NoFile,
}

/// <summary>One version of a page, as the download dialog lists it.</summary>
/// <param name="SizeBytes">The size of its file; null when Civitai names none.</param>
/// <param name="FreeAt">When early access ends, when Civitai says.</param>
/// <param name="FileName">The file's name as Civitai names it; empty for <see cref="OfferState.NoFile"/>.</param>
public sealed record VersionOffer(int VersionId, string Name, string? BaseModel, long? SizeBytes, OfferState State, DateTimeOffset? FreeAt, string FileName);

/// <summary>A Civitai page, as the download dialog shows it.</summary>
/// <param name="Type">Civitai's word for the type ("LORA", "Checkpoint", …).</param>
/// <param name="Category">The folder name of its category, from its tags as the old app derives it; null when none.</param>
/// <param name="PictureUrl">The page's picture for NSFW mode (a small one); null when it has none.</param>
/// <param name="SafePictureUrl">The picture SFW mode may show; null when the page has none that is safe.</param>
/// <param name="Versions">Newest first.</param>
/// <param name="LinkedVersionId">The version the dialog ticks first: the link's, else the newest.</param>
/// <param name="IsLora">Whether Studio downloads it in this issue (LORA, LoCon, DoRA).</param>
public sealed record ModelOffer(
    int ModelId,
    string Name,
    string Creator,
    string Type,
    string? Category,
    bool IsNsfw,
    string? PictureUrl,
    string? SafePictureUrl,
    IReadOnlyList<VersionOffer> Versions,
    int? LinkedVersionId,
    bool IsLora)
{
    /// <summary>Civitai's answer the offer was made from, so the requests need no second call.</summary>
    internal CivitaiModel? Source { get; init; }

    // The card's numbers (Browse Civitai, #44).

    public int DownloadCount { get; init; }

    public int ThumbsUpCount { get; init; }

    /// <summary>Width / height of <see cref="PictureUrl"/>'s picture; 1 when Civitai names no size.</summary>
    public double PictureRatio { get; init; } = 1;

    /// <summary>Width / height of <see cref="SafePictureUrl"/>'s picture; 1 when Civitai names no size.</summary>
    public double SafePictureRatio { get; init; } = 1;

    /// <summary>Every preview of the page is a video: its picture is a still frame of one.</summary>
    public bool IsVideoOnly { get; init; }
}

public enum OfferProblem
{
    None,
    NotFound,
    NotAModel,
    TryLater,
    Failed,

    /// <summary>The library is still opening or could not be opened: what is installed is not known yet.</summary>
    LibraryNotReady,

    /// <summary>The model is not a LoRA (a checkpoint, a VAE, …): Studio downloads LoRAs for now (#46 lifts it).</summary>
    NotALora,
}

/// <summary>
/// <see cref="ICivitaiOffers.RequestsAsync"/> refused to make requests (review round 1 of #44): the model is not a LoRA, or
/// what is installed is not known. The message is the sentence for the user.
/// </summary>
public sealed class OfferRefusedException(OfferProblem problem, string message) : InvalidOperationException(message)
{
    public OfferProblem Problem { get; } = problem;
}

/// <summary>An offer, or why there is none.</summary>
/// <param name="Text">The problem's sentence; null without one.</param>
/// <param name="RetryAfter">For <see cref="OfferProblem.TryLater"/>: the wait Civitai asked for, when it said.</param>
public sealed record OfferAnswer(ModelOffer? Offer, OfferProblem Problem, string? Text, TimeSpan? RetryAfter = null);

/// <summary>What Civitai offers for a link, and the download requests for what the user ticked.</summary>
public interface ICivitaiOffers
{
    /// <summary>True for a text that is a link to a Civitai model (with or without a version). Images and bare numbers are not, in this issue.</summary>
    bool IsModelLink(string text);

    Task<OfferAnswer> FindAsync(string link, CancellationToken ct = default);

    /// <summary>
    /// The requests for the chosen versions, in the offer's order, to the folder the settings name (or
    /// <paramref name="folder"/>, another the user picked), sorted into subfolders unless <paramref name="sort"/> is false.
    /// A version without a file is left out. Throws <see cref="InvalidOperationException"/> when no LoRA folder is set.
    /// </summary>
    Task<IReadOnlyList<DownloadRequest>> RequestsAsync(
        ModelOffer offer, IReadOnlyCollection<int> versionIds, string? folder, bool sort, string askedBy, CancellationToken ct = default);

    /// <summary>Where a version would go by the settings; null when no LoRA folder is set.</summary>
    Task<string?> TargetDirectoryAsync(ModelOffer offer, VersionOffer version, string? folder, bool sort, CancellationToken ct = default);

    /// <summary>
    /// The offer for a model a search already has (Browse Civitai, #44): no call to Civitai. What is installed is the
    /// caller's snapshot; what is in the queue is the queue's now. <paramref name="linkedVersionId"/> is the version a link
    /// named; null or one the model does not list means the newest.
    /// </summary>
    ModelOffer OfferFor(CivitaiModel model, InstalledLoras installed, int? linkedVersionId = null);

    /// <summary>
    /// An offer a page handed over, judged again by what is installed and queued now, without a call to Civitai; the
    /// problem <see cref="OfferProblem.LibraryNotReady"/> while the library is not open, never "nothing installed".
    /// </summary>
    Task<OfferAnswer> RefreshAsync(ModelOffer offer, CancellationToken ct = default);
}
