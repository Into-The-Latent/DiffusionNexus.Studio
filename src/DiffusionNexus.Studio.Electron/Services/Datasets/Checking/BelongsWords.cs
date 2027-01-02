using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Components.Pages.Datasets;
using DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;

namespace DiffusionNexus.Studio.Electron.Services.Datasets.Checking;

/// <summary>Every sentence about what has to be the same in all pictures (#215).</summary>
internal static class BelongsWords
{
    private const string TakeItOut = "Take the picture out, or say that it is fine when Studio has seen it wrong.";

    public static string Name(BelongsTrait trait) => Name(trait.Trait, trait.Word);

    private static string Name(SetTraits trait, string? word) => trait switch
    {
        SetTraits.DrawnAs => "Drawn as",
        SetTraits.Thing => Upper(Plain(word ?? "thing")),
        _ => trait.ToString()
    };

    /// <summary>At its box.</summary>
    public static string Tip(BelongsTrait trait) => trait.Trait switch
    {
        SetTraits.Thing => "Tick it when this is what the LoRA is to learn. Then it has to be in every picture",
        SetTraits.DrawnAs or SetTraits.Colours => "Ticked: it has to be the same in every picture. Untick it when it may change",
        SetTraits.Body => "Whether it is a woman or a man. Tick it when that always belongs to the character. Captions written for a character leave out what is ticked",
        SetTraits.Accessories => "Glasses, and what is on the head. Tick it when that always belongs to the character. Captions written for a character leave out what is ticked",
        _ => "Tick it when this always belongs to the character. Then Studio names the picture that differs, and captions written for a character leave it out. Take the tick away, and they name it"
    };

    /// <summary>A part of a bar.</summary>
    public static string Value(SetTraits trait, string key) => (trait, key) switch
    {
        (SetTraits.Colours, "colour") => "In colour",
        (SetTraits.Skin, "coloured") => "Unusual",
        _ => Upper(Plain(key))
    };

    // "Are not brown" can be said, "are not none" and "are not red jacket" cannot.
    private static bool HasOneWord(SetTraits trait) => trait is not (SetTraits.Accessories or SetTraits.Clothing or SetTraits.Thing);

    // In a sentence, before "here" or "in 25 of 26".
    private static string Said(SetTraits trait, string? key) => (trait, key) switch
    {
        (SetTraits.Skin, "coloured") => "unusual",
        (SetTraits.Body, _) => $"a {key}",
        (SetTraits.Accessories, "hat") => "a hat",
        (SetTraits.Accessories, "glasses_and_hat") => "glasses and a hat",
        (SetTraits.DrawnAs, "photo") => "a photo",
        (SetTraits.Colours, "colour") => "in colour",
        _ => Plain(key ?? "")
    };

    /// <summary>Beside its bar.</summary>
    /// <param name="view">With what the user called fine.</param>
    public static string Says(BelongsTrait trait, CheckView? view = null)
    {
        var n = trait.Differ.Count;
        return trait.State switch
        {
            BelongsState.MayChange => trait.IsSaid ? "May change" : "Not said yet",
            BelongsState.CannotTell => "Too few to tell",
            BelongsState.Same => "The same in all",
            BelongsState.DiffersMuch when trait.Trait == SetTraits.Thing => $"Not in {DatasetText.Pictures(n)}",
            BelongsState.DiffersMuch => $"{LibraryText.Number(n)} differ",
            _ when view is not null && !Open(view).Any(f => f.Facts.Trait == trait.Trait) => n == 1 ? "1 differs, and is fine" : $"{LibraryText.Number(n)} differ, and are fine",
            _ when trait.Trait == SetTraits.Thing => $"Not in {DatasetText.Pictures(n)}",
            _ when n == 1 => $"1 differs: {Said(trait.Trait, Of(trait, trait.Differ[0]))}",
            _ => $"{LibraryText.Number(n)} differ{(HasOneWord(trait.Trait) ? $": not {Said(trait.Trait, trait.Top!.Key)}" : "")}"
        };
    }

