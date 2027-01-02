using DiffusionNexus.Studio.Core;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Components.Pages.Datasets;
using DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;

namespace DiffusionNexus.Studio.Electron.Services.Datasets.Checking;

/// <summary>Every sentence of the rating and of what repeats in the pictures (#199, #200).</summary>
internal static class RatingWords
{
    // ---------- the rating ----------

    public static string Word(CheckView view) => !view.WasChecked ? CheckWords.NotChecked : view.Rating.Level is { } level ? Level(level) : "Not rated yet";

    /// <summary>The colour of a level. It never stands alone: the word is beside it.</summary>
    public static string Css(DatasetLevel? level) => level is { } known ? $"lv-{known.ToString().ToLowerInvariant()}" : "lv-none";

    public static string Level(DatasetLevel? level) => level?.ToString() ?? "Not checked";

    /// <summary>"Held back by: variety." and "18 of 22 are from the front." The first is empty when nothing holds it back.</summary>
    public static (string By, string What) Why(CheckView view) => view.Rating.HeldBackBy switch
    {
        null when view.Rating.Level is null && view.Variety.Axes.Count > 0 && view.NotSeen == 0 => ("", "The tagger cannot tell enough about these pictures, and a word without that would say too much."),
        null when view.Rating.Level is null => ("", "Nobody has looked at what repeats in the pictures, and a word without that would say too much."),
        null => ("", "Nothing holds it back."),
        RatingPart.Captions => ("Held back by: captions.", Has(view, CheckKind.NoCaptions) ? "No picture has one." : Has(view, CheckKind.SameCaptionOnAll) ? "All pictures have the same one."
            : $"{LibraryText.Number(Faults(view, CheckGroup.Caption))} of {LibraryText.Number(view.Summary.Judged)} are missing, or do not seem right."),
        RatingPart.Quality => ("Held back by: picture quality.",
            $"{LibraryText.Number(Faults(view, CheckGroup.Picture, CheckGroup.Twice))} of {DatasetText.Pictures(view.Summary.Judged)} {(Faults(view, CheckGroup.Picture, CheckGroup.Twice) == 1 ? "has" : "have")} a fault."),
        RatingPart.Amount => ("Held back by: the amount.", view.Rating.Different == 1 ? "There is only 1 picture." : $"There are only {LibraryText.Number(view.Rating.Different)} different pictures."),
        RatingPart.Belongs => ("Held back by: pictures that do not belong.", ""),
        _ => ("Held back by: variety.", Repeated(view))
    };

    public static string Help(CheckView view) => view.Rating.HeldBackBy switch
    {
        null when view.Rating.Level is null => view.Variety.Axes.Count > 0 && view.NotSeen == 0 ? "So look yourself: does something repeat that is not to be learned?" : "The picture tagger does that, on this PC. It takes about a second per picture.",
        null => $"“Strong” needs the pictures compared too: whether all show the same {(view.Kind == LoraKind.Character ? "character" : view.Kind == LoraKind.Style ? "style" : "thing")}. Studio cannot do that yet.",
        RatingPart.Captions => Has(view, CheckKind.NoCaptions) ? "Studio can write them, in the step Captions." : "Each is in the list below, and Studio can write a better one.",
        RatingPart.Quality => "Take them out or bring better ones. Each is in the list below.",
        RatingPart.Amount => "Most LoRAs need 15 to 40 different ones.",
        RatingPart.Belongs => "",
        _ => Worst(view) is [var axis, ..] ? Bring(axis.Aspect, axis.Missing, view.Kind) : ""
    };

    // At most three, or nobody reads them.
    private static string Repeated(CheckView view)
    {
        var worst = Worst(view).Take(3).ToList();
        var same = worst.Where(a => a.Top is { } top && top.Pictures.Count * 2 >= a.Total).Select(a => $"{Share(a.Top!.Pictures.Count, a.Total)} {Does(a.Aspect, a.Top.Key)}").ToList();
        var missing = worst.Where(a => a.Missing.Count > 0 && !IsNearlyAlways(a)).Select(a => $"None {Missing(a.Missing[0]).Verb} {string.Join(" or ", a.Missing.Select(m => Missing(m).What))}.").ToList();
        return string.Join(" ", [.. same.Count > 0 ? [$"{string.Join(", ", same)}."] : Array.Empty<string>(), .. missing]);
    }

