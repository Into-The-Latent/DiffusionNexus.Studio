namespace DiffusionNexus.Studio.Electron.Components.Grid;

/// <summary>Something a selection can be added to, sent to or marked as, and how many items it takes.</summary>
public sealed record Destination(string Id, string Label, int MinItems = 1, int? MaxItems = null)
{
    public bool Fits(int count) => count >= MinItems && (MaxItems is null || count <= MaxItems);

    /// <summary>Why the selection does not fit, for the disabled menu entry's tooltip; null when it fits.</summary>
    public string? WhyNot(int count, string noun)
    {
        if (count < MinItems)
        {
            return MinItems == 1 && MaxItems == 1
                ? $"Needs exactly 1 {noun}"
                : $"Needs at least {MinItems} {Plural(MinItems, noun)}";
        }

        if (MaxItems is { } max && count > max)
        {
            return max == 1 ? $"Works on 1 {noun} at a time" : $"Works on up to {max} {Plural(max, noun)}";
        }

        return null;
    }

    private static string Plural(int count, string noun) => count == 1 ? noun : noun + "s";
}

/// <summary>
/// The one catalogue of destinations. Each module offers the subset that makes sense for it, in the
/// "Add To…", "Send To…" and "Mark as…" menus; nothing else defines a destination.
/// </summary>
public static class Destinations
{
    public static readonly Destination Dataset = new("dataset", "Dataset");
    public static readonly Destination TrainingRun = new("training-run", "Training run");
    public static readonly Destination ImageEditor = new("image-editor", "Image Editor", 1, 1);
    public static readonly Destination Comparer = new("comparer", "Comparer");
    public static readonly Destination BatchUpscale = new("batch-upscale", "Batch Upscale");
    public static readonly Destination BatchCrop = new("batch-crop", "Batch Crop");
    public static readonly Destination Captioning = new("captioning", "Captioning");

    public static readonly Destination MarkNsfw = new("mark-nsfw", "NSFW");
    public static readonly Destination MarkSafe = new("mark-safe", "Safe");
    public static readonly Destination MarkNone = new("mark-none", "As the tagger says");

    public static IReadOnlyList<Destination> AddTo { get; } = [Dataset, TrainingRun];

    /// <summary>The user's own word on a gallery file (#75); the last one takes it back.</summary>
    public static IReadOnlyList<Destination> MarkAs { get; } = [MarkNsfw, MarkSafe, MarkNone];

    /// <summary>For the pages that can send pictures to the Image Comparer and nowhere else yet (#113). One is enough: it looks for the other one.</summary>
    public static IReadOnlyList<Destination> ToComparer { get; } = [Comparer];

    public static IReadOnlyList<Destination> SendTo { get; } = [ImageEditor, Comparer, BatchUpscale, BatchCrop, Captioning];
}