    /// <summary>Null: the colour of nothing to say.</summary>
    public static DatasetLevel? Level(BelongsTrait trait, CheckView view) => trait.State switch
    {
        BelongsState.MayChange or BelongsState.CannotTell => null,
        BelongsState.Same => DatasetLevel.Good,
        _ when !trait.IsJudged => null,
        _ => Open(view).Any(f => f.Facts.Trait == trait.Trait) ? DatasetLevel.Fair : DatasetLevel.Good
    };

    /// <summary>Over the bars: where the answer comes from, or that there is none.</summary>
    public static string Origin(CheckView view) => view.Kind switch
    {
        LoraKind.Style => "A style has one look: these have to be the same in every picture.",
        LoraKind.Concept when view.Belongs.Traits.Count == 0 => "The tagger knows no word for a thing that is in nearly all pictures, so look yourself whether it is in each of them.",
        LoraKind.Concept when view.Belongs.Traits.Any(t => t.IsTicked) => "The thing itself has to be in every picture. All else should change.",
        LoraKind.Concept => "Tick what the LoRA is to learn. Studio lists what the tagger sees in nearly all pictures.",
        _ => view.Belongs.Traits.Any(t => t.IsTicked) ? "This is what the character always has. Captions written for a character leave it out." : "Tick what always belongs to the character, and Studio looks for the picture that differs."
    };

    /// <summary>The line under the part's name.</summary>
    public static string Small(CheckView view)
    {
        var belongs = view.Belongs;
        if (view.Variety.Seen == 0) return "Not looked at yet";

        var open = Open(view);
        if (open.FirstOrDefault(f => f.Kind == CheckKind.DiffersMuch) is { } much) return $"{Name(much.Facts.Trait ?? SetTraits.None, much.Facts.Word)}: {(much.Facts.Trait == SetTraits.Thing ? "not in many" : "many differ")}";
        if (CheckRating.Faulty(open) is > 0 and var n) return $"{DatasetText.Pictures(n)} {(n == 1 ? "differs" : "differ")}";
        if (!belongs.Traits.Any(t => t.IsTicked)) return belongs.IsAnswered ? "Nothing always belongs to it" : view.Kind == LoraKind.Concept && belongs.Traits.Count == 0 ? "The tagger cannot tell" : "Say what belongs to it";
        if (view.MayBeSeen < BelongsRules.LeastKnown) return "Too few pictures to tell";
        if (belongs.Judged == 0) return "The tagger cannot tell";
        return !belongs.Traits.Any(t => t.IsTicked && t.Differ.Count > 0) ? "Nothing differs" : belongs.Traits.Any(t => t.State == BelongsState.DiffersMuch && !t.IsJudged) ? "Look at the eyes yourself" : "What differs is fine";
    }

    /// <summary>Nobody has said anything, and there is something to tick.</summary>
    public static bool IsToAsk(CheckView view) => !view.Belongs.IsAnswered && view.Belongs.Traits.Count > 0 && !view.Belongs.Traits.Any(t => t.IsTicked);

