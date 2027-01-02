using DiffusionNexus.Studio.Civitai.Training;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Electron.Components.Pages.Datasets;
using DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;
using CaptionStyle = DiffusionNexus.Studio.Core.Datasets.Checking.CaptionStyle;

namespace DiffusionNexus.Studio.Electron.Services.Training;

/// <summary>What most captions of a set are.</summary>
public enum CaptionLook
{
    /// <summary>There are none.</summary>
    None,
    Tags,
    Sentences,

    /// <summary>More than a few of each.</summary>
    Both,

    /// <summary>Too short to tell.</summary>
    Unclear
}

/// <summary>A version as Civitai would get it (#182): which pictures, and what speaks against it. All of it is known without asking anybody.</summary>
/// <param name="Pictures">How many would go: no videos, and nothing rated Trash.</param>
/// <param name="LeftOut">What stays on this PC; null: nothing.</param>
/// <param name="WhyNot">Why Civitai would not take it, and what to do; null: it would.</param>
public sealed record CivitaiSet(int Pictures, int Videos, int Trash, CaptionLook Captions, string? LeftOut, string? WhyNot)
{
    /// <summary>Civitai has a price for this many pictures. For none, or too many, any price would be made up.</summary>
    public bool CanBePriced => Pictures is > 0 and <= TrainingRun.MostPictures;

    /// <summary>Caption files that could not be read, which are neither missing nor looked at; null: there are none.</summary>
    public string? UnreadSaid { get; private init; }

    private const int Named = 3;

    /// <param name="unread">The names of the pictures whose caption file cannot be read right now.</param>
    /// <param name="trigger">Counts for the length, as if it stood in front of every caption that lacks it: Studio sends nothing yet (#183).</param>
    public static CivitaiSet Of(IReadOnlyList<DatasetItem> items, string trigger, IReadOnlySet<string>? unread = null)
    {
        var usable = items.Where(i => i.Rating != ImageRating.Trash).ToList();
        var pictures = usable.Where(i => !i.Media.IsVideo).ToList();
        var (videos, trash) = (usable.Count - pictures.Count, items.Count - usable.Count);
        var read = unread is null ? pictures : [.. pictures.Where(i => !unread.Contains(i.Media.Name))];
        var missed = pictures.Count - read.Count;
        return new CivitaiSet(pictures.Count, videos, trash, LookOf(read, missed > 0), LeftOutOf(videos, trash), WhyNotOf(pictures, trigger.Trim()))
        {
            UnreadSaid = missed == 0 ? null : $"{LibraryText.Count(missed, "caption", "captions")} cannot be read right now and {(missed == 1 ? "was" : "were")} not looked at.",
        };
    }

    /// <summary>What to say of the captions beside a base model, and whether they fit it.</summary>
    public static (string Said, bool Fits) Fit(TrainingBase of, CaptionLook captions)
    {
        var wanted = of.Labels == LabelKind.Tags ? "tags" : "whole sentences";
        var (yours, fits) = captions switch
        {
            CaptionLook.None => (" Your pictures have no captions yet.", false),
            CaptionLook.Both => (" Some of your captions are tags, some whole sentences.", false),
            CaptionLook.Unclear => ("", true),
            CaptionLook.Tags => Same("tags", of.Labels == LabelKind.Tags),
            _ => Same("whole sentences", of.Labels == LabelKind.Sentences),
        };
        return ($"{of.Name} learns best from {wanted}.{yours}", fits);

        static (string, bool) Same(string are, bool fits) => ($" Your captions are {are}{(fits ? ", so they fit" : "")}.", fits);
    }

    private static CaptionLook LookOf(IEnumerable<DatasetItem> pictures, bool isPart)
    {
        var captions = pictures.Where(i => !string.IsNullOrWhiteSpace(i.Caption)).Select(i => CaptionRules.StyleOf(i.Caption)).ToList();
        if (captions.Count == 0) return isPart ? CaptionLook.Unclear : CaptionLook.None;

        var (tags, sentences) = (captions.Count(s => s == CaptionStyle.Tags), captions.Count(s => s == CaptionStyle.Sentences));
        if (tags + sentences == 0) return CaptionLook.Unclear;

        // One in five may be otherwise: a short sentence with many commas looks like tags.
        return tags >= 4 * sentences ? CaptionLook.Tags : sentences >= 4 * tags ? CaptionLook.Sentences : CaptionLook.Both;
    }

    private static string? LeftOutOf(int videos, int trash)
    {
        var parts = new List<string>();
        if (videos > 0) parts.Add(DatasetText.Videos(videos));
        if (trash > 0) parts.Add($"{LibraryText.Count(trash, "file", "files")} rated Trash");
        return parts.Count == 0 ? null : $"{string.Join(" and ", parts)} {(videos + trash == 1 ? "stays" : "stay")} here.";
    }

    private static string? WhyNotOf(List<DatasetItem> pictures, string trigger)
    {
        if (pictures.Count == 0) return "There is no picture to train with.";
        if (pictures.Count > TrainingRun.MostPictures)
            return $"Civitai takes at most {LibraryText.Number(TrainingRun.MostPictures)} pictures, and this set has {LibraryText.Number(pictures.Count)}. Rate some as Trash to leave them out.";

        var most = $"longer than the {LibraryText.Number(TrainingRun.MostCaption)} characters Civitai takes";
        var tooLong = pictures.Where(i => Length(i.Caption, trigger) > TrainingRun.MostCaption).Select(i => i.Media.Name).ToList();
        return tooLong.Count switch
        {
            0 => null,
            1 => $"The caption of {tooLong[0]} is {most}.",
            <= Named => $"{tooLong.Count} captions are {most}: {string.Join(", ", tooLong)}.",
            _ => $"{LibraryText.Number(tooLong.Count)} captions are {most}: {string.Join(", ", tooLong.Take(Named))} and {LibraryText.Number(tooLong.Count - Named)} more.",
        };
    }

    private static int Length(string caption, string trigger) =>
        caption.Length + (trigger.Length == 0 || caption.Contains(trigger, StringComparison.OrdinalIgnoreCase) ? 0 : trigger.Length + ", ".Length);
}
