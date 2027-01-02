using System.Globalization;
using DiffusionNexus.Studio.Core;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Components.Pages.Datasets;
using DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;

namespace DiffusionNexus.Studio.Electron.Services.Datasets.Checking;

/// <summary>Every sentence of the check (#139).</summary>
internal static class CheckWords
{
    public const string NotChecked = "Not checked yet";

    /// <summary>"Look at these 6 pictures first".</summary>
    public static string Verdict(CheckSummary sum) => sum.Verdict switch
    {
        CheckVerdict.NotReady => $"Not ready: {LibraryText.Count(sum.Fixes, "thing", "things")} to fix",
        CheckVerdict.LookFirst => sum.PicturesToLookAt switch
        {
            0 => "Look at this first",
            1 => "Look at this picture first",
            _ => $"Look at these {DatasetText.Pictures(sum.PicturesToLookAt)} first"
        },
        _ when sum.Judged == 0 => "Nothing was checked",
        CheckVerdict.Ready => "Ready",
        _ => "Ready, as far as it was checked"
    };

    /// <summary>Over the list. The rating above it has a word of its own, and the two must not say different things.</summary>
    public static string Verdict(CheckView view) => view.Summary switch
    {
        { Verdict: CheckVerdict.LookFirst, PicturesToLookAt: 0 } when view.Open.Count > 1 => "Look at these first",
        { Verdict: CheckVerdict.Ready or CheckVerdict.ReadyAsFar, Judged: > 0 } when view.Rating.Level < DatasetLevel.Good => "No single picture needs work",
        _ => Verdict(view.Summary)
    };

    /// <summary>In place of the rows when there are none.</summary>
    public static string Empty(CheckView view, CheckFilter filter) =>
        filter != CheckFilter.All ? "Nothing here." : view.Rating.Level < DatasetLevel.Good ? "Nothing to fix here. What holds the set back is said above." : "Nothing to fix and nothing to look at.";

    /// <summary>At "It's fine".</summary>
    public static string FineTip(CheckFinding finding) =>
        finding.Kind == CheckKind.Repeats ? "It leaves this list. The rating stays: the pictures are no different for it" : "It does not count any more, until the picture or its caption changes";

    /// <summary>"31 of 37 pictures are in order, 1 rated Trash is left out · checked today at 14:02". Both times are the PC's own.</summary>
    public static string Line(CheckSummary sum, int trash, DateTime at, DateTime now)
    {
        // Here and not below: a line more would push the rows down at the click on "Trash".
        var left = trash == 0 ? "" : $", {LibraryText.Number(trash)} rated Trash {(trash == 1 ? "is" : "are")} left out";
        var day = at.Date == now.Date ? "today at " : at.Date == now.Date.AddDays(-1) ? "yesterday at " : at.ToString("yyyy-MM-dd ", CultureInfo.InvariantCulture);
        return $"{LibraryText.Number(sum.InOrder)} of {DatasetText.Pictures(sum.Judged)} {(sum.Judged == 1 ? "is" : "are")} in order{left} · checked {day}{at.ToString("HH:mm", CultureInfo.InvariantCulture)}";
    }

    /// <summary>What the verdict says nothing about, a sentence each. The first is always about what the tagger does, also when it is done: the rows below do not move then.</summary>
    /// <param name="run">The check that runs, or ran last, of this version.</param>
    public static IReadOnlyList<string> LeftOut(CheckView view, CheckRun? run = null)
    {
        List<string> all = [];
        if (view.Captions > 0) all.Add(Comparison(view, run));
        else if (view.MayBeSeen >= VarietyRules.LeastPictures && view.Variety.Seen + view.NotSeen > 0) all.Add(Look(view, run));
        if (view.NotMeasured > 0)
        {
            var (were, they) = view.NotMeasured == 1 ? ("was", "it is new, was") : ("were", "they are new, were");
            all.Add(view.Record.IsComplete
                ? $"{DatasetText.Pictures(view.NotMeasured)} {were} not looked at: {they} changed since the check, or could not be opened."
                : $"The check was stopped: {DatasetText.Pictures(view.NotMeasured)} {were} not looked at.");
        }
        else if (!view.Record.IsComplete)
        {
            all.Add("The check was stopped before all pictures were compared with each other.");
        }

        if (view.UnreadCaptions > 0) all.Add($"{DatasetText.Captions(view.UnreadCaptions)} cannot be read right now, so nothing is said about {(view.UnreadCaptions == 1 ? "it" : "them")}.");
        if (view.Animated > 0) all.Add($"{DatasetText.Pictures(view.Animated)} {(view.Animated == 1 ? "moves" : "move")}. Studio checks still pictures only.");
        if (view.Videos > 0) all.Add($"{DatasetText.Videos(view.Videos)} {(view.Videos == 1 ? "is" : "are")} not checked.");
        return all;
    }

