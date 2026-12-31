using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Data.Legacy;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;
using DiffusionNexus.Studio.Electron.Services.Library;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;

/// <inheritdoc cref="IPictureChecks" />
/// <remarks>
/// Built like the import from the old app: a state, an event, one run at a time. The rules: every picture of all gallery folders that has no
/// rating that counts for it as it is now (<see cref="GalleryNsfwRules.Counts"/>), newest first, never a video, nor a picture that moves; a picture is saved only when it has the
/// size and time after it was read that it had before.
/// </remarks>
internal sealed class PictureChecks : IPictureChecks
{
    internal const string ImportRunsText = "The import from the old app is running. Check your pictures when it has ended.";
    internal const string LibraryOpeningText = "Studio's library is still opening. Try again in a moment.";
    internal const string LibraryNotOpenText = "Studio's library is not open, so nothing could be saved.";
    internal const string NotLoadedText = "The picture tagger could not be started. The console says why.";
    internal const string NotSavedText = "What was found could not be saved. The console says why.";
    internal const string BrokeOffText = "Something went wrong. The console says what.";

    /// <summary>A batch is saved when it is this large, or this old.</summary>
    internal const int BatchSize = 25;

    internal static readonly TimeSpan BatchAge = TimeSpan.FromSeconds(10);

    /// <summary>From this picture on the speed is known well enough to say how long it will take.</summary>
    internal const int PicturesUntilLeftIsKnown = 20;

    // A database that is busy for a moment must not end a run of hours.
    private const int SavesUntilItFails = 3;

    // Between the tries for the last batch, which no other one follows.
    private static readonly TimeSpan BetweenLastSaves = TimeSpan.FromSeconds(1);

    private static readonly PictureCheckProgress Idle = new(PictureCheckPhase.Idle);

    private readonly IGalleryList _list;
    private readonly IGalleryMarks _marks;
    private readonly IStudioDatabase _database;
    private readonly ILegacyImportService _import;
    private readonly IStillLook _stills;
    private readonly ITaggerFiles _files;
    private readonly IPictureTagger _tagger;
    private readonly TimeProvider _clock;
    private readonly ILogger _log;

    // Guards the start of a run and its end: _run is set while one goes.
    private readonly Lock _gate = new();
    private CancellationTokenSource? _run;
    private PictureCheckProgress _current = Idle;

    public PictureChecks(
        IGalleryList list, IGalleryMarks marks, IStudioDatabase database, ILegacyImportService import, IStillLook stills, ITaggerFiles files,
        IPictureTagger tagger, TimeProvider clock, ILogger<PictureChecks>? logger = null)
    {
        (_list, _marks, _database, _import, _stills, _files, _tagger, _clock) = (list, marks, database, import, stills, files, tagger, clock);
        _log = logger ?? NullLogger<PictureChecks>.Instance;
    }

    /// <summary>Whether a picture moves. Tests say it of files nobody opens.</summary>
    internal Func<string, bool> Moves { get; init; } = AnimatedPicture.Is;

    /// <summary>How many threads the model may use: half of the processor's, so the PC stays usable while a run goes on for hours.</summary>
    internal static int Threads(int processors) => Math.Max(1, processors / 2);

    public PictureCheckProgress Current => Volatile.Read(ref _current);

    public event Action? Changed;

    public async Task<PictureCheckPlan> PlanAsync(CancellationToken ct = default)
    {
        var (pictures, unread, _) = await PicturesAsync(ct);
        var known = await _marks.GetAsync(ct);
        var notChecked = pictures.Where(p => IsUnchecked(p, known)).ToList();
        return new PictureCheckPlan(notChecked.Count, pictures.Count, _files.BytesToFetch())
        {
            UncheckedMarked = notChecked.Count(IsMarked),
            AllMarked = pictures.Count(IsMarked),
            Unread = unread,
        };

        bool IsMarked(GalleryFile file) => known.Marks.ContainsKey(file.Media.Path);
    }

    public void Start(bool allAgain)
    {
        CancellationTokenSource? run = null;
        lock (_gate)
        {
            if (_run is null)
            {
                _run = run = new CancellationTokenSource();

                // Here and not in the background: whoever started it sees it at once, and never the end of the one before.
                Volatile.Write(ref _current, new PictureCheckProgress(PictureCheckPhase.Preparing));
            }
        }

        if (run is null) _log.Warning("The pictures are being checked already: a second run was not begun.");
        else _ = Task.Run(() => RunAsync(allAgain, run));
    }

