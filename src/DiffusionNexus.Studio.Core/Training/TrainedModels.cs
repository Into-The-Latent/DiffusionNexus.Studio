using System.Text.Json.Nodes;

namespace DiffusionNexus.Studio.Core.Training;

/// <summary>
/// The base model of a training in Civitai's words, by which LoRAs are sorted into folders and filtered. Only what is certain: an SDXL training may be one of Pony, of Illustrious or of any other
/// checkpoint, so its kind alone says nothing.
/// </summary>
public static class TrainedModels
{
    // By the model's own name on Hugging Face, as AI-Toolkit proposes it.
    private static readonly Dictionary<string, string> ByName = new(StringComparer.OrdinalIgnoreCase)
    {
        ["black-forest-labs/FLUX.1-dev"] = "Flux.1 D",
        ["black-forest-labs/FLUX.1-schnell"] = "Flux.1 S",
        ["black-forest-labs/FLUX.1-Krea-dev"] = "Flux.1 Krea",
        ["stabilityai/stable-diffusion-xl-base-1.0"] = "SDXL 1.0",
        ["stable-diffusion-v1-5/stable-diffusion-v1-5"] = "SD 1.5",
        ["runwayml/stable-diffusion-v1-5"] = "SD 1.5",
        ["Tongyi-MAI/Z-Image-Turbo"] = "ZImageTurbo",
        ["Tongyi-MAI/Z-Image"] = "ZImageBase",
        ["Wan-AI/Wan2.1-T2V-1.3B-Diffusers"] = "Wan Video 1.3B t2v",
        ["Wan-AI/Wan2.1-T2V-14B-Diffusers"] = "Wan Video 14B t2v",
        ["Wan-AI/Wan2.1-I2V-14B-480P-Diffusers"] = "Wan Video 14B i2v 480p",
        ["Wan-AI/Wan2.1-I2V-14B-720P-Diffusers"] = "Wan Video 14B i2v 720p"
    };

    // The kinds that have one word for all their models. What AI-Toolkit puts behind a colon is only a choice in its own page.
    private static readonly Dictionary<string, string> ByKind = new(StringComparer.Ordinal)
    {
        ["flux_kontext"] = "Flux.1 Kontext",
        ["flux2"] = "Flux.2 D",
        ["chroma"] = "Chroma",
        ["qwen_image"] = "Qwen",
        ["qwen_image_edit"] = "Qwen",
        ["qwen_image_edit_plus"] = "Qwen",
        ["hidream"] = "HiDream",
        ["lumina2"] = "Lumina",
        ["ltx2"] = "LTXV2",
        ["wan22_14b"] = "Wan Video 2.2 T2V-A14B",
        ["wan22_14b_i2v"] = "Wan Video 2.2 I2V-A14B",
        ["wan22_5b"] = "Wan Video 2.2 TI2V-5B"
    };

    /// <summary>Every word that may be proposed.</summary>
    internal static IEnumerable<string> All => ByName.Values.Concat(ByKind.Values).Distinct();

    /// <summary>Whether each step of it is saved as two files, for high and for low noise (Wan 2.2 14B). Each half can be trained alone. Null: nobody can say.</summary>
    /// <inheritdoc cref="BaseModelOf"/>
    public static bool? IsPair(JsonObject? config)
    {
        if (ModelOf(config) is not { } model) return null;

        // AI-Toolkit's own answer when nothing is said.
        var kwargs = model["model_kwargs"] as JsonObject;
        return Is(kwargs?["train_high_noise"]) && Is(kwargs?["train_low_noise"]);

        static bool Is(JsonNode? node) => node is not JsonValue value || !value.TryGetValue<bool>(out var said) || said;
    }

    /// <summary>Null: the user has to say it.</summary>
    /// <param name="config">A job of AI-Toolkit's, whatever its shape.</param>
    public static string? BaseModelOf(JsonObject? config)
    {
        var model = ModelOf(config);
        if (Text(model?["name_or_path"]) is { } name && ByName.TryGetValue(name.Trim(), out var known)) return known;

        return Text(model?["arch"]) is { } kind ? ByKind.GetValueOrDefault(kind.Split(':')[0]) : null;
    }

    private static JsonObject? ModelOf(JsonObject? config) => (((config?["config"] as JsonObject)?["process"] as JsonArray)?.FirstOrDefault() as JsonObject)?["model"] as JsonObject;

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
