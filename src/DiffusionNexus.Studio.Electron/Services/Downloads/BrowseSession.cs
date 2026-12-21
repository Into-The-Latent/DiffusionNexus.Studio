using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Downloads;
using DiffusionNexus.Studio.Downloads.Civitai;
using DiffusionNexus.Studio.Downloads.Civitai.Browse;

namespace DiffusionNexus.Studio.Electron.Services.Downloads;

/// <summary>What the session knows of what is installed (review round 1 of #44): never a made-up "nothing installed".</summary>
public enum InstalledKnowledge
{
    /// <summary>The library is still opening: read again once it is open.</summary>
    NotYet,
    Known,

    /// <summary>The library could not be opened: <see cref="InstalledAnswer.Problem"/> is its sentence.</summary>
    Unavailable,

    /// <summary>
    /// The library is open, but reading what is installed kept failing (review round 2 of #44):
    /// <see cref="InstalledAnswer.Problem"/> says why, and "Try again" reads once more.
    /// </summary>
    Unreadable,
}

/// <summary>
/// What is installed and how well it is known, as one value (review round 2 of #44). The session replaces it in one step:
/// two fields written one after the other from the thread pool could be read by the renderer in between, a known state
/// with an old snapshot.
/// </summary>
/// <param name="Loras">What the library has; empty unless <paramref name="Is"/> is Known.</param>
/// <param name="Problem">The sentence above the cards while it cannot be known; null otherwise.</param>
public sealed record InstalledAnswer(InstalledKnowledge Is, InstalledLoras Loras, string? Problem)
{
    public static InstalledAnswer NotYet { get; } = new(InstalledKnowledge.NotYet, InstalledLoras.None, null);

    public static InstalledAnswer Known(InstalledLoras loras) => new(InstalledKnowledge.Known, loras, null);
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
    IContentModeService contentModes,
    IDownloads downloads) : IDisposable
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
    private InstalledAnswer _installed = InstalledAnswer.NotYet;

    // Ends the waits between tries of a failed read when the window goes. Never disposed, as _batch.
    private readonly CancellationTokenSource _life = new();
    private bool _disposed;

    /// <summary>The waits before a failed read of what is installed is tried again: a few tries, a little longer each.</summary>
    internal static readonly TimeSpan[] RetryWaits = [TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1)];

    /// <summary>"What is installed could not be read: {reason}", above the cards when every try failed.</summary>
    public static string UnreadableText(string reason) => $"What is installed could not be read: {reason}";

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

    /// <summary>
    /// What is installed and whether it is known, as last read: one value, replaced whole (review round 2 of #44). Read it
    /// once and use that value; while it is not Known nothing may be offered for download ("nothing installed" would offer
    /// the LoRAs the user has).
    /// </summary>
    public InstalledAnswer Installed => Volatile.Read(ref _installed);

    /// <summary>The wait before a failed read of what is installed is tried again. Tests replace it so they never sleep.</summary>
    internal Func<TimeSpan, CancellationToken, Task> RetryWait { get; set; } = Task.Delay;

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

    /// <summary>
    /// Whether a card would be shown now: the batch pages on until enough are. A model (#46) is installed by the queue's
    /// finished jobs, read once per batch question.
    /// </summary>
    private bool IsVisible(CivitaiModel model) =>
        BrowseVisibility.IsShown(
            BrowseVisibility.Judge(model, Installed.Loras, isLinked: false, CivitaiOffers.FinishedKeys(downloads.Current)), Filter, contentModes.Mode);

    /// <summary>
    /// Reads what is installed again (a download finished, the library changed or opened, "Try again"). One read at a time,
    /// and at most one more after it, however many events arrive meanwhile. A read that fails while the library is open is
    /// tried again by itself (review round 2 of #44); the last answer stands until a read has an answer.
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
            if (await ReadInstalledAsync().ConfigureAwait(false) is { } answer && !_disposed)
            {
                // One step: the renderer never sees the new knowledge with the old snapshot, or the other way round.
                Volatile.Write(ref _installed, answer);
                Raise();
            }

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

    /// <summary>
    /// One read with its tries; null when the window went meanwhile. Never "nothing installed": still opening is NotYet (read
    /// again when it is ready), a library that failed is Unavailable with its sentence, and a read that keeps failing while
    /// the library is open is Unreadable. Never "still opening" when nothing is opening: the first build kept "not yet" after
    /// such a failure, and the cards said "Checking your library" for good.
    /// </summary>
    private async Task<InstalledAnswer?> ReadInstalledAsync()
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return InstalledAnswer.Known(await library.GetInstalledAsync(_life.Token).ConfigureAwait(false));
            }
            catch (OperationCanceledException) when (_life.IsCancellationRequested)
            {
                return null;
            }
            catch (Exception) when (database.Status.IsOpening())
            {
                return InstalledAnswer.NotYet;
            }
            catch (LibraryNotOpenException ex) when (database.Status == DatabaseStatus.Unavailable)
            {
                // Only "not open" is the library's own sentence (review round 3 of #46); any other failure is tried again
                // and then "What is installed could not be read: …".
                return new InstalledAnswer(InstalledKnowledge.Unavailable, InstalledLoras.None, ex.Message);
            }
            catch (Exception ex)
            {
                // The library is open and its read failed (a locked file, a busy disk): the database will not change its
                // status again, so nothing else would read again.
                if (attempt >= RetryWaits.Length)
                    return new InstalledAnswer(InstalledKnowledge.Unreadable, InstalledLoras.None, UnreadableText(ex.Message));
            }

            try
            {
                await RetryWait(RetryWaits[attempt], _life.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return null;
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
        _life.Cancel();
        if (_listening) database.Changed -= OnDatabaseChanged;
        if (Search is not null) Search.Changed -= OnSearchChanged;
    }
}