    // Without a caption there is only this to say.
    private static string Look(CheckView view, CheckRun? run)
    {
        if (run is { End: CheckEnd.None, IsWithTagger: true }) return "The tagger is looking at the pictures.";
        if (view.NotSeen == 0) return "The tagger has looked at what repeats in the pictures.";

        var text = view.Variety.Seen == 0 ? "Nobody has looked at what repeats in the pictures."
            : $"The tagger has looked at {LibraryText.Number(view.Variety.Seen)} of {LibraryText.Number(view.Variety.Seen + view.NotSeen)} pictures.";
        return run is { NotCompared: { } why } ? $"{text} {why}" : text;
    }

    private static string Comparison(CheckView view, CheckRun? run)
    {
        if (run is { End: CheckEnd.None, IsWithTagger: true }) return "The captions are being compared with their pictures.";
        if (!view.HasEnoughToCompare && view.MayBeSeen >= CaptionMatch.LeastPictures && view.NotMeasured > 0) return $"Captions can be compared as soon as {CaptionMatch.LeastPictures} pictures were looked at.";
        if (!view.HasEnoughToCompare) return $"With fewer than {CaptionMatch.LeastPictures} pictures captions cannot be compared with them.";

        // Only the pictures without a caption are left: the line is about them.
        if (view.NotCompared == 0 && view.NotSeen > 0) return Look(view, run);
        if (view.NotCompared > 0)
        {
            var others = view.NotSeen - view.NotCompared;
            var text = $"{DatasetText.Captions(view.NotCompared)} {(view.NotCompared == 1 ? "was not compared with its picture" : "were not compared with their pictures")}"
                + (others > 0 ? $", and {LibraryText.Number(others)} more {(others == 1 ? "picture was" : "pictures were")} not looked at by the tagger." : ".");
            if (run is { NotCompared: { } why }) return $"{text} {why}";
            return text;
        }

        return view.CannotSay > 0
            ? $"{DatasetText.Captions(view.CannotSay)} {(view.CannotSay == 1 ? "has" : "have")} too few words the tagger knows to be compared."
            : "The captions were compared with what the tagger sees in their pictures.";
    }

    public static string Progress(CheckRun run) => run.Phase switch
    {
        CheckPhase.Looking => $"Looking at the pictures, {Counted(run)}",
        CheckPhase.Comparing => $"Comparing them with each other, {Counted(run)}",
        CheckPhase.Fetching => $"Downloading the picture tagger, {SizeText.Of(run.Done)} of {SizeText.Of(run.Total)}",
        CheckPhase.Loading => "Starting the picture tagger",
        _ => $"The tagger looks at the pictures, {Counted(run)}"
    };

    /// <summary>In the place of the progress when the tagger's part is over.</summary>
    public static string Ended(CheckRun run) =>
        run.End == CheckEnd.Stopped ? "The tagger was stopped. What it has seen is kept" : run.End == CheckEnd.Failed || run.NotCompared is not (null or DatasetChecks.SomeNotShownText) ? "The tagger did not look at the pictures" : "The tagger has looked at the pictures";

    /// <summary>For the check of another version.</summary>
    public static string Elsewhere(CheckRun run) => $"Another dataset is being checked{(run.Phase is CheckPhase.Fetching or CheckPhase.Loading ? "" : $", {Counted(run)}")}";

    private static string Counted(CheckRun run) => $"{LibraryText.Number(run.Done)} of {LibraryText.Number(run.Total)}";

