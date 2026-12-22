using DiffusionNexus.Studio.Core.Gallery;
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
}
