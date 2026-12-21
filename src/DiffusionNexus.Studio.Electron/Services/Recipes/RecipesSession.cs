using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Downloads;
using DiffusionNexus.Studio.Downloads.Recipes;
using DiffusionNexus.Studio.Electron.Services.Downloads;

namespace DiffusionNexus.Studio.Electron.Services.Recipes;

/// <summary>Which list the Recipes page shows.</summary>
public enum RecipesView
{
    History,
    Kept,
}

/// <summary>What one card shows and what its recipe needs, replaced as one value.</summary>
/// <param name="Needs">Null while what is installed is not known.</param>
public sealed record RecipeCardState(RecipeCardInfo Info, RecipeNeeds? Needs);

/// <summary>
/// One card in the grid: one instance per picture id for as long as the recipe is there, so the grid keeps its tile and the
/// selection keeps it. What it shows is <see cref="State"/>, replaced whole when its values or its status changed.
/// </summary>
public sealed class RecipeItem
{
    private RecipeCardState _state;

    internal RecipeItem(RecipeCardState state)
    {
        _state = state;
        ImageId = state.Info.ImageId;
    }

    public long ImageId { get; }

    public RecipeCardState State => Volatile.Read(ref _state);

    internal void Set(RecipeCardState state) => Volatile.Write(ref _state, state);
}