    public static string Title(CheckFinding finding)
    {
        var (n, word) = (finding.Facts.Count ?? 0, finding.Facts.Word);
        return finding.Kind switch
        {
            CheckKind.Unreadable => "The picture cannot be read",
            CheckKind.Empty => "The picture is empty",
            CheckKind.Soft => "The picture is blurred, or was enlarged",
            CheckKind.JpegDamage => finding.Weight == CheckWeight.Note ? "The picture was compressed quite a bit" : "The picture is damaged by strong compression",
            CheckKind.ColourCast => $"The colours lean to {word}",
            CheckKind.TooSmall => "The picture is small for this model",
            CheckKind.ExtremeShape => "The picture is very long",
            CheckKind.FewPictures => $"Only {DatasetText.Pictures(n)}",
            CheckKind.SamePicture when finding.Weight == CheckWeight.Note => $"A picture and {(n > 2 ? $"{LibraryText.Number(n - 1)} parts" : "a part")} of it",
            CheckKind.SamePicture => $"The same picture {(n > 2 ? $"{LibraryText.Number(n)} times" : "twice")}",
            CheckKind.NoCaption => "There is no caption",
            CheckKind.NoCaptions => "No picture has a caption",
            CheckKind.Refusal => "The caption is a refusal of the AI that was to write it",
            CheckKind.TriggerMissing => $"{DatasetText.Captions(n)} {(n == 1 ? "does" : "do")} not hold “{word}”",
            CheckKind.TriggerTwice => $"The trigger word is in {DatasetText.Captions(n)} more than once",
            CheckKind.TriggerQuestion => $"Is “{word}” the trigger word?",
            CheckKind.SameCaption => finding.Weight == CheckWeight.Note ? $"{DatasetText.Captions(n)} are only “{word}”" : $"{DatasetText.Pictures(n)} have the same caption",
            CheckKind.SameCaptionOnAll => finding.Weight == CheckWeight.Note ? $"Every caption is only “{word}”" : "All pictures have the same caption",
            CheckKind.Boilerplate => $"{DatasetText.Captions(n)} {(n == 1 ? "begins" : "begin")} with words about the picture as such",
            CheckKind.CutOff => "The caption may be cut off",
            CheckKind.MixedStyle => "The caption is of another style than the others",
            CheckKind.LongCaptions => $"{DatasetText.Captions(n)} {(n == 1 ? "is" : "are")} very long for this model",
            CheckKind.WrongCaption => finding.Weight == CheckWeight.Note ? "The caption may not fit this picture" : "The caption does not seem to be about this picture",
            CheckKind.WrongColour => "The colour may be wrong",
            CheckKind.Writing => "There is writing in the picture",
            CheckKind.Shared => "Nearly all pictures share something no caption says",
            CheckKind.Repeats => $"{LibraryText.Number(n)} of {DatasetText.Pictures(finding.Facts.Of ?? 0)} {RatingWords.Does(finding.Facts.Aspect ?? VarietyAspect.Outfit, word ?? "")}",
            CheckKind.Differs or CheckKind.DiffersMuch => BelongsWords.Title(finding),
            _ => throw new ArgumentOutOfRangeException(nameof(finding), finding.Kind, null)
        };
    }

