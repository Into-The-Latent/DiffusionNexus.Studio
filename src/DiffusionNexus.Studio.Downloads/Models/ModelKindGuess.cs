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
    /// a diffusion model. Null when nothing can be told.
    /// </summary>
    public static DownloadKind? FromFile(string? pathInRepository, string fileName)
    {
        var segments = (pathInRepository ?? string.Empty).Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        var folders = segments.Length > 1 ? segments[..^1] : [];

        foreach (var (words, kind) in Rules)
        {
            if (folders.Any(folder => words.Any(word => Contains(folder, word))))
                return kind;
        }

        foreach (var (words, kind) in Rules)
        {
            if (words.Any(word => Contains(fileName ?? string.Empty, word)))
                return kind;
        }

        return IsGguf(fileName) ? DownloadKind.DiffusionModel : null;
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
