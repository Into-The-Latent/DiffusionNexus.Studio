using System.Text.RegularExpressions;
using DiffusionNexus.Studio.Civitai.Models;

namespace DiffusionNexus.Studio.Downloads.Models;

/// <summary>
/// The kind Studio proposes for a model's file (#46). A proposal, never a fact: the dialog shows it in a select the user can
/// change, and when nothing can be told it proposes nothing and waits for the user's choice.
/// </summary>
public static class ModelKindGuess
{
    // The folder rules in their order: the first that matches wins. A word counts only as a whole part (see Contains). The
    // Checkpoint rule comes last and is a folder's whole name (CheckpointFolders).
    private static readonly (string[] Words, DownloadKind Kind)[] FolderRules =
    [
        (["text_encoder", "text_encoders", "clip", "t5", "umt5"], DownloadKind.TextEncoder),
        (["vae"], DownloadKind.Vae),
        (["diffusion_model", "diffusion_models", "unet", "transformer"], DownloadKind.DiffusionModel),
    ];

    // The file name's rules in their order (review round 1 of #54: narrower than a folder's). "clip" alone names no text
    // encoder in a file name (ClipStem: "Babes_1.1_clip_fixed" is a whole SD 1.5 checkpoint), and "checkpoint" none at all:
    // in machine learning it only means saved weights ("checkpoint.pth", "last-checkpoint.ckpt"). A VAE by its name alone
    // ends at LargestVaeByName.
    private static readonly (string[] Words, DownloadKind Kind)[] NameRules =
    [
        (["text_encoder", "text_encoders", "t5", "umt5"], DownloadKind.TextEncoder),
        (["vae"], DownloadKind.Vae),
        (["diffusion_model", "diffusion_models", "unet", "transformer"], DownloadKind.DiffusionModel),
    ];