    // The distance before the light: in the order the page has them.
    private static List<VarietyAxis> Worst(CheckView view) => [.. view.Variety.Axes.Where(a => a.Level is not null && a.Level == view.Variety.Level && !a.IsAsked)];

    private static string Share(int count, int of) => $"{LibraryText.Number(count)} of {LibraryText.Number(of)}";

    private static IEnumerable<CheckFinding> Open(CheckView view) => view.Findings.Where(f => f.Weight != CheckWeight.Note && !view.IsFine(f));

    private static bool Has(CheckView view, CheckKind kind) => Open(view).Any(f => f.Kind == kind);

    private static int Faults(CheckView view, params CheckGroup[] groups) =>
        Open(view).Where(f => !f.IsAboutSet && groups.Contains(f.Group)).SelectMany(f => f.Pictures).Distinct(StringComparer.OrdinalIgnoreCase).Count();

    // ---------- its five parts ----------

    public static string Part(RatingPart part) => part switch
    {
        RatingPart.Belongs => "Belongs together",
        RatingPart.Quality => "Picture quality",
        _ => part.ToString()
    };

    /// <summary>What is looked at for it, for "How is this worked out?".</summary>
    public static string LookedAt(RatingPart part, LoraKind kind) => part switch
    {
        RatingPart.Amount => "How many different pictures there are. One that is there twice counts once.",
        RatingPart.Variety => kind == LoraKind.Character ? "How much repeats: distance, view, background, clothes, pose, expression, light." : "How much repeats: what is shown, background, distance, light.",
        RatingPart.Belongs => "Whether all pictures show the same one. Studio cannot tell that yet.",
        RatingPart.Captions => "Whether each picture has one, and whether it fits its picture.",
        _ => "Blur, damage, colour, size, and pictures that are there twice."
    };

    /// <summary>The line under its name.</summary>
    public static string Small(CheckView view, RatingPart part) => part switch
    {
        RatingPart.Amount => view.Rating.Different == view.Summary.Judged ? DatasetText.Pictures(view.Summary.Judged) : $"{LibraryText.Number(view.Rating.Different)} different ones of {LibraryText.Number(view.Summary.Judged)}",
        RatingPart.Variety => view.Variety.Level switch
        {
            null when view.Summary.Judged < VarietyRules.LeastPictures => "Too few pictures to tell",
            null => view.Variety.Axes.Count > 0 && view.NotSeen == 0 ? "The tagger cannot tell" : "Not looked at yet",
            DatasetLevel.Weak or DatasetLevel.Fair => "Too much is the same",
            _ => "Different enough"
        },
        RatingPart.Belongs => "Studio cannot tell yet",
        RatingPart.Captions => Has(view, CheckKind.NoCaptions) ? "There are none" : Has(view, CheckKind.SameCaptionOnAll) ? "All are the same" : InOrder(view, CheckGroup.Caption),
        _ => InOrder(view, CheckGroup.Picture, CheckGroup.Twice)
    };

    private static string InOrder(CheckView view, params CheckGroup[] groups) => $"{LibraryText.Number(view.Summary.Judged - Faults(view, groups))} of {LibraryText.Number(view.Summary.Judged)} in order";

