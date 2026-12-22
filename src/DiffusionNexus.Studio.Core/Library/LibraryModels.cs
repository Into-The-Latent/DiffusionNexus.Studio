namespace DiffusionNexus.Studio.Core.Library;

/// <summary>What a look at the old app's database found.</summary>
public enum LegacyProbeOutcome
{
    /// <summary>A database the import can read; the counts say what it holds.</summary>
    Found,

    /// <summary>No file at the path.</summary>
    NotFound,

    /// <summary>A column the import reads is missing: the old app has not updated its database yet.</summary>
    TooOld,

    /// <summary>The file could not be read as a database; the message says why.</summary>
    Unreadable,
}

/// <summary>The answer of a look at the old app's database, before anything is imported.</summary>
/// <param name="Outcome">What was found.</param>
/// <param name="Path">The file that was looked at.</param>
/// <param name="LoraCount">The old app's models (every type); 0 unless <see cref="LegacyProbeOutcome.Found"/>.</param>
/// <param name="PictureCount">The old app's preview pictures; 0 unless <see cref="LegacyProbeOutcome.Found"/>.</param>
/// <param name="Message">
/// Why the file is <see cref="LegacyProbeOutcome.Unreadable"/>, or which columns make it
/// <see cref="LegacyProbeOutcome.TooOld"/>; null otherwise.
/// </param>
public sealed record LegacyProbe(LegacyProbeOutcome Outcome, string Path, int LoraCount, int PictureCount, string? Message);

/// <summary>Where the import from the old app stands, in the order a run moves through it.</summary>
public enum ImportPhase
{
    /// <summary>No import has run since Studio started.</summary>
    Idle,

    /// <summary>The old database is being copied; nothing is read from it until the copy is done.</summary>
    CopyingDatabase,

    /// <summary>
    /// The old settings are being brought over, into keys that are still absent. Before the models, so the cards shown
    /// while they come in already follow the imported LoRA folders.
    /// </summary>
    ImportingSettings,

    /// <summary>The old models are being brought over, a batch at a time.</summary>
    ImportingLoras,

    /// <summary>What the old app knows about the gallery's pictures is being brought over (#75), a batch at a time.</summary>
    ImportingGalleryRatings,

    Completed,

    /// <summary>The run stopped on an error; the batches saved before it stay.</summary>
    Failed,

    /// <summary>The user cancelled; the batches saved before it stay.</summary>
    Cancelled,
}

/// <summary>The state of the import that the pages show.</summary>
/// <param name="Phase">Where the run stands.</param>
/// <param name="Done">
/// Old models processed so far: added plus skipped. While <see cref="ImportPhase.ImportingGalleryRatings"/>, rated pictures.
/// </param>
/// <param name="Total">The old database's models (every type), or its rated pictures; 0 until the copy is read.</param>
/// <param name="Message">The error of a <see cref="ImportPhase.Failed"/> run; null otherwise.</param>
public sealed record ImportProgress(ImportPhase Phase, int Done, int Total, string? Message);

/// <summary>What one import run did: a row of Studio's <c>LegacyImports</c> table.</summary>
/// <param name="StartedAt">When the run started.</param>
/// <param name="FinishedAt">When it ended; null for a run that never got to the end.</param>
/// <param name="SourcePath">The old app's database it read from.</param>
/// <param name="Added">Old models added (every type, not only LoRAs).</param>
/// <param name="Skipped">Old models skipped because Studio already had them.</param>
/// <param name="Pictures">Picture rows added.</param>
/// <param name="Thumbnails">Thumbnail files written.</param>
/// <param name="Outcome">One of <see cref="ImportOutcomes"/>.</param>
/// <param name="Error">Why a run failed; null otherwise.</param>
/// <param name="SettingsWritten">The settings keys the run wrote; empty when it wrote none.</param>
/// <param name="GalleryRatings">Ratings of gallery pictures added (#75).</param>
public sealed record ImportRunSummary(
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt,
    string SourcePath,
    int Added,
    int Skipped,
    int Pictures,
    int Thumbnails,
    string Outcome,
    string? Error,
    IReadOnlyList<string> SettingsWritten,
    int GalleryRatings = 0);

/// <summary>The words <see cref="ImportRunSummary.Outcome"/> holds: how a run ended. Stored as they are in the import log.</summary>
public static class ImportOutcomes
{
    /// <summary>The run went to the end.</summary>
    public const string Completed = "Completed";

    /// <summary>The run stopped on an error; <see cref="ImportRunSummary.Error"/> says which.</summary>
    public const string Failed = "Failed";

