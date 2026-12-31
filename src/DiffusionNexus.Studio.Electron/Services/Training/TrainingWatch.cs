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
    internal Task Settled
    {
        get { lock (_gate) return _work; }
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
        var one = new Watched(versionFolder, training, job);
        bool isNew;
        lock (_gate)
        {
            var (open, ended) = (_current.Open.ToList(), _current.Ended.ToList());
            var at = open.FindIndex(o => o.Training.Id == training.Id);
            var wasKnown = ended.RemoveAll(e => e.Training.Id == training.Id) > 0 || at >= 0;
            var isOpen = job?.Status is ToolkitStatus.Queued or ToolkitStatus.Running or ToolkitStatus.Stopping;
            if (!isOpen && !wasKnown) return;

            isNew = isOpen && at < 0;
            if (isNew) open.Add(one);
            else if (!isOpen) open.RemoveAll(o => o.Training.Id == training.Id);
            else if (open[at].Job is { } known && (known.Status, known.Step) == (job!.Status, job.Step)) return;
            else open[at] = one;

            _current = new WatchState(open, ended, _current.IsSilent && open.Count > 0);
        }

        Raise();
        if (isNew) _timer.Change(Every, Timeout.InfiniteTimeSpan);

        // More steps may have been given to one whose end was seen: it will have another one.
        if (isNew || job?.Status is ToolkitStatus.Completed or ToolkitStatus.Error)
        {
            Then(() =>
            {
                Note(one, isSeen: !isNew);
                return Task.CompletedTask;
            });
        }
    }

    public void LookAgain()
    {
        if (Current is not { Open: [], Ended: [] }) Then(() => LookAsync(withEnds: true));
    }

    public void Seen(string versionFolder)
    {
        List<Watched> seen;
        lock (_gate)
        {
            seen = [.. _current.Ended.Where(e => FolderPaths.Same(e.VersionFolder, versionFolder))];
            if (seen.Count == 0) return;
            _current = _current with { Ended = [.. _current.Ended.Except(seen)] };
        }

        Raise();
        Then(() =>
        {
            foreach (var one in seen) Note(one, isSeen: true);
            return Task.CompletedTask;
        });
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
        foreach (var folder in (_list.Current.Datasets ?? []).SelectMany(d => d.Versions).Select(v => v.Folder).Where(f => !_read.Contains(f)).ToList())
        {
            var kept = TrainingFile.Read(folder);
            if (kept.IsUnread) continue;

            _read.Add(folder);
            found.AddRange(kept.Trainings.Where(t => !t.EndWasSeen && t.StartedUtc >= since).Select(t => new Watched(folder, t, null)));
        }

        Move(found);
        return Take(found) ? LookAsync() : Task.CompletedTask;
    }

    // The folder of a version has another name or place now: it was renamed, or an old dataset got its second version. A copy of it, notes and all, takes nothing.
    private void Move(IReadOnlyList<Watched> found)
    {
        var known = Current;
        var moved = found.Where(f => known.Open.Concat(known.Ended).Any(k => k.Training.Id == f.Training.Id && !File.Exists(Path.Combine(k.VersionFolder, TrainingFile.FileName))))
            .ToDictionary(f => f.Training.Id, f => f.VersionFolder);
        if (moved.Count == 0) return;

        lock (_gate) _current = _current with { Open = [.. _current.Open.Select(There)], Ended = [.. _current.Ended.Select(There)] };
        Raise();

        Watched There(Watched one) => moved.TryGetValue(one.Training.Id, out var folder) ? one with { VersionFolder = folder } : one;
    }

    // False: all of them are known already.
    private bool Take(IReadOnlyList<Watched> those)
    {
        lock (_gate)
        {
            var added = those.Where(t => !_current.Open.Concat(_current.Ended).Any(o => o.Training.Id == t.Training.Id)).ToList();
            if (added.Count > 0) _current = _current with { Open = [.. _current.Open, .. added] };
            return added.Count > 0;
        }
    }

    private async Task LookAsync(bool withEnds = false)
    {
        var now = Current;
        IReadOnlyList<Watched> asked = withEnds ? [.. now.Open, .. now.Ended] : now.Open;
        if (asked.Count == 0) return;

        var look = await _trainings.LookAsync([.. asked.Select(o => o.Training)], _over.Token);
        List<Watched> ended = [];
        bool isOver;
        lock (_gate)
        {
            var open = new List<Watched>();
            foreach (var one in _current.Open)
            {
                if (!look.Jobs.TryGetValue(one.Training.Id, out var job)) open.Add(one);
                else if (job?.Status is ToolkitStatus.Completed or ToolkitStatus.Error) ended.Add(one with { Job = job });

                // Stopped, or taken away there: the user did that himself.
                else if (job is not (null or { Status: ToolkitStatus.Stopped })) open.Add(one with { Job = job });
            }

            // It is an end still, or goes on. One nobody asked for stays as it is.
            var before = new List<Watched>();
            foreach (var one in _current.Ended)
            {
                if (!look.Jobs.TryGetValue(one.Training.Id, out var job)) before.Add(one);
                else if (job?.Status is ToolkitStatus.Completed or ToolkitStatus.Error) before.Add(one with { Job = job });
                else if (job is not (null or { Status: ToolkitStatus.Stopped })) open.Add(one with { Job = job });
            }

            _current = new WatchState(open, [.. before, .. ended], look.Problem is not null && open.Count > 0);
            isOver = open.Count == 0;
        }

        foreach (var one in ended) _log.Info(one.Job!.Status == ToolkitStatus.Error ? "A training has failed" : "A training has finished", $"{one.Training.Name}: {one.Job.Info}");
        Raise();
        if (!isOver && !_over.IsCancellationRequested) _timer.Change(look.Problem is null ? Every : EveryWhileSilent, Timeout.InfiniteTimeSpan);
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
