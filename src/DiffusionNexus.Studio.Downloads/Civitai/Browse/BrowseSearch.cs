using System.Text.Json;
using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;

namespace DiffusionNexus.Studio.Downloads.Civitai.Browse;

/// <summary>
/// One search on Civitai: a filter and a text (or a link) and the models loaded for it so far. A new text, filter or link
/// is a new instance, so an older search's answers can never land in a newer one's list. A port of the old app's
/// <c>CivitaiBrowserViewModel</c> (<c>BuildQuery</c>, <c>LoadNextAsync</c>, <c>RunTagFallbackAsync</c>,
/// <c>ResortResultsAsync</c>) without its view: every Civitai call goes through the gateway.
/// </summary>
public sealed class BrowseSearch
{
    /// <summary>
    /// Items requested per API page — Civitai's documented maximum.
    /// <para>
    /// Not merely "bigger is better": the API applies <c>query=</c> (relevance search) first to build a page window, then
    /// post-filters that window by <c>baseModels=</c>. A text search combined with a base-model filter therefore yields
    /// only the survivors of each window, so a 50-item window can come back with two items — measured 2026-08-29 for
    /// <c>query=latex</c>: 20/page for Illustrious, 12 for Pony, 2 for Flux.1 D, against a full 50 for the same filter with
    /// no search term. The auto-paginate loop then burned all <see cref="MaxAutoPaginateIterations"/> iterations (~7 s
    /// once each request is spaced by the gateway's interactive pace) and still showed a near-empty grid.
    /// </para>
    /// <para>
    /// Doubling the window roughly triples the yield (45 and 6 respectively for the cases above) for ~165 ms of extra
    /// transfer, which is far cheaper than the additional paced round trips it saves.
    /// </para>
    /// </summary>
    public const int PageSize = 100;

    /// <summary>A batch pages on until this many of its new cards are visible.</summary>
    public const int TargetVisibleCount = 50;

    /// <summary>
    /// The most pages one batch asks for. Without the cap a filter that hides everything that loads would page through
    /// Civitai for good; with it, "Load more" asks for the next ten.
    /// </summary>
    public const int MaxAutoPaginateIterations = 10;

    /// <summary>The size of the one tag query a thin text search adds (the old app's).</summary>
    public const int TagFallbackLimit = 20;

    public const string TryLaterText = CivitaiOffers.TryLaterText;
    public const string FailedText = CivitaiOffers.FailedText;
    public const string UnreadableAnswerText = "Civitai's answer could not be read.";

    private readonly ICivitaiClient _civitai;
    private readonly IApiKeys _keys;
    private readonly IReadOnlyCollection<string>? _knownBaseModels;
    private readonly object _gate = new();
    private readonly HashSet<int> _ids = [];
    private readonly HashSet<string> _unreadableIds = new(StringComparer.Ordinal);
    private readonly Dictionary<int, int?> _linked = [];
    private IReadOnlyList<CivitaiModel> _models = [];
    private string? _cursor;
    private bool _started;
    private bool _firstBatchDone;
    private Task? _running;

    /// <param name="knownBaseModels">Every base model Civitai has (the catalog); a filter that names all of them is no filter.</param>
    public BrowseSearch(ICivitaiClient civitai, IApiKeys keys, BrowseFilter filter, string? text, IReadOnlyCollection<string>? knownBaseModels = null)
    {
        _civitai = civitai ?? throw new ArgumentNullException(nameof(civitai));
        _keys = keys ?? throw new ArgumentNullException(nameof(keys));
        Filter = filter ?? throw new ArgumentNullException(nameof(filter));
        Text = text?.Trim() ?? string.Empty;
        _knownBaseModels = knownBaseModels;

        // A link or a bare number replaces the search: its models, no pages, no filter.
        if (CivitaiLinkQuery.TryParse(Text, out var link)) Link = link;
    }

    public BrowseFilter Filter { get; }

