using DiffusionNexus.Studio.Core;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Electron.Components.Pages.Gallery;
using DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;
using DiffusionNexus.Studio.Electron.Services.Downloads;
using DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;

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
    /// <param name="tickedTags">How many tags are ticked (#83).</param>
    public static string? FilteredText(GalleryFiltered filtered, GalleryViewSetting choices, int tickedTags)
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
            (filtered.WithoutTheTags, $"{LibraryText.Number(filtered.WithoutTheTags)} without the ticked {(tickedTags == 1 ? "tag" : "tags")}"),
            (filtered.BySearch, $"{LibraryText.Number(filtered.BySearch)} by the search"),
        ];
        return $"Your filters hide {LibraryText.Number(filtered.Total)}: {string.Join(", ", parts.Where(p => p.Count > 0).OrderByDescending(p => p.Count).Select(p => p.Text))}.";
    }

    // ---------- the tags (#83) ----------

    /// <summary>"Tags", "Tags · 2": the toolbar's button.</summary>
    public static string TagsButtonText(int ticked) => ticked == 0 ? "Tags" : $"Tags · {LibraryText.Number(ticked)}";

    /// <summary>What the list of tags is: "312 tags in the 4,120 pictures shown", narrowed by a text "14 of 312 tags in …".</summary>
    /// <param name="listed">How many of them match the text.</param>
    /// <param name="pictures">Those that are shown. A video has no tags.</param>
    public static string TagsListText(int listed, int all, int pictures)
    {
        if (pictures == 0) return NothingShownText;

        var tags = listed == all ? LibraryText.Count(all, "tag", "tags") : $"{LibraryText.Number(listed)} of {LibraryText.Count(all, "tag", "tags")}";
        return $"{tags} in the {LibraryText.Count(pictures, "picture", "pictures")} shown";
    }

    private const string NothingShownText = "No picture is shown.";

    /// <summary>Why the list of tags is empty.</summary>
    public static string NoTagsText(int pictures, int videos) =>
        pictures > 0 ? "None of the pictures shown has tags yet. \"Check my pictures\" finds them." : videos > 0 ? "Videos have no tags." : NothingShownText;

    public const string ReadingTagsText = "Reading the tags";

    public const string TagsNotReadText = "The tags could not be read. The console says why.";

    /// <summary>Why the ticked tags hide everything; null while they can be told.</summary>
    public static string? TagsNoteText(GalleryTagsStatus status, GalleryKnowledgeState knowledge) => status switch
    {
        GalleryTagsStatus.Known => null,
        GalleryTagsStatus.Reading => ReadingTagsText + "…",
        GalleryTagsStatus.LibraryNotOpen => knowledge.Status == GalleryKnowledgeStatus.Opening
            ? "Studio's library is still opening, so the tag filter hides everything until then."
            : GalleryPage.NoAnswerText(knowledge, "the tag filter hides everything"),
        _ => "The tags could not be read, so the tag filter hides everything. Clear the tags to see the gallery."
    };

    /// <summary>"1 tag not named in SFW mode": ticked tags that only hidden files carry.</summary>
    public static string UnnamedTagsText(int count) => $"{LibraryText.Count(count, "tag", "tags")} not named in SFW mode";

    /// <summary>Whether a tag is found by what was typed. Case, and whether it is a blank or an underscore, make no difference.</summary>
    public static bool TagMatches(string tag, string text) => tag.Replace('_', ' ').Contains(text.Replace('_', ' '), StringComparison.OrdinalIgnoreCase);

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

    // ---------- "Check my pictures" (#82): never the name of a file ----------

    /// <summary>What a run is doing: "Checking 120 of 5,300…".</summary>
    public static string CheckingText(PictureCheckProgress at) => at.Phase switch
    {
        PictureCheckPhase.Fetching => $"Downloading the picture tagger: {SizeText.Of(at.Bytes.There)} of {SizeText.Of(at.Bytes.All)}",
        PictureCheckPhase.Loading => "Loading the picture tagger…",
        PictureCheckPhase.Checking => $"Checking {LibraryText.Number(Math.Min(at.Done + 1, at.Total))} of {LibraryText.Number(at.Total)}…",
        _ => "Getting ready to check your pictures…",
    };

    /// <summary>"about 1 h 20 min left"; null as long as nobody knows, and when nothing is left.</summary>
    public static string? CheckLeftText(PictureCheckProgress at) =>
        at.Left is { } left && left > TimeSpan.Zero ? $"about {DownloadText.Duration(left.TotalSeconds)} left" : null;

    /// <summary>"2 of your gallery folders could not be read". Never with their names: those are in the Console and in Settings (#107).</summary>
    public static string NotReachableText(int folders) => $"{LibraryText.Number(folders)} of your gallery folders could not be read";

    /// <summary>"1 folder inside your gallery folders could not be read".</summary>
    public static string FoldersNotReadText(int folders) => $"{LibraryText.Count(folders, "folder", "folders")} inside your gallery folders could not be read";

    /// <summary>Both in sentences, "2 of your gallery folders could not be read. 1 folder inside …"; null when all were read.</summary>
    public static string? UnreadText(UnreadFolders unread) => !unread.Any ? null : string.Join(" ", new[]
    {
        unread.GalleryFolders > 0 ? NotReachableText(unread.GalleryFolders) + "." : null,
        unread.Inside > 0 ? FoldersNotReadText(unread.Inside) + "." : null
    }.OfType<string>());

    /// <summary>That there is nothing to check, and never "every picture" when there may be some nobody could read.</summary>
    public static string NothingToCheckText(bool foundNone, UnreadFolders unread) =>
        foundNone ? unread.Any ? "Studio found no picture to check." : "There is no picture in your gallery folders."
        : unread.Any ? "Every picture Studio could read is checked."
        : "Every picture in your gallery folders is checked.";

    /// <summary>Why a run looks at more pictures than the page counts as not checked; null when it does not.</summary>
    /// <param name="marked">How many of them the user marked himself.</param>
    /// <param name="all">How many the run looks at.</param>
    public static string? MarkedText(int marked, int all)
    {
        if (marked == 0) return null;

        var them = marked == 1 ? "it" : "them";
        var which = marked == all ? $"You marked {them} yourself." : $"{LibraryText.Number(marked)} of them you marked yourself.";
        return $"{which} Your mark stays; Studio adds what is in {them}.";
    }

    /// <summary>What a run never looks at, and why. The tagger sees one frame.</summary>
    public const string LeftOutText = "Animated pictures and videos are left out: Studio looks at still pictures only.";

    /// <summary>What came of a run, in its numbers.</summary>
    public static string CheckedText(PictureCheckProgress end)
    {
        var of = $"{LibraryText.Number(end.Done)} of {LibraryText.Count(end.Total, "picture", "pictures")}";
        var text = end.Phase switch
        {
            PictureCheckPhase.Completed when end.Total == 0 => NothingToCheckText(end.FoundNone, end.Unread),
            PictureCheckPhase.Completed when end.NotChecked + end.Animated == 0 => $"{LibraryText.Count(end.Total, "picture", "pictures")} checked.",
            PictureCheckPhase.Completed => $"{of} checked.",
            PictureCheckPhase.Stopped when end.Done == 0 => "Stopped before the first picture was checked.",
            PictureCheckPhase.Stopped => $"Stopped. {of} checked, and that is saved.",
            _ => end.Message + (end.Done == 0 ? "" : $" {of} checked by then, and that is saved."),
        };
        if (end.NotChecked > 0) text += $" {LibraryText.Number(end.NotChecked)} could not be checked.";
        if (end.Animated > 0)
            text += $" {LibraryText.Number(end.Animated)} {(end.Animated == 1 ? "is animated and was" : "are animated and were")} left out: Studio looks at still pictures only.";
        return UnreadText(end.Unread) is { } unread ? $"{text} {unread}" : text;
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
