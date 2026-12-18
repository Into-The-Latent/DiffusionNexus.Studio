using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Downloads.Civitai.Browse;

namespace DiffusionNexus.Studio.Electron.Services.Downloads;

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
    IContentModeService contentModes) : IDisposable
{
    // Cancels the running batch: a new text, filter or link replaces it. Never disposed, so a late read of its token
    // cannot throw (it holds no timer).
    private CancellationTokenSource _batch = new();
    private Task? _starting;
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

    /// <summary>What the library has, as last read; nothing while the library opens.</summary>
    public InstalledLoras Installed { get; private set; } = InstalledLoras.None;

    /// <summary>Something above changed, or the search loaded more. Raised on any thread.</summary>
    public event Action? Changed;

    /// <summary>
    /// The first visit in this window: the saved filter becomes the filter, what is installed is read, and the search
    /// starts with <paramref name="text"/>. The catalog is asked beside it and never holds the search back. Later calls get
    /// the first call's task.
    /// </summary>
    public Task StartAsync(string text) => _starting ??= StartCoreAsync(text);

    private async Task StartCoreAsync(string text)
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
        Begin(Filter, text);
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
            }
            catch (InvalidOperationException)
            {
                // The library is still opening or could not be opened: the cards stay as they are, and the page asks
                // again when it opens.
            }
            catch (Exception)
            {
                // A read that fails keeps the last snapshot; the next event reads again.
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

    private void Raise()
    {
        if (!_disposed)
            Changed?.Invoke();
    }

    public void Dispose()
    {
        _disposed = true;
        _batch.Cancel();
        if (Search is not null) Search.Changed -= OnSearchChanged;
    }
}
