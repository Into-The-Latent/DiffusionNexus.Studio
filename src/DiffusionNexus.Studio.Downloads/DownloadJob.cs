namespace DiffusionNexus.Studio.Downloads;

/// <summary>
/// What a downloaded file is, so the queue knows which handler takes it when it has arrived. The list of downloads stores
/// the name: new kinds are appended, never renamed. The four behind <see cref="Lora"/> are models (#46,
/// <see cref="Models.ModelKinds"/>): a file in a subfolder of the model folder, with no library entry.
/// </summary>
public enum DownloadKind
{
    Lora,
    Checkpoint,
    DiffusionModel,
    Vae,
    TextEncoder,

    /// <summary>
    /// A file one of Studio's own tools works with (#82: the Gallery's tagger), in Studio's data folder. No model of the user's: no dialog offers
    /// the kind, and none of his folders gets such a file.
    /// </summary>
    StudioTool,
}

/// <summary>Which key the transfer may send. The key itself is read when the transfer starts, never kept with the job.</summary>
public enum DownloadAuth
{
    None,
    Civitai,
    HuggingFace,
}

public enum DownloadState
{
    Queued,
    Running,
    Paused,
    Failed,
    Done,
}

/// <summary>Why a job failed; each has its sentence in <see cref="DownloadFailure"/>.</summary>
public enum DownloadFailureKind
{
    None,
    NeedsKey,
    Refused,
    Gone,
    NoSpace,
    FolderUnusable,
    Connection,
    Damaged,
    Other,
}

/// <summary>What a page hands over: one file. Plain data: it is kept in the queue's file, so it never holds a key.</summary>
public sealed record DownloadRequest
{
    /// <summary>What makes two requests the same download ("civitai:file:123").</summary>
    public required string Key { get; init; }

    /// <summary>The name the panel shows ("Plastic Toy World").</summary>
    public required string Title { get; init; }

    /// <summary>The line under it ("v2.0 · Krea 2").</summary>
    public required string Detail { get; init; }

    public required DownloadKind Kind { get; init; }

    public required string Url { get; init; }

    public DownloadAuth Auth { get; init; }

    /// <summary>The file's name as the source names it; the queue makes it safe (<see cref="DownloadNames.Safe"/>).</summary>
    public required string FileName { get; init; }

    public required string TargetDirectory { get; init; }

    public long? SizeBytes { get; init; }

    /// <summary>The SHA-256 the file must have, any case; null when the source names none.</summary>
    public string? Sha256 { get; init; }

    /// <summary>The Civitai version id: <c>{stem}_{suffix}{ext}</c> when the name is taken by another file.</summary>
    public string? CollisionSuffix { get; init; }

    /// <summary>Who asked: "a link", later "Browse", "Recipe", …</summary>
    public required string AskedBy { get; init; }

    public string? PictureUrl { get; init; }

    /// <summary>Whether SFW mode hides the job (its picture, and the job itself in the panel).</summary>
    public bool IsNsfw { get; init; }

    /// <summary>
    /// The kind handler's own JSON (for a LoRA: a <c>LoraToAdd</c>). Never a key. Dropped once the job is done and handed
    /// over, so the list does not carry every description and prompt for ever.
    /// </summary>
    public string? Payload { get; init; }

    /// <summary>The Civitai page (model id) the file belongs to, when it comes from Civitai: kept when the payload goes.</summary>
    public int? CivitaiModelId { get; init; }
}

