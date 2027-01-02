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

    /// <summary>Of the choices for the captions, those that say what a character always has. The others change from picture to picture.</summary>
    public const CharacterTraits Asked = CharacterTraits.Hair | CharacterTraits.Eyes | CharacterTraits.Skin | CharacterTraits.Body | CharacterTraits.Clothing | CharacterTraits.Accessories;

    /// <summary>The version's settings with what the choices for its captions say: what the captions of a character leave out is what it always has. Of anything but a character they say nothing.</summary>
    /// <param name="which">Of these alone: what nobody has chosen is no answer.</param>
    public static CheckSettings Answer(CheckSettings settings, CaptionAsk ask, CharacterTraits which = Asked)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(ask);

        if (ask.Subject != CaptionSubject.Character || (which & Asked) == 0) return settings;

        var (always, may) = settings.Belongs is { Kind: LoraKind.Character } said ? (said.Always, said.MayChange) : (SetTraits.None, SetTraits.None);
        foreach (var (trait, name) in Both.Where(b => which.HasFlag(b.Named))) (always, may) = ask.Named.HasFlag(name) ? (always & ~trait, may | trait) : (always | trait, may & ~trait);

        var clothing = settings.Clothing;
        if (which.HasFlag(CharacterTraits.Clothing))
        {
            // An answer that says the same knows which clothes were meant. Of new ones nobody has looked at any yet: whatever most pictures show. And whether others are missing was not asked.
            var isLeftOut = !ask.Named.HasFlag(CharacterTraits.Clothing);
            if (clothing?.Belongs != isLeftOut) clothing = isLeftOut ? new ClothingAnswer(true, "") : null;
            may = isLeftOut ? may & ~SetTraits.Clothing : may | SetTraits.Clothing;
        }

        return settings with { Belongs = new Belonging(LoraKind.Character, always, MayChange: may), Clothing = clothing };
    }

    /// <summary>What was changed of a character's answer, put into the one that is held: the file may know more than whoever changed it.</summary>
    public static Belonging? Merge(Belonging? before, Belonging? after, Belonging? held)
    {
        if (after is not { Kind: LoraKind.Character } || held is not { Kind: LoraKind.Character }) return after;

        var (always, may) = before is { Kind: LoraKind.Character } ? (before.Always, before.MayChange) : (SetTraits.None, SetTraits.None);
        var changed = (always ^ after.Always) | (may ^ after.MayChange);
        return held with { Always = (held.Always & ~changed) | (after.Always & changed), MayChange = (held.MayChange & ~changed) | (after.MayChange & changed) };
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

    /// <summary>The choices as they are kept for the next dataset: its character is another one.</summary>
    public static CaptionAsk General(CaptionAsk ask)
    {
        ArgumentNullException.ThrowIfNull(ask);
        return ask.Subject == CaptionSubject.Character ? ask with { Named = (ask.Named & ~Asked) | (CaptionAsk.UsuallyNamed & Asked) } : ask;
    }
}
