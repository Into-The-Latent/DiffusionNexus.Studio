namespace DiffusionNexus.Studio.Core.Library;

/// <summary>
/// Everything the library stores about one downloaded LoRA file, as plain data: no Civitai types, so the library does not
/// depend on the Civitai project, and the download queue can keep it as JSON until the file has arrived.
/// </summary>
/// <param name="Model">The Civitai page.</param>
/// <param name="Version">The version the file belongs to.</param>
/// <param name="File">The file itself; its <see cref="LoraFileInfo.LocalPath"/> is set once it is on disk.</param>
public sealed record LoraToAdd(LoraModelInfo Model, LoraVersionInfo Version, LoraFileInfo File);

/// <summary>A Civitai model page, as the library stores it on a model row.</summary>
public sealed record LoraModelInfo
{
    /// <summary>The page's id: the model's Civitai id and its page id.</summary>
    public required int CivitaiModelId { get; init; }

    public required string Name { get; init; }

    /// <summary>Civitai's word for the type ("LORA", "LoCon", "DoRA"). An unknown word is stored as a LoRA.</summary>
    public required string Type { get; init; }

    /// <summary>Whether the creator flagged the model as NSFW (or <c>CivitaiNsfw</c> judged it so).</summary>
    public bool IsNsfw { get; init; }

    /// <summary>Whether it is a person-of-interest model.</summary>
    public bool IsPoi { get; init; }

    /// <summary>The page's description, HTML as Civitai sends it.</summary>
    public string? DescriptionHtml { get; init; }

    public LoraCreatorInfo? Creator { get; init; }

    /// <summary>The page's tags as Civitai spells them.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    public bool AllowNoCredit { get; init; }

    public bool AllowDerivatives { get; init; }

    public bool AllowDifferentLicense { get; init; }
}

/// <summary>The creator of a Civitai page.</summary>
/// <param name="Username">The username on Civitai.</param>
/// <param name="AvatarUrl">The picture of the creator, when Civitai sends one.</param>
public sealed record LoraCreatorInfo(string Username, string? AvatarUrl = null);

/// <summary>One version of a Civitai page, as the library stores it on a version row.</summary>
public sealed record LoraVersionInfo
{
    public required int CivitaiVersionId { get; init; }

    /// <summary>The version's name ("v1.0", "High Noise", …).</summary>
    public required string Name { get; init; }

    /// <summary>The base model as Civitai spells it.</summary>
    public string? BaseModel { get; init; }

    public DateTimeOffset? PublishedAt { get; init; }

    /// <summary>The version's description or changelog, HTML as Civitai sends it.</summary>
    public string? DescriptionHtml { get; init; }

    /// <summary>The download address of the version's primary file.</summary>
    public string? DownloadUrl { get; init; }

    /// <summary>Early access period in days (0 = none).</summary>
    public int EarlyAccessDays { get; init; }

    /// <summary>The trigger words, in Civitai's order.</summary>
    public IReadOnlyList<string> TriggerWords { get; init; } = [];

    /// <summary>The version's gallery, in Civitai's order.</summary>
    public IReadOnlyList<LoraPictureInfo> Pictures { get; init; } = [];
}

/// <summary>One picture (or video) of a version's gallery.</summary>
public sealed record LoraPictureInfo
{
    public required string Url { get; init; }

    public int Width { get; init; }

    public int Height { get; init; }

    /// <summary>Civitai's rating; <see cref="NsfwLevel.None"/> when it sent none.</summary>
    public NsfwLevel NsfwLevel { get; init; }

    public bool IsVideo { get; init; }

    public long? CivitaiImageId { get; init; }

    public string? BlurHash { get; init; }

    /// <summary>When the picture was made on Civitai.</summary>
    public DateTimeOffset? CreatedAt { get; init; }

    public int? PostId { get; init; }

    /// <summary>Who made the picture.</summary>
    public string? Username { get; init; }

    public string? Prompt { get; init; }

    public string? NegativePrompt { get; init; }

    public long? Seed { get; init; }

    public int? Steps { get; init; }

    public string? Sampler { get; init; }

    public double? CfgScale { get; init; }
}

/// <summary>The downloaded file.</summary>
public sealed record LoraFileInfo
{
    public int? CivitaiFileId { get; init; }

    /// <summary>The file's name as Civitai names it.</summary>
    public required string Name { get; init; }

    public long? SizeBytes { get; init; }

    /// <summary>Civitai's SHA-256; any case, the library stores it lower case.</summary>
    public string? Sha256 { get; init; }

    public string? AutoV2 { get; init; }

    public string? Crc32 { get; init; }

    public string? Blake3 { get; init; }

    public string? DownloadUrl { get; init; }

    /// <summary>
    /// Where the file lies on disk. Null until it has arrived (the queue keeps the request without it);
    /// <c>AddDownloadedAsync</c> refuses a LoRA without one.
    /// </summary>
    public string? LocalPath { get; init; }
}

/// <summary>
/// What the library has installed, for "Installed" in a download dialog: the Civitai version ids and the SHA-256 of every
/// LoRA file the LoRA Viewer counts (a valid row in an enabled LoRA folder).
/// </summary>
/// <param name="CivitaiVersionIds">The installed versions' Civitai ids.</param>
/// <param name="Sha256">The installed files' SHA-256, lower case.</param>
public sealed record InstalledLoras(IReadOnlySet<int> CivitaiVersionIds, IReadOnlySet<string> Sha256)
{
    /// <summary>Nothing installed.</summary>
    public static InstalledLoras None { get; } = new(new HashSet<int>(), new HashSet<string>(StringComparer.Ordinal));
}