/// <summary>One file in the queue, as it stands.</summary>
/// <param name="FinalPath">
/// The file's path once the queue chose its name (before the transfer starts). The file is there under that name only
/// when the job is <see cref="DownloadState.Done"/>; until then its bytes are in a part beside it.
/// </param>
public sealed record DownloadJob(
    Guid Id,
    DownloadRequest Request,
    DownloadState State,
    long BytesDone,
    long? BytesTotal,
    double BytesPerSecond,
    DownloadFailureKind Failure,
    string? Message,
    string? FinalPath,
    DateTimeOffset AddedAt,
    DateTimeOffset? FinishedAt)
{
    /// <summary>
    /// Done, but the handler answered a sentence or threw: the file is not where it belongs yet (a LoRA not in the library).
    /// It is tried again when asked (<see cref="IDownloads.RetryArrivalAsync"/>), when the library opens, and at the next start.
    /// </summary>
    public bool HandOverOpen { get; init; }

    /// <summary>
    /// Its file has arrived and its handler is at work on it (a LoRA going into the library): not a transfer. It holds no
    /// transfer slot, cannot be paused, and a removal waits for it and deletes nothing.
    /// </summary>
    public bool HandingOver { get; init; }

    /// <summary>
    /// At the start: a complete file under its name is being checked (size, hash) to be its own. Shown as "Checking the file",
    /// neither running nor being added; it holds no slot (<see cref="HandingOver"/> is set too) and may go back to downloading.
    /// </summary>
    public bool Checking { get; init; }

    /// <summary>
    /// The size of the file the job left at <see cref="FinalPath"/> when it arrived; null when it could not be read (or the
    /// list is older). A file there of another size is not this job's: the path alone never ties a job to a file.
    /// </summary>
    public long? FileSize { get; init; }

    /// <summary>The SHA-256 of that file when one was checked (upper-case hex); null when none was.</summary>
    public string? FileSha256 { get; init; }
}

/// <summary>The whole queue at one moment.</summary>
/// <param name="Jobs">In the order they were added.</param>
/// <param name="AllPaused">"Pause all" holds until "Continue all"; jobs added meanwhile wait.</param>
/// <param name="Notice">A sentence for the panel about the list itself (it could not be read); null otherwise.</param>
public sealed record DownloadsSnapshot(IReadOnlyList<DownloadJob> Jobs, bool AllPaused, string? Notice = null)
{
    public static DownloadsSnapshot Empty { get; } = new([], false);
}

/// <summary>
/// The one way in for downloads: every page hands its files over here and follows them through <see cref="Current"/>.
/// Nothing else opens a connection for a file, writes a downloaded file or keeps a list of downloads.
/// </summary>
public interface IDownloads
{
    /// <summary>Safe from any thread; jobs in the order they were added.</summary>
    DownloadsSnapshot Current { get; }

    /// <summary>A job was added, removed or changed its state. Raised on any thread.</summary>
    event Action? Changed;

    /// <summary>Bytes moved; at most twice a second. Raised on any thread.</summary>
    event Action? Progressed;

    /// <summary>Once, at app start: reads the list, and goes on with what was running. A second call gets the first's task.</summary>
    Task StartAsync(CancellationToken ct = default);

    /// <summary>
    /// Queues the files; they begin at once, up to the setting's number at a time. A request whose key belongs to a job
    /// that is not done returns that job (a failed one is queued again); one whose file is done and still there returns
    /// the done job. The answer has one job per request, in order.
    /// </summary>
    Task<IReadOnlyList<DownloadJob>> AddAsync(IReadOnlyList<DownloadRequest> requests, CancellationToken ct = default);

    /// <summary>Stops the transfer and keeps what has arrived.</summary>
    void Pause(Guid id);

    /// <summary>A paused or failed job is queued again ("Continue", "Try again").</summary>
    void Resume(Guid id);

    void PauseAll();

    void ResumeAll();

    /// <summary>Cancels a running job, deletes its part and forgets it. A done job's file stays.</summary>
    Task RemoveAsync(Guid id, CancellationToken ct = default);

    /// <summary>Forgets the done jobs whose hand-over succeeded; their files stay. One whose hand-over is open stays listed.</summary>
    Task ClearFinishedAsync(CancellationToken ct = default);

    /// <summary>Hands a done job's file to its handler again ("Add it to the library"); nothing when its hand-over is not open.</summary>
    Task RetryArrivalAsync(Guid id, CancellationToken ct = default);
}

/// <summary>What happens to a file of one kind once it has arrived.</summary>
public interface IDownloadKindHandler
{
    DownloadKind Kind { get; }

    /// <summary>
    /// The file is at its final place. Returns a sentence when something is left to say ("Saved, but its details could
    /// not be stored: …"), null otherwise; a job with a sentence is handed over again at the next start. Should not
    /// throw; when it does, the job is still done and its message says so.
    /// </summary>
    Task<string?> ArrivedAsync(DownloadJob job, string finalPath, string? sha256, CancellationToken ct);
}
