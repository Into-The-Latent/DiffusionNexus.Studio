using System.Globalization;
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

    /// <summary>"31 of 37 pictures are in order, 1 rated Trash is left out · checked today at 14:02". Both times are the PC's own.</summary>
    public static string Line(CheckSummary sum, int trash, DateTime at, DateTime now)
    {
        // Here and not below: a line more would push the rows down at the click on "Trash".
        var left = trash == 0 ? "" : $", {LibraryText.Number(trash)} rated Trash {(trash == 1 ? "is" : "are")} left out";
        var day = at.Date == now.Date ? "today at " : at.Date == now.Date.AddDays(-1) ? "yesterday at " : at.ToString("yyyy-MM-dd ", CultureInfo.InvariantCulture);
        return $"{LibraryText.Number(sum.InOrder)} of {DatasetText.Pictures(sum.Judged)} {(sum.Judged == 1 ? "is" : "are")} in order{left} · checked {day}{at.ToString("HH:mm", CultureInfo.InvariantCulture)}";
    }

    /// <summary>What the verdict says nothing about, a sentence each.</summary>
    public static IReadOnlyList<string> LeftOut(CheckView view)
    {
        List<string> all = [];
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
        if (view.Pictures.Any(p => !string.IsNullOrWhiteSpace(p.Caption))) all.Add("The captions were not compared with what is in the pictures. Studio cannot do that yet.");
        if (view.Animated > 0) all.Add($"{DatasetText.Pictures(view.Animated)} {(view.Animated == 1 ? "moves" : "move")}. Studio checks still pictures only.");
        if (view.Videos > 0) all.Add($"{DatasetText.Videos(view.Videos)} {(view.Videos == 1 ? "is" : "are")} not checked.");
        return all;
    }

    public static string Progress(CheckRun run) =>
        $"{(run.Phase == CheckPhase.Looking ? "Looking at the pictures" : "Comparing them with each other")}, {LibraryText.Number(run.Done)} of {LibraryText.Number(run.Total)}";

    /// <summary>For the check of another version.</summary>
    public static string Elsewhere(CheckRun run) => $"Another dataset is being checked, {LibraryText.Number(run.Done)} of {LibraryText.Number(run.Total)}";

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
            CheckKind.SamePicture => $"The same picture {(n > 2 ? $"{LibraryText.Number(n)} times" : "twice")}",
            CheckKind.NoCaption => "There is no caption",
            CheckKind.NoCaptions => "No picture has a caption",
            CheckKind.Refusal => "The caption is a refusal of the AI that was to write it",
            CheckKind.TriggerMissing => "The trigger word is missing",
            CheckKind.TriggerTwice => $"The trigger word is in {DatasetText.Captions(n)} more than once",
            CheckKind.TriggerQuestion => $"Is “{word}” the trigger word?",
            CheckKind.SameCaption => $"{DatasetText.Pictures(n)} have the same caption",
            CheckKind.SameCaptionOnAll => finding.Weight == CheckWeight.Note ? $"Every caption is only “{word}”" : "All pictures have the same caption",
            CheckKind.Boilerplate => $"{DatasetText.Captions(n)} {(n == 1 ? "begins" : "begin")} with words about the picture as such",
            CheckKind.CutOff => "The caption may be cut off",
            CheckKind.MixedStyle => "The caption is of another style than the others",
            CheckKind.LongCaptions => $"{DatasetText.Captions(n)} {(n == 1 ? "is" : "are")} very long for this model",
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
            CheckKind.FewPictures => "Most LoRAs need 10 or more to learn what stays the same and what changes.",
            CheckKind.SamePicture => $"{How(finding.Facts.How)} In a training the picture counts more than the others.{(finding.Facts.CaptionsDiffer ? " Their captions differ." : "")}",
            CheckKind.NoCaption => "Other pictures of this version have one.",
            CheckKind.NoCaptions => "Without captions a LoRA cannot tell what belongs to its subject from what is only in the pictures.",
            CheckKind.Refusal => "A training would take it for the description of the picture.",
            CheckKind.TriggerMissing => $"“{word}” is not in the caption, so the LoRA does not connect this picture with it.",
            CheckKind.TriggerTwice => $"“{word}” once is enough.",
            CheckKind.TriggerQuestion => "Many captions begin with it. When you say so above, Studio finds the captions where it is missing.",
            CheckKind.SameCaption => "A caption helps when it says what is in its own picture.",
            CheckKind.SameCaptionOnAll => finding.Weight == CheckWeight.Note
                ? "Some train like that on purpose: everything in the pictures then belongs to that word."
                : "A LoRA cannot tell from it what belongs to its subject and what is only in one picture.",
            CheckKind.Boilerplate => "“The image shows …” and the like say nothing about what is in it.",
            CheckKind.CutOff => "It ends in the middle of a sentence, and the others do not.",
            CheckKind.MixedStyle => "Some captions are tags and some are sentences. One style for all is easier to use later.",
            CheckKind.LongCaptions => $"It reads about 75 tokens at a time, which is about {CheckRules.MostWords} words.",
            _ => throw new ArgumentOutOfRangeException(nameof(finding), finding.Kind, null)
        };
    }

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
        CheckRowState.Ignored => "Ignored",
        CheckRowState.CountsAgain => "It counts again",
        CheckRowState.Trash => "Rated Trash",
        CheckRowState.Changed => "Changed since the check",
        CheckRowState.Gone => "No longer in this version",
        _ => null
    };

    public static string Filter(CheckFilter filter) => filter switch
    {
        CheckFilter.Caption => "Captions",
        CheckFilter.Picture => "Pictures",
        _ => filter.ToString()
    };

    public static string Model(TrainingModel model) => model switch
    {
        TrainingModel.Sd15 => "SD 1.5 (512 px)",
        TrainingModel.Sdxl => "SDXL, Pony, Illustrious (1024 px)",
        _ => "Flux, Qwen, Z-Image and other newer ones (1024 px)"
    };

    public static string Kind(LoraKind kind) => kind switch
    {
        LoraKind.Style => "a style",
        LoraKind.Concept => "a concept",
        _ => "a character"
    };
}
