using System.Globalization;
using DiffusionNexus.Studio.Core.Library;

namespace DiffusionNexus.Studio.Core.Gallery;

/// <summary>
/// How many files the user's filters hide. A file is counted once, by the first filter in this order that hides it, so the
/// numbers add up.
/// </summary>
/// <param name="InSubFolders">Files that do not lie directly in their gallery folder.</param>
/// <param name="OfTheOtherKind">Videos while only pictures are shown, pictures while only videos are.</param>
/// <param name="Older">Files from before the date range.</param>
/// <param name="NotFavorites">Files without a star while only favorites are shown (#77).</param>
/// <param name="WithoutTheTags">Files that do not carry every ticked tag (#83).</param>
/// <param name="BySearch">
/// Files whose name does not hold the search text. The last one: what the search's note calls all files is what is shown and these.
/// </param>
public readonly record struct GalleryFiltered(int InSubFolders, int OfTheOtherKind, int Older, int NotFavorites, int WithoutTheTags, int BySearch)
{
    public int Total => InSubFolders + OfTheOtherKind + Older + NotFavorites + WithoutTheTags + BySearch;
}

/// <summary>A group of the arranged files.</summary>
/// <param name="Label">What it holds ("Today", "output\portraits"). Its key too: no two groups of one arrangement have the same.</param>
/// <param name="Start">Its first file's place among the arranged ones.</param>
public readonly record struct GalleryGroup(string Label, int Start, int Count)
{
    /// <summary>"Today · 13".</summary>
    public string Heading => $"{Label} · {Count.ToString("N0", CultureInfo.InvariantCulture)}";
}

/// <summary>The files that pass the filters, in order.</summary>
/// <param name="Groups">In order and without a gap; empty while nothing is grouped.</param>
public sealed record GalleryArrangement<T>(IReadOnlyList<T> Items, IReadOnlyList<GalleryGroup> Groups, GalleryFiltered Filtered);

/// <summary>
/// Filters, sorts and groups the Gallery's files (#76), by the old app's rules where it had them
/// (<c>GenerationGalleryViewModel</c>). Dates are the file's creation time in the PC's local time.
/// </summary>
public static class GalleryArrange
{
    /// <param name="items">What may be shown at all: the content mode has already taken its part.</param>
    /// <param name="isFavorite">Asked only while only favorites are shown.</param>
    /// <param name="hasTheTags">Whether a file carries every ticked tag (#83); null while none is ticked.</param>
    /// <param name="search">Without spaces around it; empty for no search.</param>
    /// <param name="now">The local time.</param>
    /// <param name="zone">The PC's time zone.</param>
    public static GalleryArrangement<T> Arrange<T>(
        IReadOnlyList<T> items, Func<T, GalleryFile> fileOf, Func<T, bool> isFavorite, Func<T, bool>? hasTheTags, GalleryViewSetting view, string search,
        DateTime now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(fileOf);
        ArgumentNullException.ThrowIfNull(isFavorite);
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(zone);

        var from = FromOf(view.Date, now);
        var places = new Places();
        var (inSubFolders, ofTheOtherKind, older, notFavorites, withoutTheTags, bySearch) = (0, 0, 0, 0, 0, 0);
        var groups = new Groups<T>(view.Group, now, places);
        foreach (var item in items)
        {
            var file = fileOf(item);
            var local = TimeZoneInfo.ConvertTimeFromUtc(file.CreatedUtc, zone);

            // The order GalleryFiltered counts in.
            if (!view.IncludeSubFolders && !places.Of(file).IsDirect) inSubFolders++;
            else if (view.Kinds != GalleryKinds.All && file.Media.IsVideo != (view.Kinds == GalleryKinds.Videos)) ofTheOtherKind++;
            else if (local < from) older++;
            else if (view.FavoritesOnly && !isFavorite(item)) notFavorites++;
            else if (hasTheTags is not null && !hasTheTags(item)) withoutTheTags++;
            else if (!Matches(file.Media.Name, search)) bySearch++;
            else groups.Add(item, file, local);
        }

        return groups.InOrder(view.Sort, new GalleryFiltered(inSubFolders, ofTheOtherKind, older, notFavorites, withoutTheTags, bySearch));
    }

