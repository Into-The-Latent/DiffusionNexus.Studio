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
public sealed record VersionOffer(int VersionId, string Name, string? BaseModel, long? SizeBytes, OfferState State, DateTimeOffset? FreeAt, string FileName)
{
    /// <summary>
    /// The version's files to choose from (#46), the primary first; for a LoRA only its primary file. Empty for
    /// <see cref="OfferState.NoFile"/>. The version's own state, size and file name are its primary file's.
    /// </summary>
    public IReadOnlyList<FileOffer> Files { get; init; } = [];

    /// <summary>
    /// For a model (#54): the kind proposed for this version's own file, judged with this version's own base model; null for a
    /// LoRA or when none can be told. A page can hold versions of two families (SDXL and Flux), so it can differ from
    /// <see cref="ModelOffer.ProposedKind"/>, which is the newest version's.
    /// </summary>
    public DownloadKind? ProposedKind { get; init; }
}

/// <summary>One downloadable file of a version (models may have several: fp8, fp16, GGUF; #46).</summary>
/// <param name="SizeBytes">Its size; null when Civitai names none.</param>
/// <param name="Label">
/// What tells the files apart, from Civitai's file details ("fp16 · pruned · SafeTensor"); parts that are missing are left
/// out; may be empty.
/// </param>
/// <param name="State">For a model's file: Installed when the queue holds a finished download of it, InQueue while it
/// downloads, else its version's state.</param>
public sealed record FileOffer(int FileId, string Name, long? SizeBytes, string Label, OfferState State, bool IsPrimary)
{
    /// <summary>
    /// For a model's file (#54): the kind proposed for this file; its version's own file proposes the version's kind, another
    /// file may differ (a GGUF beside a checkpoint is a diffusion model). Null for a LoRA or when none can be told.
    /// </summary>
    public DownloadKind? ProposedKind { get; init; }
}

/// <summary>A Civitai page, as the download dialog shows it.</summary>
/// <param name="Type">Civitai's word for the type ("LORA", "Checkpoint", …).</param>
/// <param name="Category">The folder name of its category, from its tags as the old app derives it; null when none.</param>
/// <param name="PictureUrl">The page's picture for NSFW mode (a small one); null when it has none.</param>
/// <param name="SafePictureUrl">The picture SFW mode may show; null when the page has none that is safe.</param>
/// <param name="Versions">Newest first.</param>
/// <param name="LinkedVersionId">The version the dialog ticks first: the link's, else the newest.</param>
/// <param name="IsLora">Whether it is a LoRA (LORA, LoCon, DoRA); a model Studio downloads is <see cref="IsModel"/> (#46).</param>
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

    /// <summary>What the page is to Studio (#46): a LoRA, a model it downloads (Checkpoint, VAE), or neither.</summary>
    public bool IsModel { get; init; }

    /// <summary>
    /// The kind proposed for the newest version's own file (of the newest version that has one); null for a LoRA or when none
    /// can be told. The cards, Browse's one click and the dialog of several use it; each version and file has its own
    /// (<see cref="VersionOffer.ProposedKind"/>, <see cref="FileOffer.ProposedKind"/>, #54).
    /// </summary>
    public DownloadKind? ProposedKind { get; init; }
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

    /// <summary>
    /// The page is neither a LoRA nor a model Studio downloads (a textual inversion, …; #46 took checkpoints and VAEs in), or
    /// a model's kind was not chosen. The name stays from #43.
    /// </summary>
    NotALora,

    /// <summary>The one version asked for is already in the library (review round 2 of #44): it is never downloaded again.</summary>
    AlreadyInstalled,
}

/// <summary>
/// <see cref="ICivitaiOffers.RequestsAsync(ModelOffer, IReadOnlyCollection{int}, TargetChoice, string, CancellationToken)"/>
/// refused to make requests (review round 1 of #44): the model is not a LoRA, what is installed is not known, or the one
/// version asked for is installed. The message is the sentence for the user.
/// </summary>
public sealed class OfferRefusedException(OfferProblem problem, string message) : InvalidOperationException(message)
{
    public OfferProblem Problem { get; } = problem;
}

/// <summary>An offer, or why there is none.</summary>
/// <param name="Text">The problem's sentence; null without one.</param>
/// <param name="RetryAfter">For <see cref="OfferProblem.TryLater"/>: the wait Civitai asked for, when it said.</param>
public sealed record OfferAnswer(ModelOffer? Offer, OfferProblem Problem, string? Text, TimeSpan? RetryAfter = null);

