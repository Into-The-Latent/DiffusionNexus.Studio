using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Downloads.Recipes;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;

namespace DiffusionNexus.Studio.Electron.Services.Gallery;

public enum GalleryKnowledgeStatus
{
    /// <summary>Studio's library is open, and the first answer is on its way.</summary>
    NotRead,

    /// <summary>Studio's library opens.</summary>
    Opening,

    /// <summary>The library could not be opened.</summary>
    Unavailable,

    /// <summary>The library is open, and every try to read it failed.</summary>
    Unreadable,

    /// <summary>Every file is judged by what the library knows.</summary>
    Known
}

/// <summary>Whether the Gallery knows which files are NSFW (#75).</summary>
/// <param name="Reason">Why it is <see cref="GalleryKnowledgeStatus.Unavailable"/> or <see cref="GalleryKnowledgeStatus.Unreadable"/>, when there is one.</param>
public sealed record GalleryKnowledgeState(GalleryKnowledgeStatus Status, string? Reason = null)
{
    public bool IsKnown => Status == GalleryKnowledgeStatus.Known;

    /// <summary>Why nothing is known and nothing can be marked, for a tooltip and the viewer; null when it is known.</summary>
    public string? WhyNotKnown => Status switch
    {
        GalleryKnowledgeStatus.Known => null,
        GalleryKnowledgeStatus.Opening => "Studio's library is still opening.",
        GalleryKnowledgeStatus.Unavailable => "Studio's library could not be opened.",
        GalleryKnowledgeStatus.Unreadable => "Studio's library could not be read.",
        _ => "Studio's library is being read."
    };
}

/// <summary>What the Gallery shows, worked out once per change and replaced as one value.</summary>
/// <param name="Items">One item per file of the list, in its order, also those the content mode hides. Never for the screen: that is <paramref name="Shown"/>.</param>
/// <param name="Mode">The content mode this was worked out for.</param>
/// <param name="Shown">
/// What the grid, the selection and the viewer get, in their order: what the content mode and the user's filters leave. Nothing in
/// SFW mode while <paramref name="Knowledge"/> is not known. The numbers add up: <paramref name="Items"/> are
/// <paramref name="HiddenBySfw"/>, <paramref name="Filtered"/> and these.
/// </param>
/// <param name="HiddenBySfw">How many SFW mode hides because they are NSFW. No other number holds them.</param>
/// <param name="Filtered">How many of the others the toolbar and the search hide (#76).</param>
/// <param name="Choices">The toolbar this was worked out for; its tile size says nothing.</param>
/// <param name="Search">The search text this was worked out for; empty for none.</param>
/// <param name="Groups">The items that start a group, with their heading; empty while nothing is grouped.</param>
/// <param name="PicturesNotChecked">How many of the shown pictures neither the user nor the tagger has judged; 0 while nothing is known.</param>
/// <param name="VideosNotChecked">The same of the videos. Apart, because no tagger looks at a video: only a mark makes this number smaller.</param>
/// <param name="Pictures">How many of the shown ones are pictures; the rest are <paramref name="Videos"/>.</param>
/// <param name="Favorites">How many of the shown ones have a star (#77).</param>
/// <param name="Blurred">How many of the shown ones are drawn blurred (#89): in SFW mode those that are not checked, less what the user unblurred.</param>
/// <param name="Tags">The ticked tags, and the Tags panel's list while it is open (#83).</param>
public sealed record GalleryView(
    GalleryListState State, IReadOnlyList<GalleryItem> Items, GalleryKnowledgeState Knowledge, ContentMode Mode,
    IReadOnlyList<GalleryItem> Shown, int HiddenBySfw, GalleryFiltered Filtered, GalleryViewSetting Choices, string Search,
    IReadOnlyDictionary<GalleryItem, GalleryGroup> Groups, int PicturesNotChecked, int VideosNotChecked, int Pictures, int Videos, int Favorites, int Blurred,
    GalleryTagsView Tags);

/// <summary>The version of a dataset that gallery files went into (#80).</summary>
/// <param name="IsNsfw">SFW mode hides it, and nothing may name it there.</param>
public sealed record GalleryTarget(string Dataset, int Version, bool IsNsfw)
{
    /// <summary>The version may be marked while the files are still on their way out: whoever asks where they went gets it as it is by then.</summary>
    public bool IsNsfw { get; set; } = IsNsfw;
}

/// <summary>What became of originals whose copies are in a dataset.</summary>
/// <param name="Moved">How many the Recycle Bin took.</param>
/// <param name="Refused">Those the Recycle Bin did not take.</param>
/// <param name="Left">
/// How many others are still in the gallery: not tried, because they were hidden or the user stopped. A file that somebody else deleted or
/// renamed meanwhile, or whose folder went away, is in none of the three.
/// </param>
public sealed record GalleryMoveResult(int Moved, IReadOnlyList<GalleryItem> Refused, int Left);

/// <summary>What the page says after files were added to a dataset.</summary>
/// <param name="Problems">What went wrong, each as a sentence.</param>
/// <param name="Address">The dataset's page with that version open; null while SFW mode hides it.</param>
/// <param name="Arrived">How many of the files are in the version now.</param>
/// <param name="WasMove">Their originals were to go.</param>
public sealed record GalleryAdded(string Message, IReadOnlyList<string> Problems, string? Address, int Arrived, bool WasMove)
{
    /// <summary>The version was marked NSFW only after originals had gone: what the viewer said meanwhile may name it.</summary>
    public bool WasMarkedLate { get; init; }

    /// <summary>How many of the files were in that version before, and were to be moved to where they are.</summary>
    public int ThereAlready { get; init; }
}

