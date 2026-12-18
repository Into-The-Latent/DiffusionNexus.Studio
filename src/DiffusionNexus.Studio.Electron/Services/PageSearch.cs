using DiffusionNexus.Studio.Downloads.Civitai;
using DiffusionNexus.Studio.Downloads.HuggingFace;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;

namespace DiffusionNexus.Studio.Electron.Services;

/// <summary>
/// The link between the header's search box and the page in front, one per window (#29). A page with a list registers
/// for narrowing and filters by <see cref="Text"/>; no page has a search box of its own. A search belongs to the page it
/// was typed on: another path clears it, unless <see cref="Open"/> handed it over. Used on the window's dispatcher only.
/// </summary>
/// <remarks>
/// On a navigation the router renders the new page, which registers, before or after the location event gets here. Both
/// ways go through <see cref="Follow"/>, which acts once per path, so the order does not matter.
/// </remarks>
public sealed class PageSearch : IDisposable
{
    private readonly NavigationManager _navigation;
    private string _path;
    private Registration? _page;
    private HandOver? _handOver;

    public PageSearch(NavigationManager navigation)
    {
        ArgumentNullException.ThrowIfNull(navigation);
        _navigation = navigation;
        _path = CurrentPath();
        navigation.LocationChanged += OnLocationChanged;
    }

    /// <summary>What the page in front filters by, without surrounding spaces; empty for no search.</summary>
    public string Text { get; private set; } = "";

    /// <summary>The path of the page in front, lower case, without slashes and query ("browse-civitai").</summary>
    public string Path => _path;

    /// <summary>What the page in front can narrow; null when it has no list.</summary>
    public SearchKind? Narrows => _page?.Kind;

    /// <summary>The key of an item picked in the search, for the page to select; it takes it with <see cref="TakePick"/>.</summary>
    public string? Pick { get; private set; }

    /// <summary><see cref="Text"/>, <see cref="Narrows"/> or <see cref="Pick"/> changed.</summary>
    public event Action? Changed;

    /// <summary>
    /// Somebody other than the box set <see cref="Text"/>: another page, a hand-over, <see cref="Clear"/>. The box shows it
    /// and forgets what was typed. Raised also when the text stays empty: the box may hold a text still within its wait.
    /// </summary>
    public event Action? TextReplaced;

    /// <summary>The page can be narrowed, until the returned registration is disposed.</summary>
    public IDisposable Register(SearchKind kind)
    {
        Follow();
        var page = new Registration(this, kind);
        _page = page;
        Changed?.Invoke();
        return page;
    }

    /// <summary>
    /// The box's text, once it counts. A Civitai model link is no search (#43): the page keeps its list as it is. Browse
    /// Civitai is the exception (#44): a link there shows that model's card. A Hugging Face link (#46) is no search on any
    /// page: its row opens the download dialog. Nor is a Civitai picture link (#48): its row opens the recipe page.
    /// </summary>
    public void SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var trimmed = text.Trim();
        if (trimmed == Text
            || (CivitaiOffers.IsModelLinkText(trimmed) && Narrows != SearchKind.Civitai)
            || HuggingFaceLink.KindOf(trimmed) != HuggingFaceLinkKind.None
            || Downloads.CivitaiLinkSearchSource.PictureIdOf(trimmed) is not null)
            return;

        // Another search: a pick still waiting for its page's cards is over.
        Text = trimmed;
        Pick = null;
        Changed?.Invoke();
    }

    /// <summary>
    /// The page in front puts its own text back into the box: Browse Civitai, opened again, still shows the results of
    /// the text it was left with (#44), and the box says which. The box shows it as a hand-over does.
    /// </summary>
    public void Restore(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        Text = text.Trim();
        Pick = null;
        TextReplaced?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>"Clear search" on a page.</summary>
    public void Clear()
    {
        Text = "";
        Pick = null;
        TextReplaced?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>
    /// Opens a page, narrowed to a text or with an item to select. On the page already in front the search stays as it is
    /// and only the pick is handed over.
    /// </summary>
    public void Open(string href, string text = "", string? pick = null)
    {
        ArgumentNullException.ThrowIfNull(href);

        if (PathOf(href) != _path)
        {
            _handOver = new HandOver(PathOf(href), text.Trim(), pick);
            _navigation.NavigateTo(href);
            return;
        }

        if (pick is null)
            return;

        Pick = pick;
        Changed?.Invoke();
    }

    /// <summary>The picked item's key, once: it is forgotten with this call.</summary>
    public string? TakePick()
    {
        var pick = Pick;
        Pick = null;
        return pick;
    }

    public void Dispose() => _navigation.LocationChanged -= OnLocationChanged;

    private void OnLocationChanged(object? sender, LocationChangedEventArgs e) => Follow();

    /// <summary>Another path than the last one seen: the search starts over, with what was handed to that path if anything.</summary>
    private void Follow()
    {
        var path = CurrentPath();
        if (path == _path)
            return;

        _path = path;
        var handed = _handOver?.Path == path ? _handOver : null;
        _handOver = null;
        Text = handed?.Text ?? "";
        Pick = handed?.Pick;
        TextReplaced?.Invoke();
        Changed?.Invoke();
    }

    private void Unregister(Registration page)
    {
        // The old page goes after the new one registered: only the page in front counts.
        if (!ReferenceEquals(_page, page))
            return;

        _page = null;
        Changed?.Invoke();
    }

    private string CurrentPath() => PathOf(_navigation.ToBaseRelativePath(_navigation.Uri));

    /// <summary>The path alone: a query or a fragment (a dataset's step) is the same page, and so is another case.</summary>
    private static string PathOf(string href)
    {
        var end = href.AsSpan().IndexOfAny('?', '#');
        return (end < 0 ? href : href[..end]).Trim('/').ToLowerInvariant();
    }

    private sealed record HandOver(string Path, string Text, string? Pick);

    private sealed class Registration(PageSearch owner, SearchKind kind) : IDisposable
    {
        public SearchKind Kind => kind;

        public void Dispose() => owner.Unregister(this);
    }
}
