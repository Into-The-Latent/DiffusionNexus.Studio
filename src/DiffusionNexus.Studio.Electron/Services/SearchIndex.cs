using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Electron.Services.Viewer;

namespace DiffusionNexus.Studio.Electron.Services;

/// <summary>What the search can find. The order here is the order of the groups in the list, on every page.</summary>
public enum SearchKind
{
    /// <summary>A Civitai link in the box (#43): first, because the text is for it and not a search.</summary>
    CivitaiLink,

    /// <summary>A Hugging Face link in the box (#46): beside the Civitai link, at the top, for the same reason.</summary>
    HuggingFaceLink,
    Pages,
    Datasets,
    Loras,

    /// <summary>The saved recipes (#49): only the Recipes page narrows them; no source lists them in the box.</summary>
    Recipes,

    /// <summary>The gallery's files (#76): on the Gallery page by name; elsewhere one row that opens the Gallery with the text.</summary>
    Gallery,

    /// <summary>What is open in the Image Comparer (#113): only that page narrows it; no source lists it in the box.</summary>
    Comparer,

    /// <summary>Civitai itself (#44): Browse Civitai searches it; last, because it asks the internet, not the library.</summary>
    Civitai
}

/// <summary>The words for each kind.</summary>
public static class SearchKinds
{
    /// <summary>The headline of the kind's group.</summary>
    public static string Heading(SearchKind kind) => kind switch
    {
        SearchKind.CivitaiLink => "Civitai link",
        SearchKind.HuggingFaceLink => "Hugging Face link",
        SearchKind.Pages => "Pages",
        SearchKind.Datasets => "Datasets",
        SearchKind.Civitai => "Civitai",
        SearchKind.Recipes => "Recipes",
        SearchKind.Gallery => "Gallery",
        SearchKind.Comparer => "Pairs",
        _ => "LoRAs",
    };

    /// <summary>The kind inside a sentence ("Show all 7 LoRAs", "Search datasets…").</summary>
    public static string Noun(SearchKind kind) => kind switch
    {
        SearchKind.CivitaiLink or SearchKind.HuggingFaceLink => "links",
        SearchKind.Pages => "pages",
        SearchKind.Datasets => "datasets",
        SearchKind.Civitai => "Civitai",
        SearchKind.Recipes => "recipes",
        // Pictures and videos.
        SearchKind.Gallery => "files",
        SearchKind.Comparer => "pairs",
        _ => "LoRAs",
    };

    /// <summary>What the search box says while a page of this kind is in front.</summary>
    public static string Placeholder(SearchKind kind) =>
        kind switch
        {
            SearchKind.Civitai => "Search Civitai, or paste a link…",
            SearchKind.Recipes => "Search recipes, or paste a link…",
            SearchKind.Gallery => "Search your gallery…",
            SearchKind.Comparer => "Search these pictures…",
            _ => $"Search {Noun(kind)}…",
        };
}

/// <summary>One thing the search can open.</summary>
/// <param name="Href">Relative, no leading slash.</param>
/// <param name="IsNsfw">The source's verdict; whether that hides it is the content mode's, through ContentRules.</param>
/// <param name="Picture">Its small picture in the asked mode; null shows the grey icon in a group with pictures.</param>
/// <param name="ItemKey">What the opened page selects (a LoRA card's key); null when <paramref name="Href"/> says it all.</param>
/// <param name="Model">
/// A Civitai model to download (#43), or a Hugging Face file (#46): the row opens the download dialog and navigates nowhere.
/// </param>
/// <param name="HandOver">A text the opened page searches ("Search Civitai for …", #44); null when it opens unsearched.</param>
/// <param name="Detail">A second, quieter text after the title ("Picture 143992601 on Civitai", #48); null for none.</param>
/// <param name="AskedByLink">
/// The user pasted this very item's link (#63, owner 2026-12-21: "The user should be in control of the app"): the content
/// mode never hides it, and "N matches hidden by SFW mode" never counts it. Its source still picks a safe picture or none.
/// </param>
public sealed record SearchEntry(
    string Title,
    string Href,
    bool IsNsfw = false,
    ViewerPicture? Picture = null,
    string? ItemKey = null,
    CivitaiModelRef? Model = null,
    string? HandOver = null,
    string? Detail = null,
    bool AskedByLink = false);

/// <summary>The link a download row stands for: a Civitai model, or a Hugging Face file (#46; the name stays from #43).</summary>
public sealed record CivitaiModelRef(string Link);

/// <summary>What a source answers.</summary>
/// <param name="Entries">Every match, NSFW ones included with their verdict, in the order of the list.</param>
/// <param name="Message">Why the source cannot answer right now; then there are no entries.</param>
public sealed record SearchAnswer(IReadOnlyList<SearchEntry> Entries, string? Message = null);

/// <summary>
/// Contributes one kind to the search. Pages are one source and LoRAs another; a real dataset source can replace the
/// mockup's without the search changing.
/// </summary>
public interface ISearchSource
{
    SearchKind Kind { get; }

