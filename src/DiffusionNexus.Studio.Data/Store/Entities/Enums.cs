namespace DiffusionNexus.Studio.Data.Store.Entities;

// Copied from the old app (DiffusionNexus.Domain/Enums). Every one of them is stored as text, so the
// member names are the contract with the old database: append new members, never rename one.

/// <summary>Types of diffusion models.</summary>
internal enum ModelType
{
    Unknown = 0,
    Checkpoint,
    TextualInversion,
    Hypernetwork,
    AestheticGradient,
    LORA,
    LoCon,
    DoRA,
    Controlnet,
    Poses,
    Upscaler,
    MotionModule,
    VAE,
    Wildcards,
    Workflows,
    Other,
    Embedding,
    Detection,
    Motion,

    /// <summary>CLIP / T5 / LLM text encoders. Not a Civitai type: only the old app's own classification of a local file sets it.</summary>
    TextEncoder
}

/// <summary>Categories for Civitai models by their main use.</summary>
internal enum CivitaiCategory
{
    Unknown = 0,
    Character,
    Style,
    Celebrity,
    Concept,
    Clothing,
    BaseModel,
    Poses,
    Background,
    Tool,
    Buildings,
    Vehicle,
    Objects,
    Animal,
    Assets,
    Action
}

/// <summary>Whether a model can still be had on Civitai.</summary>
internal enum ModelMode
{
    Available = 0,
    Archived,
    TakenDown
}

/// <summary>Where the model's data came from.</summary>
internal enum DataSource
{
    Unknown = 0,
    LocalFile,
    CivitaiApi,
    Manual
}

/// <summary>Commercial use the creator allows.</summary>
internal enum CommercialUse
{
    None = 0,
    Image,
    Rent,
    Sell
}

/// <summary>File format of a model file.</summary>
internal enum FileFormat
{
    Unknown = 0,
    SafeTensor,
    PickleTensor,
    Diffusers,
    Core,
    ONNX,
    Other
}

/// <summary>Floating point precision of a model file.</summary>
internal enum FilePrecision
{
    Unknown = 0,
    FP16,
    FP32,
    BF16
}

/// <summary>Whether a model file is full or pruned.</summary>
internal enum FileSizeType
{
    Unknown = 0,
    Full,
    Pruned
}

/// <summary>Result of one of Civitai's security scans.</summary>
internal enum ScanResult
{
    Pending = 0,
    Success,
    Danger,
    Error
}

/// <summary>
/// How the old app's library sync last identified a model. The old app calls this type
/// <c>SyncOutcome</c>; only the member names are stored, and they are the same.
/// </summary>
internal enum MetadataOutcome
{
    /// <summary>Never attempted.</summary>
    None = 0,

    /// <summary>Matched to a Civitai version by file hash.</summary>
    Matched,

    /// <summary>Not on Civitai; the metadata came from a .civitai.info / .json sidecar.</summary>
    Sidecar,

    /// <summary>Not on Civitai, no sidecar; the base model was read from the safetensors header.</summary>
    Header,

    /// <summary>The base model was guessed from the file name.</summary>
    Heuristic,

    /// <summary>Every source was tried and none identified the model.</summary>
    NotIdentified,

    /// <summary>The attempt failed (network, disk, parse).</summary>
    Error
}
