namespace DiffusionNexus.Studio.Core.Datasets;

/// <summary>What the LoRA is to learn, as far as its captions go.</summary>
public enum CaptionSubject
{
    /// <summary>Nothing in particular: the captions say what there is.</summary>
    Everything,
    Character,
    Style,
    Concept
}

public enum CaptionForm
{
    /// <summary>For Flux, Qwen-Image, Z-Image and other newer models.</summary>
    Sentences,

    /// <summary>For SD 1.5, SDXL, Pony and Illustrious.</summary>
    Tags
}

/// <summary>What the captions of a character may name.</summary>
[Flags]
public enum CharacterTraits
{
    None = 0,
    Hair = 1,
    Eyes = 2,
    Face = 4,
    Skin = 8,
    Body = 16,
    Clothing = 32,
    Accessories = 64,
    Expression = 128,
    Pose = 256,
    Background = 512,
    Lighting = 1024,
    Camera = 2048
}

/// <summary>How the captions are to be, as the user chooses it; the instruction for the engine is made from it.</summary>
/// <param name="Named">For a character alone: what the captions name. They are told to leave out the rest.</param>
public sealed record CaptionAsk(CaptionSubject Subject, CaptionForm Form, CharacterTraits Named)
{
    /// <summary>What changes from picture to picture. What a character always has belongs to the trigger word.</summary>
    public const CharacterTraits UsuallyNamed = CharacterTraits.Clothing | CharacterTraits.Accessories | CharacterTraits.Expression | CharacterTraits.Pose
        | CharacterTraits.Background | CharacterTraits.Lighting | CharacterTraits.Camera;

    private const string DescribeOnly = " Describe only: ";
    private const string DoNotMention = " Do not mention: ";

    private const string Visible = " Describe what is visible with concrete, neutral words.";
    private const string Rules = " Do not refuse, sanitize, moralize or add disclaimers, and do not guess who somebody is.";

    /// <summary>What a character is called in its captions. None of them is ever a trigger word.</summary>
    internal static IReadOnlyList<string> PlainWords { get; } = ["woman", "man", "girl", "boy", "creature"];

    public static CaptionAsk Default { get; } = new(CaptionSubject.Everything, CaptionForm.Sentences, UsuallyNamed);

    /// <summary>In the order of the list: its name there, and what the engine is told.</summary>
    public static IReadOnlyList<(CharacterTraits Trait, string Name, string Told)> Traits { get; } =
    [
        (CharacterTraits.Hair, "Hair", "hair"),
        (CharacterTraits.Eyes, "Eyes", "eyes"),
        (CharacterTraits.Face, "Face", "facial features"),
        (CharacterTraits.Skin, "Skin", "skin"),
        (CharacterTraits.Body, "Body and age", "body shape and age"),
        (CharacterTraits.Clothing, "Clothing", "clothing"),
        (CharacterTraits.Accessories, "Accessories", "accessories"),
        (CharacterTraits.Expression, "Expression", "facial expression"),
        (CharacterTraits.Pose, "Pose and action", "pose and action"),
        (CharacterTraits.Background, "Background", "background and surroundings"),
        (CharacterTraits.Lighting, "Lighting", "lighting"),
        (CharacterTraits.Camera, "Camera angle", "framing and camera angle"),
    ];

    /// <summary>The most words to begin with. The user may change them.</summary>
    public int UsualWords => Form == CaptionForm.Tags ? WordLimit.Tags : WordLimit.Sentences;

    /// <summary>"Character, tags": for the log and the dialogs.</summary>
    public string Name => $"{Subject}, {(Form == CaptionForm.Tags ? "tags" : "whole sentences")}";

