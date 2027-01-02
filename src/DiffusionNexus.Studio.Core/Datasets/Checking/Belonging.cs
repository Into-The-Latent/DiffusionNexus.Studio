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
/// <param name="Thing">The tagger's word for the thing of a concept.</param>
public sealed record Belonging(LoraKind Kind, SetTraits Always, string? Thing = null)
{
    private static readonly (SetTraits Trait, CharacterTraits Named)[] Both =
        [(SetTraits.Hair, CharacterTraits.Hair), (SetTraits.Eyes, CharacterTraits.Eyes), (SetTraits.Skin, CharacterTraits.Skin), (SetTraits.Body, CharacterTraits.Body), (SetTraits.Accessories, CharacterTraits.Accessories)];

    /// <summary>What the captions of a character are to leave out is what it always has. Nulls: nothing was said of that.</summary>
    public static (Belonging? Belongs, ClothingAnswer? Clothing) From(CaptionAsk ask)
    {
        ArgumentNullException.ThrowIfNull(ask);

        if (ask.Subject != CaptionSubject.Character) return (null, null);

        // Nobody has looked at the clothes yet: whatever most pictures show.
        return (new Belonging(LoraKind.Character, Both.Where(b => !ask.Named.HasFlag(b.Named)).Aggregate(SetTraits.None, (all, b) => all | b.Trait)),
            ask.Named.HasFlag(CharacterTraits.Clothing) ? null : new ClothingAnswer(true, ""));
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
        if (settings.Belongs is { Kind: LoraKind.Character } belongs) foreach (var (trait, name) in Both) named = Named(name, !belongs.Always.HasFlag(trait));
        if (settings.Clothing is { } clothing) named = Named(CharacterTraits.Clothing, !clothing.Belongs);
        return ask with { Named = named };

        CharacterTraits Named(CharacterTraits trait, bool isNamed) => isNamed ? named | trait : named & ~trait;
    }
}
