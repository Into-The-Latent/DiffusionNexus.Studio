using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Downloads.Civitai.Browse;

namespace DiffusionNexus.Studio.Electron.Services.Downloads;

/// <summary>What the session knows of what is installed (review round 1 of #44): never a made-up "nothing installed".</summary>
public enum InstalledKnowledge
{
    /// <summary>The library is still opening.</summary>
    NotYet,
    Known,

    /// <summary>The library could not be opened: <see cref="BrowseSession.LibraryProblem"/> says why.</summary>
    Unavailable,
}

/// <summary>
/// Browse Civitai's state in one window (#44, scoped): the filter, the search with what it loaded, the installed snapshot
/// and the catalog's base models. It lives as long as the window, so leaving the page and coming back asks Civitai
/// nothing. The page renders it; the searching itself is <see cref="BrowseSearch"/>.
/// </summary>
public sealed class BrowseSession(
    ICivitaiClient civitai,
    IApiKeys keys,
    ICivitaiBaseModelCatalog catalog,
    IStudioSettingsStore settings,
    ILoraLibrary library,
    DiffusionNexus.Studio.Data.Store.IStudioDatabase database,
    IContentModeService contentModes) : IDisposable
{
    // Cancels the running batch: a new text, filter or link replaces it. Never disposed, so a late read of its token
    // cannot throw (it holds no timer).
    private CancellationTokenSource _batch = new();
    private Task? _starting;
    private string _startText = "";
    private bool _listening;
    private readonly object _installedGate = new();
    private bool _readingInstalled;
    private bool _readInstalledAgain;
    private bool _disposed;

    public BrowseFilter Filter { get; private set; } = BrowseFilter.Default;

    /// <summary>The saved filter; null when none is saved (or it could not be read).</summary>
    public BrowseFilter? Saved { get; private set; }

    /// <summary>The last "Save filter" worked: "Saved" stands beside the button until the filter changes.</summary>
    public bool JustSaved { get; private set; }

    /// <summary>The last "Save filter" failed.</summary>
    public bool SaveFailed { get; private set; }

    /// <summary>
    /// The filter is the saved one, so "Save filter" has nothing to do. With nothing saved, the defaults count as saved:
    /// saving them would change nothing.
    /// </summary>
    public bool IsSaved => Filter.Equals(Saved ?? BrowseFilter.Default);

    /// <summary>The base models Civitai knows, from the catalog; empty until it answered.</summary>
    public IReadOnlyList<string> BaseModelNames { get; private set; } = [];

    /// <summary>The current search; null before the first visit in the circuit.</summary>
    public BrowseSearch? Search { get; private set; }

    /// <summary>What the library has, as last read; only meaningful while <see cref="InstalledIs"/> is Known.</summary>
    public InstalledLoras Installed { get; private set; } = InstalledLoras.None;

    /// <summary>
    /// Whether <see cref="Installed"/> is known (review round 1 of #44). While it is not, nothing may be offered for
    /// download: "nothing installed" would offer the LoRAs the user has.
    /// </summary>
    public InstalledKnowledge InstalledIs { get; private set; } = InstalledKnowledge.NotYet;

    /// <summary>The library's sentence while <see cref="InstalledIs"/> is <see cref="InstalledKnowledge.Unavailable"/>.</summary>
    public string? LibraryProblem { get; private set; }

    /// <summary>Counts the searches of this window: a new search is a new list (the page keeps a list's scroll place by it).</summary>
    public int SearchNumber { get; private set; }

    /// <summary>Something above changed, or the search loaded more. Raised on any thread.</summary>
    public event Action? Changed;

    /// <summary>
    /// The first visit in this window: the saved filter becomes the filter, what is installed is read, and the search
    /// starts with <paramref name="text"/>. The catalog is asked beside it and never holds the search back. Later calls get
    /// the first call's task.
    /// </summary>
    public Task StartAsync(string text)
    {
        // The text that is current when the start has finished is the one searched (review round 1): one handed over while
        // the first start still reads would otherwise be lost, and the box and the results would disagree.
        _startText = text ?? "";
        if (!_listening)
        {
            _listening = true;
            database.Changed += OnDatabaseChanged;
        }

        return _starting ??= StartCoreAsync();
    }

    private async Task StartCoreAsync()
    {
        try
        {
            Saved = BrowseFilterSettings.FromSetting((await settings.LoadAsync().ConfigureAwait(false)).Settings.BrowseCivitaiFilter);
        }
        catch (Exception)
        {
            // The store never throws for a bad file; anything else is nothing saved.
            Saved = null;
        }

        Filter = Saved ?? BrowseFilter.Default;
        _ = ReadCatalogAsync();

        // Before the first batch: it counts what the filter shows, and "Installed" is part of that.
        await RefreshInstalledAsync().ConfigureAwait(false);
        Begin(Filter, _startText);
    }

    /// <summary>A new search: the running batch is cancelled and its answers are thrown away.</summary>
    public void Begin(BrowseFilter filter, string text)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (_disposed)
            return;

        _batch.Cancel();
        _batch = new CancellationTokenSource();
        if (Search is not null) Search.Changed -= OnSearchChanged;

        SetFilter(filter);
        var search = new BrowseSearch(civitai, keys, filter, text, BaseModelNames);
        search.Changed += OnSearchChanged;
        Search = search;
        SearchNumber++;
        Raise();
        _ = LoadAsync(search, _batch.Token);
    }

    /// <summary>
    /// The filter without a new search: the "Show" ticks only hide what was loaded, and a link ignores the filter (it is
    /// used once the box holds a text again).
    /// </summary>
    public void Keep(BrowseFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        SetFilter(filter);
        Raise();
    }

    /// <summary>The next batch ("Load more"), or the failed one again ("Try again").</summary>
    public Task LoadMoreAsync() => Search is { } search ? LoadAsync(search, _batch.Token) : Task.CompletedTask;

    private async Task LoadAsync(BrowseSearch search, CancellationToken ct)
    {
        try
        {
            await search.LoadNextAsync(IsVisible, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // A newer search replaced it.
        }
        catch (Exception)
        {
            // A batch says its own problems (BrowseSearch never throws); should one throw all the same, the load is observed
            // here and the page shows what the search holds. A fault left in a discarded task would vanish unseen.
        }
    }

    /// <summary>Whether a card would be shown now: the batch pages on until enough are.</summary>
    private bool IsVisible(CivitaiModel model) =>
        BrowseVisibility.IsShown(BrowseVisibility.Judge(model, Installed, isLinked: false), Filter, contentModes.Mode);

    /// <summary>
    /// Reads what is installed again (a download finished, the library changed or opened). One read at a time, and at most
    /// one more after it, however many events arrive meanwhile. While the library opens it keeps the last snapshot.
    /// </summary>
    public async Task RefreshInstalledAsync()
    {
        // The page asks on its dispatcher, the first visit on the thread pool: the two flags are changed under a lock.
        lock (_installedGate)
        {
            if (_readingInstalled)
            {
                _readInstalledAgain = true;
                return;
            }

            _readingInstalled = true;
        }

        while (true)
        {
            try
            {
                Installed = await library.GetInstalledAsync().ConfigureAwait(false);
                InstalledIs = InstalledKnowledge.Known;
                LibraryProblem = null;
            }
            catch (InvalidOperationException ex)
            {
                // Never "nothing installed". Still opening: not known yet, read again when it is ready. Failed for good: the
                // page says the library's sentence and offers no download.
                if (database.Status == DiffusionNexus.Studio.Data.Store.DatabaseStatus.Unavailable)
                {
                    InstalledIs = InstalledKnowledge.Unavailable;
                    LibraryProblem = ex.Message;
                }
                else
                {
                    InstalledIs = InstalledKnowledge.NotYet;
                }
            }
            catch (Exception)
            {
                // A read that fails keeps the last answer; the next event reads again.
            }

            Raise();
            lock (_installedGate)
            {
                if (!_readInstalledAgain || _disposed)
                {
                    _readingInstalled = false;
                    return;
                }

                _readInstalledAgain = false;
            }
        }
    }

    /// <summary>"Save filter": the whole filter, ticks included. A failure says so and keeps the button.</summary>
    public async Task SaveAsync()
    {
        var filter = Filter;
        try
        {
            await settings.SaveBrowseCivitaiFilterAsync(BrowseFilterSettings.ToSetting(filter)).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The settings file is locked or unusable: the toolbar says so. Not when the filter changed while the write
            // ran: the note would be about a filter nobody tried to save.
            SaveFailed = Filter.Equals(filter);
            Raise();
            return;
        }

        Saved = filter;
        SaveFailed = false;
        JustSaved = Filter.Equals(filter);
        Raise();
    }

    private async Task ReadCatalogAsync()
    {
        try
        {
            BaseModelNames = await catalog.GetBaseModelsAsync().ConfigureAwait(false);
            Raise();
        }
        catch (Exception)
        {
            // The catalog falls back to its own list and never throws; should it all the same, the panel lists only what
            // is chosen.
        }
    }

    private void SetFilter(BrowseFilter filter)
    {
        if (!filter.Equals(Filter))
        {
            JustSaved = false;
            SaveFailed = false;
        }

        Filter = filter;
    }

    private void OnSearchChanged() => Raise();

    // The library opened (or failed): what is installed is read, without asking Civitai anything.
    private void OnDatabaseChanged()
    {
        if (!database.Status.IsOpening())
            _ = RefreshInstalledAsync();
    }

    private void Raise()
    {
        if (!_disposed)
            Changed?.Invoke();
    }

    public void Dispose()
    {
        _disposed = true;
        _batch.Cancel();
        if (_listening) database.Changed -= OnDatabaseChanged;
        if (Search is not null) Search.Changed -= OnSearchChanged;
    }
}
