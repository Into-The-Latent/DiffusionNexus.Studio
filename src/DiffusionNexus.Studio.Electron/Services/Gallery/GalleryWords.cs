using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Electron.Components.Pages.Gallery;
using DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;

namespace DiffusionNexus.Studio.Electron.Services.Gallery;

/// <summary>What the Gallery calls its choices (#76): the toolbar's options, and the line about what the filters hide.</summary>
internal static class GalleryWords
{
    public static IReadOnlyList<(GallerySort Value, string Name)> Sorts { get; } =
    [
        (GallerySort.NewestFirst, "Newest first"), (GallerySort.OldestFirst, "Oldest first"),
        (GallerySort.NameAToZ, "Name A–Z"), (GallerySort.NameZToA, "Name Z–A"),
    ];

    public static IReadOnlyList<(GalleryDateRange Value, string Name)> Dates { get; } =
    [
        (GalleryDateRange.AllTime, "All time"), (GalleryDateRange.Last10Days, "Last 10 days"), (GalleryDateRange.Last30Days, "Last 30 days"),
        (GalleryDateRange.Last3Months, "Last 3 months"), (GalleryDateRange.Last6Months, "Last 6 months"), (GalleryDateRange.ThisYear, "This year"),
    ];

    public static IReadOnlyList<(GalleryGrouping Value, string Name)> Groupings { get; } =
    [
        (GalleryGrouping.None, "None"), (GalleryGrouping.Day, "Day"), (GalleryGrouping.Week, "Week"), (GalleryGrouping.Month, "Month"),
        (GalleryGrouping.Year, "Year"), (GalleryGrouping.Folder, "Folder"),
    ];

    public static IReadOnlyList<(GalleryKinds Value, string Name)> Kinds { get; } =
        [(GalleryKinds.All, "All"), (GalleryKinds.Pictures, "Pictures"), (GalleryKinds.Videos, "Videos")];

    /// <summary>"Select 12 favorites": the selection bar's button (#77), by how many of the shown files have a star.</summary>
    public static string SelectFavoritesText(int favorites) =>
        favorites == 0 ? "Select favorites" : $"Select {LibraryText.Count(favorites, "favorite", "favorites")}";

    /// <summary>
    /// "Your filters hide 29,208: 29,000 older than Last 30 days, 208 videos." The one that hides most comes first, and the numbers
    /// add up to the first one. Null when they hide nothing.
    /// </summary>
    public static string? FilteredText(GalleryFiltered filtered, GalleryViewSetting choices)
    {
        if (filtered.Total == 0) return null;

        (int Count, string Text)[] parts =
        [
            (filtered.InSubFolders, $"{LibraryText.Number(filtered.InSubFolders)} in sub-folders"),
            (filtered.OfTheOtherKind, choices.Kinds == GalleryKinds.Videos
                ? LibraryText.Count(filtered.OfTheOtherKind, "picture", "pictures")
                : LibraryText.Count(filtered.OfTheOtherKind, "video", "videos")),
            (filtered.Older, $"{LibraryText.Number(filtered.Older)} older than {Dates.First(d => d.Value == choices.Date).Name}"),
            (filtered.NotFavorites, $"{LibraryText.Number(filtered.NotFavorites)} without a star"),
            (filtered.BySearch, $"{LibraryText.Number(filtered.BySearch)} by the search"),
        ];
        return $"Your filters hide {LibraryText.Number(filtered.Total)}: {string.Join(", ", parts.Where(p => p.Count > 0).OrderByDescending(p => p.Count).Select(p => p.Text))}.";
    }

    /// <summary>"12 pictures and 3 videos". A kind there is none of is left out.</summary>
    public static string CountText(IReadOnlyList<GalleryItem> items)
    {
        var videos = items.Count(i => i.File.Media.IsVideo);
        return GalleryPage.CountText(items.Count - videos, videos, " and ");
    }

    /// <summary>What became of Ctrl+C (#79).</summary>
    public static string CopiedText(int count, bool isCopied) =>
        isCopied ? $"{LibraryText.Count(count, "file", "files")} copied." : $"The {(count == 1 ? "file" : "files")} could not be copied.";

