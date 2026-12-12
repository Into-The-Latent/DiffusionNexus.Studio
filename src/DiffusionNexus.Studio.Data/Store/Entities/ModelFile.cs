namespace DiffusionNexus.Studio.Data.Store.Entities;

/// <summary>A file of a model version (fp16, fp32, pruned, …), and where it lies on disk.</summary>
/// <remarks>The old app's <c>SizeKB</c> is not copied: <see cref="FileSizeBytes"/> is the size.</remarks>
internal sealed class ModelFile
{
    public int Id { get; set; }

    /// <summary>Civitai file ID.</summary>
    public int? CivitaiId { get; set; }

    public int ModelVersionId { get; set; }

    public string FileName { get; set; } = string.Empty;

    /// <summary>Size in bytes, for exact matching when files are moved.</summary>
    public long? FileSizeBytes { get; set; }

    /// <summary>Civitai's file type ("Model", "Training Data", …).</summary>
    public string FileType { get; set; } = "Model";

    public bool IsPrimary { get; set; }

    public FileFormat Format { get; set; } = FileFormat.Unknown;

    public FilePrecision Precision { get; set; } = FilePrecision.Unknown;

    public FileSizeType SizeType { get; set; } = FileSizeType.Unknown;

    public string? DownloadUrl { get; set; }

    public ScanResult PickleScanResult { get; set; } = ScanResult.Pending;

    public string? PickleScanMessage { get; set; }

    public ScanResult VirusScanResult { get; set; } = ScanResult.Pending;

    public DateTimeOffset? ScannedAt { get; set; }

    public string? HashAutoV1 { get; set; }

    public string? HashAutoV2 { get; set; }

    /// <summary>Always stored lower case (a value converter), so a hash compares the same however it was spelled.</summary>
    public string? HashSHA256 { get; set; }

    public string? HashCRC32 { get; set; }

    public string? HashBLAKE3 { get; set; }

    /// <summary>Where the file lies on disk. Compared without case, as Windows does.</summary>
    public string? LocalPath { get; set; }

    /// <summary>Whether the file at <see cref="LocalPath"/> was there and valid when last checked.</summary>
    public bool IsLocalFileValid { get; set; }

    public DateTimeOffset? LocalFileVerifiedAt { get; set; }

    public ModelVersion? ModelVersion { get; set; }
}