    /// <summary>The old app's rule: the name without its extension holds the text, case ignored.</summary>
    public static bool Matches(string fileName, string search) =>
        search.Length == 0 || Path.GetFileNameWithoutExtension(fileName.AsSpan()).Contains(search, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The first local moment of a range; null for all time. Whole days: the old app counted from the very minute, so the
    /// first day of a range lost pictures by the hour. A month back that has no such day starts at its last one.
    /// </summary>
    private static DateTime? FromOf(GalleryDateRange range, DateTime now) => range switch
    {
        GalleryDateRange.Last10Days => now.Date.AddDays(-10),
        GalleryDateRange.Last30Days => now.Date.AddDays(-30),
        GalleryDateRange.Last3Months => now.Date.AddMonths(-3),
        GalleryDateRange.Last6Months => now.Date.AddMonths(-6),
        GalleryDateRange.ThisYear => new DateTime(now.Year, 1, 1),
        _ => null
    };

    /// <summary>Where a file lies in its gallery folder.</summary>
    /// <param name="IsDirect">In the gallery folder itself, not in a folder inside it.</param>
    /// <param name="Label">The gallery folder's own name and the way from there: "output\portraits".</param>
    private sealed record Place(bool IsDirect, string Label);

    /// <summary>Works each folder out once: there are hundreds, with tens of thousands of files.</summary>
    private sealed class Places
    {
        private readonly Dictionary<(string Root, string Folder), Place> _known = [];

        public Place Of(GalleryFile file)
        {
            var folder = Path.GetDirectoryName(file.Media.Path) ?? "";
            if (!_known.TryGetValue((file.Root, folder), out var place)) _known.Add((file.Root, folder), place = PlaceOf(file.Root, folder));
            return place;
        }

        private static Place PlaceOf(string root, string folder)
        {
            // The settings may spell the root with /, .. or a separator at its end.
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));

            // A drive has no name of its own.
            var name = Path.GetFileName(full) is { Length: > 0 } own ? own : full.TrimEnd('\\');
            return FolderPaths.Same(full, folder) ? new Place(true, name) : new Place(false, $@"{name}\{Path.GetRelativePath(full, folder)}");
        }
    }

    private readonly record struct Row<T>(T Item, GalleryFile File);

    private sealed record Bucket<T>(string Label, DateTime Day, List<Row<T>> Rows);

    /// <summary>The files that passed, each in its group; ungrouped they are all in one without a heading.</summary>
    private sealed class Groups<T>(GalleryGrouping grouping, DateTime now, Places places)
    {
        // By the first day of what they hold, or by the folder's label.
        private readonly Dictionary<DateTime, Bucket<T>> _byDay = [];
        private readonly Dictionary<string, Bucket<T>> _byFolder = new(StringComparer.OrdinalIgnoreCase);

        public void Add(T item, GalleryFile file, DateTime local)
        {
            Bucket<T>? group;
            if (grouping == GalleryGrouping.Folder)
            {
                var label = places.Of(file).Label;
                if (!_byFolder.TryGetValue(label, out group)) _byFolder.Add(label, group = new Bucket<T>(label, default, []));
            }
            else
            {
                var day = FirstDayOf(local);
                if (!_byDay.TryGetValue(day, out group)) _byDay.Add(day, group = new Bucket<T>(LabelOf(day), day, []));
            }

            group.Rows.Add(new Row<T>(item, file));
        }

        public GalleryArrangement<T> InOrder(GallerySort sort, GalleryFiltered filtered)
        {
            // Date groups follow a sort by date, else the newest comes first. Folders are always in the order of their names.
            IEnumerable<Bucket<T>> buckets = grouping == GalleryGrouping.Folder
                ? sort == GallerySort.NameZToA
                    ? _byFolder.Values.OrderByDescending(b => b.Label, StringComparer.OrdinalIgnoreCase)
                    : _byFolder.Values.OrderBy(b => b.Label, StringComparer.OrdinalIgnoreCase)
                : sort == GallerySort.OldestFirst ? _byDay.Values.OrderBy(b => b.Day) : _byDay.Values.OrderByDescending(b => b.Day);

            var compare = ComparerOf(sort);
            var items = new List<T>(_byDay.Values.Concat(_byFolder.Values).Sum(b => b.Rows.Count));
            var groups = new List<GalleryGroup>();
            foreach (var bucket in buckets)
            {
                bucket.Rows.Sort(compare);
                if (grouping != GalleryGrouping.None) groups.Add(new GalleryGroup(bucket.Label, items.Count, bucket.Rows.Count));
                foreach (var row in bucket.Rows) items.Add(row.Item);
            }

            return new GalleryArrangement<T>(items, groups, filtered);
        }

        private DateTime FirstDayOf(DateTime local) => grouping switch
        {
            GalleryGrouping.Day => local.Date,
            // Monday, as in ISO weeks: the last days of December may belong to week 1 of the next year.
            GalleryGrouping.Week => local.Date.AddDays(-(((int)local.DayOfWeek + 6) % 7)),
            GalleryGrouping.Month => new DateTime(local.Year, local.Month, 1),
            GalleryGrouping.Year => new DateTime(local.Year, 1, 1),
            _ => default
        };

        private string LabelOf(DateTime day) => grouping switch
        {
            GalleryGrouping.Day => day == now.Date ? DayText.Today : day == now.Date.AddDays(-1) ? DayText.Yesterday : DayText.Of(day, now.Year),
            GalleryGrouping.Week => string.Create(CultureInfo.InvariantCulture, $"Week {ISOWeek.GetWeekOfYear(day)}, {ISOWeek.GetYear(day)}"),
            GalleryGrouping.Month => day.ToString("MMMM yyyy", CultureInfo.InvariantCulture),
            GalleryGrouping.Year => day.Year.ToString(CultureInfo.InvariantCulture),
            _ => ""
        };

        private static Comparison<Row<T>> ComparerOf(GallerySort sort) => sort switch
        {
            GallerySort.OldestFirst => static (a, b) => a.File.CreatedUtc.CompareTo(b.File.CreatedUtc) is var older and not 0 ? older : ByPath(a, b),
            GallerySort.NameAToZ => ByName,
            GallerySort.NameZToA => static (a, b) => ByName(b, a),
            _ => static (a, b) => b.File.CreatedUtc.CompareTo(a.File.CreatedUtc) is var newer and not 0 ? newer : ByPath(a, b)
        };

        private static int ByName(Row<T> a, Row<T> b) =>
            string.Compare(a.File.Media.Name, b.File.Media.Name, StringComparison.OrdinalIgnoreCase) is var name and not 0 ? name : ByPath(a, b);

        private static int ByPath(Row<T> a, Row<T> b) =>
            string.Compare(a.File.Media.Path, b.File.Media.Path, StringComparison.OrdinalIgnoreCase);
    }
}
