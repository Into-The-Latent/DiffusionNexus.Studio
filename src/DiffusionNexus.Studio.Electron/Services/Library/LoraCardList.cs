using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Legacy;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;

namespace DiffusionNexus.Studio.Electron.Services.Library;

/// <summary>Where the shared card list stands.</summary>
/// <param name="Cards">The last cards read, unfiltered; null before the first successful read. They stay while a newer read runs.</param>
/// <param name="Error">Why the last read failed; null when it did not.</param>
/// <param name="IsReading">A read runs, or waits for the library to open.</param>
public sealed record LoraCardSnapshot(IReadOnlyList<LoraCard>? Cards, string? Error, bool IsReading);

/// <summary>
/// The one list of LoRA cards in Studio (#29): the LoRA Viewer and the search read the same cards, so their numbers
/// cannot disagree. Nothing else calls <see cref="ILoraLibrary.GetCardsAsync"/>. It holds every card; each reader applies
/// the content mode itself through <c>ContentRules</c>.
/// </summary>
/// <remarks>All events are raised on any thread: a component marshals to its own dispatcher.</remarks>
public interface ILoraCardList
{
    /// <summary>The state now; safe to read from any thread.</summary>
    LoraCardSnapshot Current { get; }

    /// <summary>Raised after every change of <see cref="Current"/>.</summary>
    event Action? Changed;

    /// <summary>The library changed, so the cards a reader holds are old: it asks again with <see cref="GetAsync"/>.</summary>
    event Action? OutOfDate;

    /// <summary>
    /// The cards: at once when they are up to date, else from the first read that starts after the library's last known
    /// change. Waits while the library opens. Throws what that read threw; the next call tries again.
    /// </summary>
    /// <param name="ct">Ends the waiting only. The read belongs to the list, not to the page that asked.</param>
    Task<IReadOnlyList<LoraCard>> GetAsync(CancellationToken ct = default);
}

/// <inheritdoc />
public sealed class LoraCardList : ILoraCardList
{
    private readonly ILoraLibrary _library;
    private readonly IStudioDatabase _database;
    private readonly ImportRunWatcher _runs;
    private readonly Func<Func<Task>, Task> _run;

    private readonly Lock _gate = new();
    private LoraCardSnapshot _current = new(null, null, false);

    // Counts the library's changes. The cards are up to date when the last read succeeded and began at this count.
    private int _change;
    private int _readAt = -1;

    // Whether anybody ever wanted the cards: before that, a change of the library reads nothing.
    private bool _asked;

    // One read at a time, and at most one more after it, however many changes or callers arrive meanwhile.
    private Read? _running;
    private Read? _next;

    public LoraCardList(ILoraLibrary library, ILegacyImportService import, IStudioDatabase database, LoraFolderChanges folders)
        : this(library, import, database, folders, Task.Run)
    {
    }

    /// <param name="run">Where a read runs. The thread pool: SQLite's async calls block their thread, and a read is started
    /// by the import's thread or by a key in the search box. Tests run it inline.</param>
    internal LoraCardList(
        ILoraLibrary library, ILegacyImportService import, IStudioDatabase database, LoraFolderChanges folders, Func<Func<Task>, Task> run)
    {
        _library = library;
        _database = database;
        _run = run;
        _runs = new ImportRunWatcher(import);

        // Never unsubscribed: all of them are singletons and live as long as the app.
        library.CardsChanged += MarkOutOfDate;
        // The folders decide which cards there are (#42): a change of the list is a change of the cards.
        folders.Changed += MarkOutOfDate;
        import.BatchCommitted += MarkOutOfDate;
        import.Changed += () =>
        {
            bool ended;
            lock (_gate)
                ended = _runs.TakeEnded() is not null;

            if (ended)
                MarkOutOfDate();
        };
    }

    public LoraCardSnapshot Current => Volatile.Read(ref _current);

    public event Action? Changed;

    public event Action? OutOfDate;

    public Task<IReadOnlyList<LoraCard>> GetAsync(CancellationToken ct = default)
    {
        Read read;
        var start = false;
        lock (_gate)
        {
            _asked = true;
            if (_current is { Cards: { } cards, Error: null } && _readAt == _change)
                return Task.FromResult(cards);

            if (_running is null)
            {
                read = Begin(new Read());
                start = true;
            }
            else
            {
                // A read that began before the library's last change may miss it: the one after it is asked.
                read = _running.At == _change ? _running : _next ??= new Read();
            }
        }

        if (start)
            Start(read);

        return read.Answer.Task.WaitAsync(ct);
    }

    private void MarkOutOfDate()
    {
        Read? start = null;
        lock (_gate)
        {
            _change++;
            if (_asked)
            {
                if (_running is null)
                    start = Begin(new Read());
                else
                    _next ??= new Read();
            }
        }

        if (start is not null)
            Start(start);

        Raise(OutOfDate);
    }

    // Under the lock.
    private Read Begin(Read read)
    {
        read.At = _change;
        _running = read;
        Volatile.Write(ref _current, _current with { IsReading = true });
        return read;
    }

    private void Start(Read read)
    {
        Raise(Changed);
        _ = _run(() => RunAsync(read));
    }

    /// <summary>One read. Catches everything: its failure goes to whoever waits for it and into <see cref="Current"/>.</summary>
    private async Task RunAsync(Read read)
    {
        IReadOnlyList<LoraCard>? cards = null;
        Exception? error = null;
        try
        {
            await LibraryReadyAsync();
            cards = await _library.GetCardsAsync();
        }
        catch (Exception ex)
        {
            error = ex;
        }

        Read? next;
        lock (_gate)
        {
            _running = null;
            if (cards is not null)
                _readAt = read.At;

            Volatile.Write(ref _current, new LoraCardSnapshot(cards ?? _current.Cards, error?.Message, IsReading: false));
            next = _next;
            _next = null;
            if (next is not null)
                Begin(next);
        }

        if (cards is not null)
        {
            read.Answer.TrySetResult(cards);
        }
        else
        {
            read.Answer.TrySetException(error!);

            // Seen: a read nobody waits for (a batch started it) must not end as an unobserved exception.
            _ = read.Answer.Task.Exception;
        }

        if (next is not null)
            Start(next);
        else
            Raise(Changed);
    }

    private async Task LibraryReadyAsync()
    {
        if (_database.Status.IsOpening())
        {
            var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnChanged()
            {
                if (!_database.Status.IsOpening())
                    opened.TrySetResult();
            }

            _database.Changed += OnChanged;
            try
            {
                // Once more: it may have opened before the handler was there.
                OnChanged();
                await opened.Task;
            }
            finally
            {
                _database.Changed -= OnChanged;
            }
        }

        if (_database.Status != DatabaseStatus.Ready)
            throw new InvalidOperationException(_database.Error ?? "no reason was given.");
    }

    private static void Raise(Action? handlers)
    {
        if (handlers is null)
            return;

        foreach (var handler in handlers.GetInvocationList())
        {
            try
            {
                ((Action)handler)();
            }
            catch (Exception)
            {
                // The list goes on; the component that threw has its own error handling.
            }
        }
    }

    private sealed class Read
    {
        /// <summary>The library's change count when it began; set by <see cref="Begin"/>.</summary>
        public int At { get; set; }

        /// <summary>Completed outside the lock, and never runs a waiter's code on the reading thread.</summary>
        public TaskCompletionSource<IReadOnlyList<LoraCard>> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
