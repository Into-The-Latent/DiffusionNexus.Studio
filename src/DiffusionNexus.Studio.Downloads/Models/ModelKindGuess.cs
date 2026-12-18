using System.Text.RegularExpressions;
using DiffusionNexus.Studio.Civitai.Models;

namespace DiffusionNexus.Studio.Downloads.Models;

/// <summary>
/// The kind Studio proposes for a model's file (#46). A proposal, never a fact: the dialog shows it in a select the user can
/// change, and when nothing can be told it proposes nothing and waits for the user's choice.
/// </summary>
public static class ModelKindGuess
{
    // The rules in their order: the first that matches wins. A word counts only as a whole part (see Contains).
    private static readonly (string[] Words, DownloadKind Kind)[] Rules =
    [
        (["text_encoder", "text_encoders", "clip", "t5", "umt5"], DownloadKind.TextEncoder),
        (["vae"], DownloadKind.Vae),
        (["diffusion_model", "diffusion_models", "unet", "transformer"], DownloadKind.DiffusionModel),
        (["checkpoint", "checkpoints"], DownloadKind.Checkpoint),
    ];

    // Review round 1 of #46: what is none of the four kinds (a CLIP vision model, a VAE preview), and a file that bundles
    // several ("…_incl_clips_t5xxl…"). A GGUF with a language model's word is no diffusion model.
    private static readonly string[] NotAKind = ["clip_vision", "vae_approx", "visual"];
    private static readonly string[] Bundled = ["incl", "including"];
    private static readonly string[] LanguageModel = ["qwen", "llama", "gemma", "mistral", "instruct", "vl", "llm", "mmproj"];

    // Review round 2 of #46: a GGUF with this word is an image model even when it has a language model's word (qwen-image).
    private const string ImageWord = "image";

    // Review round 3 of #46: "with", "baked" or "no" right before "vae" (any separators between) is a file that bundles a VAE
    // or says it has none, never a VAE: "…_with_vae", "…-baked-vae", "…_no_vae".
    private static readonly Regex BundledVae = new(@"(?<![a-z])(with|baked|no)[-_. ]*vae(?![a-z])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // A training run's folder ("checkpoint-1000") holds steps of a training, not checkpoints for ComfyUI.
    private static readonly Regex TrainingStep = new(@"^checkpoint-\d+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Above this a file is no VAE whatever its name says (review round 3 of #46: VAEs are a few hundred MB).</summary>
    public const long LargestVae = 2L * 1024 * 1024 * 1024;

    /// <summary>
    /// A Civitai type: VAE is a VAE; a checkpoint is one, or a diffusion model when its file is a GGUF; else nothing. A VAE
    /// whose file is known to be above <see cref="LargestVae"/> proposes nothing.
    /// </summary>
    public static DownloadKind? FromCivitai(CivitaiModelType type, string? fileName, long? sizeBytes) => SizeChecked(type switch
    {
        CivitaiModelType.VAE => DownloadKind.Vae,
        CivitaiModelType.Checkpoint => IsGguf(fileName) ? DownloadKind.DiffusionModel : DownloadKind.Checkpoint,
        _ => null,
    }, sizeBytes);

    /// <summary>
    /// A file by its place: the folder names of <paramref name="pathInRepository"/> first (the path of the file in its
    /// repository, its own name last; / and \ both separate), then <paramref name="fileName"/>. A GGUF that matched nothing is
    /// a diffusion model, unless its name has a language model's word and not <c>image</c>. Null when nothing can be told, for
    /// what is none of the four (<c>clip_vision</c>, <c>vae_approx</c>, <c>visual</c>), and for a file that bundles several
    /// (<c>incl</c>, <c>including</c>, <c>with</c>/<c>baked</c>/<c>no</c> right before <c>vae</c>) unless a folder names its
    /// kind. In the file name a rule word right after a digit is part of a version (<c>0.9vae</c>), not a part of its own; a
    /// training run's folder (<c>checkpoint-1000</c>) is no checkpoint folder. A VAE proposal for a file known to be above
    /// <see cref="LargestVae"/> is dropped (review round 3).
    /// </summary>
    public static DownloadKind? FromFile(string? pathInRepository, string fileName, long? sizeBytes) =>
        SizeChecked(FromPlace(pathInRepository, fileName), sizeBytes);

    /// <summary>The second guard, which does not depend on names: a VAE is never gigabytes large.</summary>
    private static DownloadKind? SizeChecked(DownloadKind? kind, long? sizeBytes) =>
        kind == DownloadKind.Vae && sizeBytes > LargestVae ? null : kind;

    private static DownloadKind? FromPlace(string? pathInRepository, string fileName)
    {
        var segments = (pathInRepository ?? string.Empty).Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        var folders = segments.Length > 1 ? segments[..^1] : [];
        var name = fileName ?? string.Empty;

        if (folders.Append(name).Any(part => NotAKind.Any(word => Contains(part, word))))
            return null;

        // A folder says what its files are, also a file that bundles several (review round 2 of #46).
        foreach (var (words, kind) in Rules)
        {
            if (folders.Any(folder => !(kind == DownloadKind.Checkpoint && TrainingStep.IsMatch(folder)) && words.Any(word => Contains(folder, word))))
                return kind;
        }

        if (Bundled.Any(word => Contains(name, word)) || BundledVae.IsMatch(name))
            return null;

        foreach (var (words, kind) in Rules)
        {
            if (words.Any(word => Contains(name, word, afterADigit: false)))
                return kind;
        }

        var languageModel = LanguageModel.Any(word => Contains(name, word)) && !Contains(name, ImageWord);
        return IsGguf(fileName) && !languageModel ? DownloadKind.DiffusionModel : null;
    }

    private static bool IsGguf(string? fileName) => fileName?.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// Whether <paramref name="word"/> is a whole part of <paramref name="name"/>, case ignored. Parts are separated by
    /// <c>-</c>, <c>_</c>, <c>.</c> and digits: a letter of the word never touches a letter outside it. So "clipboard" is not
    /// "clip", but "clip_l" is, and "t5xxl" is "t5" (its 5 ends the part before the letters).
    /// </summary>
    /// <param name="afterADigit">
    /// False for the file name's rule words (review round 3): a word right after a digit is part of a version ("0.9vae",
    /// "v51vae"), not a part of its own.
    /// </param>
    private static bool Contains(string name, string word, bool afterADigit = true)
    {
        for (var at = name.IndexOf(word, StringComparison.OrdinalIgnoreCase); at >= 0;
             at = name.IndexOf(word, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            var end = at + word.Length;
            var startsClean = at == 0
                || (!(char.IsLetter(name[at - 1]) && char.IsLetter(word[0])) && (afterADigit || !char.IsAsciiDigit(name[at - 1])));
            var endsClean = end == name.Length || !(char.IsLetter(name[end]) && char.IsLetter(word[^1]));
            if (startsClean && endsClean)
                return true;
        }

        return false;
    }
}
