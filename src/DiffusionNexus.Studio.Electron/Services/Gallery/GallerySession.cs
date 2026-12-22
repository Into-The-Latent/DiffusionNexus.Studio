using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Electron.Services.Datasets;

namespace DiffusionNexus.Studio.Electron.Services.Gallery;

public enum GalleryKnowledgeStatus
{
    /// <summary>Studio's library is open, and the first answer is on its way.</summary>
    NotRead,

    /// <summary>Studio's library opens.</summary>
    Opening,

    /// <summary>The library could not be opened, or not be read.</summary>
    Unavailable,

    /// <summary>Every file is judged by what the library knows.</summary>
    Known
}

/// <summary>Whether the Gallery knows which files are NSFW (#75).</summary>
/// <param name="Problem">Why it is <see cref="GalleryKnowledgeStatus.Unavailable"/>, as SFW mode says it; null otherwise.</param>
public sealed record GalleryKnowledgeState(GalleryKnowledgeStatus Status, string? Problem = null)
{
    public bool IsKnown => Status == GalleryKnowledgeStatus.Known;
}

/// <summary>What the Gallery shows, worked out once per change and replaced as one value.</summary>
/// <param name="Items">One item per file of the list, in its order, also those the content mode hides. Never for the screen: that is <paramref name="Shown"/>.</param>
/// <param name="Mode">The content mode this was worked out for.</param>
/// <param name="Shown">What the grid, the selection and the viewer get. Nothing in SFW mode while <paramref name="Knowledge"/> is not known.</param>
/// <param name="HiddenBySfw">How many SFW mode hides because they are NSFW.</param>
/// <param name="NotChecked">How many of the shown ones neither the user nor the tagger has judged; 0 while nothing is known.</param>
/// <param name="Pictures">How many of the shown ones are pictures; the rest are <paramref name="Videos"/>.</param>
public sealed record GalleryView(
    GalleryListState State, IReadOnlyList<GalleryItem> Items, GalleryKnowledgeState Knowledge, ContentMode Mode,
    IReadOnlyList<GalleryItem> Shown, int HiddenBySfw, int NotChecked, int Pictures, int Videos);

