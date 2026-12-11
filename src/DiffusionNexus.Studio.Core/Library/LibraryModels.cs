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