    /// <summary>What was counted for a part without bars.</summary>
    public static IReadOnlyList<string> Facts(CheckView view, RatingPart part)
    {
        switch (part)
        {
            case RatingPart.Amount:
                List<string> amount = ["15 to 40 different pictures are enough for most LoRAs. More of the same does not help."];
                if (view.Rating.Different < view.Summary.Judged) amount.Add($"{LibraryText.Number(view.Summary.Judged - view.Rating.Different)} more {(view.Summary.Judged - view.Rating.Different == 1 ? "is" : "are")} there twice, and {(view.Summary.Judged - view.Rating.Different == 1 ? "counts" : "count")} once.");
                if (view.Videos > 0) amount.Add($"{DatasetText.Videos(view.Videos)} {(view.Videos == 1 ? "is" : "are")} not in it.");
                return amount;
            case RatingPart.Belongs:
                return [$"Studio cannot compare yet whether all pictures show the same {(view.Kind == LoraKind.Character ? "character" : view.Kind == LoraKind.Style ? "style" : "thing")}.", "So look yourself for one that does not belong. Until then no dataset is rated better than Good."];
            case RatingPart.Captions:
                return [.. Said(CheckGroup.Caption, "Nothing was found at the captions."), .. view.NotCompared + view.CannotSay > 0 ? [$"{DatasetText.Captions(view.NotCompared + view.CannotSay)} could not be held against {(view.NotCompared + view.CannotSay == 1 ? "its picture" : "their pictures")}."] : Array.Empty<string>()];
            case RatingPart.Quality:
                return [.. Said(CheckGroup.Picture, "No picture is blurred, damaged, empty or too small."), .. Said(CheckGroup.Twice, "No picture is there twice.")];
            default:
                return [];
        }

        IEnumerable<string> Said(CheckGroup group, string none)
        {
            var open = Open(view).Where(f => f.Group == group).GroupBy(f => f.Kind).Select(g => Fact(g.Key, g.Sum(f => f.Pictures.Count))).ToList();
            return open.Count > 0 ? open : [none];
        }
    }

    private static string Fact(CheckKind kind, int n)
    {
        var (pictures, is_, has) = (DatasetText.Pictures(n), n == 1 ? "is" : "are", n == 1 ? "has" : "have");
        return kind switch
        {
            CheckKind.Unreadable => $"{pictures} cannot be read.",
            CheckKind.Empty => $"{pictures} {is_} empty.",
            CheckKind.Soft => n == 1 ? "1 picture is blurred, or was enlarged." : $"{pictures} are blurred, or were enlarged.",
            CheckKind.JpegDamage => $"{pictures} {is_} damaged by strong compression.",
            CheckKind.ColourCast => $"{pictures} {has} another colour of light than the others.",
            CheckKind.TooSmall => $"{pictures} {is_} small for this model.",
            CheckKind.SamePicture => $"{pictures} {is_} there more than once.",
            CheckKind.NoCaptions => "No picture has a caption.",
            CheckKind.NoCaption => $"{pictures} {has} no caption.",
            CheckKind.Refusal => $"{DatasetText.Captions(n)} {is_} a refusal of the AI that was to write {(n == 1 ? "it" : "them")}.",
            CheckKind.TriggerMissing => $"{DatasetText.Captions(n)} {(n == 1 ? "does" : "do")} not hold the trigger word.",
            CheckKind.SameCaption => $"{pictures} share a caption with another one.",
            CheckKind.SameCaptionOnAll => "All pictures have the same caption.",
            CheckKind.WrongCaption => $"{DatasetText.Captions(n)} {(n == 1 ? "does" : "do")} not seem to be about {(n == 1 ? "its picture" : "their pictures")}.",
            _ => $"{pictures}: {CheckWords.Title(new CheckFinding(kind, CheckWeight.Look, [], true, "", new CheckFacts(Count: n)))}."
        };
    }

    // ---------- what repeats ----------

    public static string Aspect(VarietyAspect aspect, LoraKind kind) => aspect switch
    {
        VarietyAspect.Distance => "How close",
        VarietyAspect.View => "From where",
        VarietyAspect.Subject => kind == LoraKind.Concept ? "Who or what" : "What it shows",
        _ => aspect.ToString()
    };

    /// <summary>A part of a bar: "Upper body".</summary>
    public static string Value(VarietyAspect aspect, string key) => (aspect, key) switch
    {
        (VarietyAspect.Distance, "whole") => "Whole figure",
        (VarietyAspect.Distance, "knees") => "To the knees",
        (VarietyAspect.Distance, "upper") => "Upper body",
        (_, "people") => "Several people",
        (_, "open_mouth") => "Mouth open",
        (_, "closed_eyes") => "Eyes closed",
        (_, "day") => "Daylight",
        _ => Upper(key.Replace('_', ' '))
    };