/// <summary>
/// The Gallery page's state in one window (#74, scoped): the layout, the selection, the items and what the content mode shows of
/// them (#75). It lives as long as the window, so leaving the page and coming back finds everything as it was. The files come
/// from the one <see cref="IGalleryList"/>; a file keeps its item for as long as it is listed. What is known about them comes
/// from <see cref="IGalleryMarks"/>.
/// </summary>
public sealed class GallerySession(
    IGalleryList list, IStudioSettingsStore settings, DatasetMediaKeys keys, DatasetPreviews previews,
    IGalleryMarks marks, IStudioDatabase database, IContentModeService modes) : IDisposable
{
    /// <summary>The waits before a failed read of an open library is tried again, as Browse Civitai does.</summary>
    internal static readonly TimeSpan[] RetryWaits = [TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1)];

    private readonly Lock _gate = new();

    // By path, the way the list tells files apart.
    private Dictionary<string, GalleryItem> _items = new(StringComparer.OrdinalIgnoreCase);
    private GalleryView? _view;
    private Task? _start;
    private volatile bool _disposed;
    private volatile string? _layoutProblem;
    private bool _layoutChosen;
    private int _layoutSaves;

    // What the library said last; null while it cannot be asked. Under the lock.
    private GalleryKnowledge? _known;
    private GalleryKnowledgeState _knowledge = new(GalleryKnowledgeStatus.NotRead);

    // One question at a time, and at most one after it, however many changes arrive meanwhile. Under the lock.
    private bool _asking;
    private bool _askAgain;

    // Never disposed: it holds nothing (no timer), and a read may still look at it.
    private readonly CancellationTokenSource _life = new();

    // The marks are saved one call after the other: the last click is the one that counts. On the window's own thread.
    private Task _marking = Task.CompletedTask;
    private volatile string? _markProblem;

    // Eight files at a time, however many calls overlap while the user scrolls: a disk gains nothing from more.
    private const int ReadsAtOnce = 8;
    private readonly TaskScheduler _reads = new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, ReadsAtOnce).ConcurrentScheduler;

    /// <summary>How a picture's size is read. Tests count the reads, or hold them.</summary>
    internal Func<DatasetMedia, PictureSize> SizeOf { get; set; } = previews.ReadDimensions;

    /// <summary>The page's selection; it outlives the page, so coming back finds it.</summary>
    public SelectionModel<GalleryItem> Selection { get; } = new();

    /// <summary>The wait before a failed read is tried again. Tests replace it so they never sleep.</summary>
    internal Func<TimeSpan, CancellationToken, Task> RetryWait { get; set; } = Task.Delay;

    /// <summary>
    /// What the page shows; null until the settings told the layout, so the tiles are never seen one way and then the other.
    /// Always of the content mode as it is now: a switch makes the next view from memory, whoever hears of it first.
    /// </summary>
    public GalleryView? View
    {
        get
        {
            var view = Volatile.Read(ref _view);
            if (view is null || view.Mode == modes.Mode) return view;

            lock (_gate)
            {
                Rebuild();
                return _view;
            }
        }
    }

    public bool IsReading => list.IsReading;

    public GalleryLayout Layout { get; private set; }

    /// <summary>Why the layout chosen last could not be saved; null when it was.</summary>
    public string? LayoutProblem => _layoutProblem;

    /// <summary>Why the last mark could not be saved, as a sentence; null when it was.</summary>
    public string? MarkProblem => _markProblem;

    /// <summary><see cref="StartAsync"/> was called.</summary>
    public bool IsStarted => _start is not null;

    /// <summary>Something above changed. Raised on any thread.</summary>
    public event Action? Changed;

    /// <summary>
    /// The first visit in this window: the layout is read, what the list knows already shows at once, and the folders are looked
    /// at. Later calls get the first call's task. On the window's own thread, as <see cref="SetLayoutAsync"/>.
    /// </summary>
    public Task StartAsync() => _start ??= RunStartAsync();

    private async Task RunStartAsync()
    {
        try
        {
            var layout = (await settings.LoadAsync()).Settings.GalleryLayout;
            if (!_layoutChosen) Layout = layout;
        }
        catch (Exception)
        {
            // The default layout. That the settings cannot be read is said by the list, which needs the folders from them.
        }

        if (_disposed) return;

        list.Changed += OnListChanged;
        marks.Changed += AskTheLibrary;
        database.Changed += AskTheLibrary;
        lock (_gate) _knowledge = KnowledgeWithoutAnAnswer();
        OnListChanged();
        AskTheLibrary();
        await RefreshAsync();
    }

    /// <summary>Looks at the folders again, and asks an open library again that could not be read.</summary>
    public Task RefreshAsync()
    {
        bool isUnread;
        lock (_gate) isUnread = _knowledge.Status == GalleryKnowledgeStatus.Unavailable;
        if (isUnread && database.Status == DatabaseStatus.Ready) AskTheLibrary();

        return list.RefreshAsync();
    }

    /// <summary>
    /// Saves the user's mark for these files; null takes it back. What is on the screen follows when the library says that its
    /// marks changed, never before. The answer is a sentence when it could not be saved, else null. On the window's own thread.
    /// </summary>
    public Task<string?> MarkAsync(IReadOnlyList<GalleryItem> items, bool? isNsfw)
    {
        ArgumentNullException.ThrowIfNull(items);

        var save = SaveMarkAsync(_marking, items, isNsfw);
        _marking = save;
        return save;
    }

    private async Task<string?> SaveMarkAsync(Task before, IReadOnlyList<GalleryItem> items, bool? isNsfw)
    {
        await before;
        string? problem = null;
        try
        {
            // Off the window's thread: SQLite's calls block theirs.
            await Task.Run(() => marks.SetMarkAsync([.. items.Select(i => i.Key)], isNsfw));
        }
        catch (Exception ex)
        {
            // The database's own word: EF's says to look at the inner one.
            problem = $"The mark could not be saved: {ex.GetBaseException().Message}";
        }

        foreach (var item in items) item.Settle(isNsfw);
        var isNews = problem != _markProblem;
        _markProblem = problem;

        // A mark set in the viewer that could not be saved is what the library says again.
        var isChanged = false;
        if (problem is not null) lock (_gate) isChanged = Rebuild(judge: true);
        if (isNews || isChanged) Raise();
        return problem;
    }

    /// <summary>Reads the tags of the picture's rating, unless they are known. A read that fails is tried at the next call.</summary>
    public async Task LoadTagsAsync(GalleryItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Tags is not null || item.Check is not { } check) return;

        try
        {
            item.SetTags(check, await Task.Run(() => marks.GetTagsAsync(item.Key, _life.Token)));
        }
        catch (Exception)
        {
            // The viewer shows no tags; nothing else depends on them.
        }
    }

    /// <summary>Whether the file of this item is still in the gallery folders.</summary>
    public bool IsListed(GalleryItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return Volatile.Read(ref _items).TryGetValue(item.Key, out var listed) && ReferenceEquals(listed, item);
    }

    /// <summary>The choice counts at once and for this session, also when it cannot be saved: then <see cref="LayoutProblem"/> says why.</summary>
    public async Task SetLayoutAsync(GalleryLayout layout)
    {
        _layoutChosen = true;
        if (Layout == layout) return;

        Layout = layout;
        var save = ++_layoutSaves;
        string? problem = null;
        try
        {
            await settings.SaveGalleryLayoutAsync(layout, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            problem = ex.Message;
        }

        // The last choice is the one that counts.
        if (save != _layoutSaves || problem == _layoutProblem) return;

        _layoutProblem = problem;
        Raise();
    }

    /// <summary>Reads the sizes of the pictures whose size is not known yet, off the caller's thread.</summary>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/>: the tiles are not wanted any more. What was read stays known.</exception>
    public async Task PrepareAsync(IReadOnlyList<GalleryItem> items, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(items);

        var unknown = items.Where(i => !i.SizeKnown).ToList();
        if (unknown.Count == 0) return;

        var options = new ParallelOptions { MaxDegreeOfParallelism = ReadsAtOnce, TaskScheduler = _reads, CancellationToken = ct };
        await Task.Run(() => Parallel.ForEachAsync(unknown, options, (item, _) =>
        {
            // Nothing for one that another call has read since.
            item.ReadSize(SizeOf);
            return ValueTask.CompletedTask;
        }), ct);
    }

    // On any thread. The items are made here and not in a render: there are tens of thousands.
    private void OnListChanged()
    {
        lock (_gate)
        {
            if (_disposed) return;

            Rebuild();
        }

        // Also when the view is the same: a look began or ended.
        Raise();
    }

    /// <summary>
    /// Makes the view new from what is known: once per change and never in a render, because it goes over every file. Under the
    /// lock. What is the same stays the same instance, so an import batch that says nothing new draws nothing.
    /// </summary>
    /// <param name="judge">What is known about the files changed. Other files than before are always judged.</param>
    /// <returns>Whether anything is different.</returns>
    private bool Rebuild(bool judge = false)
    {
        var (state, mode) = (list.Current, modes.Mode);
        var items = ItemsOf(state);
        var changed = false;

        // Decided on the very state that is shown: the list may have moved on since its event, and an item nobody judged yet
        // counts as safe.
        if (judge || _view is null || !ReferenceEquals(_view.State.Files, state.Files))
        {
            foreach (var item in items) changed |= item.Judge(_known);
        }

        // Without the library nobody can tell which files are NSFW: then SFW mode shows none.
        var visible = mode == ContentMode.Sfw && !_knowledge.IsKnown
            ? new VisibleSet<GalleryItem>([], 0)
            : ContentRules.Filter(items, i => i.Verdict.IsNsfw, mode);
        var shown = _view is { } before && before.Shown.SequenceEqual(visible.Items) ? before.Shown : visible.Items;
        var videos = shown.Count(i => i.File.Media.IsVideo);
        var view = new GalleryView(
            state, items, _knowledge, mode, shown, visible.HiddenCount,
            _knowledge.IsKnown ? shown.Count(i => i.Verdict.Source == GalleryVerdictSource.NotChecked) : 0, shown.Count - videos, videos);
        if (view == _view) return changed;

        Volatile.Write(ref _view, view);
        return true;
    }

    private GalleryKnowledgeState KnowledgeWithoutAnAnswer()
    {
        var status = database.Status;
        return status.IsOpening() ? new GalleryKnowledgeState(GalleryKnowledgeStatus.Opening)
            : status == DatabaseStatus.Ready ? new GalleryKnowledgeState(GalleryKnowledgeStatus.NotRead)
            : new GalleryKnowledgeState(GalleryKnowledgeStatus.Unavailable, UnavailableText("opened", database.Error ?? "no reason was given."));
    }

    private static string UnavailableText(string what, string reason) =>
        $"Studio's library could not be {what}, so SFW mode cannot tell which pictures are NSFW: {reason}";

    // On any thread: the library's status, its ratings or its marks changed.
    private void AskTheLibrary()
    {
        lock (_gate)
        {
            if (_disposed) return;
            if (_asking)
            {
                _askAgain = true;
                return;
            }

            _asking = true;
        }

        _ = Task.Run(AskTheLibraryAsync);
    }

    private async Task AskTheLibraryAsync()
    {
        while (true)
        {
            var (state, known) = await AnswerAsync();
            bool changed, again;
            lock (_gate)
            {
                if (_disposed) return;

                (_knowledge, _known) = (state, known);
                changed = Rebuild(judge: true);
                again = _askAgain;
                (_asking, _askAgain) = (again, false);
            }

            if (changed) Raise();
            if (!again) return;
        }
    }

    /// <summary>
    /// What the library knows now. A failed read of an open one is tried again by itself: no event would ever ask again. What was
    /// known stands meanwhile. Never throws.
    /// </summary>
    private async Task<(GalleryKnowledgeState State, GalleryKnowledge? Known)> AnswerAsync()
    {
        for (var attempt = 0; ; attempt++)
        {
            var without = KnowledgeWithoutAnAnswer();
            if (without.Status != GalleryKnowledgeStatus.NotRead) return (without, null);

            try
            {
                return (new GalleryKnowledgeState(GalleryKnowledgeStatus.Known), await marks.GetAsync(_life.Token));
            }
            catch (Exception ex) when (attempt >= RetryWaits.Length || _life.IsCancellationRequested)
            {
                return (new GalleryKnowledgeState(GalleryKnowledgeStatus.Unavailable, UnavailableText("read", ex.GetBaseException().Message)), null);
            }
            catch (Exception)
            {
                // Tried again below.
            }

            try
            {
                await RetryWait(RetryWaits[attempt], _life.Token);
            }
            catch (OperationCanceledException)
            {
                // The window went: the next try ends it.
            }
        }
    }

    private IReadOnlyList<GalleryItem> ItemsOf(GalleryListState state)
    {
        if (_view is { } before && ReferenceEquals(before.State.Files, state.Files)) return before.Items;

        var items = new List<GalleryItem>(state.Files.Count);
        var byPath = new Dictionary<string, GalleryItem>(state.Files.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var file in state.Files)
        {
            if (!_items.TryGetValue(file.Media.Path, out var item)) item = new GalleryItem(file, keys);
            else if (item.File != file) item.Change(file);
            if (byPath.TryAdd(file.Media.Path, item)) items.Add(item);
        }

        Volatile.Write(ref _items, byPath);
        return items;
    }

    private void Raise()
    {
        if (!_disposed) Changed?.Invoke();
    }

    public void Dispose()
    {
        lock (_gate) _disposed = true;
        _life.Cancel();
        list.Changed -= OnListChanged;
        marks.Changed -= AskTheLibrary;
        database.Changed -= AskTheLibrary;
    }
}
