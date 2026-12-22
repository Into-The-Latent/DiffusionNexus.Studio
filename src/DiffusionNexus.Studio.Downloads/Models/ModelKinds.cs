using DiffusionNexus.Studio.Core.Settings;

namespace DiffusionNexus.Studio.Downloads.Models;

/// <summary>
/// The kinds of model Studio downloads (#46), their names and the subfolder of the model folder each goes to. A model is a
/// file in a folder: it has no library entry, and "installed" means a finished job in the queue. The subfolders are
/// ComfyUI's, as the Installer SDK's <c>ExtraModelPathsConfig</c> names them.
/// </summary>
public static class ModelKinds
{
    /// <summary>
    /// The file types a model's file comes in: what ComfyUI loads, never a training ZIP, a config or an ONNX file. Civitai's
    /// files of a version and every kind proposal are judged by it (review round 4 of #46).
    /// </summary>
    public static IReadOnlyList<string> FileEndings { get; } = [".safetensors", ".sft", ".gguf", ".ckpt", ".pt", ".pth", ".bin"];

    /// <summary>Whether the name ends in one of <see cref="FileEndings"/>, case ignored.</summary>
    public static bool IsModelFile(string? fileName) =>
        fileName is not null && FileEndings.Any(e => fileName.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    /// <summary>Every kind that is a model, in the order the dialog's select lists them.</summary>
    public static IReadOnlyList<DownloadKind> All { get; } =
        [DownloadKind.Checkpoint, DownloadKind.DiffusionModel, DownloadKind.Vae, DownloadKind.TextEncoder];

    public static bool IsModel(DownloadKind kind) => kind != DownloadKind.Lora && Enum.IsDefined(kind);

    /// <summary>"Checkpoint", "Diffusion model", "VAE", "Text encoder"; "LoRA".</summary>
    public static string Name(DownloadKind kind) => kind switch
    {
        DownloadKind.Lora => "LoRA",
        DownloadKind.Checkpoint => "Checkpoint",
        DownloadKind.DiffusionModel => "Diffusion model",
        DownloadKind.Vae => "VAE",
        DownloadKind.TextEncoder => "Text encoder",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a kind this build knows."),
    };

    /// <summary>"Checkpoints", "Diffusion models", "VAEs", "Text encoders"; "LoRAs".</summary>
    public static string Plural(DownloadKind kind) => Name(kind) + "s";

    /// <summary>The kind's subfolder of the model folder; a LoRA has none (it goes to a LoRA folder).</summary>
    public static string Subfolder(DownloadKind kind) => kind switch
    {
        DownloadKind.Checkpoint => "checkpoints",
        DownloadKind.DiffusionModel => "diffusion_models",
        DownloadKind.Vae => "vae",
        DownloadKind.TextEncoder => "text_encoders",
        _ => throw new ArgumentException($"{kind} is not a model: it has no subfolder of the model folder.", nameof(kind)),
    };

    /// <summary>
    /// Where a file of the kind goes (#71): exactly into the choice's folder, else into the kind's subfolder below the choice's
    /// folder or the settings' model folder; the choice's two ticks are a LoRA's and ignored here. Null when a model folder is
    /// needed and none is set. Throws for a LoRA: a LoRA never goes into the model folder.
    /// </summary>
    public static string? TargetDirectory(StudioSettings settings, DownloadKind kind, TargetChoice target)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(target);
        var subfolder = Subfolder(kind);

        if (target.Rule == TargetRule.Exactly)
            return target.Folder;

        return (target.Folder ?? DownloadFolders.ForModels(settings)) is { } root ? Path.Combine(root, subfolder) : null;
    }
}
