using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace DiffusionNexus.Studio.Core.Datasets.Checking;

/// <summary>How much a finding weighs. Fix is for facts, never for a guess.</summary>
public enum CheckWeight
{
    /// <summary>Worth knowing. Changes neither the verdict nor the rating.</summary>
    Note,

    /// <summary>Very likely a fault.</summary>
    Look,

    /// <summary>The training would suffer for certain.</summary>
    Fix
}

/// <summary>What the LoRA is to learn. The names are in <c>.studio-check.json</c>.</summary>
public enum LoraKind
{
    Character,
    Style,
    Concept
}

/// <summary>What it is trained for. The names are in <c>.studio-check.json</c>.</summary>
public enum TrainingModel
{
    /// <summary>SD 1.5: 512 px, and its text encoder reads chunks of 75 tokens (no words): AI-Toolkit takes only the first, ComfyUI all of them.</summary>
    Sd15,

    /// <summary>SDXL, Pony, Illustrious: 1024 px, the same chunks.</summary>
    Sdxl,

    /// <summary>Flux, Qwen, Z-Image and other newer ones: 1024 px, long captions.</summary>
    Newer
}

/// <summary>What a finding is about: the filters of the page.</summary>
public enum CheckGroup
{
    Caption,
    Picture,
    Twice,

    /// <summary>What repeats in the pictures (#199).</summary>
    Variety,

    /// <summary>What differs and should not (#215).</summary>
    Belongs
}

public enum CheckKind
{
    Unreadable,
    Empty,
    Soft,
    JpegDamage,
    ColourCast,
    TooSmall,
    ExtremeShape,
    FewPictures,
    SamePicture,
    NoCaption,
    NoCaptions,
    Refusal,
    TriggerMissing,
    TriggerTwice,
    TriggerQuestion,
    SameCaption,
    SameCaptionOnAll,
    Boilerplate,
    CutOff,
    MixedStyle,
    LongCaptions,

    /// <summary>The caption fits other pictures better than its own (#141).</summary>
    WrongCaption,
    WrongColour,
    Writing,

    /// <summary>Nearly all pictures have it in common, and no caption says it.</summary>
    Shared,

    /// <summary>Too many pictures are alike in something (#199).</summary>
    Repeats,

    /// <summary>The picture is another than most in something that always belongs to it (#215).</summary>
    Differs,

    /// <summary>So many differ in it that it may not belong to it.</summary>
    DiffersMuch
}

/// <summary>What the user says of the clothes most pictures show. Of these alone: when most show others, it is asked again.</summary>
/// <param name="Outfit">The key of what was asked about. Empty: nobody had looked yet when it was said, so it is about whatever most of them show.</param>
public sealed record ClothingAnswer(bool Belongs, string Outfit);

/// <summary>What the user says about a version's training.</summary>
/// <param name="Kind">Null: not chosen, so what the dataset's category proposes counts.</param>
/// <param name="Trigger">Null: not decided. Empty: there is none.</param>
/// <param name="Clothing">Whether the clothes most pictures show are a part of the character (#199). Null: not said.</param>
/// <param name="Belongs">What else always belongs to it (#215). Null: not said.</param>
public sealed record CheckSettings(LoraKind? Kind, TrainingModel Model, string? Trigger, ClothingAnswer? Clothing = null, Belonging? Belongs = null)
{
    public static CheckSettings Default { get; } = new(null, TrainingModel.Newer, null);
}

/// <summary>What became of a look at a file. The names are in <c>.studio-check.json</c>.</summary>
public enum MeasureState
{
    Measured,

    /// <summary>It is no picture, or a damaged one.</summary>
    Unreadable,

    /// <summary>It moves: not checked, as a video is not.</summary>
    Animated
}