/// <summary>
/// The Gallery page's state in one window (#74, scoped): the layout, the toolbar's choices, the selection, the items and what the
/// content mode (#75), the filters and the search (#76) leave of them, in order. It lives as long as the window, so leaving the
/// page and coming back finds everything as it was. The files come from the one <see cref="IGalleryList"/>; a file keeps its
/// item for as long as it is listed. What is known about them comes from <see cref="IGalleryMarks"/>.
/// </summary>
public sealed class GallerySession(
    IGalleryList list, IStudioSettingsStore settings, DatasetMediaKeys keys, DatasetPreviews previews,
    IGalleryMarks marks, IGalleryTagIndex tagIndex, IStillLook stills, IStudioDatabase database, IContentModeService modes, TimeProvider clock,
    ILogger<GallerySession>? logger = null) : IDisposable
{
    /// <summary>Why favorites could not be saved, while one of the files is hidden by SFW mode: no name and no path.</summary>
    internal const string HiddenFavoriteProblemText = "Some favorites could not be saved.";

    internal const string SettingsNotReadText = "Studio's settings could not be read.";

    /// <summary>The waits before a failed read of an open library is tried again, as Browse Civitai does.</summary>
    internal static readonly TimeSpan[] RetryWaits = [TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1)];

    // Nobody here calls it. That it is there is enough (#101): it exists from the first Gallery window on, and finds out by itself which rated
    // pictures are still. What it finds comes back as a change of the library.
    private readonly IStillLook _stills = stills;

    private readonly Lock _gate = new();

    // By path, the way the list tells files apart.
    private Dictionary<string, GalleryItem> _items = new(StringComparer.OrdinalIgnoreCase);
    private GalleryView? _view;
    private Task? _start;
    private volatile bool _disposed;
    private volatile string? _layoutProblem;
    private bool _layoutChosen;
    private int _layoutSaves;

    // Set on the window's own thread, read by whoever makes the view.
    private volatile GalleryViewSetting _choices = GalleryViewSetting.Default;
    private volatile string _search = "";
    private volatile string? _choicesProblem;

    // The tags the user ticked, and whether the panel that lists them is open (#83): this window's for as long as it lives, never saved.
    // Leaving the page keeps both.
    private volatile GalleryTagChoice _ticked = GalleryTagChoice.None;
    private volatile bool _isTagsOpen;

    // Until the saved choices were read once, those not made in this window are only the first start's: never to be saved.
    private bool _choicesRead;
    private int _choicesSaves;

    /// <summary>Everything the shown list follows from, besides the items themselves: the same again is nothing to work out.</summary>
    /// <param name="Verdicts">How often a verdict changed.</param>
    /// <param name="Favorites">Null unless only favorites are shown: otherwise a star filters, sorts and groups nothing.</param>
    /// <param name="CountsTags">The Tags panel is open.</param>
    /// <param name="Tags">Null unless tags are ticked or listed: otherwise another tag filters and counts nothing.</param>
    private readonly record struct Basis(
        IReadOnlyList<GalleryFile> Files, GalleryKnowledgeState Knowledge, ContentMode Mode, int Verdicts, GalleryViewSetting Choices, string Search,
        DateTime Day, IReadOnlySet<string>? Favorites, GalleryTagChoice Ticked, bool CountsTags, GalleryTagsKnown? Tags);

    // Under the lock.
    private Basis _basis;
    private int _verdicts;
    private ITimer? _midnight;

    // What the library said last; null while it cannot be asked. Under the lock; only the state is also read without it.
    private GalleryKnowledge? _known;
    private volatile GalleryKnowledgeState _knowledge = new(GalleryKnowledgeStatus.NotRead);

    // One question at a time, and at most one after it, however many changes arrive meanwhile. Under the lock.
    private bool _asking;
    private bool _askAgain;

    // Never disposed: it holds nothing (no timer), and a read may still look at it.
    private readonly CancellationTokenSource _life = new();

    /// <summary>A mark the user asked for in this window.</summary>
    /// <param name="IsNsfw">What he asked for; null: taken back.</param>
    /// <param name="Click">The request it came with: a later one replaces it, and an earlier one's save says nothing about it.</param>
    /// <param name="SavedAfterRead">How many reads of the library had started when it was saved; null: it is not saved yet.</param>
    private readonly record struct Asked(bool? IsNsfw, int Click, int? SavedAfterRead);

    // Laid over what the library said, by path: a mark counts from the click on, whatever a save or an older read takes. An entry
    // goes when its save failed, or with the answer of a read that started after its save had ended. Under the lock.
    private readonly Dictionary<string, Asked> _asked = new(StringComparer.OrdinalIgnoreCase);
    private int _clicks;
    private int _readsStarted;

    // The marks are saved one call after the other, in the order they were asked for. On the window's own thread.
    private Task _marking = Task.CompletedTask;
    private volatile string? _markProblem;

    // The files that sentence is about. Under the lock.
    private readonly HashSet<string> _notSaved = new(StringComparer.OrdinalIgnoreCase);

    // The stars too are saved one call after the other. On the window's own thread.
    private Task _starring = Task.CompletedTask;
    private volatile string? _favoriteProblem;

    // Why the favorites asked for last could not be saved, in full, and the files that call was about. Under the lock.
    private (string Sentence, IReadOnlyList<GalleryItem> Items)? _notStarred;

    // What the user chose to see in SFW mode though nobody has checked it (#89): this window's, never saved. By path, as the file it was:
    // another file under the same name is another picture. Under the lock.
    private readonly Dictionary<string, (long Length, DateTime LastWriteUtc)> _chosen = new(StringComparer.OrdinalIgnoreCase);

    // Eight files at a time, however many calls overlap while the user scrolls: a disk gains nothing from more.
    private const int ReadsAtOnce = 8;
    private readonly TaskScheduler _reads = new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, ReadsAtOnce).ConcurrentScheduler;

    /// <summary>How a picture's size is read. Tests count the reads, or hold them.</summary>
    internal Func<DatasetMedia, PictureSize> SizeOf { get; set; } = previews.ReadDimensions;

    /// <summary>How a file's generation data is read, and who gets an answer that comes late. Tests count the reads, or hold them.</summary>
    internal Func<string, Action<GenerationRead>, GenerationRead> GenerationOf { get; set; } =
        static (path, late) => GenerationDataReader.Read(path, GenerationLimit, late);

    /// <summary>
    /// How long anyone waits for a file's generation data. An ordinary file takes milliseconds; a sleeping disk or a file in the cloud may
    /// take longer, and its data is shown when it comes.
    /// </summary>
    internal static readonly TimeSpan GenerationLimit = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long after a look for a file that is another one than the listed the same picture starts no further one. Whoever hears of the
    /// look's end asks at once: a file that keeps changing would keep the folders busy for ever.
    /// </summary>
    internal static readonly TimeSpan NextLookForAnotherFile = TimeSpan.FromSeconds(5);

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

    /// <summary>What the toolbar holds. The view follows a moment later: <see cref="GalleryView.Choices"/> says for what it was made.</summary>
    public GalleryViewSetting Choices => _choices;

    /// <summary>What the page is narrowed by; empty for nothing. The view follows a moment later, as after a choice.</summary>
    public string Search => _search;

    /// <summary>The tags the page is filtered by (#83). The view follows a moment later, as after a choice.</summary>
    public GalleryTagChoice Ticked => _ticked;

    /// <summary>The Tags panel is open in this window (#83).</summary>
    public bool IsTagsOpen => _isTagsOpen;

    /// <summary>Why the choices made last could not be saved; null when they were.</summary>
    public string? ChoicesProblem => _choicesProblem;

    /// <summary>For the tests: how many times the files were filtered, sorted and grouped.</summary>
    internal int Arrangements => Volatile.Read(ref _arrangements);

    private int _arrangements;

    /// <summary>Why the layout chosen last could not be saved; null when it was.</summary>
    public string? LayoutProblem => _layoutProblem;

    /// <summary>
    /// Why a mark could not be saved, as a sentence. It stands until the user asks for another mark, or until those files are saved
    /// after all: the save of another picture that was queued already says nothing about them.
    /// </summary>
    public string? MarkProblem => _markProblem;

    /// <summary>
    /// Why the favorites asked for last could not be saved, as a sentence; null when they were. It stands until the next call. The
    /// sentence may name a file or its folder, so it is <see cref="HiddenFavoriteProblemText"/> as long as SFW mode hides one of the
    /// files that were asked for, as things are now.
    /// </summary>
    public string? FavoriteProblem
    {
        get
        {
            // After a switch of the mode whoever asks first makes the new view, and with it this sentence.
            _ = View;
            return _favoriteProblem;
        }
    }

    /// <summary><see cref="StartAsync"/> was called.</summary>
    public bool IsStarted => _start is not null;

    /// <summary>Something above changed. Raised on any thread.</summary>
    public event Action? Changed;

    /// <summary>
    /// The first visit in this window: the layout and the choices are read, what the list knows already shows at once, and the folders are looked
    /// at. Later calls get the first call's task. On the window's own thread, as <see cref="SetLayoutAsync"/>.
    /// </summary>
    public Task StartAsync() => _start ??= RunStartAsync();

    private async Task RunStartAsync()
    {
        try
        {
            var load = await settings.LoadAsync();
            var saved = load.Settings;
            if (!_layoutChosen) Layout = saved.GalleryLayout;
            if (!load.IsUnread) TakeSaved(saved.GalleryView);
        }
        catch (Exception)
        {
            // The defaults. That the settings cannot be read is said by the list, which needs the folders from them. The saved
            // choices are read again before the first save.
        }

        if (_disposed) return;

        list.Changed += OnListChanged;
        marks.Changed += AskTheLibrary;
        database.Changed += AskTheLibrary;
        tagIndex.Changed += OnTagsChanged;
        lock (_gate)
        {
            _knowledge = KnowledgeWithoutAnAnswer();
            if (!_disposed) _midnight = clock.CreateTimer(_ => OnMidnight(), null, LocalMidnight.In(clock), Timeout.InfiniteTimeSpan);
        }

        await Task.Run(OnListChanged);
        if (_disposed) return;

        AskTheLibrary();
        await RefreshAsync();
    }

    /// <summary>Looks at the folders again, and asks an open library again that could not be read.</summary>
    public Task RefreshAsync()
    {
        // Never the lock on this thread: the page calls this before its first render, and an arrangement may hold it. Asking the
        // library takes it.
        AskAnUnreadableLibrary();
        if (_isTagsOpen || _ticked.Count > 0) tagIndex.Ask();

        return list.RefreshAsync();
    }

    private void AskAnUnreadableLibrary()
    {
        if (_knowledge.Status == GalleryKnowledgeStatus.Unreadable && database.Status == DatabaseStatus.Ready) _ = Task.Run(AskTheLibrary);
    }

    /// <summary>
    /// The user's mark for these files; null takes it back. It counts at once: when this returns its task, the view and
    /// <see cref="Changed"/> have followed, so SFW mode shows no picture that was just marked NSFW, however long its save takes.
    /// Then it is saved. The answer is a sentence when it could not be, else null; what is shown is then as before. On the
    /// window's own thread.
    /// </summary>
    public Task<string?> MarkAsync(IReadOnlyList<GalleryItem> items, bool? isNsfw)
    {
        ArgumentNullException.ThrowIfNull(items);

        string[] paths = [.. items.Select(i => i.Key)];
        int click;
        lock (_gate)
        {
            click = ++_clicks;
            _notSaved.Clear();
            _markProblem = null;

            foreach (var path in paths) _asked[path] = new Asked(isNsfw, click, null);
            foreach (var item in items) Judge(item);
            if (_view is not null) Rebuild();
        }

        Raise();
        var save = SaveMarkAsync(_marking, paths, isNsfw, click);
        _marking = save;
        return save;
    }

    private async Task<string?> SaveMarkAsync(Task before, string[] paths, bool? isNsfw, int click)
    {
        await before;
        string? problem = null;
        try
        {
            // Off the window's thread: SQLite's calls block theirs.
            await Task.Run(() => marks.SetMarkAsync(paths, isNsfw));
        }
        catch (Exception ex)
        {
            // The database's own word: EF's says to look at the inner one.
            problem = $"The mark could not be saved: {ex.GetBaseException().Message}";
        }

        var isChanged = false;
        lock (_gate)
        {
            foreach (var path in paths)
            {
                // Not one that was asked for again meanwhile: its own save decides about it.
                if (!_asked.TryGetValue(path, out var asked) || asked.Click != click) continue;

                // Saved, it stays all the same: a read that runs now may have begun before.
                if (problem is null) _asked[path] = asked with { SavedAfterRead = _readsStarted };
                else _asked.Remove(path);
            }

            if (problem is not null && _view is not null) isChanged = Rebuild(judge: true);

            var said = _markProblem;
            if (problem is null) _notSaved.ExceptWith(paths);
            else _notSaved.UnionWith(paths);
            _markProblem = problem ?? (_notSaved.Count == 0 ? null : said);
            isChanged |= _markProblem != said;
        }

        // A read that started before the save's end was noted may have held another window's newer word on the same picture, and
        // a mark that changed nothing raises no event: only a read from now on lets the library's word count again.
        if (problem is null) AskTheLibrary();
        if (isChanged) Raise();
        return problem;
    }

    /// <summary>
    /// Makes these files favorites, or takes that back (#77). <b>A star shows when it is saved, not before:</b> a small file takes
    /// milliseconds, so there is no layer of stars that are asked for, as the marks have one. The answer is a sentence when some could
    /// not be saved, else null; the view and <see cref="Changed"/> have followed what was. On the window's own thread.
    /// </summary>
    public Task<string?> FavoriteAsync(IReadOnlyList<GalleryItem> items, bool favorite)
    {
        ArgumentNullException.ThrowIfNull(items);

        bool wasSaid;
        lock (_gate)
        {
            wasSaid = _favoriteProblem is not null;
            _notStarred = null;
            _favoriteProblem = null;
        }

        if (wasSaid) Raise();
        var save = SaveFavoritesAsync(_starring, [.. items], favorite);
        _starring = save;
        return save;
    }

    private async Task<string?> SaveFavoritesAsync(Task before, GalleryItem[] items, bool favorite)
    {
        await before;
        string[] paths = [.. items.Select(i => i.Key)];
        try
        {
            // Off the window's thread: it reads and writes files.
            await Task.Run(() => list.SetFavoritesAsync(paths, favorite));
            return null;
        }
        catch (Exception ex)
        {
            string? said;
            lock (_gate)
            {
                _notStarred = (ex.Message, items);
                if (_view is null) SayFavoriteProblem(modes.Mode);
                else Rebuild();
                said = _favoriteProblem;
            }

            Raise();
            return said;
        }
    }

    /// <summary>
    /// What may be said of the favorites that could not be saved. Part of every new view, so the sentence follows the mode, the marks
    /// and the library. Under the lock.
    /// </summary>
    private bool SayFavoriteProblem(ContentMode mode)
    {
        var problem = _notStarred is not { } failed ? null
            : mode == ContentMode.Sfw && failed.Items.Any(IsHidden) ? HiddenFavoriteProblemText
            : failed.Sentence;
        if (problem == _favoriteProblem) return false;

        _favoriteProblem = problem;
        return true;

        // A file that is no longer listed counts by what was known of it last; one nobody ever judged is hidden.
        bool IsHidden(GalleryItem item)
        {
            var now = AsListedNow(item);
            return !_knowledge.IsKnown || now.WhyNotKnown is not null || now.Verdict.IsNsfw;
        }
    }

    // What this window sent to the Recycle Bin (#79), each from right before it is sent: the list says that a file is gone before the call that
    // moved it returns, and whoever hears of it asks why. Not one that still waits for its turn: it may leave the list for another reason (review
    // round 2 of #80). The items, not the paths: a later file of that name has another item. Under the lock.
    private readonly HashSet<GalleryItem> _sentToBin = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The ones of these that the page shows right now, in their order. A question that stays open for a while is about them: what SFW mode or
    /// a filter hides meanwhile is no longer meant.
    /// </summary>
    public IReadOnlyList<GalleryItem> OnlyShown(IReadOnlyList<GalleryItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0 || View is not { } view) return [];

        var asked = items.ToHashSet(ReferenceEqualityComparer.Instance);
        asked.IntersectWith(view.Shown);
        return asked.Count == items.Count ? items : [.. items.Where(asked.Contains)];
    }

    /// <summary>
    /// Moves these files to the Recycle Bin (#79), those of them that are shown right now: what SFW mode or a filter hides is never deleted,
    /// also when it was selected a moment ago. The view and <see cref="Changed"/> have followed when this returns. The marks and stars that
    /// were asked for before are saved first, or one of them would come back for the next file of that name; a stop meanwhile means that
    /// nothing was tried. On the window's own thread.
    /// </summary>
    /// <param name="progress">How many of them are done.</param>
    /// <param name="ct">Stops before the next file; no error.</param>
    /// <returns>Those that could not be moved. They are still shown. Not those a stop left out.</returns>
    public async Task<IReadOnlyList<GalleryItem>> DeleteAsync(
        IReadOnlyList<GalleryItem> items, IProgress<FileProgress>? progress = null, CancellationToken ct = default) =>
        (await DeleteAsync(items, null, progress, ct)).Refused;

    /// <param name="target">Where the files are by now, for whoever asks why they left; null: nowhere.</param>
    /// <returns>What the Recycle Bin took in this call, and what it refused.</returns>
    private async Task<(IReadOnlySet<GalleryItem> Taken, IReadOnlyList<GalleryItem> Refused)> DeleteAsync(
        IReadOnlyList<GalleryItem> items, GalleryTarget? target, IProgress<FileProgress>? progress, CancellationToken ct)
    {
        var asked = OnlyShown(items);
        var taken = new HashSet<GalleryItem>(ReferenceEqualityComparer.Instance);
        if (asked.Count == 0) return (taken, []);

        var byPath = asked.DistinctBy(i => i.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(i => i.Key, StringComparer.OrdinalIgnoreCase);
        try
        {
            await Task.WhenAll(_marking, _starring).WaitAsync(ct);
            string[] paths = [.. asked.Select(i => i.Key)];
            var done = progress is null ? null : new Counted(n => progress.Report(new FileProgress(n, paths.Length)));

            // Off the window's thread: it asks the disk.
            var left = (await Task.Run(() => list.DeleteAsync(paths, done, OnBin, ct), CancellationToken.None)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return (taken, [.. asked.Where(i => left.Contains(i.Key))]);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return (taken, []);
        }
        finally
        {
            lock (_gate)
            {
                // Another program may have written a file under the name since, without a look in between: the item is that one's now.
                _sentToBin.RemoveWhere(IsListed);
                foreach (var item in asked.Where(IsListed)) _movedTo.Remove(item);
            }
        }

        void OnBin(string path, bool isSent)
        {
            if (!byPath.TryGetValue(path, out var item)) return;

            lock (_gate)
            {
                if (isSent)
                {
                    taken.Add(item);
                    _sentToBin.Add(item);
                    if (target is not null) _movedTo[item] = target;
                }
                else
                {
                    taken.Remove(item);
                    _sentToBin.Remove(item);
                    _movedTo.Remove(item);
                }
            }
        }
    }

    /// <summary>This window moved the file to the Recycle Bin. Asked of one that is not listed any more.</summary>
    public bool IsInRecycleBin(GalleryItem item)
    {
        lock (_gate) return _sentToBin.Contains(item);
    }

    /// <summary>
    /// SFW mode hides the file, by what was known of it last; also one that is not listed any more. As long as nobody can tell which files
    /// are NSFW it hides every one.
    /// </summary>
    public bool IsHiddenInSfwMode(GalleryItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return modes.Mode == ContentMode.Sfw && (!_knowledge.IsKnown || item.WhyNotKnown is not null || item.Verdict.IsNsfw);
    }

    // Where the files went that this window moved into a dataset (#80), each from right before its original is deleted, as _sentToBin. Under the lock.
    private readonly Dictionary<GalleryItem, GalleryTarget> _movedTo = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The second half of a move into a dataset (#80): these files are in <paramref name="target"/> now, and their originals go to the Recycle
    /// Bin. It is <see cref="DeleteAsync"/> with all its rules, so an original that SFW mode or a filter hides by now stays. On the window's
    /// own thread.
    /// </summary>
    /// <param name="items">Only files that have arrived.</param>
    public async Task<GalleryMoveResult> TakeOriginalsAwayAsync(
        IReadOnlyList<GalleryItem> items, GalleryTarget target, IProgress<FileProgress>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(target);

        var (taken, refused) = await DeleteAsync(items, target, progress, ct);
        var listed = Volatile.Read(ref _items);
        string[] others = [.. items.Except(refused).Where(i => !taken.Contains(i) && listed.ContainsKey(i.Key)).Select(i => i.Key)];

        // Off the window's thread: it asks the disk.
        var left = await Task.Run(() => others.Count(File.Exists), CancellationToken.None);
        var message = $"The originals of a move into a dataset: {items.Count} asked, {taken.Count} moved to the Recycle Bin, {refused.Count} refused, {left} left";
        var detail = LogText.List([$"Into: {target.Dataset}", .. refused.Select(i => $"Refused: {i.Key}"), .. others.Select(p => $"Left: {p}")]);
        if (refused.Count > 0) logger?.Warning(message, detail);
        else logger?.Info(message, detail);
        return new GalleryMoveResult(taken.Count, refused, left);
    }

    /// <summary>The dataset this window moved the file into; null: none. Asked of one that is not listed any more.</summary>
    public GalleryTarget? MovedTo(GalleryItem item)
    {
        lock (_gate) return _movedTo.GetValueOrDefault(item);
    }

    private sealed class Counted(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    /// <summary>
    /// The user wants to see these files that SFW mode blurs, and no others: there is no "all", because he only ever decides about what he
    /// is shown. Nothing for one that is not blurred, or not for that reason.
    /// </summary>
    public void Unblur(IReadOnlyList<GalleryItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        ChangeBlur(items, () =>
        {
            foreach (var item in items.Where(i => i.IsBlurred && i.Verdict.Source == GalleryVerdictSource.NotChecked)) _chosen[item.Key] = Stamp(item.File);
        });
    }

    /// <summary>Takes <see cref="Unblur"/> back for these files.</summary>
    public void BlurAgain(IReadOnlyList<GalleryItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        ChangeBlur(items, () => Forget(items.Select(i => i.Key)));
    }

    private void Forget(IEnumerable<string> paths)
    {
        foreach (var path in paths) _chosen.Remove(path);
    }

    /// <summary>What makes a file under one path another one. The same for the address of its picture (<see cref="DatasetMediaKeys"/>).</summary>
    private static (long Length, DateTime LastWriteUtc) Stamp(GalleryFile file) => (file.Media.Length, file.Media.LastWriteUtc);

    // How files are drawn is no other arrangement: the lists stay as they are, and nobody is asked for anything.
    private void ChangeBlur(IReadOnlyList<GalleryItem> items, Action change)
    {
        lock (_gate)
        {
            change();
            if (_view is not { } view) return;

            var isChanged = false;
            foreach (var item in items) isChanged |= Blur(item, view.Mode);
            if (!isChanged) return;

            Volatile.Write(ref _view, view with { Blurred = view.Shown.Count(i => i.IsBlurred) });
        }

        Raise();
    }

    /// <summary>
    /// The one place that decides who is blurred (#89). It follows a new verdict, so it comes after <see cref="Judge"/>. What SFW mode
    /// hides stays as it was: one that is NSFW, and every file while the library cannot be asked. It is on screen until the grid and the
    /// viewer have the new list, and neither is a reason to show it. Under the lock.
    /// </summary>
    private bool Blur(GalleryItem item, ContentMode mode)
    {
        if (mode != ContentMode.Sfw) return item.SetBlurred(false);
        if (!_knowledge.IsKnown || item.Verdict.IsNsfw) return false;

        return item.SetBlurred(item.Verdict.Source == GalleryVerdictSource.NotChecked
            && !(_chosen.TryGetValue(item.Key, out var chosen) && chosen == Stamp(item.File)));
    }

    /// <summary>
    /// The one place that decides which mark counts: the one asked for in this window, else the library's. Under the lock.
    /// </summary>
    private bool Judge(GalleryItem item)
    {
        var isChanged = item.Judge(_known, _knowledge.WhyNotKnown,
            _asked.TryGetValue(item.Key, out var asked) ? asked.IsNsfw
            : _known is not null && _known.Marks.TryGetValue(item.Key, out var isNsfw) ? isNsfw : null);
        if (isChanged) _verdicts++;

        // Whoever says "NSFW", a mark of any window or a rating, takes back that the user wants to see it here (#89), also when that is taken
        // back later.
        if (item.Verdict.IsNsfw) _chosen.Remove(item.Key);
        return isChanged;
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

    /// <summary>
    /// Reads how the picture was made (#78), off the caller's thread, unless that is known of the file as it is now. Only for a
    /// picture the viewer shows, never for the list. A file that could not be read is read again at the next call, one that takes too
    /// long is not: its answer comes by itself, with <see cref="Changed"/>. One read after the other: whoever steps over fifty pictures
    /// on a slow drive waits for the one that is being read, at most <see cref="GenerationLimit"/>, and for the last.
    /// </summary>
    /// <param name="isWanted">
    /// Asked on any thread right before the read starts, which may be long after the call. False: the picture is not on screen any more,
    /// and nothing is read.
    /// </param>
    public Task LoadGenerationAsync(GalleryItem item, Func<bool> isWanted)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(isWanted);
        if (item.GenerationKnown) return Task.CompletedTask;

        var before = item.GenerationReads;
        return Task.Run(async () =>
        {
            await _generationTurn.WaitAsync();
            try
            {
                if (!_disposed && isWanted() && item.ReadGeneration(GenerationOf, before, OnLate) is { } listed) LookForAnother(item, listed);
            }
            finally
            {
                _generationTurn.Release();
            }
        });

        void OnLate(GalleryFile file, GenerationRead answer)
        {
            if (_disposed) return;

            var (isNews, isAnother) = item.TakeLate(file, answer);
            if (isAnother) LookForAnother(item, file);
            if (isNews) Raise();
        }
    }

    // The last look that was started because a file was not the listed one, and when it ended; null: it still runs. Under the lock.
    private (GalleryItem Item, GalleryFile Listed, long? EndedAt)? _lookedForAnother;

    /// <summary>
    /// Another file has the name of a listed one (#89): the folders are looked at, which nobody waits for, so it gets its own state. Bounded
    /// twice, because whoever hears of the look asks again: once for one listed file, whatever the look finds, and for the same picture
    /// not again within <see cref="NextLookForAnotherFile"/> after the look has ended.
    /// </summary>
    private void LookForAnother(GalleryItem item, GalleryFile listed)
    {
        lock (_gate)
        {
            if (_disposed) return;
            if (_lookedForAnother is { } last && ReferenceEquals(last.Item, item)
                && (ReferenceEquals(last.Listed, listed) || last.EndedAt is not { } at || clock.GetElapsedTime(at) < NextLookForAnotherFile)) return;

            _lookedForAnother = (item, listed, null);
        }

        _ = LookAsync();

        async Task LookAsync()
        {
            try
            {
                await list.RefreshAsync();
            }
            catch (Exception)
            {
                // What went wrong with the look is said by the list.
            }

            lock (_gate)
            {
                if (_lookedForAnother is { } last && ReferenceEquals(last.Listed, listed)) _lookedForAnother = last with { EndedAt = clock.GetTimestamp() };
            }
        }
    }

    // Never disposed: it holds nothing, and a read may still give it back.
    private readonly SemaphoreSlim _generationTurn = new(1);

    /// <summary>
    /// The item the file at this path has by now, which is the one that is judged; the given one when the path is not listed. A file that was gone for
    /// a look and came back has another item than before.
    /// </summary>
    public GalleryItem AsListedNow(GalleryItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return Volatile.Read(ref _items).GetValueOrDefault(item.Key) ?? item;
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

    /// <summary>
    /// The saved choices, wherever nothing was chosen in this window yet; only the first time. On the window's own thread.
    /// </summary>
    /// <returns>Whether the choices are others now.</returns>
    private bool TakeSaved(GalleryViewSetting saved)
    {
        if (_choicesRead) return false;

        _choicesRead = true;
        var before = _choices;
        _choices = before.Over(saved);
        return _choices != before;
    }

    /// <summary>
    /// The toolbar's choices: they count at once and for this session, also when they cannot be saved (<see cref="ChoicesProblem"/>
    /// then says why). The view is worked out on the thread pool. The task ends when both is done. On the window's own thread.
    /// </summary>
    public Task ChooseAsync(GalleryViewSetting choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        if (choices == _choices) return Task.CompletedTask;

        var arranges = !choices.ArrangesLike(_choices);
        _choices = choices;
        if (!arranges) Raise();
        return Task.WhenAll(arranges ? ArrangeAsync() : Task.CompletedTask, SaveChoicesAsync());
    }

    /// <summary>The slider moves: the tiles follow, and nothing is saved before <see cref="SaveChoicesAsync"/>. On the window's own thread.</summary>
    public void SetTileSize(int size)
    {
        var choices = _choices with { TileSize = size };
        if (choices == _choices) return;

        _choices = choices;
        Raise();
    }

    /// <summary>
    /// Saves the choices as they are now. When the saved ones could not be read before, they are read first, so a change of one does
    /// not write the first start's over the others; as long as that fails nothing is saved. On the window's own thread.
    /// </summary>
    public async Task SaveChoicesAsync()
    {
        var save = ++_choicesSaves;
        string? problem = null;
        var arranged = Task.CompletedTask;
        try
        {
            var load = _choicesRead ? null : await settings.LoadAsync();
            if (load is { IsUnread: true })
            {
                problem = SettingsNotReadText;
            }
            else
            {
                if (load is not null && TakeSaved(load.Settings.GalleryView))
                {
                    Raise();
                    arranged = ArrangeAsync();
                }

                await settings.SaveGalleryViewAsync(_choices, CancellationToken.None);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            problem = ex.Message;
        }

        await arranged;

        // The last save is the one that counts: it wrote every choice.
        if (save != _choicesSaves || problem == _choicesProblem) return;

        _choicesProblem = problem;
        Raise();
    }

    /// <summary>What the search box narrows the page by; empty for nothing. Never saved. On the window's own thread.</summary>
    public Task SearchAsync(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text == _search) return Task.CompletedTask;

        _search = text;
        return ArrangeAsync();
    }

    // ---------- the tags (#83) ----------

    /// <summary>
    /// Ticks a tag, or takes that back: the page shows the files that carry every ticked one. The view is worked out on the thread pool, and
    /// the task ends with it. On the window's own thread.
    /// </summary>
    public Task TickAsync(string tag, bool isTicked)
    {
        ArgumentNullException.ThrowIfNull(tag);
        return FilterByAsync(isTicked ? _ticked.With(tag) : _ticked.Without([tag]));
    }

    /// <summary>Takes these ticks back, and no others. On the window's own thread.</summary>
    public Task UntickAsync(IReadOnlyList<string> tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        return FilterByAsync(_ticked.Without(tags));
    }

    /// <summary>No tag is ticked any more. On the window's own thread.</summary>
    public Task ClearTagsAsync() => FilterByAsync(GalleryTagChoice.None);

    private Task FilterByAsync(GalleryTagChoice ticked)
    {
        if (ticked.Equals(_ticked)) return Task.CompletedTask;

        _ticked = ticked;
        logger?.Debug($"The tag filter changed ({LogText.Count(ticked.Count, "tag", "tags")})", LogText.List(ticked.Names));
        if (ticked.Count > 0) tagIndex.Ask();
        return ArrangeAsync();
    }

    /// <summary>Opens or closes the Tags panel of this window. The tags are counted only while it is open. On the window's own thread.</summary>
    public Task ShowTagsAsync(bool isOpen)
    {
        if (isOpen == _isTagsOpen) return Task.CompletedTask;

        _isTagsOpen = isOpen;
        if (isOpen) tagIndex.Ask();
        return ArrangeAsync();
    }

    /// <summary>"Try again": the tags could not be read, or the library's ratings, without which no tag counts.</summary>
    public void ReadTagsAgain()
    {
        tagIndex.Ask();
        AskAnUnreadableLibrary();
    }

    // On any thread: more tags are known, or they cannot be read any more.
    private void OnTagsChanged()
    {
        bool isChanged;
        lock (_gate)
        {
            if (_disposed || _view is null) return;

            isChanged = Rebuild();
        }

        if (isChanged) Raise();
    }

    /// <summary>
    /// Whether the tags can be told, for the page. A file's tags count only with its rating, so without the ratings nobody knows any. Under
    /// the lock.
    /// </summary>
    private GalleryTagsStatus StatusOf(GalleryTagsKnown? tags) => _knowledge.Status switch
    {
        // The index hears of the library a moment later than this window may.
        GalleryKnowledgeStatus.Known => tags is null or { Status: GalleryTagsStatus.LibraryNotOpen } ? GalleryTagsStatus.Reading : tags.Status,
        GalleryKnowledgeStatus.NotRead => GalleryTagsStatus.Reading,
        GalleryKnowledgeStatus.Unreadable => GalleryTagsStatus.Unreadable,
        _ => GalleryTagsStatus.LibraryNotOpen
    };

    // Two changes in a row: whoever comes second finds the view made of both.
    private Task ArrangeAsync() => Task.Run(() =>
    {
        bool isChanged;
        lock (_gate)
        {
            // Before the start there is nothing to arrange; the first view is made of these choices.
            if (_disposed || _view is null) return;

            isChanged = Rebuild();
        }

        if (isChanged) Raise();
    });

    // "Today" is another day, and so is the first one of a date range.
    private void OnMidnight()
    {
        bool isChanged;
        lock (_gate)
        {
            if (_disposed) return;

            isChanged = _view is not null && Rebuild();
            _midnight?.Change(LocalMidnight.In(clock), Timeout.InfiniteTimeSpan);
        }

        if (isChanged) Raise();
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
        (GalleryItem Item, double Ratio)[] stale;
        lock (_gate)
        {
            if (_disposed) return;

            Rebuild();
            stale = list.IsReading ? [] : [.. _view!.Items.Where(i => i.SizeIsStale).Select(i => (i, i.AspectRatio))];
        }

        // Also when the view is the same: a look began or ended.
        Raise();
        if (stale.Length > 0) _ = MeasureAgainAsync(stale);
    }

    /// <summary>
    /// The sizes somebody asked for, of files that are other ones since (#89). The grid hands a tile over once and does not ask again, and a
    /// file that changed changes no list: it kept the shape of the file before, or a square.
    /// </summary>
    private async Task MeasureAgainAsync((GalleryItem Item, double Ratio)[] stale)
    {
        try
        {
            await PrepareAsync([.. stale.Select(s => s.Item)], _life.Token);
        }
        catch (Exception)
        {
            // The window went. A size that could not be read is asked for again after the next look.
        }

        if (stale.Any(s => s.Item.AspectRatio != s.Ratio)) Raise();
    }

    /// <summary>
    /// Makes the view new from what is known: once per change and never in a render, because it goes over every file. Under the
    /// lock. The files, less what the content mode hides, less what the user's filters hide, sorted and grouped. What is the same
    /// stays the same instance, so an import batch that says nothing new draws nothing.
    /// </summary>
    /// <param name="judge">What is known about the files changed. Other files than before are always judged.</param>
    /// <returns>Whether anything is different.</returns>
    private bool Rebuild(bool judge = false)
    {
        var (state, mode, now) = (list.Current, modes.Mode, clock.GetLocalNow().DateTime);
        var items = ItemsOf(state, mode);
        var changed = false;

        // Decided on the very state that is shown: the list may have moved on since its event, and an item nobody judged yet
        // counts as safe.
        if (judge || _view is null || !ReferenceEquals(_view.State.Files, state.Files))
        {
            foreach (var item in items) changed |= Judge(item);
        }

        if (_view is null || !ReferenceEquals(_view.State.Files, state.Files))
        {
            foreach (var item in items) changed |= item.SetFavorite(state.Favorites.Contains(item.Key));
        }
        else if (!ReferenceEquals(_view.State.Favorites, state.Favorites))
        {
            // The same files: only what had a star or has one now can be different. Looking up tens of thousands of paths for one click
            // took longer than everything else a star needs.
            foreach (var path in _view.State.Favorites.Concat(state.Favorites))
            {
                if (_items.TryGetValue(path, out var item)) changed |= item.SetFavorite(state.Favorites.Contains(path));
            }
        }

        changed |= SayFavoriteProblem(mode);

        // Another tile size, or a setting that says the same again, is no other arrangement.
        var choices = _view is not null && _choices.ArrangesLike(_view.Choices) ? _view.Choices : _choices;
        var (ticked, countsTags) = (_ticked, _isTagsOpen);
        var tags = countsTags || ticked.Count > 0 ? tagIndex.Current : null;
        var basis = new Basis(
            state.Files, _knowledge, mode, _verdicts, choices, _search, now.Date, choices.FavoritesOnly ? state.Favorites : null, ticked, countsTags, tags);
        if (_view is not null && basis == _basis)
        {
            // Only something about the look itself may be new, such as why it failed, or the stars.
            if (_view.State == state) return changed;

            Volatile.Write(ref _view, _view with { State = state, Favorites = _view.Shown.Count(i => i.Favorite) });
            return true;
        }

        _basis = basis;
        _arrangements++;

        // Who is blurred follows from the same things, and from what the user unblurred.
        foreach (var item in items) changed |= Blur(item, mode);

        // Without the library nobody can tell which files are NSFW: then SFW mode shows none.
        var visible = mode == ContentMode.Sfw && !_knowledge.IsKnown
            ? new VisibleSet<GalleryItem>([], 0)
            : ContentRules.Filter(items, i => i.Verdict.IsNsfw, mode);

        // Tags that cannot be told hide everything: showing it all would show what the user filtered away.
        var tagsStatus = StatusOf(tags);
        if (tagsStatus != GalleryTagsStatus.Known) tags = null;
        var arranged = GalleryArrange.Arrange(
            visible.Items, static i => i.File, static i => i.Favorite, GalleryTagsView.Filter(ticked, tags), choices, basis.Search, now, clock.LocalTimeZone);
        var shown = _view is { } before && before.Shown.SequenceEqual(arranged.Items) ? before.Shown : arranged.Items;
        IReadOnlyDictionary<GalleryItem, GalleryGroup> groups = arranged.Groups.ToDictionary(g => arranged.Items[g.Start]);
        if (_view is not null && _view.Groups.Count == groups.Count && _view.Groups.All(g => groups.TryGetValue(g.Key, out var group) && group == g.Value))
            groups = _view.Groups;
        var (videos, videosNotChecked, picturesNotChecked, blurred) = (0, 0, 0, 0);
        foreach (var item in shown)
        {
            if (item.IsBlurred) blurred++;
            var isVideo = item.File.Media.IsVideo;
            if (isVideo) videos++;
            if (!_knowledge.IsKnown || item.Verdict.Source != GalleryVerdictSource.NotChecked) continue;
            if (isVideo) videosNotChecked++;
            else picturesNotChecked++;
        }

        var tagsView = basis.Tags is null
            ? GalleryTagsView.NotAsked
            : GalleryTagsView.Make(tagsStatus, ticked, tags, mode, visible.Items, shown, countsTags, _view?.Tags);
        var view = new GalleryView(
            state, items, _knowledge, mode, shown, visible.HiddenCount, arranged.Filtered, choices, basis.Search, groups,
            picturesNotChecked, videosNotChecked, shown.Count - videos, videos, shown.Count(i => i.Favorite), blurred, tagsView);
        if (view == _view) return changed;

        Volatile.Write(ref _view, view);
        return true;
    }

    private GalleryKnowledgeState KnowledgeWithoutAnAnswer()
    {
        var status = database.Status;
        return status.IsOpening() ? new GalleryKnowledgeState(GalleryKnowledgeStatus.Opening)
            : status == DatabaseStatus.Ready ? new GalleryKnowledgeState(GalleryKnowledgeStatus.NotRead)
            : new GalleryKnowledgeState(GalleryKnowledgeStatus.Unavailable, database.Error);
    }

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
            var (state, known, read) = await AnswerAsync();
            bool changed, again;
            lock (_gate)
            {
                if (_disposed) return;

                (_knowledge, _known) = (state, known);

                // What was saved before this read started is in its answer.
                if (known is not null)
                {
                    foreach (var path in _asked.Where(a => a.Value.SavedAfterRead < read).Select(a => a.Key).ToList()) _asked.Remove(path);
                }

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
    /// <returns><c>Read</c>: which read of the library this is the answer of, counted from 1 as they start.</returns>
    private async Task<(GalleryKnowledgeState State, GalleryKnowledge? Known, int Read)> AnswerAsync()
    {
        for (var attempt = 0; ; attempt++)
        {
            var without = KnowledgeWithoutAnAnswer();
            if (without.Status != GalleryKnowledgeStatus.NotRead) return (without, null, 0);

            int read;
            lock (_gate) read = ++_readsStarted;
            try
            {
                return (new GalleryKnowledgeState(GalleryKnowledgeStatus.Known), await marks.GetAsync(_life.Token), read);
            }
            catch (Exception ex) when (attempt >= RetryWaits.Length || _life.IsCancellationRequested)
            {
                return (new GalleryKnowledgeState(GalleryKnowledgeStatus.Unreadable, ex.GetBaseException().Message), null, 0);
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

    private IReadOnlyList<GalleryItem> ItemsOf(GalleryListState state, ContentMode mode)
    {
        if (_view is { } before && ReferenceEquals(before.State.Files, state.Files)) return before.Items;

        var items = new List<GalleryItem>(state.Files.Count);
        var byPath = new Dictionary<string, GalleryItem>(state.Files.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var file in state.Files)
        {
            if (!_items.TryGetValue(file.Media.Path, out var item)) item = new GalleryItem(file, keys);
            else if (item.File != file)
            {
                // Another file: nobody has checked it as far as anyone knows by now. Whoever draws the item before it is judged, a moment
                // later, must not find the new picture without its blur.
                if (mode == ContentMode.Sfw && Stamp(item.File) != Stamp(file)) item.SetBlurred(true);
                item.Change(file);
            }

            if (byPath.TryAdd(file.Media.Path, item)) items.Add(item);
        }

        // What he chose to see is remembered as long as that very file is listed.
        Forget([.. _chosen.Where(c => !byPath.TryGetValue(c.Key, out var item) || Stamp(item.File) != c.Value).Select(c => c.Key)]);

        Volatile.Write(ref _items, byPath);
        return items;
    }

    private void Raise()
    {
        if (!_disposed) Changed?.Invoke();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _midnight?.Dispose();
        }

        _life.Cancel();
        list.Changed -= OnListChanged;
        marks.Changed -= AskTheLibrary;
        tagIndex.Changed -= OnTagsChanged;
        database.Changed -= AskTheLibrary;
    }
}
