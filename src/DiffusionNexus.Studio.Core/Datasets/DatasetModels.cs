using DiffusionNexus.Studio.Core.Selection;

namespace DiffusionNexus.Studio.Core.Datasets;

/// <summary>What a dataset is made of. The numbers are in the old app's settings files: never change one.</summary>
public enum DatasetType
{
    Image = 0,
    Video = 1,
    Instruction = 2
}

/// <summary>One picture or video of a version.</summary>
/// <param name="Name">The file name with its extension: what ratings are kept under.</param>
/// <param name="VideoPreviewPath">The preview picture the old app made of a video; null for a picture, or when there is none.</param>
public sealed record DatasetMedia(string Name, string Path, bool IsVideo, long Length, DateTime LastWriteUtc, string? VideoPreviewPath);

/// <summary>One version of a dataset, with what its card and the version menu say about it.</summary>
/// <param name="Folder">Its <c>V2</c> folder; the dataset's own folder when <paramref name="IsDatasetRoot"/>.</param>
/// <param name="IsDatasetRoot">An old dataset whose pictures lie directly in its folder, without a version folder.</param>
/// <param name="MadeFrom">The version it was made from; null when nobody wrote it down.</param>
/// <param name="Captioned">How many pictures and videos have a caption file that is not empty.</param>
/// <param name="Cover">The picture its card shows: the first picture, else the first video.</param>
public sealed record DatasetVersion(
    int Number, string Folder, bool IsDatasetRoot, string Description, bool IsNsfw, int? MadeFrom,
    int Pictures, int Videos, int Captioned, int TrainingRuns, DatasetMedia? Cover)
{
    public int Media => Pictures + Videos;
}

/// <summary>One dataset: a folder below the dataset folder.</summary>
/// <param name="Category">The place of its category in the list of categories; null: none.</param>
/// <param name="SettingsError">Why its settings file cannot be used, as a sentence; null when it can, or when there is none.</param>
/// <param name="Versions">By number. Without a readable folder, none.</param>
public sealed record Dataset(
    string Name, string Folder, int? Category, DatasetType? Type, string? SettingsError, IReadOnlyList<DatasetVersion> Versions)
{
    /// <summary>It has a version marked as NSFW, or a settings file that may say so. Asked when its versions cannot be read.</summary>
    public bool HasNsfwMark { get; init; }

    /// <summary>
    /// The whole dataset counts as NSFW when none of its versions is safe: SFW mode then hides it everywhere. One whose
    /// folder cannot be read is judged by its settings.
    /// </summary>
    public bool IsNsfw => Versions.Count > 0 ? Versions.All(v => v.IsNsfw) : HasNsfwMark;
}

/// <summary>One picture or video with its caption and rating.</summary>
/// <param name="CaptionError">Why the caption file could not be read; the caption is then empty.</param>
public sealed record DatasetItem(DatasetMedia Media, string Caption, ImageRating Rating, string? CaptionError = null);

/// <summary>Everything in a version.</summary>
/// <param name="Items">By file name.</param>
/// <param name="RatingsError">Why the ratings could not be read; every picture then shows as not rated.</param>
public sealed record DatasetContent(IReadOnlyList<DatasetItem> Items, string? RatingsError);
