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
    public static (string By, string What) Why(CheckView view, CheckRun? run = null) => view.Rating.HeldBackBy switch
    {
        null when view.Rating.Level is null && IsLooking(view, run) => ("", "The tagger is looking at what repeats in the pictures."),
        null when view.Rating.Level is null => ("", NoWord(view).Why),
        null => ("", "Nothing holds it back."),
        RatingPart.Captions => ("Held back by: captions.", Has(view, CheckKind.NoCaptions) ? "No picture has one." : Has(view, CheckKind.SameCaptionOnAll) ? "All pictures have the same one."
            : $"{Share(Faults(view, CheckGroup.Caption), Readable(view))} {(Faults(view, CheckGroup.Caption) == 1 ? "is missing, or does" : "are missing, or do")} not seem right."),
        RatingPart.Quality when OnlyTwice(view) => ("Held back by: picture quality.",
            $"{LibraryText.Number(Faults(view, CheckGroup.Twice))} of {DatasetText.Pictures(view.Summary.Judged)} {(Faults(view, CheckGroup.Twice) == 1 ? "is" : "are")} there already."),
        RatingPart.Quality => ("Held back by: picture quality.",
            $"{LibraryText.Number(Faults(view, CheckGroup.Picture, CheckGroup.Twice))} of {DatasetText.Pictures(view.Summary.Judged)} {(Faults(view, CheckGroup.Picture, CheckGroup.Twice) == 1 ? "has" : "have")} a fault."),
        RatingPart.Amount => ("Held back by: the amount.", view.Rating.Different == 1 ? view.Summary.Judged == 1 ? "There is only 1 picture." : "There is only 1 different picture." : $"There are only {LibraryText.Number(view.Rating.Different)} different pictures."),
        RatingPart.Belongs => BelongsWords.Why(view) is var (by, what, _) ? (by, what) : default,
        _ => ("Held back by: variety.", Repeated(view))
    };

    public static string Help(CheckView view, CheckRun? run = null) => view.Rating.HeldBackBy switch
    {
        null when view.Rating.Level is null && IsLooking(view, run) => "The word comes when it is done.",
        null when view.Rating.Level is null => NoWord(view).Help,
        null when BelongsWords.IsToAsk(view) => "Nobody has said yet what always belongs to it. Tick it under “Belongs together”, and Studio looks for the picture that differs.",
        null => $"“Strong” needs the pictures compared too: whether all show the same {(view.Kind == LoraKind.Character ? "character" : view.Kind == LoraKind.Style ? "style" : "thing")}. Studio cannot do that yet.",
        RatingPart.Captions => Has(view, CheckKind.NoCaptions) ? "Studio can write them, in the step Captions." : Has(view, CheckKind.SameCaptionOnAll) ? "Studio can write one for each, in the step Captions." : "The step Check lists each, and Studio can write a better one.",
        RatingPart.Quality => (OnlyTwice(view), Faults(view, CheckGroup.Picture, CheckGroup.Twice) == 1) switch
        {
            (true, true) => "Take it out. The step Check shows it.",
            (true, false) => "Take them out. The step Check lists each.",
            (false, true) => "Take it out or bring a better one. The step Check shows it.",
            _ => "Take them out or bring better ones. The step Check lists each."
        },
        RatingPart.Amount => "Most LoRAs need 15 to 40 different ones.",
        RatingPart.Belongs => BelongsWords.Why(view).Help,
        _ => HelpVariety(Worst(view))
    };

    // Nothing else is missing by then: the quick part is over before the tagger begins.
    private static bool IsLooking(CheckView view, CheckRun? run) => run is { End: CheckEnd.None, IsWithTagger: true } && view.Record.IsComplete && view.Stills > 0 && view.Videos <= view.Pictures.Count;

    /// <summary>Whether the user's answer about the clothes is about these: then it can be changed.</summary>
    public static bool HasAnswer(CheckView view, VarietyAxis axis) =>
        axis.Aspect == VarietyAspect.Outfit && view.Record.Settings.Clothing is { } said && (axis.IsAnswered || string.Equals(said.Outfit, axis.Top?.Key, StringComparison.Ordinal));

    // The question is what holds most characters back, and it is put right with one click.
    private static string HelpVariety(List<VarietyAxis> worst)
    {
        var (first, isAsked) = (worst.FirstOrDefault(a => !a.IsAsked), worst.Any(a => a.IsAsked));
        return string.Join(" ", [.. first is null ? Array.Empty<string>() : [Bring(first.Aspect, first.Top?.Key ?? "", first.Missing)], .. isAsked ? ["Say in the step Check whether the clothes belong to the character."] : Array.Empty<string>()]);
    }

    /// <summary>Why there is no word: always the first thing that is missing, and never that nobody has looked when somebody has looked at some.</summary>
    private static (string Why, string Help) NoWord(CheckView view)
    {
        var judged = view.Summary.Judged;
        if (view.Pictures.Count == 0) return (view.Videos > 0 ? "There are only videos in it, and only still pictures are rated." : view.Trash > 0 ? "All its pictures are rated Trash." : "There is no picture in it.", "");
        if (view.Videos > view.Pictures.Count) return ("Most of them are videos, and only still pictures are rated.", "");
        if (view.Stills == 0) return ("There is no still picture in it, and only these are rated.", "");

        const string Again = "Check again: what was looked at already is not looked at twice.";
        if (!CheckRating.IsNearlyAll(view.NotMeasured, view.Stills) || view.Rating.Parts.Any(p => p is { Part: RatingPart.Amount, Level: null }) && view.NotMeasured > 0)
            return ($"Only {Share(judged, view.Stills)} pictures were looked at, and a word without the others would say too much.", Again);
        if (!view.Record.IsComplete) return ("The check was stopped before all pictures were compared with each other, and a word without that would say too much.", Again);
        if (view.Variety.Seen == 0) return ("Nobody has looked at what repeats in the pictures, and a word without that would say too much.", "The picture tagger does that, on this PC. It takes about a second per picture.");
        if (!CheckRating.IsNearlyAll(view.Variety.NotSeen, view.Variety.Seen + view.Variety.NotSeen))
            return ($"The tagger has looked at {Share(view.Variety.Seen, view.Variety.Seen + view.Variety.NotSeen)} pictures, and a word without the others would say too much.", "It takes about a second per picture, on this PC.");
        if (!CheckRating.IsNearlyAll(judged - Readable(view), judged))
            return ($"{Share(judged - Readable(view), judged)} captions cannot be read right now, and a word without them would say too much.", "Another program may have the files open. Studio looks again when you come back to its window.");
        return ("The tagger cannot tell enough about these pictures, and a word without that would say too much.", "So look yourself: does something repeat that is not to be learned?");
    }

    // At most three, or nobody reads them.
    private static string Repeated(CheckView view)
    {
        var worst = Worst(view).Take(3).ToList();
        var same = worst.Where(a => a.Top is { } top && top.Pictures.Count * 2 >= Known(a)).Select(a => $"{(a.Unknown.Count * 4 < a.Total ? Share(a.Top!.Pictures.Count, a.Total) : $"{LibraryText.Number(a.Top!.Pictures.Count)} of the {LibraryText.Number(Known(a))} that can be told")} {Does(a.Aspect, a.Top.Key)}").ToList();
        var missing = worst.Where(a => a.Missing.Count > 0 && !IsNearlyAlways(a)).Select(a => $"None {Missing(a.Missing[0]).Verb} {string.Join(" or ", a.Missing.Select(m => Missing(m).What))}.").ToList();
        return string.Join(" ", [.. same.Count > 0 ? [$"{string.Join(", ", same)}."] : Array.Empty<string>(), .. missing]);
    }

    // The distance before the light: in the order the page has them.
    private static List<VarietyAxis> Worst(CheckView view) => [.. view.Variety.Axes.Where(a => a.Level is not null && a.Level == view.Variety.Level)];

    private static int Known(VarietyAxis axis) => axis.Total - axis.Unknown.Count;

    private static string Share(int count, int of) => $"{LibraryText.Number(count)} of {LibraryText.Number(of)}";

    private static IReadOnlyList<CheckFinding> Open(CheckView view) => view.Open;

    private static bool Has(CheckView view, CheckKind kind) => Open(view).Any(f => f.Kind == kind);

    private static int Faults(CheckView view, params CheckGroup[] groups) =>
        CheckRating.Faulty(Open(view).Where(f => groups.Contains(f.Group)));

    private static bool OnlyTwice(CheckView view) => Faults(view, CheckGroup.Picture) == 0;

    /// <summary>Judged pictures whose caption could be read, also when there is none.</summary>
    private static int Readable(CheckView view) => view.Pictures.Count(p => p.IsJudged && p.Caption is not null);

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
        RatingPart.Belongs => kind switch
        {
            LoraKind.Style => "Whether all pictures have one look: photo or drawn, colour or black and white.",
            LoraKind.Concept => "Whether what the LoRA is to learn is in every picture.",
            _ => "Whether what always belongs to the character is the same in all of them. Studio does not compare faces yet, so Good is the best word so far."
        },
        RatingPart.Captions => "Whether each picture has one, and whether it fits its picture.",
        _ => "Blur, damage, colour, size, and pictures that are there twice."
    };

    /// <summary>The line under its name.</summary>
    public static string Small(CheckView view, RatingPart part) => part switch
    {
        _ when view.Stills == 0 => "No still picture",
        _ when !view.Record.IsComplete && CheckRating.IsNearlyAll(view.NotMeasured, view.Stills) && view.Rating.Parts.Single(p => p.Part == part).Level is null => "The check was stopped",
        RatingPart.Amount when !CheckRating.IsNearlyAll(view.NotMeasured, view.Stills) => $"{Share(view.Summary.Judged, view.Stills)} looked at",
        RatingPart.Amount when view.Rating.Different == 0 => "None can be read",
        RatingPart.Amount when view.Rating.Different + view.Pictures.Count(p => p.Measure?.State == MeasureState.Unreadable) is var all && all == view.Summary.Judged && all > view.Rating.Different =>
            $"{Share(view.Rating.Different, all)} can be read",
        RatingPart.Amount when view.Rating.Different == 1 && view.Summary.Judged > 1 => $"1 different one of {LibraryText.Number(view.Summary.Judged)}",
        RatingPart.Amount => view.Rating.Different == view.Summary.Judged ? DatasetText.Pictures(view.Summary.Judged) : $"{LibraryText.Number(view.Rating.Different)} different ones of {LibraryText.Number(view.Summary.Judged)}",
        RatingPart.Belongs => BelongsWords.Small(view),
        RatingPart.Variety => view.Variety.Level switch
        {
            null or >= DatasetLevel.Good when view.MayBeSeen < VarietyRules.LeastPictures => "Too few pictures to tell",
            null or >= DatasetLevel.Good when view.Variety.Seen == 0 => "Not looked at yet",
            null or >= DatasetLevel.Good when !CheckRating.IsNearlyAll(view.Variety.NotSeen + view.NotMeasured, view.Variety.Seen + view.Variety.NotSeen + view.NotMeasured) =>
                $"{Share(view.Variety.Seen, view.Variety.Seen + view.Variety.NotSeen + view.NotMeasured)} looked at",
            null => "The tagger cannot tell",
            DatasetLevel.Weak or DatasetLevel.Fair => "Too much is the same",
            _ => "Different enough"
        },
        _ when view.Summary.Judged == 0 => "Not looked at yet",
        RatingPart.Captions when Readable(view) == 0 => "None can be read",
        RatingPart.Captions => view.Pictures.All(p => !p.IsJudged || string.IsNullOrWhiteSpace(p.Caption)) ? "There are none" : Has(view, CheckKind.SameCaptionOnAll) ? "All are the same" : InOrder(view, Readable(view), CheckGroup.Caption),
        _ => InOrder(view, view.Summary.Judged, CheckGroup.Picture, CheckGroup.Twice)
    };

    private static string InOrder(CheckView view, int of, params CheckGroup[] groups) => $"{Share(of - Faults(view, groups), of)} in order";

    /// <summary>What was counted for a part without bars.</summary>
    public static IReadOnlyList<string> Facts(CheckView view, RatingPart part)
    {
        if (view.Stills == 0 && part is not RatingPart.Amount) return ["There is no still picture in it."];

        if (view.Summary.Judged == 0 && part is (RatingPart.Captions or RatingPart.Quality)) return ["Nobody has looked at these pictures as they are now."];

        string[] notLooked = view.NotMeasured == 0 ? [] : [$"{DatasetText.Pictures(view.NotMeasured)} {(view.NotMeasured == 1 ? "was" : "were")} not looked at yet."];
        switch (part)
        {
            case RatingPart.Amount:
                List<string> amount = ["15 to 40 different pictures are enough for most LoRAs. More of the same does not help."];
                var unreadable = view.Pictures.Count(p => p.Measure?.State == MeasureState.Unreadable);
                var copies = view.Summary.Judged - unreadable - view.Rating.Different;
                if (copies > 0) amount.Add($"{LibraryText.Number(copies)} more {(copies == 1 ? "is a copy of another one, and is" : "are copies of others, and are")} not counted.");
                if (unreadable > 0) amount.Add($"{LibraryText.Number(unreadable)} cannot be read, and {(unreadable == 1 ? "is" : "are")} not counted.");
                if (view.NotMeasured > 0) amount.Add($"{LibraryText.Number(view.NotMeasured)} {(view.NotMeasured == 1 ? "was not looked at yet, and is" : "were not looked at yet, and are")} not counted.");
                if (view.Videos > 0) amount.Add($"{DatasetText.Videos(view.Videos)} {(view.Videos == 1 ? "is" : "are")} not in it.");
                return amount;
            case RatingPart.Captions:
                var inUse = view.Summary.Judged - Readable(view);

                // Only a note, and told all the same: whoever wants the word in them looks here.
                var lacking = view.Findings.Where(f => f.Kind == CheckKind.TriggerMissing).ToList();
                string[] noTrigger = [.. lacking.Where(f => !view.IsFine(f)).Select(f => Fact(f.Kind, f.Pictures.Count))];
                const string fine = "What was found at the captions you called fine.", others = "What else was found at the captions you called fine.";
                return [.. Readable(view) == 0 ? Array.Empty<string>() : Said(CheckGroup.Caption, noTrigger.Length > 0 ? null : lacking.Count > 0 ? fine : "Nothing was found at the captions.", noTrigger.Length > 0 ? others : fine), .. noTrigger,
                    .. inUse > 0 ? [$"{DatasetText.Captions(inUse)} cannot be read right now."] : Array.Empty<string>(), .. view.NotCompared + view.CannotSay > 0 ? [$"{DatasetText.Captions(view.NotCompared + view.CannotSay)} {(view.NotCompared + view.CannotSay == 1 ? "was not compared with its picture" : "were not compared with their pictures")}."] : Array.Empty<string>(), .. notLooked];
            case RatingPart.Quality:
                return [.. Said(CheckGroup.Picture, "No picture is blurred, badly damaged, empty or too small.", "What was found at the pictures you called fine."),
                    .. Said(CheckGroup.Twice, view.Record.IsComplete && view.NotMeasured == 0 ? "No picture is there twice." : null, "That some are there twice you called fine."),
                    .. view.Record.IsComplete ? Array.Empty<string>() : ["Not all pictures were compared with each other."], .. notLooked];
            default:
                return [];
        }

        IEnumerable<string> Said(CheckGroup group, string? none, string fine)
        {
            var open = Open(view).Where(f => f.Group == group).GroupBy(f => f.Kind).Select(g => Fact(g.Key, g.Sum(f => f.Pictures.Count))).ToList();
            return open.Count > 0 ? open : view.Findings.Any(f => f.Weight != CheckWeight.Note && f.Group == group) ? [fine] : none is null ? [] : [none];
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
            CheckKind.TriggerMissing => $"{DatasetText.Captions(n)} {(n == 1 ? "does" : "do")} not hold the trigger word. AI-Toolkit adds it by itself, unless it is a part of a longer word there.",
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
        (VarietyAspect.Outfit, "nude" or "completely_nude") => "are nude",
        (VarietyAspect.Outfit, "topless") => "are topless",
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
        (_, "thing") => "show things",
        _ => $"show a {key}"
    };

    /// <summary>Beside its bar.</summary>
    public static string Says(VarietyAxis axis, LoraKind kind)
    {
        if (axis.IsSettled) return "Belongs to the character";
        if (axis.Total == 0) return "Nobody is in them";
        if (axis.Level is null || axis.Top is not { } top)
            return Known(axis) * 2 < axis.Total && axis.Total >= VarietyRules.LeastPictures ? "Not known for most" : Known(axis) < VarietyRules.LeastKnown ? "Too few to tell" : VarietyRules.IsItself(axis.Aspect, kind) ? "May be the concept itself" : "Nobody is in most of them";

        var value = Value(axis.Aspect, top.Key).ToLowerInvariant();
        return IsNearlyAlways(axis) ? $"Nearly always: {value}"
            : axis.Missing.Count > 0 ? Upper(string.Join(", ", axis.Missing.Select(m => Missing(m).No)))
            : top.Pictures.Count >= VarietyRules.Mostly * Known(axis) ? $"Mostly: {value}" : "Varied";
    }

    // Then it says enough, and what is missing goes without saying.
    private static bool IsNearlyAlways(VarietyAxis axis) => axis.Top is { } top && top.Pictures.Count >= 0.9 * axis.Total;

    /// <summary>What the user can do about it. Never more of what repeats.</summary>
    /// <param name="top">What repeats.</param>
    public static string Bring(VarietyAspect aspect, string top, IReadOnlyList<string> missing) => aspect switch
    {
        VarietyAspect.Distance when top == "face" || missing is ["whole"] => "Bring some from further away.",
        VarietyAspect.Distance when top == "whole" || missing is ["face"] => "Bring some from nearer.",
        VarietyAspect.Distance => "Bring some from nearer and from further away.",
        VarietyAspect.View when top == "side" => "Bring some from the front and from behind.",
        VarietyAspect.View when top == "behind" => "Bring some from the front and from the side.",
        VarietyAspect.View => missing.Count == 1 ? $"Bring some {Missing(missing[0]).What}." : "Bring some from the side and from behind.",
        VarietyAspect.Background => "Bring some from another place. 5 or 6 are enough.",
        VarietyAspect.Outfit => "Bring some with other clothes.",
        VarietyAspect.Pose => "Bring some in other poses.",
        VarietyAspect.Expression => "Bring some with other expressions.",
        VarietyAspect.Light => "Bring some in another light.",
        _ => "Bring 5 or 6 of something else in this style."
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
