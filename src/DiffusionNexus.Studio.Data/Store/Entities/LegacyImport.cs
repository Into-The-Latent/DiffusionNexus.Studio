namespace DiffusionNexus.Studio.Data.Store.Entities;

/// <summary>One run of the import from the old app, for the Settings section.</summary>
internal sealed class LegacyImport
{
    public int Id { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    /// <summary>Null while the run is still going (or when it never got to the end).</summary>
    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary>The old app's database the run read from.</summary>
    public string SourcePath { get; set; } = string.Empty;

    /// <summary>LoRAs added.</summary>
    public int Added { get; set; }

    /// <summary>LoRAs skipped because they were already there.</summary>
    public int Skipped { get; set; }

    /// <summary>Picture rows written.</summary>
    public int Pictures { get; set; }

    /// <summary>Thumbnail files written.</summary>
    public int Thumbnails { get; set; }

    /// <summary>Ratings of gallery pictures added (#75); 0 for the runs before there were any.</summary>
    public int GalleryChecks { get; set; }

    /// <summary>One of <see cref="Core.Library.ImportOutcomes"/>.</summary>
    public string Outcome { get; set; } = string.Empty;

    /// <summary>The error message of a failed run.</summary>
    public string? Error { get; set; }

    /// <summary>The settings keys the run wrote, joined with ","; null when it wrote none.</summary>
    public string? SettingsWritten { get; set; }
}