    /// <summary>The text, trimmed; empty for browsing without one.</summary>
    public string Text { get; }

    public CivitaiLinkQuery? Link { get; }

    public bool IsLinkLookup => Link is not null;

    /// <summary>
    /// The lookup is of a pasted Civitai address, not of a typed bare number (review round 2 of #63): only an address's model
    /// is shown in SFW mode though it is NSFW (<see cref="BrowseVisibility.IsShownThoughNsfw"/>).
    /// </summary>
    public bool IsAddressLookup => Link is { IsBareId: false };

    /// <summary>Everything loaded, each model once, in the order to show. A new list after every change.</summary>
    public IReadOnlyList<CivitaiModel> Models => Volatile.Read(ref _models);

    /// <summary>Whether Civitai named a next page. Before the first batch there is nothing to load more of.</summary>
    public bool HasMore { get; private set; }

    /// <summary>Models Civitai sent in a shape the client could not read, over all batches.</summary>
    public int Unreadable { get; private set; }

    /// <summary>Why the last batch ended early; null when it did not.</summary>
    public string? Problem { get; private set; }

    /// <summary>A link's status line: why it shows nothing, or what its cards do not say themselves.</summary>
    public string? Message { get; private set; }

    public bool IsLoading { get; private set; }

    /// <summary>A batch has ended, so an empty list means "no results", not "not asked yet".</summary>
    public bool HasLoaded { get; private set; }

    /// <summary>Raised when something above changed, also in the middle of a batch; on any thread.</summary>
    public event Action? Changed;

    /// <summary>The version a link named for this model; null for the latest or for a model that is not linked.</summary>
    public int? LinkedVersionOf(int modelId)
    {
        lock (_gate) return _linked.GetValueOrDefault(modelId);
    }

    /// <summary>
    /// One batch: pages until <see cref="TargetVisibleCount"/> of its new cards are visible, the cursor ends, or
    /// <see cref="MaxAutoPaginateIterations"/> pages were asked. A call while a batch runs gets that batch. A cancelled
    /// batch adds nothing and says nothing.
    /// </summary>
    /// <param name="isVisible">Whether a model's card would be shown with the filter's ticks and the content mode.</param>
    public Task LoadNextAsync(Func<CivitaiModel, bool> isVisible, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(isVisible);
        lock (_gate)
        {
            if (_running is { IsCompleted: false } running) return running;
            if (_started && !HasMore && Problem is null) return Task.CompletedTask;
            _started = true;
            IsLoading = true;
            return _running = RunAsync(isVisible, ct);
        }
    }

