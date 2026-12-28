using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Engine.Captions;

namespace DiffusionNexus.Studio.Electron.Services.Datasets;

/// <summary>What the user wants written (#117): which pictures get a caption, and how it is to be.</summary>
public sealed record CaptionChoice(IReadOnlyList<DatasetPictureItem> Items, CaptionWish Wish)
{
    /// <summary>
    /// What the engine can write of these: pictures, one for each caption file, and none with a text of the user's that is not on the disk yet.
    /// </summary>
    public static IReadOnlyList<DatasetPictureItem> Writable(IEnumerable<DatasetPictureItem> items) =>
        [.. items.Where(i => !i.Media.IsVideo && !i.HasUnsavedCaption).DistinctBy(i => DatasetFiles.BaseName(i.Media.Name), StringComparer.OrdinalIgnoreCase)];

    /// <summary>The trigger word of a version, when its captions show one.</summary>
    public static string TriggerOf(IEnumerable<DatasetPictureItem> items) =>
        CaptionText.CommonFirstWord(items.Where(i => i.HasCaption).Select(i => i.SavedCaption));
}
