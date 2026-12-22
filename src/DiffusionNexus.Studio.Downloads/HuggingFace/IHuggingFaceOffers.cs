namespace DiffusionNexus.Studio.Downloads.HuggingFace;

/// <summary>Why a Hugging Face link offers no file.</summary>
public enum HuggingFaceProblem
{
    None,

    /// <summary>The link names no file (a repository, a folder): nothing is asked.</summary>
    NotAFile,
    NotFound,

    /// <summary>The file needs an account that accepted its terms (401 or 403): its page is named.</summary>
    NeedsAgreement,
    Failed,
}

/// <summary>A file a Hugging Face link names, as its one HEAD request described it (#46).</summary>
/// <param name="SizeBytes">From the answer's headers; null when they name none.</param>
/// <param name="Sha256">The file's SHA-256 when the answer names one (LFS files); null otherwise.</param>
/// <param name="ProposedKind">The kind proposed from its path and name (<see cref="Models.ModelKindGuess.FromFile"/>); null when none can be told.</param>
public sealed record HuggingFaceOffer(HuggingFaceFile File, long? SizeBytes, string? Sha256, DownloadKind? ProposedKind);

/// <summary>An offer, or why there is none.</summary>
/// <param name="Text">The problem's sentence; null without one.</param>
/// <param name="PageUrl">For <see cref="HuggingFaceProblem.NeedsAgreement"/>: the repository's page.</param>
public sealed record HuggingFaceAnswer(HuggingFaceOffer? Offer, HuggingFaceProblem Problem, string? Text, string? PageUrl = null);

/// <summary>
/// What a pasted Hugging Face link offers, and its download request (#46). One file per link: a repository or a folder
/// gets a sentence. Besides the transfer, this is the one place that asks Hugging Face.
/// </summary>
public interface IHuggingFaceOffers
{
    /// <summary>Any link to huggingface.co (a file or not). Asks nothing.</summary>
    bool IsLink(string text);

    /// <summary>
    /// The key of the file's download request (<c>hf:{repository}@{revision}:{path}</c>), made here alone, so the dialog can
    /// find the file in the queue (review round 1 of #46).
    /// </summary>
    string KeyOf(HuggingFaceFile file);

    /// <summary>
    /// One HEAD request for the file, not followed to where it redirects, with the Hugging Face key only when one is set.
    /// Never throws but the caller's cancel.
    /// </summary>
    Task<HuggingFaceAnswer> FindAsync(string link, CancellationToken ct = default);

    /// <summary>
    /// The request for the file as the kind chosen, to where <paramref name="target"/> says for a model
    /// (<see cref="Models.ModelKinds.TargetDirectory"/>). Throws InvalidOperationException("No model folder is set.") when
    /// none is set and the choice names none, and ArgumentException for a kind that is not a model.
    /// </summary>
    Task<DownloadRequest> RequestAsync(HuggingFaceOffer offer, DownloadKind kind, TargetChoice target, string askedBy, CancellationToken ct = default);
}