    private async Task RunAsync(Func<CivitaiModel, bool> isVisible, CancellationToken ct)
    {
        // Problem and loading show at once; the first page can take seconds behind the gateway's pace.
        Problem = null;
        Raise();
        try
        {
            var key = await _keys.GetAsync(ApiKeyKind.Civitai, ct).ConfigureAwait(false);
            if (Link is not null) await LookUpAsync(Link, key, ct).ConfigureAwait(false);
            else await PageAsync(isVisible, key, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // A newer search replaced this one: nothing it found is shown anywhere.
        }
        catch (Exception ex)
        {
            // A batch never throws (review round 1): what loaded stays, HasMore stays as it was, and "Try again" asks again.
            // The old app caught everything here too; an exception out of a batch left the page showing part of the results
            // as all of them, with no way to ask on.
            Fail(ex);
        }
        finally
        {
            IsLoading = false;
            if (!ct.IsCancellationRequested) HasLoaded = true;
            Raise();
        }
    }

    private async Task PageAsync(Func<CivitaiModel, bool> isVisible, string? key, CancellationToken ct)
    {
        var cursor = _cursor;
        var failed = false;
        var visibleInBatch = 0;
        var retried = false;
        CivitaiModelsQuery? firstQuery = null;

        for (var iterations = 1; ; iterations++)
        {
            var query = Query(cursor);
            firstQuery ??= query;

            CivitaiPagedResponse<CivitaiModel> page;
            try
            {
                page = await _civitai.GetModelsAsync(query, key, ct).ConfigureAwait(false);
            }
            catch (CivitaiRateLimitedException ex) when (!retried && !ct.IsCancellationRequested)
            {
                // Said while it lasts, then the same page once more. The gateway's own cooldown holds the request until
                // Civitai's wait is over, also when Civitai named none.
                retried = true;
                Problem = TryLaterText;
                Raise();
                if (ex.RetryAfter is { } wait && wait > TimeSpan.Zero) await Task.Delay(wait, ct).ConfigureAwait(false);
                Problem = null;
                iterations--;
                continue;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // What loaded stays, and the cursor still names the page that failed: "Try again" asks for it.
                Fail(ex);
                failed = true;
                break;
            }

            ct.ThrowIfCancellationRequested();
            visibleInBatch += Add(page.Items, isVisible);
            CountUnreadable(page);
            cursor = page.Metadata?.NextCursor;
            lock (_gate)
            {
                _cursor = cursor;
                HasMore = !string.IsNullOrEmpty(cursor);
            }

            Raise();

            if (visibleInBatch >= TargetVisibleCount || string.IsNullOrEmpty(cursor) || iterations >= MaxAutoPaginateIterations)
                break;
        }

        // Tag-fallback: REST query= is Meilisearch full-text these days (names, tags, and more), but an explicit tag= query
        // can still surface models the text ranking pushed out of the fetched pages. When a fresh search yielded thin
        // results, fire a tag= query with the same text and merge unique ids in. Once per search, when its first batch has
        // finished, however many tries that took (review round 1: a first batch that failed half-way lost it for good).
        if (!failed && !_firstBatchDone)
        {
            _firstBatchDone = true;
            if (Text.Length > 0 && Models.Count(m => Visible(m, isVisible)) < TargetVisibleCount)
                await TagFallbackAsync(firstQuery!, isVisible, key, ct).ConfigureAwait(false);
        }

        // The REST API silently ignores sort= whenever query= is present — pages come back in Meilisearch relevance
        // order — and the tag-fallback appends its items at the end. Re-sort what was loaded so the chosen sort still
        // holds during a text search, also when the batch ended with a problem. Without a search term the API order is
        // already correct, so don't touch it.
        if (Text.Length > 0)
        {
            ct.ThrowIfCancellationRequested();
            lock (_gate) Volatile.Write(ref _models, BrowseSorter.Sort(_models, Filter.Sort));
        }
    }

    /// <summary>
    /// Counts a page's unreadable models: once per id over the whole search (a text page and its tag query can send the
    /// same one), every time for one without an id.
    /// </summary>
    private void CountUnreadable(CivitaiPagedResponse<CivitaiModel> page)
    {
        var ids = page.UnreadableIds ?? [];
        lock (_gate)
            Unreadable += Math.Max(0, page.Unreadable - ids.Count) + ids.Count(_unreadableIds.Add);
    }

    /// <summary>Whether a model is visible; one that cannot be judged is not.</summary>
    private static bool Visible(CivitaiModel model, Func<CivitaiModel, bool> isVisible)
    {
        try
        {
            return isVisible(model);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// A second <c>tag=</c> query with the search text, merged in. Civitai indexes a separate set of tags per model, and a
    /// "latex" search misses anything tagged "latex" but not named so. It only adds: a failure keeps the results.
    /// </summary>
    private async Task TagFallbackAsync(CivitaiModelsQuery primary, Func<CivitaiModel, bool> isVisible, string? key, CancellationToken ct)
    {
        var tagQuery = new CivitaiModelsQuery
        {
            Tag = Text,
            Types = primary.Types,
            Sort = primary.Sort,
            Period = primary.Period,
            Nsfw = primary.Nsfw,
            BaseModels = primary.BaseModels,
            Limit = TagFallbackLimit,
        };

        try
        {
            var page = await _civitai.GetModelsAsync(tagQuery, key, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            Add(page.Items, isVisible);
            CountUnreadable(page);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Non-fatal: the primary results are already there.
        }
    }

    private async Task LookUpAsync(CivitaiLinkQuery link, string? key, CancellationToken ct)
    {
        CivitaiLinkLookupResult result;
        try
        {
            result = await new CivitaiLinkLookup(_civitai).ResolveAsync(link, key, ct).ConfigureAwait(false);
        }
        catch (CivitaiRateLimitedException ex) when (!ct.IsCancellationRequested)
        {
            Problem = TryLaterText;
            Raise();
            if (ex.RetryAfter is { } wait && wait > TimeSpan.Zero) await Task.Delay(wait, ct).ConfigureAwait(false);
            Problem = null;
            try
            {
                result = await new CivitaiLinkLookup(_civitai).ResolveAsync(link, key, ct).ConfigureAwait(false);
            }
            catch (Exception again) when (!ct.IsCancellationRequested)
            {
                Fail(again);
                return;
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            Fail(ex);
            return;
        }

        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            foreach (var match in result.Matches)
            {
                if (!_ids.Add(match.Model.Id)) continue;
                _linked[match.Model.Id] = match.VersionId;
                Volatile.Write(ref _models, [.. _models, match.Model]);
            }
        }

        Message = result.Message;
        HasMore = false;
    }

    /// <summary>
    /// Adds what is new and can be shown; answers how many of those are visible. A model that cannot be looked at or judged
    /// (a client that let a null list through) is left out and counted as unreadable: one model never costs the batch.
    /// </summary>
    private int Add(IEnumerable<CivitaiModel?>? models, Func<CivitaiModel, bool> isVisible)
    {
        var added = new List<CivitaiModel>();
        var visible = 0;
        lock (_gate)
        {
            foreach (var model in models ?? [])
            {
                bool shown;
                try
                {
                    if (model is null) { Unreadable++; continue; }
                    if (model.ModelVersions.Count == 0) continue;
                    if (model.Mode is not null) continue; // skip archived/taken-down
                    if (_ids.Contains(model.Id)) continue;

                    // A card must be possible: one the page could not judge would be a hole in the list.
                    if (BrowseVisibility.Judge(model, InstalledLoras.None, isLinked: false) is null) { Unreadable++; continue; }
                    shown = isVisible(model);
                }
                catch (Exception)
                {
                    Unreadable++;
                    continue;
                }

                _ids.Add(model.Id);
                added.Add(model);
                if (shown) visible++;
            }

            if (added.Count > 0) Volatile.Write(ref _models, [.. _models, .. added]);
        }

        return visible;
    }

    /// <summary>
    /// The batch ends with a sentence. <see cref="HasMore"/> and the cursor stay as the last page left them, so the next
    /// call asks for the page that failed (or starts again when the first one did).
    /// </summary>
    private void Fail(Exception ex) =>
        Problem = ex switch
        {
            CivitaiRateLimitedException => TryLaterText,
            // The way there failed: no answer, a timeout, an error status.
            HttpRequestException or TaskCanceledException or IOException => FailedText,
            // Civitai answered, but with something that could not be read or used.
            _ => UnreadableAnswerText,
        };

    /// <summary>The query for a page; NSFW is always included, because hiding is done here.</summary>
    internal CivitaiModelsQuery Query(string? cursor) => new()
    {
        Query = Text.Length == 0 ? null : Text,
        Types = Filter.CivitaiTypes,
        Sort = Filter.CivitaiSort,
        Period = Filter.Period,
        // Always request NSFW from the API so we get the full result set, then hide by the content mode. Sending
        // nsfw=false here strips them at the server and they can't come back without a new search.
        Nsfw = "true",
        BaseModels = Filter.CivitaiBaseModels(_knownBaseModels),
        Limit = PageSize,
        Cursor = cursor,
    };

    private void Raise() => Changed?.Invoke();
}