    public void Stop()
    {
        CancellationTokenSource? run;
        lock (_gate) run = _run;

        // Its callbacks run on the thread pool, never on the page's thread.
        _ = run?.CancelAsync();
    }

    public void Forget()
    {
        lock (_gate)
        {
            if (_run is not null || !_current.IsEnd) return;
            Volatile.Write(ref _current, Idle);
        }

        RaiseChanged();
    }

    // Nothing may escape: nobody waits for it. The token source holds nothing that has to be released.
    private async Task RunAsync(bool allAgain, CancellationTokenSource run)
    {
        PictureCheckProgress end;
        try
        {
            RaiseChanged();
            end = await CheckAsync(allAgain, run.Token);
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested)
        {
            _log.Info("Checking the pictures was stopped before the first one");
            end = new PictureCheckProgress(PictureCheckPhase.Stopped);
        }
        catch (Exception ex)
        {
            _log.Error("The pictures were not checked.", ex);
            end = Failed(ex is LibraryNotOpenException ? LibraryNotOpenText : BrokeOffText);
        }

        // The end and the free place together: a start right after it never has its first state written over.
        lock (_gate)
        {
            Volatile.Write(ref _current, end);
            _run = null;
        }

        RaiseChanged();
    }

    private static PictureCheckProgress Failed(string message) => new(PictureCheckPhase.Failed) { Message = message };

    private PictureCheckProgress Refused(string message)
    {
        _log.Warning("The pictures are not checked now.", message);
        return Failed(message);
    }

    private async Task<PictureCheckProgress> CheckAsync(bool allAgain, CancellationToken ct)
    {
        if (ImportRunWatcher.IsRunningPhase(_import.Current.Phase)) return Refused(ImportRunsText);

        var status = _database.Status;
        if (status != DatabaseStatus.Ready) return Refused(status.IsOpening() ? LibraryOpeningText : LibraryNotOpenText);

        var (pictures, unread, names) = await PicturesAsync(ct);
        var foundNone = pictures.Count == 0;
        if (unread.Any)
        {
            _log.Warning(
                $"The pictures of folders that could not be read are not checked ({LogText.Count(unread.GalleryFolders, "gallery folder", "gallery folders")}, {LogText.Count(unread.Inside, "folder", "folders")} inside others).",
                LogText.List(names));
        }

        if (!allAgain)
        {
            // A still picture whose rating counts only from then on must not go through the tagger once more (#101).
            await _stills.LookAsync(ct);
            var known = await _marks.GetAsync(ct);
            pictures = [.. pictures.Where(p => IsUnchecked(p, known))];
        }

        // Before the tagger is fetched: 380 MB for nothing.
        if (pictures.Count == 0)
        {
            _log.Info("There is no picture to check");
            return new PictureCheckProgress(PictureCheckPhase.Completed) { Unread = unread, FoundNone = foundNone };
        }

        // Nor for pictures that all move: the first still one ends the look, so mostly one file is opened.
        if (!pictures.Any(p => MayBeStill(p.Media.Path, ct)))
        {
            SayLeftOut([.. pictures.Select(p => p.Media.Path)]);
            return new PictureCheckProgress(PictureCheckPhase.Completed, 0, pictures.Count) { Animated = pictures.Count, Unread = unread };
        }

        TaggerPaths files;
        try
        {
            files = await _files.GetAsync(
                (there, all) => Publish(new PictureCheckProgress(PictureCheckPhase.Fetching, Total: pictures.Count) { Bytes = (there, all) }), ct);
        }
        catch (TaggerNotThereException ex)
        {
            return Refused(ex.Message);
        }

        Publish(new PictureCheckProgress(PictureCheckPhase.Loading, Total: pictures.Count));
        if (await LoadAsync(files, ct) is not { } tagger) return Failed(NotLoadedText);
        try
        {
            return await CheckAsync(pictures, tagger, ct) with { Unread = unread };
        }
        finally
        {
            await GiveBackAsync(tagger);
        }
    }

