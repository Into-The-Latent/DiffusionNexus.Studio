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
    private static readonly string[] NotAKind = ["clip_vision", "vae_approx"];
    private static readonly string[] Bundled = ["incl", "including"];
    private static readonly string[] LanguageModel = ["qwen", "llama", "gemma", "mistral", "instruct", "vl", "llm", "mmproj"];

    // Review round 2 of #46: a GGUF with this word is an image model even when it has a language model's word (qwen-image).
    private const string ImageWord = "image";

    /// <summary>A Civitai type: VAE is a VAE; a checkpoint is one, or a diffusion model when its file is a GGUF; else nothing.</summary>
    public static DownloadKind? FromCivitai(CivitaiModelType type, string? fileName) => type switch
    {
        CivitaiModelType.VAE => DownloadKind.Vae,
        CivitaiModelType.Checkpoint => IsGguf(fileName) ? DownloadKind.DiffusionModel : DownloadKind.Checkpoint,
        _ => null,
    };

    /// <summary>
    /// A file by its place: the folder names of <paramref name="pathInRepository"/> first (the path of the file in its
    /// repository, its own name last; / and \ both separate), then <paramref name="fileName"/>. A GGUF that matched nothing is
    /// a diffusion model, unless its name has a language model's word and not <c>image</c>. Null when nothing can be told, for
    /// what is none of the four (<c>clip_vision</c>, <c>vae_approx</c>), and for a file that bundles several (<c>incl</c>,
    /// <c>including</c>) unless a folder names its kind.
    /// </summary>
    public static DownloadKind? FromFile(string? pathInRepository, string fileName)
    {
        var segments = (pathInRepository ?? string.Empty).Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        var folders = segments.Length > 1 ? segments[..^1] : [];
        var name = fileName ?? string.Empty;

        if (folders.Append(name).Any(part => NotAKind.Any(word => Contains(part, word))))
            return null;

        // A folder says what its files are, also a file that bundles several (review round 2 of #46).
        foreach (var (words, kind) in Rules)
        {
            if (folders.Any(folder => words.Any(word => Contains(folder, word))))
                return kind;
        }

        if (Bundled.Any(word => Contains(name, word)))
            return null;

        foreach (var (words, kind) in Rules)
        {
            if (words.Any(word => Contains(fileName ?? string.Empty, word)))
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
    private static bool Contains(string name, string word)
    {
        for (var at = name.IndexOf(word, StringComparison.OrdinalIgnoreCase); at >= 0;
             at = name.IndexOf(word, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            var end = at + word.Length;
            var startsClean = at == 0 || !(char.IsLetter(name[at - 1]) && char.IsLetter(word[0]));
            var endsClean = end == name.Length || !(char.IsLetter(name[end]) && char.IsLetter(word[^1]));
            if (startsClean && endsClean)
                return true;
        }

        return false;
    }
}
