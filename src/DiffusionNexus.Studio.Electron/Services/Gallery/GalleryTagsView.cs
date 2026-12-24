using System.Runtime.InteropServices;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Gallery;

namespace DiffusionNexus.Studio.Electron.Services.Gallery;

/// <summary>A row of the Tags panel (#83).</summary>
/// <param name="Count">How many of the files that are shown carry it: so many would be left after ticking it.</param>
public readonly record struct GalleryTagCount(string Name, int Count, bool IsTicked);

/// <summary>What the Gallery's view knows about tags (#83), worked out with it and never in a render.</summary>
/// <param name="Status">Whether the tags can be told. Unless they are known, no file carries any, and a ticked tag hides them all.</param>
/// <param name="Ticked">The filter this was worked out for. Its names are not for the screen: those are <paramref name="Named"/>.</param>
/// <param name="Named">The ticked tags that may be named, in the order they were ticked.</param>
/// <param name="Unnamed">
/// The ones that may not: in SFW mode those that no file carries which the mode leaves. The page says how many they are, never which.
/// </param>
/// <param name="List">
/// The ticked tags that may be named, then every other tag of the files that are shown, the most frequent first. Null while the panel is closed,
/// and while the tags cannot be told.
/// </param>
public sealed record GalleryTagsView(
    GalleryTagsStatus Status, GalleryTagChoice Ticked, IReadOnlyList<string> Named, IReadOnlyList<string> Unnamed, IReadOnlyList<GalleryTagCount>? List)
{
    /// <summary>Nothing is ticked and the panel is closed: nobody asked.</summary>
    public static GalleryTagsView NotAsked { get; } = new(GalleryTagsStatus.Reading, GalleryTagChoice.None, [], [], null);

    /// <summary>
    /// The one rule of what a file's tags are: those of the very rating the session holds, and it holds one only while that belongs to the file as it
    /// is now. So a video, a picture that changed since and one that nobody checked have none; nor has one that was checked again a moment ago,
    /// until the index has read that rating too.
    /// </summary>
    private static ReadOnlySpan<int> TagsOf(GalleryItem item, GalleryTagsKnown tags) => item.Check is { } check ? tags.TagsOf(item.Key, check) : [];

    /// <summary>Whether a file carries every ticked tag; null while none is ticked.</summary>
    /// <param name="tags">Null while they cannot be told: then no file does.</param>
    public static Func<GalleryItem, bool>? Filter(GalleryTagChoice ticked, GalleryTagsKnown? tags)
    {
        if (ticked.Count == 0) return null;

        int?[] asked = [.. ticked.Names.Select(n => tags?.NumberOf(n))];
        if (tags is null || asked.Contains(null)) return static _ => false;

        int[] numbers = [.. asked.OfType<int>()];
        return item =>
        {
            var carried = TagsOf(item, tags);
            foreach (var number in numbers)
            {
                if (carried.BinarySearch(number) < 0) return false;
            }

            return true;
        };
    }

    /// <param name="tags">What is known when <paramref name="status"/> is <see cref="GalleryTagsStatus.Known"/>; else null.</param>
    /// <param name="visible">What the content mode leaves, before any filter.</param>
    /// <param name="shown">What the filters leave of it.</param>
    /// <param name="counts">The panel is open, and wants its list.</param>
    /// <param name="before">The view before this one. What is the same stays the same instance.</param>
    public static GalleryTagsView Make(
        GalleryTagsStatus status, GalleryTagChoice ticked, GalleryTagsKnown? tags, ContentMode mode, IReadOnlyList<GalleryItem> visible,
        IReadOnlyList<GalleryItem> shown, bool counts, GalleryTagsView? before)
    {
        var (named, unnamed) = (ticked.Names, (IReadOnlyList<string>)[]);
        if (mode == ContentMode.Sfw && ticked.Count > 0)
        {
            var carried = CarriedBy(visible, ticked, tags);
            named = [.. ticked.Names.Where(carried.Contains)];
            unnamed = [.. ticked.Names.Where(n => !carried.Contains(n))];
        }

        var view = new GalleryTagsView(
            status, ticked, Kept(named, before?.Named), Kept(unnamed, before?.Unnamed),
            counts && tags is not null ? Kept(Count(shown, named, ticked, tags), before?.List) : null);
        return view == before ? before : view;
    }

    private static IReadOnlyList<T> Kept<T>(IReadOnlyList<T> now, IReadOnlyList<T>? before) => before is not null && now.SequenceEqual(before) ? before : now;

    /// <summary>The ticked tags that at least one of these files carries.</summary>
    private static HashSet<string> CarriedBy(IReadOnlyList<GalleryItem> items, GalleryTagChoice ticked, GalleryTagsKnown? tags)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        if (tags is null) return found;

        var missing = ticked.Names.Where(n => tags.NumberOf(n) is not null).ToDictionary(n => tags.NumberOf(n)!.Value);
        foreach (var item in items)
        {
            if (missing.Count == 0) break;

            foreach (var tag in TagsOf(item, tags))
            {
                if (missing.Remove(tag, out var name)) found.Add(name);
            }
        }

        return found;
    }

    private static List<GalleryTagCount> Count(IReadOnlyList<GalleryItem> shown, IReadOnlyList<string> named, GalleryTagChoice ticked, GalleryTagsKnown tags)
    {
        var counts = new Dictionary<int, int>();
        foreach (var item in shown)
        {
            foreach (var tag in TagsOf(item, tags)) CollectionsMarshal.GetValueRefOrAddDefault(counts, tag, out _)++;
        }

        return
        [
            .. named.Select(n => new GalleryTagCount(n, tags.NumberOf(n) is { } number ? counts.GetValueOrDefault(number) : 0, true)),
            .. counts.Select(c => new GalleryTagCount(tags.Names.GetValueOrDefault(c.Key, ""), c.Value, false))
                .Where(t => t.Name.Length > 0 && !ticked.Contains(t.Name))
                .OrderByDescending(t => t.Count).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Name, StringComparer.Ordinal)
        ];
    }
}