    // All gallery folders, whatever a page's filters show; the list has the newest first.
    private async Task<(IReadOnlyList<GalleryFile> Pictures, UnreadFolders Unread, IReadOnlyList<string> UnreadNames)> PicturesAsync(CancellationToken ct)
    {
        var now = _list.Current;
        var state = now.Status == GalleryStatus.NotRead ? await _list.RefreshAsync(ct) : now;
        return ([.. state.Files.Where(f => !f.Media.IsVideo)], new UnreadFolders(state.NotReachable.Count, state.FoldersNotRead), state.NotReachable);
    }

    private static bool IsUnchecked(GalleryFile file, GalleryKnowledge known) =>
        !known.Checks.TryGetValue(file.Media.Path, out var check) || !GalleryNsfwRules.Counts(check, file.Media);

    /// <returns>Null when it cannot be loaded.</returns>
    private async Task<ITaggerUse?> LoadAsync(TaggerPaths files, CancellationToken ct)
    {
        var threads = Threads(Environment.ProcessorCount);
        var step = _log.Step("Loading the tagger", $"{files.Model}\n{files.Words}", _clock);
        try
        {
            var tagger = await _tagger.UseAsync(files.Model, files.Words, threads, ct);
            step.Done(LogText.Count(threads, "thread", "threads"));
            return tagger;
        }
        catch (OperationCanceledException)
        {
            step.Stopped();
            throw;
        }
        catch (Exception ex)
        {
            step.Failed(ex);
            return null;
        }
    }

    private async Task GiveBackAsync(ITaggerUse tagger)
    {
        try
        {
            await tagger.DisposeAsync();
        }
        catch (Exception ex)
        {
            _log.Warning("The tagger's memory could not be given back.", exception: ex);
        }
    }

    private async Task<PictureCheckProgress> CheckAsync(IReadOnlyList<GalleryFile> pictures, ITaggerUse tagger, CancellationToken ct)
    {
        var step = _log.Step("Checking pictures", LogText.Count(pictures.Count, "picture", "pictures"), _clock, LogLevel.Information);
        var batch = new Batch(_marks, _clock, _log);
        var refused = new List<string>();
        var animated = new List<string>();
        var began = _clock.GetTimestamp();
        var phase = PictureCheckPhase.Completed;
        Exception? error = null;
        try
        {
            Publish(new PictureCheckProgress(PictureCheckPhase.Checking, 0, pictures.Count));
            for (var i = 0; i < pictures.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var path = pictures[i].Media.Path;
                var (check, why) = await CheckAsync(path, tagger, ct);
                if (check is not null) batch.Add(check);
                else if (why is null) animated.Add(path);
                else refused.Add($"{path}: {why}");

                await batch.SaveWhenDueAsync();
                Publish(new PictureCheckProgress(PictureCheckPhase.Checking, i + 1, pictures.Count, refused.Count)
                {
                    Left = i + 1 < PicturesUntilLeftIsKnown ? null : _clock.GetElapsedTime(began) / (i + 1) * (pictures.Count - i - 1),
                });
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            phase = PictureCheckPhase.Stopped;
        }
        catch (Exception ex)
        {
            (phase, error) = (PictureCheckPhase.Failed, ex);
        }

        // Whatever ended it: what was found is kept.
        if (phase != PictureCheckPhase.Failed)
        {
            try
            {
                await batch.SaveTheLastAsync();
            }
            catch (Exception ex)
            {
                (phase, error) = (PictureCheckPhase.Failed, ex);
            }
        }

        SayLeftOut(animated);
        var result = $"{LibraryText.Number(batch.Saved)} checked, {LibraryText.Number(refused.Count)} could not be checked";
        var detail = LogText.List(refused);
        switch (phase)
        {
            case PictureCheckPhase.Completed: step.Done(result, detail); break;
            case PictureCheckPhase.Stopped: step.Stopped(result, detail); break;
            default: step.Failed(error, detail, result); break;
        }

        return new PictureCheckProgress(phase, batch.Saved, pictures.Count, refused.Count)
        {
            Animated = animated.Count,
            Message = phase != PictureCheckPhase.Failed ? null : error is LibraryNotOpenException ? LibraryNotOpenText : NotSavedText,
        };
    }

    /// <summary>One that cannot be read may be a still picture: the run finds out, and counts it as one that could not be checked.</summary>
    private bool MayBeStill(string path, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            return !Moves(path);
        }
        catch (Exception)
        {
            return true;
        }
    }

