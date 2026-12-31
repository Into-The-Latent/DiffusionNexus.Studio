using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Electron.Services.Training;

/// <param name="VersionFolder">Where it is noted.</param>
/// <param name="Job">As AI-Toolkit told it last; null: it was not asked yet, or never answered.</param>
public sealed record Watched(string VersionFolder, StartedTraining Training, ToolkitJob? Job);

/// <summary>Never changed, only replaced.</summary>
/// <param name="Open">Not over, as far as anybody knows; the longest known first.</param>
/// <param name="Ended">Finished or failed, and nobody has looked at it yet.</param>
/// <param name="IsSilent">AI-Toolkit did not answer the last time, so this is how it was before.</param>
public sealed record WatchState(IReadOnlyList<Watched> Open, IReadOnlyList<Watched> Ended, bool IsSilent)
{
    public static WatchState Empty { get; } = new([], [], false);
}

/// <summary>Knows on every page how the trainings are that Studio has started (#151). It only asks: nothing is started or stopped because of it.</summary>
public interface ITrainingWatch
{
    WatchState Current { get; }

    /// <summary>Raised on any thread.</summary>
    event Action? Changed;

    /// <summary>What its Train step has just learned of one, and shows. One that is not over is followed from then on; an end that is told here has been seen.</summary>
    /// <param name="job">Null: AI-Toolkit does not have it any more.</param>
    void Tell(string versionFolder, StartedTraining training, ToolkitJob? job);

    /// <summary>The user has come back to the window, maybe from AI-Toolkit: the ends that wait to be seen are asked for as well, because one that failed may go on by now.</summary>
    void LookAgain();

    /// <summary>The user has seen how the trainings of this version ended. That is noted, so it is not said again after a restart.</summary>
    void Seen(string versionFolder);

    /// <summary>The version of a folder, as the list of datasets has it now; null: it is not in there.</summary>
    (Dataset Dataset, DatasetVersion Version)? Find(string versionFolder);
}

