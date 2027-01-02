namespace DiffusionNexus.Studio.Core.Datasets.Checking;

/// <summary>What can have to be the same in every picture of a version (#215). The names are in <c>.studio-check.json</c>.</summary>
[Flags]
public enum SetTraits
{
    None = 0,
    Hair = 1,
    Eyes = 2,
    Skin = 4,

    /// <summary>A woman or a man. Of the age and the shape the tagger's words change with the picture.</summary>
    Body = 8,

    /// <summary>Its answer is the <see cref="ClothingAnswer"/>, never one of its own.</summary>
    Clothing = 16,
    Accessories = 32,

    /// <summary>Of a style: photo or drawn.</summary>
    DrawnAs = 64,

    /// <summary>Of a style: colour, or black and white.</summary>
    Colours = 128,

    /// <summary>Of a concept: the thing itself.</summary>
    Thing = 256
}

/// <summary>What the user says always belongs to what the LoRA learns (#215).</summary>
/// <param name="Kind">What it was said of: an answer about a character says nothing of the same pictures taken as a style.</param>
/// <param name="Always">Never the clothes: see <see cref="SetTraits.Clothing"/>.</param>
/// <param name="Thing">The tagger's word for the thing of a concept. It stays when its box is emptied, or the row would go from under the mouse.</param>
/// <param name="MayChange">Of a character: what the user has said does not always belong to it, so the captions name it. What is in neither nobody has said anything of.</param>
public sealed record Belonging(LoraKind Kind, SetTraits Always, string? Thing = null, SetTraits MayChange = SetTraits.None)
{
    private static readonly (SetTraits Trait, CharacterTraits Named)[] Both =
        [(SetTraits.Hair, CharacterTraits.Hair), (SetTraits.Eyes, CharacterTraits.Eyes), (SetTraits.Skin, CharacterTraits.Skin), (SetTraits.Body, CharacterTraits.Body), (SetTraits.Accessories, CharacterTraits.Accessories)];

    /// <summary>What the captions of a character are to leave out is what it always has. Nulls: nothing was said of that.</summary>
    public static (Belonging? Belongs, ClothingAnswer? Clothing) From(CaptionAsk ask)
    {
        ArgumentNullException.ThrowIfNull(ask);

        if (ask.Subject != CaptionSubject.Character) return (null, null);

        // Nobody has looked at the clothes yet: whatever most pictures show.
        var isClothed = ask.Named.HasFlag(CharacterTraits.Clothing);
        return (new Belonging(LoraKind.Character, Those(isNamed: false), MayChange: Those(isNamed: true) | (isClothed ? SetTraits.Clothing : SetTraits.None)), isClothed ? null : new ClothingAnswer(true, ""));

        SetTraits Those(bool isNamed) => Both.Where(b => ask.Named.HasFlag(b.Named) == isNamed).Aggregate(SetTraits.None, (all, b) => all | b.Trait);
    }

    /// <summary>The version's settings with what the choices for its captions say. Of anything but a character they say nothing.</summary>
    public static CheckSettings Answer(CheckSettings settings, CaptionAsk ask)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var (belongs, clothing) = From(ask);
        if (belongs is null) return settings;

        // An answer that says the same knows which clothes were meant. Clothes the captions name belong to nobody, and whether others are missing was not asked.
        return settings with { Belongs = belongs, Clothing = settings.Clothing?.Belongs == (clothing is not null) ? settings.Clothing : clothing };
    }

    /// <summary>The same the other way round: the choices for the captions, as this version's answer has them. What has no answer stays.</summary>
    public static CaptionAsk Into(CheckSettings settings, CaptionAsk ask)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(ask);

        if (ask.Subject != CaptionSubject.Character) return ask;

        var named = ask.Named;
        if (settings.Belongs is { Kind: LoraKind.Character } belongs)
        {
            foreach (var (trait, name) in Both) named = belongs.Always.HasFlag(trait) ? named & ~name : belongs.MayChange.HasFlag(trait) ? named | name : named;
            if (belongs.MayChange.HasFlag(SetTraits.Clothing)) named |= CharacterTraits.Clothing;
        }

        if (settings.Clothing is { } clothing) named = clothing.Belongs ? named & ~CharacterTraits.Clothing : named | CharacterTraits.Clothing;
        return ask with { Named = named };
    }

    /// <summary>The choices as they are kept for the next dataset: what this version has an answer for is about its own character, and stays as it was before.</summary>
    /// <param name="last">What was kept until now.</param>
    public static CaptionAsk General(CheckSettings settings, CaptionAsk ask, CaptionAsk? last)
    {
        ArgumentNullException.ThrowIfNull(ask);

        if (ask.Subject != CaptionSubject.Character) return ask;

        // What comes out the same whatever went in has an answer.
        var answered = ~(Into(settings, ask with { Named = CharacterTraits.None }).Named ^ Into(settings, ask with { Named = (CharacterTraits)~0 }).Named);
        return ask with { Named = (ask.Named & ~answered) | ((last is { Subject: CaptionSubject.Character } ? last.Named : CaptionAsk.UsuallyNamed) & answered) };
    }
}