    /// <summary>The page that shows this kind and can be narrowed to a text; null when there is none (pages).</summary>
    string? HomeHref { get; }

    bool HasPictures { get; }

    /// <summary>The matches of a text that is not blank and has no spaces around it. The mode only picks the pictures.</summary>
    SearchAnswer Find(string text, ContentMode mode);

    /// <summary>The search box got the focus: get ready to answer. Never throws and never blocks.</summary>
    void Prepare()
    {
    }

    /// <summary>The same text may have another answer now. Raised on any thread.</summary>
    event Action? Changed
    {
        add { }
        remove { }
    }
}

/// <summary>One headline of the list and what is under it.</summary>
/// <param name="Count">All matches the content mode shows, not only the ones in <paramref name="Shown"/>.</param>
/// <param name="Shown">The first matches; all of them when the kind has no page of its own to show the rest.</param>
/// <param name="Message">Why this kind cannot be searched right now.</param>
public sealed record SearchGroup(
    SearchKind Kind, string? HomeHref, bool HasPictures, int Count, IReadOnlyList<SearchEntry> Shown, string? Message)
{
    /// <summary>Whether "Show all" belongs under the matches.</summary>
    public bool HasMore => Count > Shown.Count;
}

/// <summary>What the list shows, and how many matches the content mode hid (for its last line).</summary>
public sealed record SearchResults(IReadOnlyList<SearchGroup> Groups, int HiddenCount);

/// <summary>Every sidebar page that can be opened, plus the Licences page, which has no sidebar entry.</summary>
public sealed class PageSearchSource : ISearchSource
{
    private static readonly IReadOnlyList<SearchEntry> Pages =
    [
        .. NavItems.All.Where(i => !i.Planned).Select(i => new SearchEntry(i.Title, i.Href)),
        new SearchEntry("Third-party licences", "licenses"),
    ];

    public SearchKind Kind => SearchKind.Pages;

    public string? HomeHref => null;

    public bool HasPictures => false;

    public SearchAnswer Find(string text, ContentMode mode) =>
        new([.. Pages.Where(p => p.Title.Contains(text, StringComparison.OrdinalIgnoreCase))]);
}

/// <summary>The search behind the header's box: asks every source and applies the content mode, in this one place.</summary>
public sealed class SearchIndex
{
    /// <summary>How many matches a group shows before "Show all".</summary>
    public const int PerGroup = 3;

    private readonly IReadOnlyList<ISearchSource> _sources;

    public SearchIndex(IEnumerable<ISearchSource> sources)
    {
        // By kind, not by registration: the list looks the same wherever a source was registered.
        _sources = [.. sources.OrderBy(s => s.Kind)];
        foreach (var source in _sources)
            source.Changed += () => Changed?.Invoke();
    }

    /// <summary>A source's answer may have changed. Raised on any thread.</summary>
    public event Action? Changed;

    /// <summary>The search box got the focus.</summary>
    public void Prepare()
    {
        foreach (var source in _sources)
            source.Prepare();
    }

    /// <summary>
    /// The groups with matches, or with a reason why they cannot answer. A blank query finds nothing. The content mode
    /// filters centrally, before the count and the cap, so a hidden match takes no place and no number names it. A pasted
    /// link's own row (<see cref="SearchEntry.AskedByLink"/>, #63) is never hidden.
    /// </summary>
    /// <param name="page">
    /// The path of the page in front: a row that would hand the text to that very page is left out, because the page
    /// searches it already ("Search Civitai for …" on Browse Civitai, #44).
    /// </param>
    public SearchResults Find(string? query, ContentMode mode, string? page = null)
    {
        var text = query?.Trim() ?? "";
        if (text.Length == 0)
            return new SearchResults([], 0);

        var groups = new List<SearchGroup>();
        var hidden = 0;
        foreach (var source in _sources)
        {
            var answer = source.Find(text, mode);
            var entries = page is null ? answer.Entries : [.. answer.Entries.Where(e => !HandsOverTo(e, page))];
            // A pasted link's own row is never hidden (#63): the user asked for exactly that item.
            var visible = ContentRules.Filter(entries, e => e.IsNsfw && !e.AskedByLink, mode);
            hidden += visible.HiddenCount;
            if (visible.Items.Count == 0 && answer.Message is null)
                continue;

            var shown = source.HomeHref is null ? visible.Items : [.. visible.Items.Take(PerGroup)];
            groups.Add(new SearchGroup(source.Kind, source.HomeHref, source.HasPictures, visible.Items.Count, shown, answer.Message));
        }

        return new SearchResults(groups, hidden);
    }

    private static bool HandsOverTo(SearchEntry entry, string page) =>
        entry.HandOver is not null && string.Equals(entry.Href.Trim('/'), page.Trim('/'), StringComparison.OrdinalIgnoreCase);
}