    /// <summary>After "18 of 22": "are from the front".</summary>
    public static string Does(VarietyAspect aspect, string key) => (aspect, key) switch
    {
        (VarietyAspect.Distance, "whole") => "show the whole figure",
        (VarietyAspect.Distance, "knees") => "show it down to the knees",
        (VarietyAspect.Distance, "upper") => "show the upper body",
        (VarietyAspect.Distance, _) => "show only the face",
        (VarietyAspect.View, "front") => "are from the front",
        (VarietyAspect.View, "side") => "are from the side",
        (VarietyAspect.View, _) => "are from behind",
        (VarietyAspect.Background, "plain") => "have a plain background",
        (VarietyAspect.Background, _) => $"are {key}",
        (VarietyAspect.Outfit, _) => $"wear the same: {key.Replace('_', ' ')}",
        (VarietyAspect.Pose, _) => $"are {key}",
        (VarietyAspect.Expression, "smiling") => "smile",
        (VarietyAspect.Expression, "open_mouth") => "have an open mouth",
        (VarietyAspect.Expression, "closed_eyes") => "have closed eyes",
        (VarietyAspect.Expression, _) => $"look {key}",
        (VarietyAspect.Light, "day") => "are in daylight",
        (VarietyAspect.Light, "evening") => "are in the evening",
        (VarietyAspect.Light, "night") => "are at night",
        (VarietyAspect.Light, _) => "are dark",
        (_, "people") => "show several people",
        (_, "nature" or "food") => $"show {key}",
        (_, "animal") => "show an animal",
        _ => $"show a {key}"
    };

    /// <summary>Beside its bar.</summary>
    public static string Says(VarietyAxis axis)
    {
        if (axis.IsSettled) return "Belongs to the character";
        if (axis.Total == 0) return "Nobody is in them";
        if (axis.Level is null || axis.Top is not { } top) return axis.Total < VarietyRules.LeastPictures ? "Too few to tell" : "Not known for most";

        var value = Value(axis.Aspect, top.Key).ToLowerInvariant();
        return IsNearlyAlways(axis) ? $"Nearly always: {value}"
            : axis.Missing.Count > 0 ? Upper(string.Join(", ", axis.Missing.Select(m => Missing(m).No)))
            : top.Pictures.Count >= VarietyRules.Mostly * axis.Total ? $"Mostly: {value}" : "Varied";
    }

    // Then it says enough, and what is missing goes without saying.
    private static bool IsNearlyAlways(VarietyAxis axis) => axis.Top is { } top && top.Pictures.Count >= 0.9 * axis.Total;

    /// <summary>What the user can do about it.</summary>
    public static string Bring(VarietyAspect aspect, IReadOnlyList<string> missing, LoraKind kind) => aspect switch
    {
        VarietyAspect.Distance => "Bring some from nearer and from further away.",
        VarietyAspect.View => missing.Count == 1 ? $"Bring some {Missing(missing[0]).What}." : "Bring some from the side and from behind.",
        VarietyAspect.Background => "Bring some from another place. 5 or 6 are enough.",
        VarietyAspect.Outfit => "Bring some with other clothes, or say above that the clothes belong to the character.",
        VarietyAspect.Pose => "Bring some in other poses.",
        VarietyAspect.Expression => "Bring some with other expressions.",
        VarietyAspect.Light => "Bring some in another light.",
        _ => kind == LoraKind.Style ? "Bring 5 or 6 of something else in this style." : "Bring some with others, or without anybody."
    };

    private static (string No, string Verb, string What) Missing(string key) => key switch
    {
        "side" => ("none from the side", "is", "from the side"),
        "behind" => ("none from behind", "is", "from behind"),
        "face" => ("no face close up", "shows", "the face close up"),
        "whole" => ("no whole figure", "shows", "the whole figure"),
        _ => ("no upper body", "shows", "the upper body")
    };

    private static string Upper(string text) => $"{char.ToUpperInvariant(text[0])}{text[1..]}";
}
