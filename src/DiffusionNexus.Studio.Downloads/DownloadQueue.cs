using DiffusionNexus.Studio.Core.Settings;

namespace DiffusionNexus.Studio.Downloads;

/// <summary>The queue's surroundings. Tests pass their own clock and free-space answer.</summary>
/// <param name="File">The list's file (<see cref="StudioPaths.DownloadsFile"/>).</param>
internal sealed record DownloadsOptions(string File)
{
    public TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>The free bytes of the drive a folder lies on; null when that cannot be read (it then does not block).</summary>
    public Func<string, long?> FreeSpace { get; init; } = DriveSpace.FreeBytes;
}

/// <summary>
/// The queue (<see cref="IDownloads"/>): one job per file, the order they were added, the setting's number at a time, kept
/// across restarts in <see cref="DownloadsFile"/>. It knows jobs, not Civitai and not LoRAs: a request is plain data, the
/// transport moves the bytes, and a handler per kind says what happens when a file has arrived.
/// </summary>
/// <remarks>
/// Every change of the list happens under one lock and publishes a new <see cref="DownloadsSnapshot"/>; the file is written
/// and the events are raised after it, outside the lock. A transfer runs on the thread pool with its own cancellation, and
/// the reason it was cancelled (pause, remove, the app closing) decides what becomes of the job.
/// </remarks>
internal sealed class DownloadQueue : IDownloads, IDisposable
{
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan ProgressSaveInterval = TimeSpan.FromSeconds(5);

    private readonly IFileTransport _transport;
    private readonly IStudioSettingsStore _settings;
    private readonly IApiKeys _keys;
    private readonly IReadOnlyList<IDownloadKindHandler> _handlers;
    private readonly DownloadsOptions _options;
    private readonly DownloadsFile _file;

    private readonly object _gate = new();
    private readonly List<Entry> _entries = [];
    private bool _allPaused;
    private string? _notice;
    private bool _disposed;
    private Task? _start;
    private DownloadsSnapshot _current = DownloadsSnapshot.Empty;

    // The file: one write at a time, never an older list after a newer one.
    private readonly object _fileGate = new();
    private long _version;
    private long _written;
    private bool _writable = true;

    // Progress: when the last event went out and when the list was last saved for it.
    private DateTimeOffset _lastProgressEvent = DateTimeOffset.MinValue;
    private DateTimeOffset _lastProgressSave = DateTimeOffset.MinValue;

    // Names are chosen one job at a time, so two jobs never pick the same free name.
    private readonly SemaphoreSlim _naming = new(1, 1);

    public DownloadQueue(
        IFileTransport transport,
        IStudioSettingsStore settings,
        IApiKeys keys,
        IEnumerable<IDownloadKindHandler> handlers,
        DownloadsOptions options)
    {
        _transport = transport;
        _settings = settings;
        _keys = keys;
        _handlers = [.. handlers];
        _options = options;
        _file = new DownloadsFile(options.File);
    }

    public event Action? Changed;

    public event Action? Progressed;

    public DownloadsSnapshot Current
    {
        get { lock (_gate) return _current; }
    }

    private enum StopReason
    {
        None,
        Pause,
        Remove,
        Closing,
    }

    /// <summary>One job and what only the queue needs to know about it.</summary>
    private sealed class Entry(DownloadJob job, bool arrivalPending = false)
    {
        public DownloadJob Job { get; set; } = job;

        /// <summary>The handler answered with a sentence or threw: it runs again at the next start.</summary>
        public bool ArrivalPending { get; set; } = arrivalPending;

        public CancellationTokenSource? Cancel { get; set; }

        public StopReason Stop { get; set; }

        /// <summary>The transfer, made cold under the lock and started after <see cref="Changed"/> went out.</summary>
        public Task<Task>? Cold { get; set; }

        /// <summary>The running transfer; null when none ran yet.</summary>
        public Task? Run { get; set; }

        /// <summary>
        /// Being removed: set under the lock in the step that cancels its run. From then on nothing starts, resumes, pauses
        /// or counts progress for it, and a request with its key is a new job.
        /// </summary>
        public bool Removing { get; set; }

        /// <summary>A Resume met the job still unwinding from a pause: when the run ends it is queued, not paused.</summary>
        public bool GoOnAfterStop { get; set; }