    /// <summary>The user cancelled the run.</summary>
    public const string Cancelled = "Cancelled";
}

/// <summary>
/// One tile of the LoRA Viewer: one Civitai model page (or one model without a page) in one LoRA folder. A class,
/// not a record: <see cref="Equals(object?)"/> compares <see cref="Key"/> only, so the selection keeps the same LoRA
/// across reloads although the other values may have changed.
/// </summary>
public sealed class LoraCard : IEquatable<LoraCard>
{
    /// <summary><c>page:&lt;Civitai page id&gt;|&lt;folder&gt;</c> or <c>model:&lt;Studio model id&gt;|&lt;folder&gt;</c>, the folder lower case.</summary>
    public required string Key { get; init; }

    /// <summary>Studio's model rows the card groups, in ascending order.</summary>
    public required IReadOnlyList<int> ModelIds { get; init; }

    public required string Name { get; init; }

    /// <summary>The distinct base models of the installed versions; empty or <c>???</c> is "Unknown".</summary>
    public required IReadOnlyList<string> BaseModels { get; init; }

    /// <summary>The shown version's primary picture; null when it has none.</summary>
    public int? PictureId { get; init; }

    /// <summary>
    /// The picture's version token for its URL (<see cref="LibraryImageUrls"/>): another picture behind the same
    /// <see cref="PictureId"/> has another token. Null exactly when <see cref="PictureId"/> is null.
    /// </summary>
    public string? PictureVersion { get; init; }

    /// <summary>Width / height of the picture; 1 when there is none or a dimension is missing.</summary>
    public double PictureAspectRatio { get; init; } = 1.0;

    /// <summary>
    /// The picture SFW mode shows (owner's decision, 2026-12-11): the first safe still of the shown version, else its
    /// first safe picture (a video shows its poster), else the same through the other installed versions, newest first.
    /// Null when no installed version has a safe picture: the tile shows "No preview", never an NSFW picture. The same
    /// as <see cref="PictureId"/> when that one is safe. <see cref="PictureId"/> stays what NSFW mode shows.
    /// </summary>
    public int? SafePictureId { get; init; }

    /// <summary>The safe picture's version token (<see cref="LibraryImageUrls"/>). Null exactly when <see cref="SafePictureId"/> is null.</summary>
    public string? SafePictureVersion { get; init; }

    /// <summary>Width / height of the safe picture; 1 when there is none or a dimension is missing.</summary>
    public double SafePictureAspectRatio { get; init; } = 1.0;

    /// <summary>The shown version's trigger words, in their order.</summary>
    public required IReadOnlyList<string> TriggerWords { get; init; }

    /// <summary>The primary file's name without its extension.</summary>
    public required string FileName { get; init; }

    /// <summary>The primary file's full path.</summary>
    public required string FilePath { get; init; }

    /// <summary>The LoRA folder as configured, without a trailing separator; empty when no folders are configured.</summary>
    public required string FolderPath { get; init; }

    public int? CivitaiPageId { get; init; }

    /// <summary>The shown version's Civitai ID.</summary>
    public int? CivitaiVersionId { get; init; }

    /// <summary>The oldest <c>CreatedAt</c> of the card's model rows.</summary>
    public DateTimeOffset AddedAt { get; init; }

    /// <summary>When the shown version was published on Civitai.</summary>
    public DateTimeOffset? PublishedAt { get; init; }

    /// <summary>How many distinct versions are installed in this folder.</summary>
    public int VersionCount { get; init; }

    /// <summary>Required: the default verdict means "shown", so a card built without one would fail open.</summary>
    public required NsfwVerdict Verdict { get; init; }

    /// <summary>Whether SFW mode hides the card (<see cref="NsfwVerdict.IsHidden"/>).</summary>
    public bool IsNsfw => Verdict.IsHidden;

    public bool Equals(LoraCard? other) => other is not null && string.Equals(Key, other.Key, StringComparison.Ordinal);

    public override bool Equals(object? obj) => Equals(obj as LoraCard);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Key);
}

/// <summary>The read-only detail of one card: the LoRA and every version of its model rows.</summary>
/// <param name="Name">The name of the card's primary model row.</param>
/// <param name="Creator">The primary row's creator; null when unknown.</param>
/// <param name="Type">The model type's name (<c>LORA</c>, <c>LoCon</c>, …).</param>
/// <param name="BaseModels">The distinct base models of the installed versions, as on the card.</param>
/// <param name="Tags">The distinct tag names of the card's model rows.</param>
/// <param name="Versions">Installed versions first, then the newest first.</param>
public sealed record LoraDetail(
    string Name,
    string? Creator,
    string Type,
    IReadOnlyList<string> BaseModels,
    IReadOnlyList<string> Tags,
    IReadOnlyList<LoraVersionDetail> Versions);