    private void SayLeftOut(IReadOnlyList<string> animated)
    {
        if (animated.Count == 0) return;

        _log.Info(
            $"{LogText.Count(animated.Count, "animated picture was", "animated pictures were")} left out: the tagger looks at still pictures only",
            LogText.List(animated));
    }

    /// <summary>One picture: what the tagger says of it and the file it was, or why there is nothing to save. Neither: it is animated, and was left out.</summary>
    private async Task<(PictureCheck? Check, string? Why)> CheckAsync(string path, ITaggerUse tagger, CancellationToken ct)
    {
        try
        {
            // As the file is now, not as it was listed: a run takes hours.
            var before = Seen(path);
            if (Moves(path)) return (null, null);

            var said = await tagger.TagAsync(path, ct);
            return Seen(path) == before
                ? (new PictureCheck(path, before.Length, before.LastWriteUtc, said), null)
                : (null, "it changed while it was read");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Its reason is in the run's last line. The next run tries it again.
            return (null, ex.Message);
        }
    }

    private static (long Length, DateTime LastWriteUtc) Seen(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? (file.Length, file.LastWriteTimeUtc) : throw new FileNotFoundException("it is not there any more");
    }

    /// <summary>A new state of the run; the same one raises nothing.</summary>
    private void Publish(PictureCheckProgress progress)
    {
        if (Current == progress) return;

        Volatile.Write(ref _current, progress);
        RaiseChanged();
    }

    // Each listener on its own: a page that went away must not stop the run.
    private void RaiseChanged()
    {
        foreach (var handler in Changed?.GetInvocationList() ?? [])
        {
            try
            {
                ((Action)handler)();
            }
            catch (Exception ex)
            {
                _log.Warning("A page could not follow the check of the pictures.", exception: ex);
            }
        }
    }

    /// <summary>The checks that are not saved yet. Used by one run, on its own thread.</summary>
    private sealed class Batch(IGalleryMarks marks, TimeProvider clock, ILogger log)
    {
        private readonly List<PictureCheck> _checks = [];
        private long _since = clock.GetTimestamp();
        private int _failed;

        public int Saved { get; private set; }

        public void Add(PictureCheck check)
        {
            if (_checks.Count == 0) _since = clock.GetTimestamp();
            _checks.Add(check);
        }

        public async Task SaveWhenDueAsync()
        {
            if (_checks.Count == 0 || (_checks.Count < BatchSize * (_failed + 1) && clock.GetElapsedTime(_since) < BatchAge)) return;

            try
            {
                await SaveAsync();
            }
            catch (Exception ex) when (ex is not LibraryNotOpenException)
            {
                _failed++;
                if (_failed == SavesUntilItFails) throw;

                // They are kept, and go with the next batch.
                _since = clock.GetTimestamp();
                SayItTriesAgain(ex);
            }
        }

        /// <summary>
        /// What is left when the run is over or was stopped. No other batch follows that could take it along, so it is tried like three batches would
        /// be, a second apart. A library that was closed is not asked again.
        /// </summary>
        public async Task SaveTheLastAsync()
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    await SaveAsync();
                    return;
                }
                catch (Exception ex) when (ex is not LibraryNotOpenException && attempt < SavesUntilItFails)
                {
                    SayItTriesAgain(ex);
                }

                await Task.Delay(BetweenLastSaves, clock);
            }
        }

        private void SayItTriesAgain(Exception ex) => log.Warning("What was found could not be saved. Studio tries again.", exception: ex);

        /// <summary>Not cancellable: a stop keeps what was done.</summary>
        private async Task SaveAsync()
        {
            if (_checks.Count == 0) return;

            var began = clock.GetTimestamp();
            await marks.SaveChecksAsync(_checks, CancellationToken.None);
            log.Debug($"{LogText.Count(_checks.Count, "check was", "checks were")} saved in {(long)clock.GetElapsedTime(began).TotalMilliseconds} ms");
            Saved += _checks.Count;
            _checks.Clear();
            _failed = 0;
        }
    }
}