        /// <summary>
        /// The file at <c>FinalPath</c> is this job's, complete (and checked when a hash was known). Saved before the handler
        /// runs: a job with it never transfers or picks a name again; at the next start it goes straight to the handler.
        /// </summary>
        public bool Arrived { get; set; }

        /// <summary>Its handler is at work on the arrived file: no transfer, no slot, no pause; a removal waits for it.</summary>
        public bool HandingOver { get; set; }

        /// <summary>Ends when its removal has ended (whatever came of it): an add with its key waits for it.</summary>
        public TaskCompletionSource? Removal { get; set; }
    }

    /// <summary>
    /// After every change of a job's state: the event, and the pump, so a slot that came free or a job that became startable
    /// is never left waiting, whatever path made the change.
    /// </summary>
    private void Raise()
    {
        Changed?.Invoke();
        if (!_disposed)
            _ = PumpAsync();
    }

    // ---------- start ----------

    public Task StartAsync(CancellationToken ct = default)
    {
        lock (_gate)
            return _start ??= Task.Run(StartCore, CancellationToken.None);
    }

    private async Task StartCore()
    {
        var read = _file.Read();
        lock (_gate)
        {
            _writable = read.Writable;
            _notice = read.Notice;
            _allPaused = read.List.AllPaused;
            foreach (var stored in read.List.Jobs)
            {
                var job = stored.Job;

                // Studio closed while it ran: it goes on from its part.
                if (job.State == DownloadState.Running)
                    job = job with { State = DownloadState.Queued, BytesPerSecond = 0 };

                var arrived = stored.Arrived && job.State != DownloadState.Done && job.FinalPath is not null;
                if (arrived)
                    job = job with { State = DownloadState.Running, BytesPerSecond = 0 };
                else if (job.State != DownloadState.Done && job.FinalPath is { } path)
                    job = job with { BytesDone = SafePartialBytes(path) };

                _entries.Add(new Entry(job, stored.ArrivalPending && job.State == DownloadState.Done) { Arrived = arrived, HandingOver = arrived });
            }

            Publish();
        }

        Save();
        Raise();

        // A file that had arrived when Studio closed (the handler was still at work) is never downloaded again.
        List<Entry> arrivedAtStart;
        lock (_gate)
            arrivedAtStart = [.. _entries.Where(e => e.Arrived)];
        foreach (var entry in arrivedAtStart)
        {
            // Its run is the hand-over: a removal waits for it like for a transfer.
            var handOver = Task.Run(() => ArrivedAtStartAsync(entry));
            lock (_gate)
                entry.Run ??= handOver;
        }

        _ = Task.Run(RetryArrivalsAsync);
        await PumpAsync().ConfigureAwait(false);
    }

    private Task RetryArrivalsAsync() => RetryOpenArrivalsAsync();

    /// <summary>
    /// Done jobs whose hand-over is open are handed over once more, one after the other: at the start, and when the host says
    /// the handler's target is ready (Studio's library opened).
    /// </summary>
    public async Task RetryOpenArrivalsAsync()
    {
        List<Entry> pending;
        lock (_gate)
            pending = [.. _entries.Where(e => e.ArrivalPending && e.Job.State == DownloadState.Done)];

        foreach (var entry in pending)
            await RetryAsync(entry).ConfigureAwait(false);
    }

    public async Task RetryArrivalAsync(Guid id, CancellationToken ct = default)
    {
        Entry? entry;
        lock (_gate)
            entry = Find(id) is { ArrivalPending: true, Job.State: DownloadState.Done } found ? found : null;

        if (entry is not null)
            await RetryAsync(entry).ConfigureAwait(false);
    }

    private readonly SemaphoreSlim _retrying = new(1, 1);

    /// <summary>One hand-over again, one at a time (the start, the library opening and a click may meet).</summary>
    private async Task RetryAsync(Entry entry)
    {
        await _retrying.WaitAsync().ConfigureAwait(false);
        try
        {
            DownloadJob job;
            lock (_gate)
            {
                if (!entry.ArrivalPending || !_entries.Contains(entry))
                    return;

                job = entry.Job;
            }

            if (job.FinalPath is not { } path || !File.Exists(path))
            {
                // It can never succeed: the hand-over closes, says why, and the job can be cleared.
                lock (_gate)
                {
                    entry.ArrivalPending = false;
                    entry.Job = entry.Job with { Message = $"The file is no longer there: {job.FinalPath}", Request = entry.Job.Request with { Payload = null } };
                    Publish();
                }

                Save();
                Raise();
                return;
            }

            var (message, stillPending) = await ArriveAsync(job, path, job.Request.Sha256).ConfigureAwait(false);
            lock (_gate)
            {
                if (!_entries.Contains(entry))
                    return;

                entry.ArrivalPending = stillPending;
                entry.Job = entry.Job with { Message = message, Request = WithoutPayloadWhenHandedOver(entry) };
                Publish();
            }

            Save();
            Raise();
        }
        finally
        {
            _retrying.Release();
        }
    }

