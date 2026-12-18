using System.Text.Json.Serialization;

namespace DiffusionNexus.Studio.Civitai.Models;

/// <summary>
/// Represents a downloadable file for a model version.
/// </summary>
public sealed record CivitaiModelFile
{
    /// <summary>The file ID.</summary>
    [JsonPropertyName("id")]
    public int Id { get; init; }

    /// <summary>The filename.</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    /// <summary>The file size in KB.</summary>
    [JsonPropertyName("sizeKB")]
    public double SizeKB { get; init; }

    /// <summary>The file type (Model, Training Data, etc.).</summary>
    [JsonPropertyName("type")]
    public string Type { get; init; } = string.Empty;

    /// <summary>Whether this is the primary file for the version.</summary>
    [JsonPropertyName("primary")]
    public bool? Primary { get; init; }

    /// <summary>File metadata (precision, size, format).</summary>
    [JsonPropertyName("metadata")]
    public CivitaiFileMetadata? Metadata { get; init; }

    /// <summary>Status of the pickle scan.</summary>
    [JsonPropertyName("pickleScanResult")]
    public CivitaiScanResult PickleScanResult { get; init; }

    /// <summary>Message from pickle scan.</summary>
    [JsonPropertyName("pickleScanMessage")]
    public string? PickleScanMessage { get; init; }

    /// <summary>Status of the virus scan.</summary>
    [JsonPropertyName("virusScanResult")]
    public CivitaiScanResult VirusScanResult { get; init; }

    /// <summary>When the file was scanned.</summary>
    [JsonPropertyName("scannedAt")]
    public DateTimeOffset? ScannedAt { get; init; }

    /// <summary>File hashes.</summary>
    [JsonPropertyName("hashes")]
    public CivitaiFileHashes? Hashes { get; init; }

    /// <summary>The download URL for this file.</summary>
    [JsonPropertyName("downloadUrl")]
    public string? DownloadUrl { get; init; }
}

/// <summary>
/// File metadata about format and precision. The words are kept as Civitai sent them (#46 review round 1): the enums read
/// as before (an unknown word as the enum's first value, as the tolerant converter does), and <c>…IsKnown</c> says whether
/// the word is one the enum names, so a label never calls an nf4 file "fp16".
/// </summary>
public sealed record CivitaiFileMetadata
{
    [JsonPropertyName("fp")]
    [JsonConverter(typeof(TolerantMetaStringJsonConverter))]
    public string? FpWord { get; init; }

    [JsonPropertyName("size")]
    [JsonConverter(typeof(TolerantMetaStringJsonConverter))]
    public string? SizeWord { get; init; }

    [JsonPropertyName("format")]
    [JsonConverter(typeof(TolerantMetaStringJsonConverter))]
    public string? FormatWord { get; init; }

    [JsonIgnore]
    public CivitaiFloatingPoint? Fp { get => Read<CivitaiFloatingPoint>(FpWord); init => FpWord = value?.ToString(); }

    [JsonIgnore]
    public CivitaiFileSize? Size { get => Read<CivitaiFileSize>(SizeWord); init => SizeWord = value?.ToString(); }

    [JsonIgnore]
    public CivitaiFileFormat? Format { get => Read<CivitaiFileFormat>(FormatWord); init => FormatWord = value?.ToString(); }

    [JsonIgnore]
    public bool FpIsKnown => IsKnown<CivitaiFloatingPoint>(FpWord);

    [JsonIgnore]
    public bool SizeIsKnown => IsKnown<CivitaiFileSize>(SizeWord);

    [JsonIgnore]
    public bool FormatIsKnown => IsKnown<CivitaiFileFormat>(FormatWord);

    // As TolerantEnumConverter reads it: a name in any case, a defined number, else the first value; no word is null.
    private static T? Read<T>(string? word) where T : struct, Enum =>
        word is null ? null
        : int.TryParse(word, out var number) ? (Enum.IsDefined(typeof(T), number) ? (T)Enum.ToObject(typeof(T), number) : default(T))
        : Enum.TryParse<T>(word, ignoreCase: true, out var value) ? value
        : default(T);

    private static bool IsKnown<T>(string? word) where T : struct, Enum =>
        word is not null && (Enum.GetNames<T>().Contains(word, StringComparer.OrdinalIgnoreCase)
            || (int.TryParse(word, out var number) && Enum.IsDefined(typeof(T), number)));
}

/// <summary>
/// File hash values in multiple formats.
/// </summary>
public sealed record CivitaiFileHashes
{
    [JsonPropertyName("AutoV1")]
    public string? AutoV1 { get; init; }

    [JsonPropertyName("AutoV2")]
    public string? AutoV2 { get; init; }

    [JsonPropertyName("SHA256")]
    public string? SHA256 { get; init; }

    [JsonPropertyName("CRC32")]
    public string? CRC32 { get; init; }

    [JsonPropertyName("BLAKE3")]
    public string? BLAKE3 { get; init; }

    [JsonPropertyName("AutoV3")]
    public string? AutoV3 { get; init; }

    [JsonPropertyName("SHA256_12")]
    public string? SHA256_12 { get; init; }

    /// <summary>
    /// Every hash value present, of every kind. Image tools write different kinds into their
    /// metadata (A1111 AutoV2, others AutoV3 or SHA256_12), so a match tries them all (#628).
    /// </summary>
    public IEnumerable<string> AllValues()
    {
        string?[] values = [AutoV1, AutoV2, SHA256, CRC32, BLAKE3, AutoV3, SHA256_12];
        return values.Where(v => !string.IsNullOrEmpty(v)).Select(v => v!);
    }
}
