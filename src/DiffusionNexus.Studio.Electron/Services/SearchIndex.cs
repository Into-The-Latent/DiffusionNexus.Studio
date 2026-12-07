namespace DiffusionNexus.Studio.Electron.Services;

/// <summary>One thing the Ctrl K palette can open.</summary>
/// <param name="Href">Relative, no leading slash.</param>
/// <param name="Kind"><c>"Page"</c> or <c>"Dataset"</c>; pages are listed first.</param>
public sealed record SearchEntry(string Title, string Href, string Kind);

/// <summary>
/// Something that contributes entries to the search. Pages register one source; datasets another,
/// so a real dataset source can replace the mockup's without the palette changing.
/// </summary>
public interface ISearchSource
{
    IEnumerable<SearchEntry> Entries { get; }
}

/// <summary>Every sidebar page that can be opened, plus the Licences page, which has no sidebar entry.</summary>
public sealed class PageSearchSource : ISearchSource
{
    public IEnumerable<SearchEntry> Entries =>
        NavItems.All
            .Where(i => !i.Planned)
            .Select(i => new SearchEntry(i.Title, i.Href, "Page"))
            .Append(new SearchEntry("Third-party licences", "licenses", "Page"));
}

/// <summary>The search behind the Ctrl K palette.</summary>
public sealed class SearchIndex(IEnumerable<ISearchSource> sources)
{
    public const int MaxResults = 8;

    public const string PageKind = "Page";

    /// <summary>
    /// Case-insensitive "contains" on the title. Pages first, then everything else, each kind in the
    /// order its sources gave it, at most <see cref="MaxResults"/>. A blank query lists every page and
    /// nothing else, so the palette opens on "where can I go" rather than on every dataset.
    /// </summary>
    public IReadOnlyList<SearchEntry> Find(string? query)
    {
        var text = query?.Trim() ?? "";
        var all = sources.SelectMany(s => s.Entries).ToList();

        if (text.Length == 0) return all.Where(e => e.Kind == PageKind).ToList();

        var matches = all.Where(e => e.Title.Contains(text, StringComparison.OrdinalIgnoreCase));

        // OrderBy is stable, so the source order survives within each kind.
        return matches.OrderBy(e => e.Kind == PageKind ? 0 : 1).Take(MaxResults).ToList();
    }
}