    /// <summary>The payload stays only while the hand-over is open: the handler needs it then, never after.</summary>
    private static DownloadRequest WithoutPayloadWhenHandedOver(Entry entry) =>
        entry.ArrivalPending ? entry.Job.Request : entry.Job.Request with { Payload = null };

    /// <summary>The handler again for a file that had arrived (it is idempotent); a file that went meanwhile is said so.</summary>
    private async Task ArrivedAtStartAsync(Entry entry)
    {
        DownloadJob job;
        lock (_gate)
            job = entry.Job;

        var path = job.FinalPath!;
        if (File.Exists(path))
        {
            await FinishAsync(entry, path, job.Request.Sha256).ConfigureAwait(false);
            return;
        }

        Fail(entry, DownloadFailureKind.Other, $"The file was there and is gone: {path}");
    }

    // ---------- the page's calls ----------

    public async Task<IReadOnlyList<DownloadJob>> AddAsync(IReadOnlyList<DownloadRequest> requests, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(requests);
        foreach (var request in requests)
            Validate(request);

        await StartAsync(CancellationToken.None).WaitAsync(ct).ConfigureAwait(false);

        // A job with one of these keys is being removed: wait for the removal to end, then the same-key rule applies to what
        // came of it (gone: a new job; failed: that job again). Never two jobs with one key.
        var keys = requests.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        while (true)
        {
            Task[] removals;
            lock (_gate)
                removals = [.. _entries.Where(e => e.Removing && e.Removal is not null && keys.Contains(e.Job.Request.Key)).Select(e => e.Removal!.Task)];

            if (removals.Length == 0)
                break;

            await Task.WhenAll(removals).WaitAsync(ct).ConfigureAwait(false);
        }

        var answer = new List<DownloadJob>(requests.Count);
        lock (_gate)
        {
            foreach (var request in requests)
                answer.Add(AddOne(request));

            Publish();
        }

        Save();
        Raise();
        await PumpAsync().ConfigureAwait(false);
        return answer;
    }

    /// <summary>The same-key rule, under the lock.</summary>
    private DownloadJob AddOne(DownloadRequest request)
    {
        // A job being removed is gone for the same-key rule: the request is a new job.
        var existing = _entries.FirstOrDefault(e => e.Job.Request.Key == request.Key && !e.Removing);
        if (existing is not null)
        {
            switch (existing.Job.State)
            {
                case DownloadState.Queued or DownloadState.Running or DownloadState.Paused:
                    return existing.Job;

                case DownloadState.Failed:
                    existing.Job = existing.Job with { State = DownloadState.Queued, Failure = DownloadFailureKind.None, Message = null };
                    return existing.Job;

                case DownloadState.Done when existing.Job.FinalPath is { } path && File.Exists(path):
                    return existing.Job;

                default:
                    // Done, but its file is gone: it is downloaded again, as a new job.
                    _entries.Remove(existing);
                    break;
            }
        }

        var job = new DownloadJob(
            Guid.NewGuid(), request, DownloadState.Queued, 0, request.SizeBytes, 0, DownloadFailureKind.None, null, null,
            _options.Clock.GetUtcNow(), null);
        _entries.Add(new Entry(job));
        return job;
    }

    public void Pause(Guid id)
    {
        CancellationTokenSource? cancel = null;
        lock (_gate)
        {
            if (Find(id) is not { } entry)
                return;

            if (entry.Job.State == DownloadState.Running && !entry.HandingOver)
            {
                entry.Stop = StopReason.Pause;
                entry.GoOnAfterStop = false;
                cancel = entry.Cancel;
            }
            else if (entry.Job.State == DownloadState.Queued)
            {
                entry.Job = Paused(entry.Job);
                Publish();
            }
            else
            {
                return;
            }
        }

        if (cancel is not null)
        {
            Cancel(cancel);
            return;
        }

        Save();
        Raise();
    }