    // Review round 1 of #54: in a file name "clip" names a text encoder only as CLIP-L or CLIP-G: "clip" as a part of its
    // own (no letter or digit before it), then one "-", "_", "." or nothing, then "l" or "g" with no letter after it. So
    // "clip_l", "clip-g", "clipl", "clip_l_fp16", "long_clip_l", "clip_l_hidream" are, "clip_fixed", "clip-fix",
    // "clip_large", "longclip-L" and "v2clip_l" are not. Review round 2: not "clip_h" either: a loose file of that name is
    // mostly the CLIP-ViT-H image encoder (IP-Adapter, Wan's image-to-video); SD 2's text encoder comes in its checkpoint or
    // in a text_encoder folder.
    private static readonly Regex ClipStem = new(@"(?<![a-z0-9])clip[-_.]?[lg](?![a-z])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // Review round 1 of #46: what is none of the four kinds (a CLIP vision model, a VAE preview), and a file that bundles
    // several ("…_incl_clips_t5xxl…"). A GGUF with a language model's word is no diffusion model.
    // Review round 4: a ViT is an image encoder (CLIP vision), never a text encoder.
    // #54: an ELLA adapter ("ella-sd1.5-tsc-t5xl") connects SD 1.5 to a T5 encoder; it is none of the four.
    // Review round 1 of #54: an OpenVINO export ("vae_decoder/openvino_model.bin") is for OpenVINO's runtime, not ComfyUI.
    private static readonly string[] NotAKind = ["clip_vision", "vae_approx", "visual", "vit", "ella", "openvino"];
    private static readonly string[] Bundled = ["incl", "including"];
    private static readonly string[] LanguageModel = ["qwen", "llama", "gemma", "mistral", "instruct", "vl", "llm", "mmproj"];

    // Review round 2 of #46: a GGUF with this word is an image model even when it has a language model's word (qwen-image).
    private const string ImageWord = "image";

    // Review round 3 of #46: "with", "baked" or "no" right before "vae" (any separators between) is a file that bundles a VAE
    // or says it has none, never a VAE: "…_with_vae", "…-baked-vae", "…_no_vae".
    private static readonly Regex BundledVae = new(@"(?<![a-z])(with|baked|no)[-_. ]*vae(?![a-z])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // Review round 4: OpenCLIP's files ("open_clip_model", "open-clip-…") are image encoders, not text encoders.
    private static readonly Regex OpenClip = new(@"(?<![a-z])open[-_. ]*clip(?![a-z])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // Review round 4: a folder is the Checkpoint rule only when its whole name is this ("process_checkpoint",
    // "checkpoint-1000" are not).
    private static readonly string[] CheckpointFolders = ["checkpoint", "checkpoints"];

    /// <summary>
    /// Above this a file is no VAE whatever its name says (review rounds 3 and 4 of #46, #54): VAEs are a few hundred MB,
    /// Wan 2.2's is 2.82 GB; a whole SD 1.5 checkpoint is 4,265,146,304 bytes ("4.27 GB"), which is under 4 GiB, so the
    /// limit sits between the two at 3,500,000,000 bytes. The few VAEs above it (seen on Civitai in review round 2 of #54:
    /// about 5.2 GB) get no proposal, and the user chooses.
    /// </summary>
    public const long LargestVae = 3_500_000_000L;

    /// <summary>
    /// Above this a VAE proposal that rests on the file name alone (no folder says VAE) is dropped (review round 1 of #54):
    /// whole SD 1.5 checkpoints are named "…-VAE-pruned", "… + VAE pruned", "…-VAE.ckpt" and start at about 2 GB when
    /// pruned; the largest VAE that is passed around by its name alone, Wan 2.2's (about 1.41 GB as safetensors), stays below.
    /// Wan 2.2's 2.82 GB <c>.pth</c> at a repository's root then gets no proposal: the user chooses.
    /// </summary>
    public const long LargestVaeByName = 1_500_000_000L;

    // Review round 4 (BIG 1): the families whose Civitai "Checkpoint" files are whole checkpoints (model, text encoders and
    // VAE in one). For the newer ones (Flux, Qwen-Image, Wan, …) a "Checkpoint" upload is mostly the diffusion model alone.
    // An allow-list on purpose: a family nobody knows yet gets no proposal ("you choose"), never a wrong folder.
    private static readonly string[] WholeCheckpointFamilies = ["SD 1", "SD 2", "SDXL", "Pony", "Illustrious", "NoobAI"];

    // The one exception to the prefixes: Pony V7 is AuraFlow-based, and its "Checkpoint" files may be the diffusion model
    // alone. When unsure the rule ends at "you choose".
    private static readonly string[] NotWholeCheckpointFamilies = ["Pony V7"];

    // Review round 1 of #54 (F1): Civitai's file types (CivitaiModelFile.Type) as they come on real Checkpoint pages. A
    // file's own type says more than the page's: a Checkpoint page of an SDXL family ships its UNet alone, its CLIPs, GGUFs,
    // a VAE, a negative embedding, a workflow … beside the checkpoint, and only "Model" and "Pruned Model" are the page's
    // kind itself.
    private static readonly string[] PagesOwnFileTypes = ["Model", "Pruned Model"];
    private static readonly string[] DiffusionModelFileTypes = ["Diffusion Model", "UNet"];
    private static readonly string[] TextEncoderFileTypes = ["Text Encoder"];

    /// <summary>Civitai's file type of a VAE (<see cref="CivitaiModelFile.Type"/>): a Checkpoint page does not list such a file (#54).</summary>
    public const string VaeFileType = "VAE";

    /// <summary>
    /// Civitai's file types that are no model of the four kinds (review round 1 of #54): a negative embedding, a config,
    /// training data, an archive, a LoRA, a CLIP vision model, a workflow. Such a file is listed on no page.
    /// </summary>
    public static IReadOnlyList<string> NotAModelFileTypes { get; } =
        ["Negative", "Config", "Training Data", "Archive", "Enhancement LoRA", "CLIPVision", "Workflow"];

    /// <summary>Whether a Civitai file type is one of <paramref name="types"/>, case and surrounding blanks ignored.</summary>
    public static bool IsFileType(string? fileType, IEnumerable<string> types) =>
        fileType?.Trim() is { } trimmed && types.Contains(trimmed, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A Civitai file by the page's type <paramref name="type"/> and the file's own <paramref name="fileType"/> (case and
    /// surrounding blanks ignored; review round 1 of #54). Only a Checkpoint or a VAE page proposes anything.
    /// <list type="bullet">
    /// <item><c>Model</c>, <c>Pruned Model</c> or no file type (older saved data has none): the page's rule. A VAE page's
    /// file is a VAE (none when it is known to be above <see cref="LargestVae"/>); a Checkpoint page's is a diffusion model
    /// when it is a GGUF, a checkpoint only when <paramref name="baseModel"/> (Civitai's spelling, of the version whose file is
    /// judged) belongs to a family whose checkpoints are whole (its name starts with SD 1, SD 2, SDXL, Pony, Illustrious or
    /// NoobAI, but not Pony V7), and nothing for any other base model or none (review round 4 of #46).</item>
    /// <item><c>Diffusion Model</c> or <c>UNet</c>: a diffusion model; <c>Text Encoder</c>: a text encoder; <c>VAE</c>: a
    /// VAE, size-checked as above (a Checkpoint page does not list it, <c>CivitaiOffers.ModelFiles</c>).</item>
    /// <item>Every other type (<see cref="NotAModelFileTypes"/>, <c>Other</c>, one nobody knows yet): nothing, the user
    /// chooses. On a Checkpoint page an <c>Other</c> file is often the UNet or the CLIPs alone, and a wrong proposal is worse
    /// than none.</item>
    /// </list>
    /// </summary>
    public static DownloadKind? FromCivitai(CivitaiModelType type, string? fileType, string? fileName, long? sizeBytes, string? baseModel)
    {
        if (type is not (CivitaiModelType.Checkpoint or CivitaiModelType.VAE))
            return null;

        var pagesOwn = string.IsNullOrWhiteSpace(fileType) || IsFileType(fileType, PagesOwnFileTypes);
        return SizeChecked(
            pagesOwn ? type switch
            {
                CivitaiModelType.VAE => DownloadKind.Vae,
                _ when IsGguf(fileName) => DownloadKind.DiffusionModel,
                _ when IsWholeCheckpointFamily(baseModel) => DownloadKind.Checkpoint,
                _ => null,
            }
            : IsFileType(fileType, DiffusionModelFileTypes) ? DownloadKind.DiffusionModel
            : IsFileType(fileType, TextEncoderFileTypes) ? DownloadKind.TextEncoder
            : IsFileType(fileType, [VaeFileType]) ? DownloadKind.Vae
            : null,
            sizeBytes);
    }

    /// <summary>Whether a Civitai base model's checkpoints are whole (<see cref="WholeCheckpointFamilies"/>), case ignored.</summary>
    public static bool IsWholeCheckpointFamily(string? baseModel) =>
        !string.IsNullOrWhiteSpace(baseModel)
        && WholeCheckpointFamilies.Any(family => baseModel.Trim().StartsWith(family, StringComparison.OrdinalIgnoreCase))
        && !NotWholeCheckpointFamilies.Any(family => baseModel.Trim().StartsWith(family, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// A file by its place: the folder names of <paramref name="pathInRepository"/> first (the path of the file in its
    /// repository, its own name last; / and \ both separate), then <paramref name="fileName"/>. A GGUF that matched nothing is
    /// a diffusion model, unless its name has a language model's word and not <c>image</c>. Null when nothing can be told, for
    /// what is none of the four (<c>clip_vision</c>, <c>vae_approx</c>, <c>visual</c>), and for a file that bundles several
    /// (<c>incl</c>, <c>including</c>, <c>with</c>/<c>baked</c>/<c>no</c> right before <c>vae</c>) unless a folder names its
    /// kind. In the file name a rule word right after a digit is part of a version (<c>0.9vae</c>), not a part of its own.
    /// Review round 4: only a model file (<see cref="ModelKinds.FileEndings"/>) gets a proposal; a ViT or OpenCLIP file is no
    /// kind; a folder is the Checkpoint rule only when its whole name is <c>checkpoint</c> or <c>checkpoints</c>. A VAE
    /// proposal for a file known to be above <see cref="LargestVae"/> is dropped. #54: in a checkpoints folder, a file name that
    /// clearly names a text encoder or a VAE (not bundled, a VAE not too large) wins over the folder.
    /// Review round 1 of #54: a file name's rules are narrower than a folder's. <c>clip</c> names a text encoder there only as
    /// CLIP-L or CLIP-G (<c>clip_l</c>, <c>clip-g</c>, <c>clipl</c>, …; not <c>clip_h</c>; a folder named with <c>clip</c> still
    /// decides); <c>checkpoint</c> in a file name proposes nothing; a VAE by its name alone is dropped above
    /// <see cref="LargestVaeByName"/> (in a checkpoints folder the folder decides then); an OpenVINO export is no kind.
    /// </summary>
    public static DownloadKind? FromFile(string? pathInRepository, string fileName, long? sizeBytes) =>
        SizeChecked(FromPlace(pathInRepository, fileName, sizeBytes), sizeBytes);

    /// <summary>The second guard, which does not depend on names: a VAE is never gigabytes large.</summary>
    private static DownloadKind? SizeChecked(DownloadKind? kind, long? sizeBytes) =>
        kind == DownloadKind.Vae && sizeBytes > LargestVae ? null : kind;

    private static DownloadKind? FromPlace(string? pathInRepository, string fileName, long? sizeBytes)
    {
        var segments = (pathInRepository ?? string.Empty).Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        var folders = segments.Length > 1 ? segments[..^1] : [];
        var name = fileName ?? string.Empty;

        if (!ModelKinds.IsModelFile(name))
            return null;

        if (folders.Append(name).Any(part => NotAKind.Any(word => Contains(part, word)) || OpenClip.IsMatch(part)))
            return null;

        // A folder says what its files are, also a file that bundles several (review round 2 of #46).
        foreach (var (words, kind) in FolderRules)
        {
            if (folders.Any(folder => words.Any(word => Contains(folder, word))))
                return kind;
        }

        if (folders.Any(folder => CheckpointFolders.Contains(folder, StringComparer.OrdinalIgnoreCase)))
        {
            // #54: people keep text encoders and VAEs in their checkpoints folder too ("checkpoints/t5xxl_fp16"); a name
            // that clearly says one of the two wins there, by the file name's own rules (review round 1 of #54: a CLIP stem,
            // and a VAE not above LargestVaeByName). A bundled file stays a checkpoint.
            var clear = NameKind(name);
            return clear is DownloadKind.TextEncoder or DownloadKind.Vae && !TooLargeForAVaeByName(clear, sizeBytes) ? clear : DownloadKind.Checkpoint;
        }

        if (IsBundled(name))
            return null;

        // A name that says VAE but is too large to be one by its name alone proposes nothing (review round 1 of #54).
        if (NameKind(name) is { } named)
            return TooLargeForAVaeByName(named, sizeBytes) ? null : named;

        var languageModel = LanguageModel.Any(word => Contains(name, word)) && !Contains(name, ImageWord);
        return IsGguf(fileName) && !languageModel ? DownloadKind.DiffusionModel : null;
    }

    /// <summary>A file that bundles several kinds, or says it has no VAE (review rounds 1 to 3 of #46).</summary>
    private static bool IsBundled(string name) => Bundled.Any(word => Contains(name, word)) || BundledVae.IsMatch(name);

    /// <summary>A VAE proposal that rests on the file name alone, for a file known to be above <see cref="LargestVaeByName"/>.</summary>
    private static bool TooLargeForAVaeByName(DownloadKind? kind, long? sizeBytes) => kind == DownloadKind.Vae && sizeBytes > LargestVaeByName;

    /// <summary>
    /// The first of <see cref="NameRules"/> a file name's own words match (a rule word right after a digit does not; a
    /// text encoder also by <see cref="ClipStem"/>); null for a bundled file.
    /// </summary>
    private static DownloadKind? NameKind(string name)
    {
        if (IsBundled(name))
            return null;

        foreach (var (words, kind) in NameRules)
        {
            if (words.Any(word => Contains(name, word, afterADigit: false)) || (kind == DownloadKind.TextEncoder && ClipStem.IsMatch(name)))
                return kind;
        }

        return null;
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