/// <summary>
/// The Recipes page's state in one window (#49, scoped): the view (History or Kept), the search text, the selection, the
/// cards and what is installed. It lives as long as the window, so opening a recipe and going back finds everything as it
/// was. The cards come from <see cref="IRecipes.ListAsync"/>, read again on <see cref="IRecipes.Changed"/> (one read at a time,
/// at most one more after it); what is installed is read as <see cref="BrowseSession"/> reads it, and a new answer judges the
/// cards again from memory, without reading the store. So does a new day (their time labels and groups).
/// </summary>
public sealed class RecipesSession(
    IRecipes recipes,
    ILoraLibrary library,
    IStudioDatabase database,
    IDownloads downloads,
    TimeProvider clock) : IDisposable
{
    private readonly object _gate = new();

    // The cards by picture id, and the stored recipe each was built from: an unchanged recipe (the store hands back the
    // same instance) keeps its card.
    private Dictionary<long, RecipeItem> _items = [];
    private Dictionary<long, StoredRecipe> _stored = [];
    private IReadOnlyList<RecipeItem> _list = [];
    private DateTime _day;

    private Task? _listStart;
    private Task? _installedStart;
    private bool _readingList;
    private bool _readListAgain;

    // The reads of the store begun so far, and while the old recipes' import has just ended, the number of the last read
    // begun before its end: the session says "bringing over" until a later read has landed (review round 2). The page reads
    // _bringingOver alone, never the store's flag (review round 3): true once the session learns the store brings over,
    // false only when that read has landed. _importEnded: the end was seen, so a late look at the store's flag sets nothing.
    private int _readsBegun;
    private int? _importEndedAfterRead;
    private bool _bringingOver;
    private bool _importEnded;
    private string? _listProblem;
    private bool _readingInstalled;
    private bool _readInstalledAgain;
    private InstalledAnswer _installed = InstalledAnswer.NotYet;
    private ITimer? _midnight;
    private bool _disposed;

    // Ends the waits between tries of a failed read when the window goes. Never disposed: a late read of its token cannot throw.
    private readonly CancellationTokenSource _life = new();

    /// <summary>History or Kept.</summary>
    public RecipesView View { get; set; }

    /// <summary>The text the page is narrowed by, kept for the way back (the box empties on another page).</summary>
    public string SearchText { get; set; } = "";

    /// <summary>The page's selection; it outlives the page, so coming back finds it.</summary>
    public SelectionModel<RecipeItem> Selection { get; } = new();

    /// <summary>The recipe the page opened last; its page then offers the way back to the view.</summary>
    public long? OpenedFromList { get; set; }

    /// <summary>A read of the store has succeeded: <see cref="Items"/> is a list the store gave (review round 1: never after a failed read alone).</summary>
    public bool HasList { get; private set; }

    /// <summary>Why the last read of the store failed; null once a read succeeded again. The cards stay the last good list.</summary>
    public string? ListProblem
    {
        get { lock (_gate) return _listProblem; }
    }

    /// <summary>
    /// The old app's recipes are coming over right now, and still after the import ended, until a read of the store that began
    /// after its end has landed (review round 2), or failed: the last recipe's read may be on its way, and the cards before it
    /// would say "No recipes yet". Then <see cref="Changed"/> is raised once. The session's own state (review round 3): true
    /// from the moment it learns that the store brings over (<see cref="IRecipes.BringingOldRecipesOverChanged"/>, or
    /// <see cref="IRecipes.IsBringingOldRecipesOver"/> at its start), so there is no moment between the store's flag and the
    /// session's tail in which the page sees neither. An import with nothing to do never says it.
    /// </summary>
    public bool IsBringingOldRecipesOver
    {
        get
        {
            lock (_gate)
                return _bringingOver;
        }
    }

    /// <summary>Every card, in no particular order; the page sorts and filters.</summary>
    public IReadOnlyList<RecipeItem> Items => Volatile.Read(ref _list);

    /// <summary>What is installed and how well it is known, as last read: one value (BrowseSession's rule).</summary>
    public InstalledAnswer Installed => Volatile.Read(ref _installed);

    /// <summary>The local day the cards' time labels were made for.</summary>
    public DateTime Day
    {
        get { lock (_gate) return _day; }
    }

    /// <summary>For the tests: how many times the store was read.</summary>
    internal int ListReads { get; private set; }

    /// <summary>The wait before a failed read of what is installed is tried again. Tests replace it so they never sleep.</summary>
    internal Func<TimeSpan, CancellationToken, Task> RetryWait { get; set; } = Task.Delay;

    /// <summary>The page's wait after a new text in the box (250 ms). Tests replace it so they never wait on real time.</summary>
    internal Func<TimeSpan, CancellationToken, Task> SearchWait { get; set; } = Task.Delay;

    /// <summary>Something above changed. Raised on any thread.</summary>
    public event Action? Changed;

    /// <summary>
    /// The first visit in this window: the cards are read and kept up to date, and so is what is installed. Later calls get
    /// the first call's task.
    /// </summary>
    public Task StartAsync() => Task.WhenAll(StartListAsync(), StartInstalledAsync());

    /// <summary>
    /// The cards alone (the recipe page needs to know whether its recipe is kept): read, and read again whenever a recipe
    /// changed; a new day relabels them. Later calls get the first call's task.
    /// </summary>
    public Task StartListAsync()
    {
        TaskCompletionSource started;
        lock (_gate)
        {
            if (_listStart is not null || _disposed)
                return _listStart ?? Task.CompletedTask;

            started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _listStart = started.Task;
            _day = clock.GetLocalNow().Date;
            _midnight = clock.CreateTimer(_ => OnMidnight(), null, UntilMidnight(), Timeout.InfiniteTimeSpan);
        }

        // Outside the lock: the read raises Changed, and a listener must never run under it.
        recipes.Changed += OnRecipesChanged;
        recipes.BringingOldRecipesOverChanged += OnBringingOverChanged;

        // Asked after the listener is in place: an end that comes now is heard, and then this look sets nothing.
        if (recipes.IsBringingOldRecipesOver)
        {
            lock (_gate)
            {
                if (!_importEnded)
                    _bringingOver = true;
            }
        }

        _ = Complete(RefreshListAsync(), started);
        return started.Task;
    }

    private Task StartInstalledAsync()
    {
        TaskCompletionSource started;
        lock (_gate)
        {
            if (_installedStart is not null || _disposed)
                return _installedStart ?? Task.CompletedTask;

            started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _installedStart = started.Task;
        }

        library.CardsChanged += OnLibraryChanged;
        downloads.Changed += OnLibraryChanged;
        database.Changed += OnDatabaseChanged;
        _ = Complete(RefreshInstalledAsync(), started);
        return started.Task;
    }

    private static async Task Complete(Task work, TaskCompletionSource started)
    {
        try
        {
            await work.ConfigureAwait(false);
        }
        finally
        {
            started.TrySetResult();
        }
    }

    public RecipeItem? Find(long imageId)
    {
        lock (_gate)
            return _items.GetValueOrDefault(imageId);
    }

    // ---------- the cards ----------

    /// <summary>
    /// Reads the store again and builds the cards. One read at a time, and at most one more after it however many changes
    /// arrive meanwhile (Review Focus 1 and 5). Off the caller's thread: <see cref="IRecipes.ListAsync"/> reads on the pool.
    /// </summary>
    public async Task RefreshListAsync()
    {
        lock (_gate)
        {
            if (_readingList)
            {
                _readListAgain = true;
                return;
            }

            _readingList = true;
        }

        while (true)
        {
            int read;
            lock (_gate)
                read = ++_readsBegun;

            try
            {
                ListReads++;
                var stored = await recipes.ListAsync(_life.Token).ConfigureAwait(false);
                if (!_disposed)
                {
                    ApplyList(stored);
                    Landed(read);
                    Raise();
                }
            }
            catch (OperationCanceledException) when (_life.IsCancellationRequested)
            {
                // The window went.
            }
            catch (Exception ex)
            {
                // The store's folder could not be read: the cards stay the last good list (none before the first), the page
                // says why, and "Try again" or the next change reads again. Never "no recipes" (review round 1).
                if (!_disposed)
                {
                    lock (_gate)
                        _listProblem = ex.Message;
                    Landed(read);
                    Raise();
                }
            }

            lock (_gate)
            {
                if (!_readListAgain || _disposed)
                {
                    _readingList = false;
                    return;
                }

                _readListAgain = false;
            }
        }
    }

    /// <summary>A read landed: one that began after the import ended ends "bringing over".</summary>
    private void Landed(int read)
    {
        lock (_gate)
        {
            if (_importEndedAfterRead is { } last && read > last)
            {
                _importEndedAfterRead = null;
                _bringingOver = false;
            }
        }
    }

    private void ApplyList(IReadOnlyList<StoredRecipe> stored)
    {
        lock (_gate)
        {
            var now = clock.GetLocalNow();
            var installed = Installed;
            var items = new Dictionary<long, RecipeItem>(stored.Count);
            var byId = new Dictionary<long, StoredRecipe>(stored.Count);
            foreach (var recipe in stored)
            {
                if (!byId.TryAdd(recipe.ImageId, recipe))
                    continue;

                _items.TryGetValue(recipe.ImageId, out var item);
                if (item is not null && _stored.TryGetValue(recipe.ImageId, out var before) && ReferenceEquals(before, recipe))
                {
                    items.Add(recipe.ImageId, item);
                    continue;
                }

                var info = RecipeList.Card(recipe, now);
                var state = new RecipeCardState(info, NeedsOf(info, installed));
                if (item is null)
                    item = new RecipeItem(state);
                else if (!item.State.Equals(state))
                    item.Set(state);

                items.Add(recipe.ImageId, item);
            }

            _items = items;
            _stored = byId;
            Volatile.Write(ref _list, [.. items.Values]);
            HasList = true;
            _listProblem = null;
        }
    }

    private static RecipeNeeds? NeedsOf(RecipeCardInfo info, InstalledAnswer installed) =>
        installed.Is == InstalledKnowledge.Known ? RecipeList.Needs(info, installed.Loras) : null;

    /// <summary>A new answer of what is installed: every card judged again from memory, the store is not read.</summary>
    private void Judge(InstalledAnswer installed)
    {
        lock (_gate)
        {
            foreach (var item in _items.Values)
            {
                var state = item.State;
                var needs = NeedsOf(state.Info, installed);
                if (!Equals(needs, state.Needs))
                    item.Set(state with { Needs = needs });
            }
        }
    }

    /// <summary>
    /// The page is shown, or the midnight timer fired: when the local date is another than the cards were made for, their
    /// time labels are made again from the recipes in memory. Nothing is read.
    /// </summary>
    public void CheckDay()
    {
        lock (_gate)
        {
            var now = clock.GetLocalNow();
            if (now.Date == _day || _disposed)
                return;

            _day = now.Date;
            foreach (var (id, item) in _items)
            {
                var state = item.State;
                var info = RecipeList.Card(_stored[id], now);
                if (!info.Equals(state.Info))
                    item.Set(state with { Info = info });
            }
        }

        // The groups move even when no label did ("Today" becomes "This week").
        Raise();
    }

    private void OnMidnight()
    {
        CheckDay();
        lock (_gate)
        {
            if (!_disposed)
                _midnight?.Change(UntilMidnight(), Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>From now to the next local midnight; at least a moment, so a timer that fires early simply fires again.</summary>
    private TimeSpan UntilMidnight()
    {
        var now = clock.GetLocalNow();
        var midnight = now.Date.AddDays(1);
        var next = new DateTimeOffset(midnight, clock.LocalTimeZone.GetUtcOffset(midnight));
        var due = next - now;
        return due > TimeSpan.FromMilliseconds(1) ? due : TimeSpan.FromMilliseconds(1);
    }

    // ---------- what is installed ----------

    /// <summary>The waits before a failed read of what is installed is tried again (BrowseSession's).</summary>
    internal static readonly TimeSpan[] RetryWaits = BrowseSession.RetryWaits;

    /// <summary>
    /// Reads what is installed again (a download finished, the library changed or opened, "Try again"). One read at a time,
    /// and at most one more after it, however many events arrive meanwhile (BrowseSession's rule).
    /// </summary>
    public async Task RefreshInstalledAsync()
    {
        lock (_gate)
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
                Volatile.Write(ref _installed, answer);
                Judge(answer);
                Raise();
            }

            lock (_gate)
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
    /// One read with its tries; null when the window went meanwhile. Never "nothing installed": still opening is NotYet, a
    /// library that failed is Unavailable with its sentence, a read that keeps failing while it is open is Unreadable
    /// (<see cref="BrowseSession"/>'s rules, and its sentences).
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
                return new InstalledAnswer(InstalledKnowledge.Unavailable, InstalledLoras.None, ex.Message);
            }
            catch (Exception ex)
            {
                if (attempt >= RetryWaits.Length)
                    return new InstalledAnswer(InstalledKnowledge.Unreadable, InstalledLoras.None, BrowseSession.UnreadableText(ex.Message));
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

    // ---------- events: any thread ----------

    private void OnRecipesChanged(long imageId) => _ = RefreshListAsync();

    private void OnLibraryChanged() => _ = RefreshInstalledAsync();

    /// <summary>
    /// The import starts: the page says so. It ends: the session goes on saying so until a read that begins now has landed
    /// (that read raises <see cref="Changed"/>).
    /// </summary>
    private void OnBringingOverChanged()
    {
        if (recipes.IsBringingOldRecipesOver)
        {
            lock (_gate)
            {
                if (_disposed || _importEnded)
                    return;

                _bringingOver = true;
            }

            Raise();
            return;
        }

        lock (_gate)
        {
            if (_disposed)
                return;

            _importEnded = true;
            _bringingOver = true;
            _importEndedAfterRead = _readsBegun;
        }

        _ = RefreshListAsync();
    }

    // The library opened (or failed): what is installed is read.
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
        lock (_gate)
        {
            _disposed = true;
            _midnight?.Dispose();
        }

        _life.Cancel();
        recipes.Changed -= OnRecipesChanged;
        recipes.BringingOldRecipesOverChanged -= OnBringingOverChanged;
        library.CardsChanged -= OnLibraryChanged;
        downloads.Changed -= OnLibraryChanged;
        database.Changed -= OnDatabaseChanged;
    }
}