/// <summary>One version in the detail view.</summary>
/// <param name="Id">Studio's version ID.</param>
/// <param name="Name">The version's name.</param>
/// <param name="BaseModel">The base model as Civitai spells it; null when unknown.</param>
/// <param name="IsInstalled">Whether the version has a file in the card's folder.</param>
/// <param name="Files">The version's file rows.</param>
/// <param name="TriggerWords">The trigger words, in their order.</param>
/// <param name="DescriptionText">The description as plain text, never HTML.</param>
/// <param name="Pictures">The preview pictures, in their order.</param>
public sealed record LoraVersionDetail(
    int Id,
    string Name,
    string? BaseModel,
    bool IsInstalled,
    IReadOnlyList<LoraFileDetail> Files,
    IReadOnlyList<string> TriggerWords,
    string DescriptionText,
    IReadOnlyList<LoraPictureDetail> Pictures);

/// <summary>One file of a version.</summary>
/// <param name="Name">The file name.</param>
/// <param name="SizeBytes">The size; null when unknown.</param>
/// <param name="Path">Where it lies on disk; null when it has no local path.</param>
/// <param name="HashPrefix">The first 10 characters of the SHA-256; null when there is none.</param>
public sealed record LoraFileDetail(string Name, long? SizeBytes, string? Path, string? HashPrefix);

/// <summary>One preview picture of a version, with what the image viewer's generation panel shows.</summary>
/// <param name="Id">The picture's ID for <c>/library/images/{id}</c>.</param>
/// <param name="AspectRatio">Width / height; 1 when a dimension is missing.</param>
/// <param name="IsNsfw">Whether SFW mode hides it, judged in its version's context.</param>
/// <param name="IsVideo">Whether it is a video.</param>
/// <param name="Version">The picture's version token for its URL (<see cref="LibraryImageUrls"/>).</param>
public sealed record LoraPictureDetail(
    int Id,
    double AspectRatio,
    bool IsNsfw,
    bool IsVideo,
    string? Prompt,
    string? NegativePrompt,
    string? Model,
    long? Seed,
    int? Width,
    int? Height,
    string Version);

/// <summary>A LoRA file the last check found gone from disk: one row of the missing-files list.</summary>
/// <param name="FileId">The file row's ID, for the removal.</param>
/// <param name="LoraName">The name of the file's model.</param>
/// <param name="FileName">The file's name on disk.</param>
/// <param name="Folder">The folder it was in.</param>
/// <param name="LastCheckedAt">When the check last looked.</param>
/// <param name="IsNsfw">Whether SFW mode hides the row: its LoRA's verdict.</param>
/// <param name="OnUnreachableDrive">
/// Whether the file's drive or share cannot be reached right now: the file may well be there, so the row cannot be
/// removed (<see cref="RemoveResult.Unreachable"/>).
/// </param>
public sealed record MissingFile(
    int FileId,
    string LoraName,
    string FileName,
    string Folder,
    DateTimeOffset? LastCheckedAt,
    bool IsNsfw,
    bool OnUnreachableDrive);

/// <summary>Where the picture endpoint can get one picture from; it checks itself whether the files exist.</summary>
/// <param name="ThumbnailFilePath">The thumbnail file in the cache folder; null when there is none.</param>
/// <param name="LocalFilePath">The local preview of a <c>file://</c> picture; null otherwise.</param>
/// <param name="WebUrl">The picture's web URL; null when it is not a web picture.</param>
/// <param name="IsVideo">Whether it is a video.</param>
/// <param name="Version">
/// The row's version token now (<see cref="LibraryImageUrls"/>): an answer is cached for good only when the request
/// names this one.
/// </param>
public sealed record PictureSource(string? ThumbnailFilePath, string? LocalFilePath, string? WebUrl, bool IsVideo, string Version);

/// <summary>What a removal of missing files did.</summary>
/// <param name="Removed">File rows removed from the library.</param>
/// <param name="CameBack">Files that exist on disk again, so they were kept and marked valid.</param>
/// <param name="Unreachable">Files on a drive or share that cannot be reached right now: kept, their flags unchanged.</param>
public sealed record RemoveResult(int Removed, int CameBack, int Unreachable);