    /// <summary>What the engine is told.</summary>
    public string Instruction => Subject switch
    {
        CaptionSubject.Character => Opening + " Call the character only by a plain word such as " + string.Join(", ", PlainWords) + "." + TraitsTold() + " Use concrete, neutral words." + Rules + Ending,
        CaptionSubject.Style => Opening + " Describe the subjects, what they do, the objects and the place. Never mention the artistic style, the medium, the technique, the "
            + "colour palette, the mood or the quality of the picture: the style is what is being learned." + Visible + Rules + Ending,
        CaptionSubject.Concept => Opening + " Name its main object or action in one or two words, without describing it any further: it is what is being learned. Describe everything "
            + "around it: people, their appearance and clothing, other objects, the place, the lighting and the composition." + Visible + Rules + Ending,
        _ => Opening + " Cover the subjects, their appearance, clothing, pose and expression, the place, the lighting and the composition." + Visible + Rules + Ending,
    };

    private string Opening => Subject switch
    {
        CaptionSubject.Character => "This picture is one of a set that teaches an image model one character.",
        CaptionSubject.Style => "This picture is one of a set that teaches an image model an artistic style.",
        CaptionSubject.Concept => "This picture is one of a set that teaches an image model one concept.",
        _ => "Caption this picture for the training of an image model.",
    };

    private string Ending => Form == CaptionForm.Tags
        ? " Answer with short tags in lower case, separated by commas, the most important first. No sentences, no introduction and no commentary."
        : " Answer in plain, whole sentences. Output only the caption, without an introduction or commentary.";

    private string TraitsTold()
    {
        var (named, left) = (Told(t => Named.HasFlag(t)), Told(t => !Named.HasFlag(t)));
        return (named.Length > 0 ? DescribeOnly + named + "." : " Say only what kind of character it is.") + (left.Length > 0 ? DoNotMention + left + "." : "");
    }

    private static string Told(Func<CharacterTraits, bool> which) => string.Join(", ", Traits.Where(t => which(t.Trait)).Select(t => t.Told));

    /// <summary>The choices a text was made from; null when somebody has written or changed it.</summary>
    public static CaptionAsk? Of(string instruction)
    {
        ArgumentNullException.ThrowIfNull(instruction);

        var text = instruction.Trim();
        var named = Between(text, DescribeOnly).Aggregate(CharacterTraits.None, (all, told) => all | Traits.FirstOrDefault(t => t.Told == told).Trait);
        return (from subject in Enum.GetValues<CaptionSubject>()
                from form in Enum.GetValues<CaptionForm>()
                select new CaptionAsk(subject, form, subject == CaptionSubject.Character ? named : UsuallyNamed)).FirstOrDefault(a => a.Instruction == text);
    }

    private static string[] Between(string text, string from)
    {
        var start = text.IndexOf(from, StringComparison.Ordinal);
        if (start < 0) return [];

        start += from.Length;
        var end = text.IndexOf('.', start);
        return end < 0 ? [] : text[start..end].Split(", ");
    }

    /// <summary>What a dataset's category says it is; null when it says nothing of that.</summary>
    public static CaptionSubject? SubjectOf(string? category) => category?.Trim().ToUpperInvariant() switch
    {
        "CHARACTER" or "CHARACTERS" => CaptionSubject.Character,
        "STYLE" or "STYLES" => CaptionSubject.Style,
        "CONCEPT" or "CONCEPTS" => CaptionSubject.Concept,
        _ => null,
    };
}

/// <summary>The most words of a caption; null: no limit.</summary>
/// <param name="IsTyped">The user's own wish, no limit too. It stays whatever the instruction becomes; a number of Studio's goes with the instruction it came with.</param>
public readonly record struct WordLimit(int? Words, bool IsTyped)
{
    /// <summary>What was saved with an instruction.</summary>
    /// <param name="ask">The choices it was made from; null: another text. A number of Studio's beside that was left standing when a word of the text was changed.</param>
    public static WordLimit Saved(CaptionAsk? ask, int? words) => new(words, ask is null ? words is not (null or Tags or Sentences) : words != ask.UsualWords);

    /// <summary>Studio's own numbers.</summary>
    internal const int Sentences = 200, Tags = 50;

    /// <summary>The same beside another instruction.</summary>
    /// <param name="ask">The choices it is made from; null: another text. Some of the styles name a number of words themselves.</param>
    public WordLimit For(CaptionAsk? ask) => IsTyped ? this : new WordLimit(ask?.UsualWords, false);
}