    /// <summary>What holds the rating back, and what helps.</summary>
    public static (string By, string What, string Help) Why(CheckView view)
    {
        var open = Open(view);
        var (n, first) = (CheckRating.Faulty(open), open.OrderByDescending(f => open.Count(o => o.Facts.Trait == f.Facts.Trait)).First());
        const string Several = "Take them out, or untick what may change.";
        if (open.FirstOrDefault(f => f.Kind == CheckKind.DiffersMuch) is { } much)
            return ("Held back by: what does not belong together.", much.Facts.Trait switch
            {
                SetTraits.Thing => $"{Title(much)}.",
                { } own when HasOneWord(own) => $"{Name(own, null)}: {Share(much.Facts)} are not {Said(own, much.Facts.Says?[0])}.",
                _ => $"{Title(much)} from the others."
            }, much.Facts.Trait == SetTraits.Thing ? "It has to be in the pictures. Untick it when it is not what the LoRA is to learn." : Several);

        var here = open.Count(f => f.Facts.Trait == first.Facts.Trait);
        var (trait, name) = (first.Facts.Trait!.Value, Name(first.Facts.Trait!.Value, first.Facts.Word));
        var most = trait == SetTraits.Thing ? $"in {Share(first.Facts)}" : $"{Said(trait, first.Facts.Says?[0])} in {Share(first.Facts)}";
        var others = here > 1 ? $"not in {LibraryText.Number(here)}" : trait == SetTraits.Thing ? "not in this one" : $"{Said(trait, first.Facts.Sees?[0])} in this one";
        return ($"Held back by: {DatasetText.Pictures(n)} that {(n == 1 ? "does" : "do")} not belong.", $"{name}: {most}, but {others}.", n == 1 ? "Take it out, or say that it is fine when Studio has seen it wrong." : Several);
    }

    public static string Title(CheckFinding finding)
    {
        var (trait, facts) = (finding.Facts.Trait ?? SetTraits.None, finding.Facts);
        var name = Name(trait, facts.Word);
        return finding.Kind == CheckKind.DiffersMuch && trait == SetTraits.Thing ? $"{name}: not to be seen in {Share(facts)}"
            : finding.Kind == CheckKind.DiffersMuch ? $"{name}: {Share(facts)} differ"
            : trait == SetTraits.Thing ? $"{name}: not to be seen here, but in {Share(facts)}"
            : $"{name}: {Said(trait, facts.Sees?[0])} here, {Said(trait, facts.Says?[0])} in {Share(facts)}";
    }

    public static string Why(CheckFinding finding) => (finding.Kind, finding.Facts.Trait) switch
    {
        (CheckKind.DiffersMuch, _) when finding.Weight == CheckWeight.Note => "The tagger reads the colour of eyes by the light and is often wrong, so look yourself.",
        (CheckKind.DiffersMuch, SetTraits.Thing) => "With so many without it, it may not be what the LoRA is to learn.",
        (CheckKind.DiffersMuch, SetTraits.DrawnAs or SetTraits.Colours) => "With so many it may not be a part of this style at all.",
        (CheckKind.DiffersMuch, _) => "With so many it may not belong to this character at all.",
        (_, SetTraits.Thing) => "What the LoRA is to learn has to be in every picture.",
        (_, SetTraits.DrawnAs or SetTraits.Colours) => "A style has one look, and the LoRA would learn two.",
        (_, var trait) => $"You said the {trait?.ToString().ToLowerInvariant()} always {(trait is SetTraits.Eyes or SetTraits.Accessories ? "belong" : "belongs")} to this character."
    };

    /// <summary>What the user can do about it.</summary>
    public static string Solution(CheckFinding finding) =>
        finding.Kind == CheckKind.DiffersMuch ? "Untick it under “Belongs together”, and nothing is looked for there. Or take the others out." : TakeItOut;

    /// <summary>Which of its values a picture has.</summary>
    private static string? Of(BelongsTrait trait, string picture) => trait.Values.FirstOrDefault(v => v.Pictures.Contains(picture, StringComparer.OrdinalIgnoreCase))?.Key;

    private static List<CheckFinding> Open(CheckView view) => [.. view.Open.Where(f => f.Group == CheckGroup.Belongs)];

    private static string Share(CheckFacts facts) => $"{LibraryText.Number(facts.Count ?? 0)} of {LibraryText.Number(facts.Of ?? 0)}";

    private static string Plain(string word) => word.Replace('_', ' ');

    private static string Upper(string text) => text.Length == 0 ? text : $"{char.ToUpperInvariant(text[0])}{text[1..]}";
}