    public void Resume(Guid id)
    {
        lock (_gate)
        {
            if (Find(id) is not { } entry)
                return;

            // Still unwinding from a pause a moment ago: it goes on when the run has ended.
            if (entry.Job.State == DownloadState.Running && entry.Stop == StopReason.Pause && !entry.HandingOver)
            {
                entry.GoOnAfterStop = true;
                return;
            }

            if (entry.Job.State is not (DownloadState.Paused or DownloadState.Failed))
                return;

            entry.Arrived = false;
            entry.Job = entry.Job with { State = DownloadState.Queued, Failure = DownloadFailureKind.None, Message = null };
            Publish();
        }

        Save();
        Raise();
        _ = PumpAsync();
    }

    public void PauseAll()
    {
        List<CancellationTokenSource> cancels = [];
        lock (_gate)
        {
            _allPaused = true;
            foreach (var entry in _entries.Where(e => !e.Removing))
            {
                if (entry.Job.State == DownloadState.Running && entry.Cancel is not null && !entry.HandingOver)
                {
                    entry.Stop = StopReason.Pause;
                    entry.GoOnAfterStop = false;
                    cancels.Add(entry.Cancel);
                }
                else if (entry.Job.State == DownloadState.Queued)
                {
                    entry.Job = Paused(entry.Job);
                }
            }

            Publish();
        }

        Save();
        Raise();
        cancels.ForEach(Cancel);
    }

    public void ResumeAll()
    {
        lock (_gate)
        {
            _allPaused = false;
            foreach (var entry in _entries.Where(e => !e.Removing))
            {
                if (entry.Job.State == DownloadState.Paused)
                    entry.Job = entry.Job with { State = DownloadState.Queued };
                else if (entry.Job.State == DownloadState.Running && entry.Stop == StopReason.Pause && !entry.HandingOver)
                    entry.GoOnAfterStop = true;
            }

            Publish();
        }

        Save();
        Raise();
        _ = PumpAsync();
    }

    public async Task RemoveAsync(Guid id, CancellationToken ct = default)
    {
        Entry? entry;
        Task? run = null;
        CancellationTokenSource? cancel = null;
        lock (_gate)
        {
            entry = Find(id);
            if (entry is null)
                return;

            // In the same step as the cancel: from here on the pump never starts it, and nothing resumes it.
            entry.Removing = true;
            entry.Removal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (entry.Run is { } running && !running.IsCompleted)
            {
                entry.Stop = StopReason.Remove;
                cancel = entry.Cancel;
                run = running;
            }
        }

        try
        {
            await RemoveCoreAsync(entry, run, cancel, ct).ConfigureAwait(false);
        }
        finally
        {
            entry.Removal?.TrySetResult();
        }
    }

    private async Task RemoveCoreAsync(Entry entry, Task? run, CancellationTokenSource? cancel, CancellationToken ct)
    {
        if (cancel is not null)
            Cancel(cancel);

        if (run is not null)
        {
            // The transfer saves what it has before it gives up; only then may its part go.
            try { await run.WaitAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        }

        string? part;
        lock (_gate)
        {
            if (!_entries.Contains(entry))
                return;

            part = entry.Job.State != DownloadState.Done ? entry.Job.FinalPath : null;
        }

        // The part goes first; the job only when it did. One that cannot go stays in the list and says so, in its place,
        // so nothing is left behind unseen.
        var reason = part is null ? null : await DeletePartialAsync(part).ConfigureAwait(false);
        lock (_gate)
        {
            if (reason is null)
            {
                _entries.Remove(entry);
            }
            else
            {
                // Nothing runs for it (its run ended above, and the mark kept the pump off it): failed, in its place.
                entry.Removing = false;
                entry.Job = entry.Job with
                {
                    State = DownloadState.Failed,
                    Failure = DownloadFailureKind.Other,
                    BytesPerSecond = 0,
                    Message = $"The download was stopped, but what had arrived could not be deleted: {reason} \"Remove\" tries again.",
                };
            }

            Publish();
        }

        Save();
        Raise();
        await PumpAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Deletes a part. The transport refuses while its own transfer of the file still unwinds (a moment after the cancel),
    /// and another program may hold it: tried again for about two seconds. Null when it went, else why not.
    /// </summary>
    private async Task<string?> DeletePartialAsync(string part)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                _transport.DeletePartial(part);
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= DeleteAttempts)
                    return ex.Message;
            }