/// <summary>What was measured of one file, and of which: its size and time as they were.</summary>
/// <param name="Sharpness">How much is left of the finest detail; low is soft. Null: the picture is too small to say.</param>
/// <param name="Grid">How much the 8 × 8 blocks of a JPEG stand out; 1 is not at all.</param>
/// <param name="JpegQuality">What the file's own tables say; null for any other file type.</param>
/// <param name="LightA">The colour of the light, red against green; 0 is grey.</param>
/// <param name="LightB">Blue against green.</param>
/// <param name="IsEmpty">Nearly one single colour.</param>
public sealed record PictureMeasure(
    long Length, DateTime LastWriteUtc, MeasureState State, int Width, int Height,
    double? Sharpness, double Grid, int? JpegQuality, double LightA, double LightB, bool IsEmpty);

/// <summary>How two pictures are the same. The names are in <c>.studio-check.json</c>.</summary>
public enum SameHow
{
    File,
    Picture,
    Mirrored,

    /// <summary>One is a part of the other.</summary>
    Crop
}

/// <summary>Two pictures of a version that are the same, by file name.</summary>
public sealed record SamePair(string A, string B, SameHow How);

/// <summary>A picture as the rules see it.</summary>
/// <param name="Caption">Null: the caption cannot be read, so nothing is said about it.</param>
/// <param name="Measure">Null: this file was not measured, because it is new or another one since.</param>
public sealed record CheckedPicture(string Name, long Length, DateTime LastWriteUtc, string? Caption, PictureMeasure? Measure)
{
    /// <summary>Neither what moves nor what nobody has looked at is judged.</summary>
    public bool IsJudged => Measure is { State: not MeasureState.Animated };
}

/// <summary>A word of the tagger's, and how many of the pictures have it.</summary>
public sealed record SharedWord(string Word, int Pictures);

/// <summary>What the sentences about a finding need. Which are there depends on the kind.</summary>
/// <param name="Says">What the caption says and the tagger does not see.</param>
/// <param name="Sees">What the tagger sees and the caption does not say.</param>
/// <param name="Of">Of how many pictures <paramref name="Shared"/> or <paramref name="Count"/> counts.</param>
/// <param name="Aspect">In what the pictures are alike; <paramref name="Word"/> is the key of what repeats.</param>
/// <param name="Missing">Keys of what there is not one picture of.</param>
public sealed record CheckFacts(
    int? Width = null, int? Height = null, int? Count = null, string? Word = null, SameHow? How = null, bool CaptionsDiffer = false,
    IReadOnlyList<string>? Says = null, IReadOnlyList<string>? Sees = null, IReadOnlyList<SharedWord>? Shared = null, int? Of = null, VarietyAspect? Aspect = null,
    IReadOnlyList<string>? Missing = null, SetTraits? Trait = null);

/// <summary>One thing the check has found.</summary>
/// <param name="Pictures">Their file names. Empty: the set as a whole.</param>
/// <param name="IsAboutSet">It is about the set, whether or not it names pictures: it counts against no single picture.</param>
/// <param name="Basis">What it was judged by. As long as that is the same, "It's fine" holds.</param>
public sealed record CheckFinding(CheckKind Kind, CheckWeight Weight, IReadOnlyList<string> Pictures, bool IsAboutSet, string Basis, CheckFacts Facts)
{
    public CheckGroup Group => Kind switch
    {
        CheckKind.SamePicture => CheckGroup.Twice,
        CheckKind.Writing => CheckGroup.Picture,
        CheckKind.Repeats => CheckGroup.Variety,
        CheckKind.Differs or CheckKind.DiffersMuch => CheckGroup.Belongs,
        >= CheckKind.NoCaption => CheckGroup.Caption,
        _ => CheckGroup.Picture
    };

    /// <summary>Which finding it is, also after the caption was changed: its row on the page.</summary>
    public string Id => IsAboutSet ? $"{Kind}{Facts.Aspect}{Facts.Trait}" : $"{Kind}{Facts.Trait}|{string.Join('|', Pictures)}";

    /// <summary>What "It's fine" is remembered by.</summary>
    public string Fingerprint =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{Kind}|{Basis}"))).AsSpan(0, 8));
}