/// <summary>One model's versions to make requests for (the dialog of several asks for many models at once).</summary>
public sealed record OfferPick(ModelOffer Offer, IReadOnlyCollection<int> VersionIds)
{
    /// <summary>The files chosen, of the picked versions (#46); null = each version's primary file. Ignored for a LoRA.</summary>
    public IReadOnlyCollection<int>? FileIds { get; init; }

    /// <summary>
    /// The kind the user chose for a model's files (#46); null = each file's own proposal (<see cref="FileOffer.ProposedKind"/>,
    /// #54), and a file without one refuses the call. Ignored for a LoRA.
    /// </summary>
    public DownloadKind? Kind { get; init; }

    /// <summary>
    /// For a LoRA: the file of the version that has this SHA-256, when it has one; else the primary file (#617 of the old
    /// app: a republished file need not be the primary one). The waitlist names the file it followed (#47). Ignored for a
    /// model.
    /// </summary>
    public string? Sha256 { get; init; }
}

/// <summary>A version that was asked for and is already in the library, so no request was made for it.</summary>
/// <param name="Text">"{name} {version} is already in your library."</param>
public sealed record InstalledVersion(int ModelId, int VersionId, string Text)
{
    /// <summary>A model's file that was refused (review round 2 of #46); null for a LoRA, whose version is refused whole.</summary>
    public int? FileId { get; init; }
}

/// <summary>
/// The requests made, and the versions asked for that the library already has (review round 2 of #44). The caller adds
/// only <see cref="Requests"/>, and says which were left out: a count shown before must equal what was added.
/// </summary>
public sealed record OfferRequests(IReadOnlyList<DownloadRequest> Requests, IReadOnlyList<InstalledVersion> AlreadyInstalled);

/// <summary>What Civitai offers for a link, and the download requests for what the user ticked.</summary>
public interface ICivitaiOffers
{
    /// <summary>
    /// True for a text that is a link to a Civitai model (with or without a version). A bare number is not; nor is a picture
    /// link, which opens its recipe instead (#48).
    /// </summary>
    bool IsModelLink(string text);

    Task<OfferAnswer> FindAsync(string link, CancellationToken ct = default);

    /// <summary>
    /// The offer for a Civitai model page by its id (the LoRA Viewer, #45): the same answers as for a link. No version is
    /// linked (<see cref="ModelOffer.LinkedVersionId"/> is the newest); an id of 0 or less is <see cref="OfferProblem.NotFound"/>.
    /// </summary>
    Task<OfferAnswer> FindAsync(int modelId, CancellationToken ct = default);

    /// <summary>
    /// The requests for the chosen versions, in the offer's order, to where <paramref name="target"/> says (#71): as the
    /// settings have it, exactly into a folder, or below one with the choice's own two subfolder ticks.
    /// A version without a file is left out. Throws <see cref="InvalidOperationException"/> when no LoRA folder is set and
    /// the choice names none.
    /// A model's pick (#46) goes, file by file, to its kind's subfolder of the model folder or of the folder the choice is
    /// below, or exactly into the choice's folder (<see cref="Models.ModelKinds.TargetDirectory"/>); the kind is the pick's,
    /// else the file's own proposal (#54). The ticks are ignored for it, and a file whose download the queue holds finished
    /// counts as installed. Without a model folder it throws "No model folder is set.".
    /// What is installed is read here, fresh (review round 2 of #44): a version the library has is never asked for. For
    /// the one version asked for that is <see cref="OfferRefusedException"/> with <see cref="OfferProblem.AlreadyInstalled"/>;
    /// of several, the installed ones are left out and listed in <see cref="OfferRequests.AlreadyInstalled"/>.
    /// </summary>
    Task<OfferRequests> RequestsAsync(
        ModelOffer offer, IReadOnlyCollection<int> versionIds, TargetChoice target, string askedBy, CancellationToken ct = default);

    /// <summary>
    /// The requests of several models with one read of the library (review round 2 of #44): the same rules as for one
    /// model, the picks in their order. One version asked for in all is refused as for one model.
    /// </summary>
    Task<OfferRequests> RequestsAsync(IReadOnlyList<OfferPick> picks, TargetChoice target, string askedBy, CancellationToken ct = default);

    /// <summary>Where a LoRA's version would go; null when no LoRA folder is set and <paramref name="target"/> names none.</summary>
    Task<string?> TargetDirectoryAsync(ModelOffer offer, VersionOffer version, TargetChoice target, CancellationToken ct = default);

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

    /// <summary>
    /// Several offers judged again with one read of the library (review round 2 of #44): one answer per offer, in their
    /// order; while the library is not open every answer is <see cref="OfferProblem.LibraryNotReady"/>.
    /// </summary>
    Task<IReadOnlyList<OfferAnswer>> RefreshAsync(IReadOnlyList<ModelOffer> offers, CancellationToken ct = default);
}