    public static string Why(CheckFinding finding)
    {
        var (width, height, word) = (LibraryText.Number(finding.Facts.Width ?? 0), LibraryText.Number(finding.Facts.Height ?? 0), finding.Facts.Word);
        return finding.Kind switch
        {
            CheckKind.Unreadable => "The file is damaged, cut off, or no picture at all. A training stops at it, or skips it.",
            CheckKind.Empty => "It is nearly one single colour, so there is nothing to learn from it.",
            CheckKind.Soft => "Its fine detail is missing everywhere, also where it is sharpest. The LoRA learns to draw it that way.",
            CheckKind.JpegDamage => $"The blocks of JPEG compression show{(finding.Facts.Count is { } quality ? $", its quality is about {quality} of 100" : "")}. The LoRA can learn them as a pattern.",
            CheckKind.ColourCast => $"Its light is much more {word} than that of the other pictures.",
            CheckKind.TooSmall => $"It has {width} × {height} pixels, and the model trains with about {LibraryText.Number(finding.Facts.Count ?? 0)} × {LibraryText.Number(finding.Facts.Count ?? 0)}.",
            CheckKind.ExtremeShape => $"It has {width} × {height} pixels. A trainer crops or shrinks a picture of that shape.",
            CheckKind.FewPictures => "Most LoRAs need 15 to 40, to learn what stays the same and what changes.",
            CheckKind.SamePicture when finding.Weight == CheckWeight.Note => "A close-up made that way is fine, as long as it is sharp.",
            CheckKind.SamePicture => $"{How(finding.Facts.How)} In a training the picture counts more than the others.{(finding.Facts.CaptionsDiffer ? " Their captions differ." : "")}",
            CheckKind.NoCaption => "Without one the LoRA cannot tell what in this picture belongs to its subject.",
            CheckKind.NoCaptions => "Without captions a LoRA cannot tell what belongs to its subject from what is only in the pictures.",
            CheckKind.Refusal => "A training would take it for the description of the picture.",
            CheckKind.TriggerMissing => "AI-Toolkit puts the trigger word in front by itself when it trains, unless it is a part of a longer word there. Civitai, or another program, may not.",
            CheckKind.TriggerTwice => $"“{word}” once is enough.",
            CheckKind.TriggerQuestion => "Many captions begin with it. When you say so above, Studio says how many do not hold it.",
            CheckKind.SameCaption or CheckKind.SameCaptionOnAll when finding.Weight == CheckWeight.Note => "Some train like that on purpose: everything in the pictures then belongs to that word.",
            CheckKind.SameCaption => "A caption helps when it says what is in its own picture.",
            CheckKind.SameCaptionOnAll => "A LoRA cannot tell from it what belongs to its subject and what is only in one picture.",
            CheckKind.Boilerplate => "“The image shows …” and the like say nothing about what is in it.",
            CheckKind.CutOff => "It ends in the middle of a sentence, and the others do not.",
            CheckKind.MixedStyle => "Some captions are tags and some are sentences. One style for all is easier to use later.",
            CheckKind.LongCaptions => $"AI-Toolkit takes only the first 75 tokens of a caption for this model, about {CheckRules.MostWords} words, and leaves out the rest.",
            CheckKind.WrongCaption => (Tags(finding.Facts.Says), Tags(finding.Facts.Sees)) switch
            {
                ("", "") => "What it says fits other pictures of this version better.",
                ("", var sees) => $"The tagger sees: {sees}.",
                (var says, "") => $"It says: {says}, and the tagger does not see that.",
                var (says, sees) => $"It says: {says}. The tagger sees: {sees}."
            },
            CheckKind.WrongColour => $"The caption says {Tags(finding.Facts.Says)}, the tagger sees {Tags(finding.Facts.Sees)}.",
            CheckKind.Writing => $"The tagger sees: {Tag(word ?? "")}. The LoRA may learn to draw it. When it belongs there, say so in the caption.",
            CheckKind.Shared => Upper($"{string.Join(", ", (finding.Facts.Shared ?? []).Select(s => $"{InWords(s.Word)} ({LibraryText.Number(s.Pictures)} of {LibraryText.Number(finding.Facts.Of ?? 0)})"))}. The LoRA learns that as part of its subject."),
            CheckKind.Repeats => "The LoRA takes what is always there for a part of its subject.",
            CheckKind.Differs or CheckKind.DiffersMuch => BelongsWords.Why(finding),
            _ => throw new ArgumentOutOfRangeException(nameof(finding), finding.Kind, null)
        };
    }

