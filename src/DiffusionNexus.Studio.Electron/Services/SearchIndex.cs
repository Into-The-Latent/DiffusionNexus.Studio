using DiffusionNexus.Studio.Core.Content;

namespace DiffusionNexus.Studio.Electron.Services;

/// <summary>One thing the Ctrl K palette can open.</summary>
/// <param name="Href">Relative, no leading slash.</param>
/// <param name="Kind"><c>"Page"</c> or <c>"Dataset"</c>; pages are listed first.</param>
/// <param name="IsNsfw">The source's verdict; whether that hides it is the content mode's, through ContentRules.</param>
public sealed record SearchEntry(string Title, string Href, string Kind, bool IsNsfw = false);

/// <summary>What the palette shows, and how many matches the content mode hid (for its note).</summary>
public sealed record SearchResults(IReadOnlyList<SearchEntry> Entries, int HiddenCount);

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
    /// The content mode filters centrally, before the cap, so a hidden match never takes a result
    /// slot and every source follows the mode without code of its own.
    /// </summary>
    public SearchResults Find(string? query, ContentMode mode)
    {
        var text = query?.Trim() ?? "";
        var all = sources.SelectMany(s => s.Entries).ToList();

        if (text.Length == 0)
        {
            // Pages are never NSFW; filtered anyway, so the rule has no exception.
            var pages = ContentRules.Filter(all.Where(e => e.Kind == PageKind), e => e.IsNsfw, mode);
            return new SearchResults(pages.Items, pages.HiddenCount);
        }

        var matches = ContentRules.Filter(
            all.Where(e => e.Title.Contains(text, StringComparison.OrdinalIgnoreCase)), e => e.IsNsfw, mode);

        // OrderBy is stable, so the source order survives within each kind.
        var shown = matches.Items.OrderBy(e => e.Kind == PageKind ? 0 : 1).Take(MaxResults).ToList();
        return new SearchResults(shown, matches.HiddenCount);
    }
}