            await Task.Delay(DeleteRetry).ConfigureAwait(false);
        }
    }

    private const int DeleteAttempts = 10;
    private static readonly TimeSpan DeleteRetry = TimeSpan.FromMilliseconds(200);

    public Task ClearFinishedAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            // A job whose file is not handed over yet stays: forgetting it would leave its file out of the library for good.
            if (_entries.RemoveAll(e => e.Job.State == DownloadState.Done && !e.ArrivalPending) == 0)
                return Task.CompletedTask;

            Publish();
        }

        Save();
        Raise();
        return Task.CompletedTask;
    }

    // ---------- the scheduler ----------

    /// <summary>Starts queued jobs, in the order they were added, up to the setting's number at a time.</summary>
    private async Task PumpAsync()
    {
        var limit = await LimitAsync().ConfigureAwait(false);

        List<Entry> started = [];
        lock (_gate)
        {
            if (_allPaused || _disposed)
                return;

            // Transfers only: a job whose file is being handed over holds no slot.
            var running = _entries.Count(e => e.Job.State == DownloadState.Running && !e.HandingOver);
            foreach (var entry in _entries.Where(e => e.Job.State == DownloadState.Queued && !e.Removing).Take(Math.Max(0, limit - running)).ToList())
            {
                var cancel = new CancellationTokenSource();
                entry.Cancel = cancel;
                entry.Stop = StopReason.None;
                entry.Job = entry.Job with { State = DownloadState.Running, BytesPerSecond = 0, Failure = DownloadFailureKind.None, Message = null };
                // Cold, so RemoveAsync can wait for it at once; it starts after Changed went out, so no event of the
                // transfer comes before the one that says it runs.
                entry.Cold = new Task<Task>(() => RunAsync(entry, cancel));
                entry.Run = entry.Cold.Unwrap();
                started.Add(entry);
            }

            if (started.Count == 0)
                return;

            Publish();
        }

        Save();
        Changed?.Invoke();
        foreach (var entry in started)
            entry.Cold!.Start(TaskScheduler.Default);
    }

    private async Task<int> LimitAsync()
    {
        try
        {
            var count = (await _settings.LoadAsync().ConfigureAwait(false)).Settings.DownloadsAtOnce;
            return Math.Clamp(count, StudioSettings.MinDownloadsAtOnce, StudioSettings.MaxDownloadsAtOnce);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return StudioSettings.DefaultDownloadsAtOnce;
        }
    }

    // ---------- one transfer ----------

    private async Task RunAsync(Entry entry, CancellationTokenSource cancel)
    {
        var ct = cancel.Token;
        try
        {
            await TransferAsync(entry, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            StopReason stop;
            lock (_gate)
            {
                stop = entry.Stop;
                if (stop == StopReason.Pause)
                {
                    // A Resume came while it unwound: queued again, not paused.
                    entry.Job = entry.GoOnAfterStop && !entry.Removing
                        ? entry.Job with { State = DownloadState.Queued, BytesPerSecond = 0 }
                        : Paused(entry.Job);
                    entry.GoOnAfterStop = false;
                    Publish();
                }
            }

            // Removing ends in RemoveAsync; closing leaves the job running in the file, so the next start goes on.
            if (stop == StopReason.Pause)
            {
                Save();
                Raise();
            }
        }
        catch (Exception ex)
        {
            Fail(entry, DownloadFailureKind.Other, DownloadFailure.Text(DownloadFailureKind.Other, entry.Job.Request.Auth, ex.Message));
        }
        finally
        {
            // Only its own source: a Resume between the catch and here may have started a new run with a new one.
            lock (_gate)
            {
                if (ReferenceEquals(entry.Cancel, cancel))
                    entry.Cancel = null;
            }

            cancel.Dispose();

            if (!_disposed)
                _ = PumpAsync();
        }
    }

    private async Task TransferAsync(Entry entry, CancellationToken ct)
    {
        DownloadJob job;
        lock (_gate)
            job = entry.Job;
        var request = job.Request;
        var folder = request.TargetDirectory;

        // 1. The folder.
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Fail(entry, DownloadFailureKind.FolderUnusable, DownloadFailure.FolderUnusable(folder));
            return;
        }

        // 2. The name: the one chosen before (its part is there), else a safe one that holds no other file.
        var target = await ChooseNameAsync(entry, job, ct).ConfigureAwait(false);
        if (target is null)
            return;

        // Whatever produced the name (a stored one, the collision rule), nothing is written outside the folder.
        if (!DownloadNames.LiesDirectlyIn(target.TargetPath, folder))
        {
            Fail(entry, DownloadFailureKind.Other, DownloadFailure.Text(DownloadFailureKind.Other, DownloadAuth.None,
                $"the file name \"{Path.GetFileName(target.TargetPath)}\" does not fit the folder."));
            return;
        }

        if (target.ExistingContentMatches)
        {
            await FinishAsync(entry, target.TargetPath, request.Sha256).ConfigureAwait(false);
            return;
        }

        var destination = target.TargetPath;

        // 3. The room: what is still to come plus a reserve. A drive whose free space cannot be read does not block.
        var toCome = Math.Max(0, (job.BytesTotal ?? request.SizeBytes ?? 0) - SafePartialBytes(destination));
        if (_options.FreeSpace(folder) is { } free && free < toCome + DownloadFailure.Reserve)
        {
            Fail(entry, DownloadFailureKind.NoSpace, DownloadFailure.NoSpace(DownloadFailure.DriveOf(folder), toCome + DownloadFailure.Reserve, free));
            return;
        }

        // 4. The key, read now: one saved after the job was added is used, and none is ever kept with the job.
        var key = await KeyAsync(request.Auth, ct).ConfigureAwait(false);

        // 5. The bytes.
        var result = await _transport.FetchAsync(
            new TransportRequest(request.Url, destination, request.Title, key, string.IsNullOrWhiteSpace(request.Sha256) ? null : request.Sha256.Trim()),
            new Reporter(this, entry),
            ct).ConfigureAwait(false);

        switch (result.Outcome)
        {
            case TransportOutcome.Completed:
                await FinishAsync(entry, result.FilePath ?? destination, result.Sha256 ?? request.Sha256).ConfigureAwait(false);
                return;

            case TransportOutcome.HashMismatch:
                Fail(entry, DownloadFailureKind.Damaged, DownloadFailure.Text(DownloadFailureKind.Damaged, request.Auth));
                return;
        }

        var (kind, message) = result.StatusCode switch
        {
            401 or 403 when key is null => (DownloadFailureKind.NeedsKey, DownloadFailure.Text(DownloadFailureKind.NeedsKey, request.Auth)),
            401 or 403 => (DownloadFailureKind.Refused, DownloadFailure.Text(DownloadFailureKind.Refused, request.Auth)),
            404 or 410 => (DownloadFailureKind.Gone, DownloadFailure.Text(DownloadFailureKind.Gone, request.Auth)),
            _ => Diagnose(folder, destination, toCome, result),
        };
        Fail(entry, kind, message);
    }

    /// <summary>
    /// A failure without a refusal: the folder went (a drive pulled, a folder removed), the drive filled up, the connection
    /// broke off with the part kept, or something else the transport names.
    /// </summary>
    private (DownloadFailureKind, string) Diagnose(string folder, string destination, long toCome, TransportResult result)
    {
        if (!Directory.Exists(folder))
            return (DownloadFailureKind.FolderUnusable, DownloadFailure.FolderUnusable(folder));

        if (_options.FreeSpace(folder) is { } free && free < DownloadFailure.Reserve)
            return (DownloadFailureKind.NoSpace, DownloadFailure.NoSpace(DownloadFailure.DriveOf(folder), toCome + DownloadFailure.Reserve, free));

        // The connection broke off, or the server failed (5xx, "too many requests") after the transport's own retries:
        // what arrived is kept, and "Try again" goes on from it.
        if (result.PartialKept && result.StatusCode is null or 429 or >= 500)
            return (DownloadFailureKind.Connection, DownloadFailure.Connection(SafePartialBytes(destination)));

        var detail = result.ErrorMessage ?? (result.StatusCode is { } status ? $"the server answered {status}." : null);
        return (DownloadFailureKind.Other, DownloadFailure.Text(DownloadFailureKind.Other, DownloadAuth.None, detail));
    }

    /// <summary>Picks the file's name, once per job; null when the job failed on it.</summary>
    private async Task<CollisionResolution?> ChooseNameAsync(Entry entry, DownloadJob job, CancellationToken ct)
    {
        // Continuing: the part belongs to the name chosen before.
        if (job.FinalPath is { } chosen && !File.Exists(chosen))
            return new CollisionResolution(chosen, false);

        var folder = job.Request.TargetDirectory;
        if (DownloadNames.Fit(DownloadNames.Safe(job.Request.FileName), folder, job.Request.CollisionSuffix) is not { } safe)
        {
            Fail(entry, DownloadFailureKind.Other, $"The folder's path is too long for this file: {folder}");
            return null;
        }

        if (!DownloadNames.LiesDirectlyIn(Path.Combine(folder, safe), folder))
        {
            Fail(entry, DownloadFailureKind.Other, DownloadFailure.Text(DownloadFailureKind.Other, DownloadAuth.None, $"the file name \"{safe}\" does not fit the folder."));
            return null;
        }

        await _naming.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            HashSet<string> reserved;
            lock (_gate)
            {
                reserved = new HashSet<string>(
                    _entries.Where(e => e != entry && e.Job.State != DownloadState.Done && e.Job.FinalPath is not null).Select(e => e.Job.FinalPath!),
                    StringComparer.OrdinalIgnoreCase);
            }

            var resolution = await CollisionPolicy.ResolveAsync(folder, safe, job.Request.CollisionSuffix, job.Request.Sha256, reserved.Contains, ct)
                .ConfigureAwait(false);

            // The name changed (the old one was taken meanwhile): the old part goes, or it would stay for good.
            if (job.FinalPath is { } old && !string.Equals(old, resolution.TargetPath, StringComparison.OrdinalIgnoreCase))
            {
                try { _transport.DeletePartial(old); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }

            lock (_gate)
            {
                entry.Job = entry.Job with { FinalPath = resolution.TargetPath };
                Publish();
            }

            Save();
            return resolution;
        }
        finally
        {
            _naming.Release();
        }
    }

    private async Task<string?> KeyAsync(DownloadAuth auth, CancellationToken ct) => auth switch
    {
        DownloadAuth.Civitai => await _keys.GetAsync(ApiKeyKind.Civitai, ct).ConfigureAwait(false),
        DownloadAuth.HuggingFace => await _keys.GetAsync(ApiKeyKind.HuggingFace, ct).ConfigureAwait(false),
        _ => null,
    };

    /// <summary>The file is at its final place: the handler runs, then the job is done whatever it answered.</summary>
    private async Task FinishAsync(Entry entry, string finalPath, string? sha256)
    {
        DownloadJob job;
        lock (_gate)
        {
            entry.Arrived = true;
            entry.HandingOver = true;
            entry.Job = entry.Job with { FinalPath = finalPath, BytesPerSecond = 0 };
            job = entry.Job;
            Publish();
        }

        // Saved before the handler runs: Studio closed meanwhile must never download the file a second time. The slot is
        // free from here on: the next job starts while the handler works.
        Save();
        Raise();

        var (message, pending) = await ArriveAsync(job, finalPath, sha256).ConfigureAwait(false);
        long? size = null;
        try { size = new FileInfo(finalPath).Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        lock (_gate)
        {
            entry.ArrivalPending = pending;
            entry.Arrived = false;
            entry.HandingOver = false;
            entry.Job = entry.Job with
            {
                State = DownloadState.Done,
                BytesDone = size ?? entry.Job.BytesDone,
                BytesTotal = size ?? entry.Job.BytesTotal,
                BytesPerSecond = 0,
                Failure = DownloadFailureKind.None,
                Message = message,
                FinishedAt = _options.Clock.GetUtcNow(),
            };
            entry.Job = entry.Job with { Request = WithoutPayloadWhenHandedOver(entry) };
            Publish();
        }

        Save();
        Raise();
    }

    /// <summary>Hands the file to its kind's handler. Never throws: a missing or failing handler is a sentence.</summary>
    private async Task<(string? Message, bool Pending)> ArriveAsync(DownloadJob job, string finalPath, string? sha256)
    {
        var handler = _handlers.FirstOrDefault(h => h.Kind == job.Request.Kind);
        if (handler is null)
            return (DownloadFailure.NotFinished("nothing in this build takes this kind of file."), false);

        try
        {
            var message = await handler.ArrivedAsync(job, finalPath, sha256, CancellationToken.None).ConfigureAwait(false);
            return (message, message is not null);
        }
        catch (Exception ex)
        {
            return (DownloadFailure.NotFinished(ex.Message), true);
        }
    }

    private void Fail(Entry entry, DownloadFailureKind kind, string message)
    {
        lock (_gate)
        {
            var path = entry.Job.FinalPath;
            entry.Arrived = false;
            entry.HandingOver = false;
            entry.Job = entry.Job with
            {
                State = DownloadState.Failed,
                Failure = kind,
                Message = message,
                BytesPerSecond = 0,
                BytesDone = path is null ? 0 : SafePartialBytes(path),
            };
            Publish();
        }

        Save();
        Raise();
    }

    /// <summary>Progress from the transport: the numbers at once, the event at most twice a second, the file every 5 s.</summary>
    private sealed class Reporter(DownloadQueue queue, Entry entry) : IProgress<TransportProgress>
    {
        public void Report(TransportProgress value) => queue.OnProgress(entry, value);
    }

    private void OnProgress(Entry entry, TransportProgress value)
    {
        bool raise, save;
        lock (_gate)
        {
            if (entry.Job.State != DownloadState.Running || entry.Removing || !_entries.Contains(entry))
                return;

            entry.Job = entry.Job with
            {
                BytesDone = value.BytesDone,
                BytesTotal = value.BytesTotal ?? entry.Job.BytesTotal,
                BytesPerSecond = value.BytesPerSecond,
            };
            Publish();

            var now = _options.Clock.GetUtcNow();
            raise = now - _lastProgressEvent >= ProgressInterval;
            if (raise)
                _lastProgressEvent = now;

            save = now - _lastProgressSave >= ProgressSaveInterval;
            if (save)
                _lastProgressSave = now;
        }

        if (save)
            Save();

        if (raise)
            Progressed?.Invoke();
    }

    // ---------- helpers ----------

    /// <summary>The entry the page means; one being removed is out of reach.</summary>
    private Entry? Find(Guid id) => _entries.FirstOrDefault(e => e.Job.Id == id && !e.Removing);

    private DownloadJob Paused(DownloadJob job) => job with
    {
        State = DownloadState.Paused,
        BytesPerSecond = 0,
        BytesDone = job.FinalPath is { } path ? SafePartialBytes(path) : job.BytesDone,
    };

    private long SafePartialBytes(string path)
    {
        try
        {
            return _transport.PartialBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static void Cancel(CancellationTokenSource cancel)
    {
        try { cancel.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    private static void Validate(DownloadRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Key)) throw new ArgumentException("A download needs a key.", nameof(request));
        if (string.IsNullOrWhiteSpace(request.Url)) throw new ArgumentException("A download needs an address.", nameof(request));
        if (!Path.IsPathFullyQualified(request.TargetDirectory))
            throw new ArgumentException("A download needs a full folder path.", nameof(request));
    }

    /// <summary>The job as the pages see it: with the marks only the queue keeps.</summary>
    private static DownloadJob Shown(Entry e)
    {
        var open = e.ArrivalPending && e.Job.State == DownloadState.Done;
        return e.Job.HandOverOpen == open && e.Job.HandingOver == e.HandingOver
            ? e.Job
            : e.Job with { HandOverOpen = open, HandingOver = e.HandingOver };
    }

    /// <summary>A new snapshot for <see cref="Current"/>; under the lock. Counts a version for the file.</summary>
    private void Publish()
    {
        _current = new DownloadsSnapshot(
            [.. _entries.Select(Shown)],
            _allPaused, _notice);
        _version++;
    }

    /// <summary>Writes the list as it is now. A failed write keeps the old file; the next change writes again.</summary>
    private void Save()
    {
        DownloadsFile.Stored list;
        long version;
        lock (_gate)
        {
            if (!_writable)
                return;

            list = new DownloadsFile.Stored(DownloadsFile.Format, _allPaused, [.. _entries.Select(e => new DownloadsFile.StoredJob(e.Job, e.ArrivalPending, e.Arrived))]);
            version = _version;
        }

        lock (_fileGate)
        {
            if (version <= _written)
                return;

            try
            {
                _file.Write(list);
                _written = version;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Another program holds the file: the old list stays whole, and the next change writes it again.
            }
        }
    }

    /// <summary>The app closes: transfers stop and save their parts; the list keeps them running, so the next start goes on.</summary>
    public void Dispose()
    {
        List<CancellationTokenSource> cancels;
        lock (_gate)
        {
            if (_disposed)
                return;

            _disposed = true;
            cancels = [];
            foreach (var entry in _entries.Where(e => e.Cancel is not null))
            {
                entry.Stop = StopReason.Closing;
                cancels.Add(entry.Cancel!);
            }
        }

        cancels.ForEach(Cancel);
    }
}