    /// <summary>Why a drag out of the grid did not start (#81), when the user can do something about it: <see cref="ElectronFileDrag.MostFiles"/>.</summary>
    public static string TooManyToDragText { get; } =
        $"Too many files for one drag. Select fewer: {LibraryText.Number(ElectronFileDrag.MostFiles)} at most, fewer when their paths are long.";

    /// <summary>What will be moved to the Recycle Bin (#79): one file by its name, several by their number.</summary>
    /// <param name="mayBeNamed">False: SFW mode or a filter hides it by now, and it is only counted.</param>
    public static string DeleteText(IReadOnlyList<GalleryItem> items, bool mayBeNamed) =>
        $"{(items.Count == 1 && mayBeNamed ? items[0].Title : CountText(items))} will be moved to the Recycle Bin.";

    /// <summary>How many of the files that could not be moved are named.</summary>
    internal const int NamesAtMost = 5;

    /// <summary>
    /// "3 files could not be moved to the Recycle Bin and are still in your gallery: a.png, b.png, c.png". Whatever has no name here,
    /// because there are too many or because it is not to be named, is "and 12 more"; the numbers add up.
    /// </summary>
    /// <param name="names">Those that may be named: never one that SFW mode hides.</param>
    public static string NotDeletedText(int count, IReadOnlyList<string> names)
    {
        var said = names.Take(NamesAtMost).ToList();
        var more = said.Count < count ? $" and {LibraryText.Number(count - said.Count)} more" : "";
        return $"{LibraryText.Count(count, "file", "files")} could not be moved to the Recycle Bin and {(count == 1 ? "is" : "are")} still in your gallery"
            + (said.Count == 0 ? "." : $": {string.Join(", ", said)}{more}");
    }

    // ---------- adding to a dataset (#80) ----------

    /// <summary>"V3 (12 pictures and 1 video)", for the dropdown.</summary>
    public static string VersionText(DatasetVersion version) =>
        $"V{version.Number} ({(version.Media == 0 ? "empty" : GalleryPage.CountText(version.Pictures, version.Videos, " and "))})";

    /// <summary>Why the version the files go into will be marked.</summary>
    public static string WillBeMarkedText(int nsfw, int all) =>
        $"This version will be marked NSFW, because {(all == 1 ? "the file is" : $"{LibraryText.Number(nsfw)} of the files {(nsfw == 1 ? "is" : "are")}")}.";

    /// <summary>"12 added · 1 ignored · 11 moved to the Recycle Bin".</summary>
    /// <param name="imported">What the import said.</param>
    /// <param name="thereAlready">How many files were to be moved to where they are.</param>
    public static string AddedText(string imported, int moved, int thereAlready) => string.Join(" · ", new[]
    {
        imported.Length == 0 ? "Nothing added" : imported,
        moved > 0 ? $"{LibraryText.Number(moved)} moved to the Recycle Bin" : null,
        thereAlready > 0 ? $"{LibraryText.Number(thereAlready)} in this version already" : null
    }.OfType<string>());

    /// <summary>Of files that were to be moved, and whose originals nobody tried to delete: SFW mode or a filter hid them, or the user stopped.</summary>
    public static string StillInGalleryText(int count) =>
        $"{LibraryText.Count(count, "file", "files")} {(count == 1 ? "is" : "are")} in the dataset and still in your gallery.";

    /// <summary>Of files that were to be moved, and that another program saved over since "Add": what is there now was not copied, or not surely.</summary>
    public static string ChangedText(int count) => count == 1
        ? "1 file changed while it was added and is still in your gallery."
        : $"{LibraryText.Number(count)} files changed while they were added and are still in your gallery.";

    /// <summary>What the viewer says of its picture, unless that was moved. No name of the dataset: the note may outlast a switch to SFW mode.</summary>
    public static string AddedInViewerText(string title, GalleryAdded added) =>
        added.Arrived == 0 ? added.ThereAlready > 0 ? $"{title} is in that version already." : $"{title} was not added to the dataset."
        : added.WasMove ? $"{title} was added to the dataset, and is still in your gallery."
        : $"{title} was added to the dataset.";
}