    /// <summary>What solves it, and who (#220). Null: it is only a note, and there is nothing to solve.</summary>
    /// <param name="isTried">Studio has written this caption already.</param>
    public static (string Who, string What)? Solution(CheckFinding finding, bool isTried)
    {
        ArgumentNullException.ThrowIfNull(finding);
        if (finding.Weight == CheckWeight.Note) return null;
        if (CheckFixes.IsAboutCaption(finding) && !isTried)
        {
            return ("Studio can do it:", finding.Kind switch
            {
                CheckKind.NoCaption => "it writes one.",
                CheckKind.NoCaptions => "it writes one for each picture.",
                CheckKind.SameCaption or CheckKind.SameCaptionOnAll => "it writes a new one for each picture.",
                _ => "it writes a new one."
            });
        }

        return ("You:", finding.Kind switch
        {
            CheckKind.Unreadable => "bring the file again, or rate it Trash.",
            CheckKind.Empty => "rate it Trash.",
            CheckKind.Soft => "bring a sharper one, or rate it Trash.",
            CheckKind.JpegDamage => "bring a better copy of it, or rate it Trash.",
            CheckKind.ColourCast => "put the colours right in a picture editor, or rate it Trash.",
            CheckKind.TooSmall => "bring a larger one, or rate it Trash.",
            CheckKind.ExtremeShape => "crop it to what matters, or rate it Trash.",
            CheckKind.FewPictures => "bring more of them, and different ones.",
            CheckKind.SamePicture => "keep the best one, and rate the others Trash.",
            CheckKind.Repeats => Lower(RatingWords.Bring(finding.Facts.Aspect ?? VarietyAspect.Outfit, finding.Facts.Word ?? "", finding.Facts.Missing ?? [])),
            CheckKind.Differs or CheckKind.DiffersMuch => Lower(BelongsWords.Solution(finding)),
            _ when isTried => "Studio has written it, and it is still doubted. Write it yourself, or say that it is fine.",
            _ => "have a look at it, and say when it is fine."
        });
    }

    private static string Lower(string text) => $"{char.ToLowerInvariant(text[0])}{text[1..]}";

    private static string Tags(IReadOnlyList<string>? words) => string.Join(", ", (words ?? []).Select(Tag));

    private static string Tag(string word) => word.Replace('_', ' ');

    private static string Upper(string text) => $"{char.ToUpperInvariant(text[0])}{text[1..]}";

    // The tagger's words for what a set can share, as one says them.
    private static string InWords(string word) => word switch
    {
        "looking_at_viewer" => "looking at the viewer",
        "white_background" or "black_background" or "grey_background" or "simple_background" or "blurry_background" => $"a {Tag(word)}",
        "day" => "daylight",
        "smile" => "a smile",
        "closed_mouth" => "a closed mouth",
        "open_mouth" => "an open mouth",
        "upper_body" => "only the upper body",
        "full_body" => "the full body",
        "cowboy_shot" => "seen from the thighs up",
        "portrait" => "a portrait",
        "from_side" => "seen from the side",
        "from_behind" => "seen from behind",
        "depth_of_field" => "a blurred background",
        _ => Tag(word)
    };

    private static string How(SameHow? how) => how switch
    {
        SameHow.File => "The files are equal.",
        SameHow.Mirrored => "One is the mirror image of the other.",
        SameHow.Crop => "One is a part of the other.",
        _ => "They look the same."
    };

    public static string Weight(CheckWeight weight) => weight switch
    {
        CheckWeight.Fix => "Fix",
        CheckWeight.Look => "Look",
        _ => "Note"
    };

    /// <summary>What a row says when what it was about is gone. Null: it is not.</summary>
    public static string? State(CheckRowState state) => state switch
    {
        CheckRowState.InOrder => "In order now",
        CheckRowState.StillRepeats => "Still so, and something else matters more now",
        CheckRowState.Better => "Better, and still what holds it back",
        CheckRowState.Unknown => "Not known any more",
        CheckRowState.Ignored => "Ignored",
        CheckRowState.CountsAgain => "It counts again",
        CheckRowState.Trash => "Rated Trash",
        CheckRowState.Changed => "Changed since the check",
        CheckRowState.Gone => "No longer in this version",
        _ => null
    };

    public static string Filter(CheckFilter filter) => filter switch
    {
        CheckFilter.Studio => "Studio can do",
        CheckFilter.You => "Only you",
        CheckFilter.Caption => "Captions",
        CheckFilter.Picture => "Pictures",
        _ => filter.ToString()
    };

    public static string Model(TrainingModel model) => model switch
    {
        TrainingModel.Sd15 => "SD 1.5 (512 px)",
        TrainingModel.Sdxl => "SDXL, Pony, Illustrious (1024 px)",
        _ => "Newer models (1024 px)"
    };

    public static string Kind(LoraKind kind) => kind switch
    {
        LoraKind.Style => "a style",
        LoraKind.Concept => "a concept",
        _ => "a character"
    };
}