/// <inheritdoc cref="ITrainingWatch"/>
/// <remarks>It hears of trainings in three ways: Studio starts one, the list of datasets was read by whoever needed it, or a Train step sees one that is not over. It never reads that list itself.</remarks>
public sealed class TrainingWatch : ITrainingWatch, IDisposable
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan EveryWhileSilent = TimeSpan.FromMinutes(1);

    // Older ones are asked for by nobody but their own page.
    private static readonly TimeSpan Forgotten = TimeSpan.FromDays(14);

    private readonly ITrainings _trainings;
    private readonly IDatasetList _list;
    private readonly TimeProvider _clock;
    private readonly ILogger _log;
    private readonly ITimer _timer;
    private readonly CancellationTokenSource _over = new();

    // For the two below. What raises the event or asks somebody comes after it.
    private readonly Lock _gate = new();
    private WatchState _current = WatchState.Empty;
    private Task _work = Task.CompletedTask;

    // Those the footer has no word for any more: stopped, or their end was seen. AI-Toolkit can go on with each of them, and nobody tells Studio. So they are asked for when the user comes
    // back to the window, and shown nowhere. Under the gate, like the state.
    private List<Watched> _aside = [];

    // Those that were told of since the look under way began: what it brings of them is older. Under the gate.
    private readonly HashSet<string> _told = [];

    // The versions whose notes are known. Only touched by the work, which is one after the other.
    private readonly HashSet<string> _read = new(StringComparer.OrdinalIgnoreCase);

    public TrainingWatch(ITrainings trainings, IDatasetList list, TimeProvider clock, ILogger<TrainingWatch>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(trainings);
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(clock);
        (_trainings, _list, _clock, _log) = (trainings, list, clock, logger ?? NullLogger<TrainingWatch>.Instance);
        _timer = clock.CreateTimer(_ => Then(() => LookAsync()), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        trainings.Started += Follow;
        list.Changed += OnList;
        OnList();
    }

    public WatchState Current => Volatile.Read(ref _current);

    public event Action? Changed;

    /// <summary>For tests: what was asked of it until now is done.</summary>
    internal Task Settled => SettledAsync();

    // What it does may bring about more of it.
    private async Task SettledAsync()
    {
        while (true)
        {
            Task work;
            lock (_gate) work = _work;
            await work.ConfigureAwait(false);
            lock (_gate)
            {
                if (ReferenceEquals(work, _work)) return;
            }
        }
    }

    public void Dispose()
    {
        _trainings.Started -= Follow;
        _list.Changed -= OnList;
        _timer.Dispose();
        _over.Cancel();
    }

    private void Follow(string versionFolder, StartedTraining training)
    {
        if (Take([new Watched(versionFolder, training, null)])) Then(() => LookAsync());
    }

    public void Tell(string versionFolder, StartedTraining training, ToolkitJob? job)
    {
        ArgumentNullException.ThrowIfNull(training);
        Watched one;
        bool isNew, wasOpen, wasSilent, wasShown;
        lock (_gate)
        {
            var (open, ended) = (_current.Open.ToList(), _current.Ended.ToList());
            var at = open.FindIndex(o => o.Training.Id == training.Id);
            var known = open.Concat(ended).Concat(_aside).FirstOrDefault(o => o.Training.Id == training.Id);
            _told.Add(training.Id);

            // The step of a copy of the folder has the same notes: the training stays where it is.
            one = (known ?? new Watched(versionFolder, training, null)) with { Job = job };
            wasOpen = at >= 0;
            wasSilent = _current.IsSilent;
            var isOpen = IsOpen(job);
            if (!isOpen && known is null) return;
            if (wasOpen && isOpen && !wasSilent && known!.Job is { } before && (before.Status, before.Step) == (job!.Status, job.Step)) return;

            wasShown = ended.RemoveAll(e => e.Training.Id == training.Id) > 0 || wasOpen;
            _aside.RemoveAll(a => a.Training.Id == training.Id);
            isNew = isOpen && !wasOpen;
            if (isNew) open.Add(one);
            else if (isOpen) open[at] = one;
            else
            {
                if (wasOpen) open.RemoveAt(at);
                if (job is not null) _aside.Add(one);

                // It went on where nobody saw it, and the user sees its end at this moment.
                if (!wasShown && !IsNews(known!.Job, job)) return;
            }

            // Whoever tells it has just had an answer.
            if (wasShown || isNew) _current = new WatchState(open, ended, false);
        }

        if (!isNew && IsEnd(job) && (wasOpen || !wasShown)) Say(one);
        if (!isNew && !wasShown)
        {
            Note([one], isSeen: true);
            return;
        }

        Raise();
        if (isNew || (wasSilent && IsOpen(job))) _timer.Change(Every, Timeout.InfiniteTimeSpan);

        // More steps may have been given to one whose end was seen: it will have another one.
        if (isNew || IsEnd(job)) Note([one], isSeen: !isNew);
    }

    public void LookAgain()
    {
        lock (_gate)
        {
            if (_current is { Open: [], Ended: [] } && _aside.Count == 0) return;
        }

        Then(() => LookAsync(withAll: true));
    }

    public void Seen(string versionFolder)
    {
        List<Watched> seen;
        lock (_gate)
        {
            seen = [.. _current.Ended.Where(e => FolderPaths.Same(e.VersionFolder, versionFolder))];
            if (seen.Count == 0) return;
            _current = _current with { Ended = [.. _current.Ended.Except(seen)] };
            _aside.AddRange(seen);

            // Before anybody can find that one of them goes on, and note that.
            Note(seen, isSeen: true);
        }

        Raise();
    }

    public (Dataset Dataset, DatasetVersion Version)? Find(string versionFolder)
    {
        foreach (var dataset in _list.Current.Datasets ?? [])
        {
            if (dataset.Versions.FirstOrDefault(v => FolderPaths.Same(v.Folder, versionFolder)) is { } version) return (dataset, version);
        }

        return null;
    }

    private void OnList()
    {
        if (_list.Current.Datasets is { Count: > 0 }) Then(ReadAsync);
    }

    // The notes of the versions that are new here. A file that is in use is read the next time.
    private Task ReadAsync()
    {
        var since = _clock.GetUtcNow().UtcDateTime - Forgotten;
        var found = new List<Watched>();
        List<string> folders = [.. (_list.Current.Datasets ?? []).SelectMany(d => d.Versions).Select(v => v.Folder)];

        // One that is gone may come back under its name, with what was moved there.
        _read.IntersectWith(folders);
        foreach (var folder in folders.Where(f => !_read.Contains(f)))
        {
            var kept = TrainingFile.Read(folder);
            if (kept.IsUnread) continue;

            _read.Add(folder);
            found.AddRange(kept.Trainings.Where(t => t.StartedUtc >= since).Select(t => new Watched(folder, t, null)));
        }

        Move(found);

        // A copy of a dataset has the same notes: it is one training, and its end was seen when any of them says so.
        var ones = found.GroupBy(f => f.Training.Id).Select(g => g.FirstOrDefault(f => f.Training.EndWasSeen) ?? g.First()).ToList();
        lock (_gate) _aside.AddRange(ones.Where(o => o.Training.EndWasSeen && !IsKnown(o)));
        return Take([.. ones.Where(o => !o.Training.EndWasSeen)]) ? LookAsync() : Task.CompletedTask;
    }

    // The folder of a version has another name or place now: it was renamed, or an old dataset got its second version. A copy of it, notes and all, takes nothing.
    private void Move(IReadOnlyList<Watched> found)
    {
        List<Watched> known;
        lock (_gate) known = [.. _current.Open, .. _current.Ended, .. _aside];
        var moved = found.Where(f => known.Any(k => k.Training.Id == f.Training.Id && !File.Exists(Path.Combine(k.VersionFolder, TrainingFile.FileName))))
            .DistinctBy(f => f.Training.Id).ToDictionary(f => f.Training.Id, f => f.VersionFolder);
        if (moved.Count == 0) return;

        lock (_gate)
        {
            _current = _current with { Open = [.. _current.Open.Select(There)], Ended = [.. _current.Ended.Select(There)] };
            _aside = [.. _aside.Select(There)];
        }

        Raise();

        Watched There(Watched one) => moved.TryGetValue(one.Training.Id, out var folder) ? one with { VersionFolder = folder } : one;
    }

    // False: all of them are known already.
    private bool Take(IReadOnlyList<Watched> those)
    {
        lock (_gate)
        {
            var added = those.Where(t => !IsKnown(t)).ToList();
            if (added.Count > 0) _current = _current with { Open = [.. _current.Open, .. added] };
            return added.Count > 0;
        }
    }

    // Under the gate.
    private bool IsKnown(Watched one) => _current.Open.Concat(_current.Ended).Concat(_aside).Any(o => o.Training.Id == one.Training.Id);

    private static bool IsOpen(ToolkitJob? job) => job?.Status is ToolkitStatus.Queued or ToolkitStatus.Running or ToolkitStatus.Stopping;

    private static bool IsEnd(ToolkitJob? job) => job?.Status is ToolkitStatus.Completed or ToolkitStatus.Error;

    // Another end than the one that is known. Of one that failed again at once the reason may be all that is new.
    private static bool IsNews(ToolkitJob? before, ToolkitJob? job) => IsEnd(job) && before is not null && (before.Status, before.Step, before.Info) != (job!.Status, job.Step, job.Info);

    /// <param name="withAll">Also those whose end stands in the footer, and those it has no word for any more.</param>
    private async Task LookAsync(bool withAll = false)
    {
        IReadOnlyList<Watched> asked;
        lock (_gate)
        {
            asked = withAll ? [.. _current.Open, .. _current.Ended, .. _aside] : _current.Open;
            _told.Clear();
        }

        if (asked.Count == 0) return;

        var look = await _trainings.LookAsync([.. asked.Select(o => o.Training)], _over.Token);

        // Ends nobody knew of, and those that go on.
        List<Watched> news = [];
        List<Watched> again = [];
        bool isOver;
        lock (_gate)
        {
            var (open, ended, aside) = (new List<Watched>(), new List<Watched>(), new List<Watched>());

            // One nobody asked for stays where it is. One that was taken away there is forgotten: the user did that himself.
            foreach (var one in _current.Open)
            {
                if (!Has(one, out var job)) open.Add(one);
                else if (IsOpen(job)) open.Add(one with { Job = job });
                else if (IsEnd(job)) news.Add(one with { Job = job });
                else if (job is not null) aside.Add(one with { Job = job });
            }

            foreach (var one in _current.Ended)
            {
                if (!Has(one, out var job)) ended.Add(one);
                else if (IsOpen(job)) again.Add(one with { Job = job });
                else if (IsEnd(job)) ended.Add(one with { Job = job });
                else if (job is not null) aside.Add(one with { Job = job });
            }

            foreach (var one in _aside)
            {
                if (!Has(one, out var job)) aside.Add(one);
                else if (IsOpen(job)) again.Add(one with { Job = job });

                // It went on and was over before anybody looked. How one was that is known from its notes alone, nobody can say.
                else if (IsNews(one.Job, job)) news.Add(one with { Job = job });
                else if (job is not null) aside.Add(one with { Job = job });
            }

            bool Has(Watched one, out ToolkitJob? job)
            {
                job = null;
                return !_told.Contains(one.Training.Id) && look.Jobs.TryGetValue(one.Training.Id, out job);
            }

            _current = new WatchState([.. open, .. again], [.. ended, .. news], look.Problem is not null && open.Count + again.Count > 0);
            _aside = aside;
            isOver = _current.Open.Count == 0;
        }

        // It will have another end, or has one, whatever its notes say.
        if (withAll) Note([.. again, .. news], isSeen: false);
        foreach (var one in news) Say(one);
        Raise();
        if (!isOver && !_over.IsCancellationRequested) _timer.Change(look.Problem is null ? Every : EveryWhileSilent, Timeout.InfiniteTimeSpan);
    }

    private void Say(Watched one) =>
        _log.Info(one.Job!.Status == ToolkitStatus.Error ? "A training has failed" : "A training has finished", $"{one.Training.Name}: {one.Job.Info}");

    // In the order it was asked for: the last one counts.
    private void Note(IReadOnlyList<Watched> those, bool isSeen)
    {
        if (those.Count == 0) return;
        Then(() =>
        {
            foreach (var one in those) Note(one, isSeen);
            return Task.CompletedTask;
        });
    }

    private void Note(Watched one, bool isSeen)
    {
        try
        {
            TrainingFile.NoteSeen(one.VersionFolder, one.Training.Id, isSeen);
        }
        catch (DatasetFileException ex)
        {
            _log.Warning("Whether the end of a training was seen could not be noted", $"{one.Training.Name}: {ex.Message}", ex.InnerException);
        }
    }

    // One after the other, off the caller's thread. Nothing that goes wrong ends it.
    private void Then(Func<Task> what)
    {
        lock (_gate) _work = AfterAsync(_work);

        async Task AfterAsync(Task before)
        {
            await before.ConfigureAwait(false);
            try
            {
                if (!_over.IsCancellationRequested) await Task.Run(what).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_over.IsCancellationRequested)
            {
                // Studio ends.
            }
            catch (Exception ex)
            {
                _log.Warning("The trainings could not be followed", exception: ex);
            }
        }
    }

    private void Raise()
    {
        foreach (var handler in Changed?.GetInvocationList() ?? [])
        {
            try
            {
                ((Action)handler)();
            }
            catch (Exception ex)
            {
                // The others still hear of it.
                _log.Warning("A page could not show how a training is", exception: ex);
            }
        }
    }
}
