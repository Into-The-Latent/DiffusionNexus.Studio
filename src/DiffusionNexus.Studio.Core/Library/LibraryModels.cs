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

    /// <summary>The old models are being brought over, a batch at a time.</summary>
    ImportingLoras,

    /// <summary>The old settings are being brought over, into keys that are still absent.</summary>
    ImportingSettings,

    Completed,

    /// <summary>The run stopped on an error; the batches saved before it stay.</summary>
    Failed,

    /// <summary>The user cancelled; the batches saved before it stay.</summary>
    Cancelled,
}

/// <summary>The state of the import that the pages show.</summary>
/// <param name="Phase">Where the run stands.</param>
/// <param name="Done">Old models processed so far: added plus skipped.</param>
/// <param name="Total">The old database's models (every type); 0 until the copy is read.</param>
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
/// <param name="Outcome">"Completed", "Failed" or "Cancelled".</param>
/// <param name="Error">Why a run failed; null otherwise.</param>
/// <param name="SettingsWritten">The settings keys the run wrote; empty when it wrote none.</param>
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
    IReadOnlyList<string> SettingsWritten);
