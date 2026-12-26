using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Downloads;

/// <summary>The queue's surroundings. Tests pass their own clock and free-space answer.</summary>
/// <param name="File">The list's file (<see cref="StudioPaths.DownloadsFile"/>).</param>
internal sealed record DownloadsOptions(string File)
{
    public TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>The free bytes of the drive a folder lies on; null when that cannot be read (it then does not block).</summary>
    public Func<string, long?> FreeSpace { get; init; } = DriveSpace.FreeBytes;

    /// <summary>
    /// Whether the drive or share a path lies on can be reached now (<see cref="DriveSpace.IsReachable"/>): a file that is not
    /// found on a drive that is not there is not "gone".
    /// </summary>
    public Func<string, bool> Reachable { get; init; } = DriveSpace.IsReachable;

    /// <summary>Called after each write of the list, with the file's path, while no other write can begin (tests copy it).</summary>
    public Action<string>? Saved { get; init; }

    /// <summary>Called right before each write of the list; an I/O exception from it fails that write (tests refuse saves).</summary>
    public Action<string>? BeforeSave { get; init; }

    /// <summary>
    /// The pause between two reads of a file that is there but another program holds (a virus scanner lets go a moment
    /// later): it is read up to <see cref="DownloadQueue.HeldReads"/> times before it counts as "not right now". Tests shorten it.
    /// </summary>
    public TimeSpan HeldFileRetry { get; init; } = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// The pause before a save of the list that was refused (another program holds the file) is tried again, and between two such
    /// tries, on <see cref="Clock"/>. Tests shorten it, or move the clock.
    /// </summary>
    public TimeSpan SaveRetry { get; init; } = TimeSpan.FromSeconds(1);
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
/// <para>
/// No file-system call is made while the lock is held: a LoRA folder on a sleeping network share would hold every window for
/// the length of a network timeout. What the disk says is read before the lock is taken or after it is let go, and applied
/// under it after checking that the job is still in the state that was assumed.
/// </para>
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
    private readonly DownloadLog _log;

    private readonly object _gate = new();
    private readonly List<Entry> _entries = [];

    // The removals under way, also after their job left the list: until a removal has ended, an add with its key waits. Each
    // removal owns its completion: a job that one removal gave up on can be removed again before the first has quite ended.
    private readonly List<Removal> _removals = [];

    private sealed record Removal(Entry Entry, TaskCompletionSource Done);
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

    // Under the file's lock (#102): the newest version whose save was refused, and whether a retry is at it. It is owed while it is
    // newer than what is written.
    private long _refused;
    private bool _savingAgain;

    // Cancelled when the queue is disposed: the retry then writes nothing more.
    private readonly CancellationTokenSource _closing = new();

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
        DownloadsOptions options,
        ILogger<DownloadQueue>? logger = null)
    {
        _log = new DownloadLog(logger ?? NullLogger<DownloadQueue>.Instance, options.Clock);
        _transport = transport;
        _settings = settings;
        _keys = keys;
        _handlers = [.. handlers];
        _options = options;
        _file = new DownloadsFile(options.File);
    }

    public event Action? Changed;

    public event Action? Progressed;

    /// <summary>Only ever copies memory and never waits for the lock: every render reads it.</summary>
    public DownloadsSnapshot Current => Volatile.Read(ref _current);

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
        /// Being removed: set under the lock in the step that registers the removal, and saved before its run is cancelled.
        /// From then on nothing starts, resumes, pauses or counts progress for it, and an add with its key waits for the
        /// removal to end. It is never set without a removal that really runs (<see cref="Removal"/>).
        /// </summary>
        public bool Removing { get; set; }

        /// <summary>A Resume met the job still unwinding from a pause: when the run ends it is queued, not paused.</summary>
        public bool GoOnAfterStop { get; set; }

        /// <summary>A transfer stopped like a pause because its removal could not be saved: it ends failed with this sentence.</summary>
        public string? StopMessage { get; set; }

        /// <summary>
        /// At the start: a file a kill may have left complete under the job's name (no part beside it) is being checked. The
        /// job is shown as being handed over meanwhile; <see cref="Before"/> is what it goes back to when the file is not its.
        /// </summary>
        public bool Verify { get; set; }

        public DownloadJob? Before { get; set; }

        /// <summary>
        /// The file at <c>FinalPath</c> is this job's, complete (and checked when a hash was known). Saved before the handler
        /// runs: a job with it never transfers or picks a name again; at the next start it goes straight to the handler.
        /// </summary>
        public bool Arrived { get; set; }

        /// <summary>Its handler is at work on the arrived file: no transfer, no slot, no pause; a removal waits for it.</summary>
        public bool HandingOver { get; set; }

        /// <summary>The running transfer in the log (#99); its first end is written, whoever says it.</summary>
        public LogStep? Step { get; set; }

        /// <summary>The log has said that its file cannot be reached; not again before it was. Under the lock.</summary>
        public bool IsSaidAway { get; set; }

        /// <summary>At the start: its file was looked for, whatever came of it.</summary>
        public TaskCompletionSource Looked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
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
        Disk("the list's file");
        var read = _file.Read();
        _log.Read(read.List.Jobs.Count, read.Notice);

        // What the disk says, read before the lock: removals to finish, what each part holds, files a kill left unmarked.
        List<Entry> loaded = [];
        foreach (var stored in read.List.Jobs)
        {
            var job = stored.Job;

            // Its removal had begun when Studio ended: it is finished now, and the job is never started or shown as a download.
            if (stored.Removing)
            {
                if (await FinishRemovalAtStartAsync(stored).ConfigureAwait(false) is not { } kept)
                    continue;

                loaded.Add(new Entry(kept));
                continue;
            }

            // Studio closed while it ran: it goes on from its part.
            if (job.State == DownloadState.Running)
                job = job with { State = DownloadState.Queued, BytesPerSecond = 0 };

            var arrived = stored.Arrived && job.State != DownloadState.Done && job.FinalPath is not null;
            if (arrived)
            {
                loaded.Add(new Entry(job with { State = DownloadState.Running, BytesPerSecond = 0 }) { Arrived = true, HandingOver = true });
            }
            else if (job.State != DownloadState.Done && job.FinalPath is { } path && MayBeItsOwnFile(job, path))
            {
                // Killed between the transfer's rename and the "arrived" save: the file is checked before anything starts.
                loaded.Add(new Entry(job with { State = DownloadState.Running, BytesPerSecond = 0 }) { Verify = true, Before = job, HandingOver = true });
            }
            else
            {
                if (job.State != DownloadState.Done && job.FinalPath is { } part)
                    job = job with { BytesDone = SafePartialBytes(part) };

                loaded.Add(new Entry(job, stored.ArrivalPending && job.State == DownloadState.Done));
            }
        }

        List<Entry> handOvers;
        lock (_gate)
        {
            _writable = read.Writable;
            _notice = read.Notice;
            _allPaused = read.List.AllPaused;
            _entries.AddRange(loaded);

            // A file that had arrived when Studio closed (the handler was still at work) is never downloaded again. Its run is
            // the hand-over (or the check of its file), made here, so a removal waits for it from the first moment on.
            handOvers = [.. _entries.Where(e => e.Arrived || e.Verify)];
            foreach (var entry in handOvers)
            {
                var each = entry;
                entry.Cold = new Task<Task>(() => each.Verify ? VerifyAtStartAsync(each) : ArrivedAtStartAsync(each));
                entry.Run = entry.Cold.Unwrap();
            }

            Publish();
        }

        Save();
        Raise();
        foreach (var entry in handOvers)
            entry.Cold!.Start(TaskScheduler.Default);

        // What cannot be reached is said in one line, when all of them were looked for.
        var looked = Task.WhenAll(handOvers.Where(e => e.Arrived).Select(e => e.Looked.Task));
        _ = Task.Run(async () =>
        {
            await RetryAllOpenAsync().ConfigureAwait(false);
            await looked.ConfigureAwait(false);
            SayAway();
        });
        await PumpAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// A job whose removal had begun: its part goes, and it is forgotten (null). A done or arrived job has no part, so
    /// forgetting it is the whole removal. A part that cannot go leaves the job as it would at runtime: failed with the
    /// sentence, nothing running, the mark off.
    /// </summary>
    private async Task<DownloadJob?> FinishRemovalAtStartAsync(DownloadsFile.StoredJob stored)
    {
        var job = stored.Job;
        if (job.State == DownloadState.Done || stored.Arrived || job.FinalPath is not { } part)
            return null;

        if (await DeletePartialAsync(part).ConfigureAwait(false) is not { } reason)
            return null;

        return job with
        {
            State = DownloadState.Failed,
            Failure = DownloadFailureKind.Other,
            BytesPerSecond = 0,
            BytesDone = SafePartialBytes(part),
            Message = NotDeleted(reason),
        };
    }

    private static string NotDeleted(string reason) =>
        $"The download was stopped, but what had arrived could not be deleted: {reason} \"Remove\" tries again.";

    /// <summary>
    /// A file sits under the job's name with no unfinished part (<c>.part</c>) beside it, and the request names what tells it
    /// apart from a stranger's file (its SHA-256 or its size): it may be the job's own, complete. A lone state file
    /// (<c>.part.json</c>) does not rule that out: the transport renames the part first and deletes its state after, so a kill
    /// between the two leaves exactly that. Read before the lock.
    /// </summary>
    private bool MayBeItsOwnFile(DownloadJob job, string path)
    {
        if (string.IsNullOrWhiteSpace(job.Request.Sha256) && job.Request.SizeBytes is null)
            return false;

        Disk("whether a job's file is there");
        try
        {
            return File.Exists(path) && !File.Exists(path + ".part");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>
    /// At the start: the file under the job's name is its own when its SHA-256 is the request's (when the request has one),
    /// else when its size is the request's. Then it arrived (marked, handed over, done). The same three answers as every
    /// other look at a job's file: one that cannot be read right now (another program holds it, its drive is away) fails
    /// the job with that sentence and keeps its name, so "Try again" and the next start look again; it is never taken for a
    /// stranger's file and fetched a second time. Else the job goes back to what it was.
    /// </summary>
    private async Task VerifyAtStartAsync(Entry entry)
    {
        var before = entry.Before!;
        var path = before.FinalPath!;
        var sha = string.IsNullOrWhiteSpace(before.Request.Sha256) ? null : before.Request.Sha256.Trim();

        var (check, sentence) = await CheckFileAsync(path, before.Request.SizeBytes, sha).ConfigureAwait(false);
        if (check == FileCheck.NotNow)
        {
            var kept = SafePartialBytes(path);
            lock (_gate)
            {
                entry.Verify = false;
                entry.HandingOver = false;
                entry.Before = null;
                entry.Job = before with
                {
                    State = DownloadState.Failed,
                    Failure = DownloadFailureKind.Other,
                    BytesPerSecond = 0,
                    BytesDone = kept,
                    Message = sentence,
                };
                Publish();
            }

            _log.Failed(null, before, DownloadFailureKind.Other, sentence ?? InUse(path), null);
            Save();
            Raise();
            return;
        }

        if (check == FileCheck.Own)
        {
            // The state file a kill left between the transport's rename and its state delete goes now: the file is complete.
            DeleteLeftoverState(path);
            lock (_gate)
                entry.Verify = false;

            await FinishAsync(entry, path, sha).ConfigureAwait(false);
            return;
        }

        // Not its own (or not provably): as before, it is kept, and the transfer picks another name for the job.
        var bytes = SafePartialBytes(path);
        lock (_gate)
        {
            entry.Verify = false;
            entry.HandingOver = false;
            entry.Before = null;
            entry.Job = before with { BytesDone = bytes };
            Publish();
        }

        Save();
        Raise();
    }

    /// <summary>
    /// Done jobs whose hand-over is open are handed over once more, one after the other: at the start, and when the host says
    /// the handler's target is ready (Studio's library opened).
    /// </summary>
    public async Task RetryOpenArrivalsAsync()
    {
        await RetryAllOpenAsync().ConfigureAwait(false);
        SayAway();
    }

    // The files that were found out of reach and are not said yet. Under the lock.
    private readonly List<(DownloadJob Job, string Sentence)> _away = [];

    /// <summary>Under the lock: a file that cannot be reached is one for the next <see cref="SayAway"/>, unless the log has it.</summary>
    private void NoteAway(Entry entry, DownloadJob job, string sentence)
    {
        if (entry.IsSaidAway) return;

        entry.IsSaidAway = true;
        _away.Add((job, sentence));
    }

    private void SayAway()
    {
        List<(DownloadJob, string)> away;
        lock (_gate)
        {
            away = [.. _away];
            _away.Clear();
        }

        _log.Away(away);
    }

    private async Task RetryAllOpenAsync()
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

        if (entry is null) return;

        await RetryAsync(entry).ConfigureAwait(false);
        SayAway();
    }

    private readonly SemaphoreSlim _retrying = new(1, 1);

    /// <summary>
    /// One hand-over again, one at a time (the start, the library opening and a click may meet). It is the job's run while it
    /// lasts (<see cref="Entry.HandingOver"/>, <see cref="Entry.Run"/>), so a removal waits for it as for any hand-over.
    /// </summary>
    private async Task RetryAsync(Entry entry)
    {
        await _retrying.WaitAsync().ConfigureAwait(false);
        var run = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            DownloadJob job;
            lock (_gate)
            {
                if (!entry.ArrivalPending || entry.Removing || !_entries.Contains(entry))
                    return;

                // From here on a removal waits for this hand-over: the file is never forgotten while the handler adds it,
                // nor handed over a second time by an add of the same key meanwhile.
                job = entry.Job;
                entry.HandingOver = true;
                entry.Run = run.Task;
            }

            // Only the job's own file is handed over: a file another download put under its name never gets its details. The
            // answer, and the sentence for it, are read off the lock.
            var (check, sentence) = job.FinalPath is { } path ? await CheckFileAsync(job, path).ConfigureAwait(false) : (FileCheck.NotOwn, null);
            if (check != FileCheck.Own)
            {
                // Not there right now (a drive or share that mounts later, a file another program holds a moment): the
                // hand-over stays open and is tried again. A file that is gone or not its own can never succeed: it closes.
                lock (_gate)
                {
                    if (!_entries.Contains(entry) || !entry.ArrivalPending)
                        return;

                    entry.Job = check == FileCheck.NotNow
                        ? entry.Job with { Message = sentence }
                        : entry.Job with { Message = $"The file is no longer there: {job.FinalPath}", Request = entry.Job.Request with { Payload = null } };
                    entry.ArrivalPending = check == FileCheck.NotNow;
                    if (check == FileCheck.NotNow) NoteAway(entry, job, sentence ?? InUse(job.FinalPath!));
                    Publish();
                }

                if (check == FileCheck.NotOwn) _log.HandedOver(job, "The file is no longer there.");
                Save();
                Raise();
                return;
            }

            lock (_gate)
                entry.IsSaidAway = false;

            var (message, stillPending) = await ArriveAsync(job, job.FinalPath!, job.FileSha256).ConfigureAwait(false);
            _log.HandedOver(job, message);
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
            lock (_gate)
            {
                if (ReferenceEquals(entry.Run, run.Task))
                {
                    entry.HandingOver = false;
                    entry.Run = null;
                }
            }

            run.TrySetResult();
            _retrying.Release();
        }
    }

    /// <summary>The payload stays only while the hand-over is open: the handler needs it then, never after.</summary>
    private static DownloadRequest WithoutPayloadWhenHandedOver(Entry entry) =>
        entry.ArrivalPending ? entry.Job.Request : entry.Job.Request with { Payload = null };

    /// <summary>
    /// The handler again for a file that had arrived (it is idempotent). A file that went meanwhile, or that is not the one
    /// the job left (another size or hash), is said so; one on a drive that is not there right now keeps its hand-over open.
    /// </summary>
    private async Task ArrivedAtStartAsync(Entry entry)
    {
        DownloadJob job;
        lock (_gate)
            job = entry.Job;

        var path = job.FinalPath!;
        FileCheck check;
        string? message;
        try
        {
            (check, message) = await CheckFileAsync(job, path).ConfigureAwait(false);
            if (check == FileCheck.NotNow)
            {
                lock (_gate)
                    NoteAway(entry, job, message ?? InUse(path));
            }
        }
        finally
        {
            entry.Looked.TrySetResult();
        }

        if (check == FileCheck.Own)
        {
            // Only a hash that was checked is passed on and recorded (the one recorded at the arrival).
            await FinishAsync(entry, path, job.FileSha256).ConfigureAwait(false);
            return;
        }

        if (check == FileCheck.NotNow)
        {
            // Done, with its hand-over open: it is tried again like every open hand-over (library ready, the button, the
            // next start), and never downloaded again.
            lock (_gate)
            {
                entry.Arrived = false;
                entry.HandingOver = false;
                entry.ArrivalPending = true;
                entry.Job = entry.Job with
                {
                    State = DownloadState.Done,
                    BytesPerSecond = 0,
                    Failure = DownloadFailureKind.None,
                    Message = message,
                    FinishedAt = entry.Job.FinishedAt ?? _options.Clock.GetUtcNow(),
                };
                Publish();
            }

            Save();
            Raise();
            return;
        }

        Fail(entry, DownloadFailureKind.Other, $"The file was there and is gone: {path}");
    }

    /// <summary>What a look at a job's file found.</summary>
    private enum FileCheck
    {
        /// <summary>The file the job left: there, of its size, with its hash when one was recorded.</summary>
        Own,

        /// <summary>Not there on a drive that is, or another file (another size or hash).</summary>
        NotOwn,

        /// <summary>Cannot be told right now: its drive or share is not there, or another program holds the file.</summary>
        NotNow,
    }

    /// <summary>
    /// Whether the file at the path is the one the job left there, with the sentence for "not right now". Three answers, not
    /// two: a file that is there is never called gone because it could not be read a moment. Reads the disk: never under the lock.
    /// </summary>
    private Task<(FileCheck Check, string? Sentence)> CheckFileAsync(DownloadJob job, string path, CancellationToken ct = default) =>
        CheckFileAsync(path, job.FileSize, job.FileSha256, ct);

    /// <summary>
    /// The same three answers for a file that must have this size and this SHA-256 (each only when known). A file that is
    /// there but cannot be read (a virus scanner holds it a moment) is read again, <see cref="HeldReads"/> times
    /// <see cref="DownloadsOptions.HeldFileRetry"/> apart, before it is "not right now"; a drive that is away is answered at once.
    /// </summary>
    private async Task<(FileCheck Check, string? Sentence)> CheckFileAsync(string path, long? expectedSize, string? expectedSha256, CancellationToken ct = default)
    {
        for (var read = 1; ; read++)
        {
            var answer = await CheckFileOnceAsync(path, expectedSize, expectedSha256, ct).ConfigureAwait(false);
            var held = answer.Check == FileCheck.NotNow && answer.Sentence is not null && answer.Sentence.StartsWith(InUseText, StringComparison.Ordinal);
            if (!held || read >= HeldReads)
                return answer;

            await Task.Delay(_options.HeldFileRetry, ct).ConfigureAwait(false);
        }
    }

    private async Task<(FileCheck Check, string? Sentence)> CheckFileOnceAsync(string path, long? expectedSize, string? expectedSha256, CancellationToken ct)
    {
        Disk("the job's file");
        if (SizeOf(path) is not { } size)
            return NotRead(path);

        if (expectedSize is { } left && left != size)
            return (FileCheck.NotOwn, null);

        if (string.IsNullOrWhiteSpace(expectedSha256))
            return (FileCheck.Own, null);

        // The same answer as for the size (#109): the hash of a large file takes seconds to read, and a drive that drops out
        // meanwhile leaves no file to find. Called gone here, the done job was forgotten and the file fetched again.
        Disk("a file's hash");
        if (await CollisionPolicy.HashOfAsync(path, ct).ConfigureAwait(false) is not { } hash)
            return NotRead(path);

        return string.Equals(hash, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase) ? (FileCheck.Own, null) : (FileCheck.NotOwn, null);
    }

    /// <summary>
    /// The answer for a file whose size or hash could not be read: there but held by another program, not there on a drive that
    /// is (gone), or not there because its drive is not. Whichever look misses the file asks all three.
    /// </summary>
    /// <remarks>
    /// The file is asked for once more after its drive said it is there (review round 1 of #109): a drive that comes back between
    /// the two questions said "not there" and then "the drive is there". Only "not there, drive there, still not there" is gone. A
    /// file that is there by then is answered like a held one, which <see cref="CheckFileAsync(string, long?, string?, CancellationToken)"/>
    /// reads again. It narrows the gap and does not close it: a drive that drops out once more before the last question is still
    /// "gone" (review round 2), and no number of looks would change that.
    /// </remarks>
    private (FileCheck Check, string? Sentence) NotRead(string path)
    {
        if (FileExists(path))
            return (FileCheck.NotNow, InUse(path));

        if (!Reachable(path))
            return (FileCheck.NotNow, DriveMissing(path));

        return FileExists(path) ? (FileCheck.NotNow, InUse(path)) : (FileCheck.NotOwn, null);
    }

    /// <summary>A lone <c>.part.json</c> beside a file that is complete and the job's own: the transport's delete takes it.</summary>
    private void DeleteLeftoverState(string path)
    {
        Disk("a leftover state file");
        try
        {
            if (File.Exists(path + ".part.json") && !File.Exists(path + ".part"))
                _transport.DeletePartial(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // It stays; the next check of this name treats it the same way.
        }
    }

    private const string InUseText = "The file is in use by another program right now: ";
    private const string DriveMissingText = "The drive is not there right now: ";

    private static string InUse(string path) => InUseText + path;

    /// <summary>The sentence for a drive or share that is not there; asks the disk (junctions), so never under the lock.</summary>
    private string DriveMissing(string path)
    {
        Disk("the root of a drive");
        return DriveMissingText + DriveSpace.RootOf(path);
    }

    /// <summary>Whether a job's message is one of the "not right now" sentences (its file's drive away, or the file held).</summary>
    private static bool SaysNotNow(string? message) =>
        message is not null
        && (message.StartsWith(InUseText, StringComparison.Ordinal) || message.StartsWith(DriveMissingText, StringComparison.Ordinal));

    /// <summary>The file's size; null when it is not there or cannot be read.</summary>
    private long? SizeOf(string path)
    {
        Disk("a file's size");
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? info.Length : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private bool FileExists(string path)
    {
        Disk("whether a file is there");
        try
        {
            return File.Exists(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private bool Reachable(string path)
    {
        Disk("whether a drive is there");
        return _options.Reachable(path);
    }

    /// <summary>
    /// Set by the tests for the whole test project: called when the queue is about to ask the disk (or a seam that may) while
    /// it holds its lock. A sleeping network share would then hold every window for the length of a network timeout.
    /// </summary>
    internal static Action<string>? WhenDiskUnderLock { get; set; }

    /// <summary>Every question to the disk, the network or the settings store goes through here first.</summary>
    private void Disk(string what)
    {
        if (WhenDiskUnderLock is { } report && Monitor.IsEntered(_gate))
            report(what);
    }

    // ---------- the page's calls ----------

    public async Task<IReadOnlyList<DownloadJob>> AddAsync(IReadOnlyList<DownloadRequest> requests, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(requests);
        foreach (var request in requests)
            Validate(request);

        await StartAsync(CancellationToken.None).WaitAsync(ct).ConfigureAwait(false);

        var keys = requests.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        List<DownloadJob>? answer = null;
        List<Entry> handOverAgain = [];
        List<DownloadJob> added = [];
        while (answer is null)
        {
            // Whether the done jobs with these keys still have their files: read before the lock.
            var files = await DoneFilesAsync(keys, ct).ConfigureAwait(false);

            Task[] removals;
            lock (_gate)
            {
                // One step: "is one of these keys being removed?" and "add the jobs". A removal that began elsewhere cannot land
                // between the two, so there are never two jobs with one key. While one runs, the add waits for it, then the
                // same-key rule applies to what came of it (gone: a new job; failed: that job again).
                removals = [.. _removals.Where(r => keys.Contains(r.Entry.Job.Request.Key)).Select(r => r.Done.Task)];
                if (removals.Length == 0 && Knows(files, keys))
                {
                    answer = new List<DownloadJob>(requests.Count);
                    foreach (var request in requests)
                        answer.Add(AddOne(request, files, handOverAgain, added));

                    Publish();
                }
            }

            // Only the removal that really runs is waited for, and the caller's token ends the wait.
            if (removals.Length > 0)
                await Task.WhenAll(removals).WaitAsync(ct).ConfigureAwait(false);

            if (answer is null)
                ct.ThrowIfCancellationRequested();
        }

        _log.Added(added);
        Save();
        Raise();

        // A done job whose hand-over is open, asked for again: its file goes to the handler once more.
        foreach (var entry in handOverAgain)
        {
            _ = Task.Run(async () =>
            {
                await RetryAsync(entry).ConfigureAwait(false);
                SayAway();
            });
        }

        await PumpAsync().ConfigureAwait(false);
        return answer;
    }

    /// <summary>Whether the done jobs with these keys still have their own files (path and size), read from the disk.</summary>
    /// <summary>What the disk said about a done job's file, and the sentence when it could not tell right now.</summary>
    private sealed record DoneFile(string Path, FileCheck Check, string? Sentence);

    /// <summary>
    /// Whether the done jobs with these keys still have their own files, read from the disk off the lock: the size it left,
    /// and the hash when one was recorded (two versions of a LoRA often have the same size).
    /// </summary>
    private async Task<Dictionary<Entry, DoneFile>> DoneFilesAsync(HashSet<string> keys, CancellationToken ct)
    {
        List<(Entry Entry, DownloadJob Job)> done;
        lock (_gate)
        {
            done = [.. _entries
                .Where(e => !e.Removing && e.Job.State == DownloadState.Done && e.Job.FinalPath is not null && keys.Contains(e.Job.Request.Key))
                .Select(e => (e, e.Job))];
        }

        var files = new Dictionary<Entry, DoneFile>();
        foreach (var (entry, job) in done)
        {
            var (check, sentence) = await CheckFileAsync(job, job.FinalPath!, ct).ConfigureAwait(false);
            files[entry] = new DoneFile(job.FinalPath!, check, sentence);
        }

        return files;
    }

    /// <summary>Under the lock: every done job with these keys was looked at on the disk (it may have become done since).</summary>
    private bool Knows(Dictionary<Entry, DoneFile> files, HashSet<string> keys) =>
        _entries.Where(e => !e.Removing && e.Job.State == DownloadState.Done && e.Job.FinalPath is not null && keys.Contains(e.Job.Request.Key))
            .All(e => files.TryGetValue(e, out var file) && string.Equals(file.Path, e.Job.FinalPath, StringComparison.Ordinal));

    /// <summary>The same-key rule, under the lock, on what the disk said before it.</summary>
    private DownloadJob AddOne(DownloadRequest request, Dictionary<Entry, DoneFile> files, List<Entry> handOverAgain, List<DownloadJob> added)
    {
        var existing = _entries.FirstOrDefault(e => e.Job.Request.Key == request.Key && !e.Removing);
        if (existing is not null)
        {
            switch (existing.Job.State)
            {
                case DownloadState.Queued or DownloadState.Running or DownloadState.Paused:
                    return Shown(existing);

                case DownloadState.Failed:
                    existing.Job = existing.Job with { State = DownloadState.Queued, Failure = DownloadFailureKind.None, Message = null };
                    added.Add(existing.Job);
                    return Shown(existing);

                // Its own file is still there (the size and hash it left): the done job is the answer. Its hand-over, when
                // open, is tried again, as "Add it to the library" does (and says what came of it). A handed-over job's
                // "not right now" sentence from an earlier add goes: the file is back.
                case DownloadState.Done when files.TryGetValue(existing, out var file) && file.Check == FileCheck.Own:
                    if (existing.ArrivalPending && !handOverAgain.Contains(existing))
                        handOverAgain.Add(existing);
                    else if (!existing.ArrivalPending && SaysNotNow(existing.Job.Message))
                        existing.Job = existing.Job with { Message = null };
                    return Shown(existing);

                // Its drive is not there right now, or another program holds the file: not gone. The done job stays, with
                // its hand-over and payload, and says why.
                case DownloadState.Done when files.TryGetValue(existing, out var away) && away.Check == FileCheck.NotNow:
                    existing.Job = existing.Job with { Message = away.Sentence };
                    return Shown(existing);

                default:
                    // Done, but its file is gone or another file lies under its name: it is downloaded again, as a new job.
                    _entries.Remove(existing);
                    break;
            }
        }

        var job = new DownloadJob(
            Guid.NewGuid(), request, DownloadState.Queued, 0, request.SizeBytes, 0, DownloadFailureKind.None, null, null,
            _options.Clock.GetUtcNow(), null);
        _entries.Add(new Entry(job));
        added.Add(job);
        return job;
    }

    public void Pause(Guid id)
    {
        CancellationTokenSource? cancel = null;
        DownloadJob job;
        lock (_gate)
        {
            if (Find(id) is not { } entry)
                return;

            job = entry.Job;
            if (entry.Job.State == DownloadState.Running && !entry.HandingOver)
            {
                // The intent counts a version: the list says "paused" from now on (see Save), also when Studio closes
                // before the transfer has stopped.
                entry.Stop = StopReason.Pause;
                entry.GoOnAfterStop = false;
                cancel = entry.Cancel;
                Publish();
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

        _log.Paused(job);

        // Saved before the transfer is stopped, as a removal is.
        Save();
        if (cancel is not null)
        {
            Cancel(cancel);
            return;
        }

        Raise();
    }

    public void Resume(Guid id)
    {
        DownloadJob job;
        lock (_gate)
        {
            if (Find(id) is not { } entry)
                return;

            job = entry.Job;

            // Still unwinding from a pause a moment ago: it goes on when the run has ended (and the list says "running" again).
            if (entry.Job.State == DownloadState.Running && entry.Stop == StopReason.Pause && !entry.HandingOver)
            {
                entry.GoOnAfterStop = true;
                Publish();
            }
            else if (entry.Job.State is not (DownloadState.Paused or DownloadState.Failed))
            {
                return;
            }
            else
            {
                entry.Arrived = false;
                entry.Job = entry.Job with { State = DownloadState.Queued, Failure = DownloadFailureKind.None, Message = null };
                Publish();
            }
        }

        _log.Resumed(job);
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

        _log.AllPaused();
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

        _log.AllResumed();
        Save();
        Raise();
        _ = PumpAsync();
    }

    /// <summary>
    /// Once begun, a removal always runs to its end in the background; the caller's token only ends the caller's waiting.
    /// </summary>
    public async Task RemoveAsync(Guid id, CancellationToken ct = default)
    {
        Removal? removal;
        var begun = false;
        lock (_gate)
        {
            if (Find(id) is { } entry)
            {
                // One step: the mark and the registered removal. From here on the pump never starts it, nothing resumes it,
                // and an add with its key waits for the removal. The mark counts a version, so the save below writes it.
                entry.Removing = true;
                removal = new Removal(entry, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
                _removals.Add(removal);
                Publish();
                begun = true;
            }
            else
            {
                // Being removed already (a second click): the caller is answered when that removal has ended, whatever came
                // of it, never before.
                removal = _removals.LastOrDefault(r => r.Entry.Job.Id == id);
            }
        }

        if (removal is null)
            return;

        if (begun)
            _ = Task.Run(() => RemoveInBackgroundAsync(removal));

        await removal.Done.Task.WaitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>The removal, whatever the caller does meanwhile; it never leaves the mark behind without a removal that runs.</summary>
    private async Task RemoveInBackgroundAsync(Removal removal)
    {
        var entry = removal.Entry;
        try
        {
            await RemoveCoreAsync(entry).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Not expected (every step catches its own failures); should it happen, the job stays, failed and saying why.
            lock (_gate)
            {
                if (_entries.Contains(entry) && entry.Removing)
                {
                    entry.Removing = false;
                    entry.Job = entry.Job with { State = DownloadState.Failed, Failure = DownloadFailureKind.Other, BytesPerSecond = 0, Message = DownloadFailure.Text(DownloadFailureKind.Other, DownloadAuth.None, ex.Message) };
                    Publish();
                }
            }

            _log.NotRemoved(entry.Job, "It ended unexpectedly.", ex);
            Save();
            Raise();
        }
        finally
        {
            lock (_gate)
                _removals.Remove(removal);

            removal.Done.TrySetResult();
        }
    }

    private async Task RemoveCoreAsync(Entry entry)
    {
        // 1. The intent to remove reaches the disk before anything is stopped or deleted: Studio ending from here on (a kill, a
        //    crash, a power cut, quitting) finishes the removal at the next start instead of downloading the file again.
        if (Save() is { } unsaved)
        {
            await RefuseRemovalAsync(entry, unsaved).ConfigureAwait(false);
            return;
        }

        // 2. Its run stops: a transfer is cancelled (it saves what it has before it gives up); a hand-over is waited for.
        Task? run = null;
        CancellationTokenSource? cancel = null;
        lock (_gate)
        {
            if (entry.Run is { IsCompleted: false } running)
            {
                entry.Stop = StopReason.Remove;
                cancel = entry.Cancel;
                run = running;
            }
        }

        if (cancel is not null)
            Cancel(cancel);

        if (run is not null)
        {
            try { await run.ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { }
        }

        string? part;
        lock (_gate)
        {
            if (!_entries.Contains(entry))
                return;

            part = entry.Job.State != DownloadState.Done ? entry.Job.FinalPath : null;
        }

        // 3. The part goes first; the job only when it did. One that cannot go stays in the list and says so, in its place,
        //    so nothing is left behind unseen.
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
                    Message = NotDeleted(reason),
                };
            }

            Publish();
        }

        // 4. The list without the job: a save like any other (#102). The mark on the disk has made the removal certain, so the job is
        //    gone whatever comes of this save: a refused one is tried again, and a Studio that ends before starts from the mark.
        Save();
        if (reason is null)
            _log.Removed(entry.Job);
        else
            _log.NotRemoved(entry.Job, NotDeleted(reason));

        Raise();
    }

    /// <summary>
    /// The removal's mark could not be saved: nothing is removed, because a kill would then bring the download back from zero.
    /// The job stays and says so; a transfer stops as a pause would (its part kept) and ends failed with the sentence.
    /// </summary>
    private async Task RefuseRemovalAsync(Entry entry, string why)
    {
        var sentence = $"It could not be removed: the list of downloads could not be saved: {why} \"Remove\" tries again.";
        _log.NotRemoved(entry.Job, sentence);
        CancellationTokenSource? cancel = null;
        Task? handOver = null;
        lock (_gate)
        {
            entry.Removing = false;
            if (entry.HandingOver)
            {
                handOver = entry.Run;
            }
            else if (entry.Job.State == DownloadState.Running && entry.Cancel is { } running)
            {
                entry.Stop = StopReason.Pause;
                entry.GoOnAfterStop = false;
                entry.StopMessage = sentence;
                cancel = running;
            }
            else if (entry.Job.State == DownloadState.Done)
            {
                entry.Job = entry.Job with { Message = sentence };
            }
            else if (entry.Job.State != DownloadState.Running)
            {
                entry.Job = entry.Job with { State = DownloadState.Failed, Failure = DownloadFailureKind.Other, BytesPerSecond = 0, Message = sentence };
            }

            Publish();
        }

        // The run's end saves and raises.
        if (cancel is not null)
        {
            Cancel(cancel);
            return;
        }

        if (handOver is not null)
        {
            try { await handOver.ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { }

            lock (_gate)
            {
                if (entry.Job.State == DownloadState.Done)
                    entry.Job = entry.Job with { Message = sentence };
                Publish();
            }
        }

        Save();
        Raise();
    }

    /// <summary>
    /// Deletes a part. The transport refuses while its own transfer of the file still unwinds (a moment after the cancel),
    /// and another program may hold it: tried again for about two seconds. Null when it went, else why not.
    /// </summary>
    private async Task<string?> DeletePartialAsync(string part)
    {
        for (var attempt = 1; ; attempt++)
        {
            Disk("a part's delete");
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

    /// <summary>How often a file that is there but held by another program is read before it counts as "not right now".</summary>
    internal const int HeldReads = CollisionPolicy.HeldReads;
    private static readonly TimeSpan DeleteRetry = TimeSpan.FromMilliseconds(200);

    public Task ClearFinishedAsync(CancellationToken ct = default)
    {
        List<DownloadJob> cleared;
        lock (_gate)
        {
            // A job whose file is not handed over yet stays: forgetting it would leave its file out of the library for good.
            static bool IsOver(Entry e) => e.Job.State == DownloadState.Done && !e.ArrivalPending;
            cleared = [.. _entries.Where(IsOver).Select(e => e.Job)];
            if (_entries.RemoveAll(IsOver) == 0)
                return Task.CompletedTask;

            Publish();
        }

        _log.Cleared(cleared);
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
                entry.StopMessage = null;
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

        foreach (var entry in started)
            entry.Step = _log.Started(entry.Job);

        Save();
        Changed?.Invoke();
        foreach (var entry in started)
            entry.Cold!.Start(TaskScheduler.Default);
    }

    private async Task<int> LimitAsync()
    {
        Disk("the settings");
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
            entry.Step?.Stopped();

            // What the part holds now (the transfer saved it before it gave up), read before the lock.
            var (path, bytes) = PartOf(entry);
            StopReason stop;
            lock (_gate)
            {
                stop = entry.Stop;
                if (stop == StopReason.Pause)
                {
                    var job = WithPart(entry.Job, path, bytes);

                    // A removal that could not be saved stopped it: failed, saying so. A Resume came while it unwound:
                    // queued again, not paused.
                    entry.Job = entry.StopMessage is { } message
                        ? job with { State = DownloadState.Failed, Failure = DownloadFailureKind.Other, BytesPerSecond = 0, Message = message }
                        : entry.GoOnAfterStop && !entry.Removing
                            ? job with { State = DownloadState.Queued, BytesPerSecond = 0 }
                            : Paused(job);
                    entry.GoOnAfterStop = false;
                    entry.StopMessage = null;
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
            Fail(entry, DownloadFailureKind.Other, DownloadFailure.Text(DownloadFailureKind.Other, entry.Job.Request.Auth, ex.Message), ex);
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
        Disk("the download's folder");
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
            // Its hash was just compared with the request's: a checked hash. A state file a kill left beside it goes.
            DeleteLeftoverState(target.TargetPath);
            await FinishAsync(entry, target.TargetPath, request.Sha256).ConfigureAwait(false);
            return;
        }

        var destination = target.TargetPath;

        // 3. The room: what is still to come plus a reserve. A drive whose free space cannot be read does not block.
        var toCome = Math.Max(0, (job.BytesTotal ?? request.SizeBytes ?? 0) - SafePartialBytes(destination));
        if (Free(folder) is { } free && free < toCome + DownloadFailure.Reserve)
        {
            Fail(entry, DownloadFailureKind.NoSpace, DownloadFailure.NoSpace(DriveOf(folder), toCome + DownloadFailure.Reserve, free));
            return;
        }

        // 4. The key, read now: one saved after the job was added is used, and none is ever kept with the job.
        var key = await KeyAsync(request.Auth, ct).ConfigureAwait(false);

        // 5. The bytes.
        Disk("the transport");
        var result = await _transport.FetchAsync(
            new TransportRequest(request.Url, destination, request.Title, key, string.IsNullOrWhiteSpace(request.Sha256) ? null : request.Sha256.Trim()),
            new Reporter(this, entry),
            ct).ConfigureAwait(false);

        switch (result.Outcome)
        {
            case TransportOutcome.Completed:
                // Only the hash the transfer really checked is recorded: a request's text it did not check (not 64 hex digits)
                // would make every later check of the file fail.
                await FinishAsync(entry, result.FilePath ?? destination, result.Sha256).ConfigureAwait(false);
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
        Disk("the folder after a failure");
        if (!Directory.Exists(folder))
            return (DownloadFailureKind.FolderUnusable, DownloadFailure.FolderUnusable(folder));

        if (Free(folder) is { } free && free < DownloadFailure.Reserve)
            return (DownloadFailureKind.NoSpace, DownloadFailure.NoSpace(DriveOf(folder), toCome + DownloadFailure.Reserve, free));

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
        if (job.FinalPath is { } chosen && !FileExists(chosen))
            return new CollisionResolution(chosen, false);

        // A file under its stored name with no unfinished part beside it may be its own, complete (a kill in the transport's
        // rename window, the job failed meanwhile): it is recognised by the start's rule, its hash, else its size. A request
        // with neither has nothing to recognise it by, and the collision rule decides as before.
        var sha = string.IsNullOrWhiteSpace(job.Request.Sha256) ? null : job.Request.Sha256.Trim();
        if (job.FinalPath is { } stored && (sha is not null || job.Request.SizeBytes is not null) && !FileExists(stored + ".part"))
        {
            var (check, sentence) = await CheckFileAsync(stored, job.Request.SizeBytes, sha, ct).ConfigureAwait(false);
            if (check == FileCheck.Own)
                return new CollisionResolution(stored, true);

            if (check == FileCheck.NotNow)
            {
                Fail(entry, DownloadFailureKind.Other, sentence ?? InUse(stored));
                return null;
            }
        }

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
        CollisionResolution resolution;
        try
        {
            HashSet<string> reserved;
            lock (_gate)
            {
                reserved = new HashSet<string>(
                    _entries.Where(e => e != entry && e.Job.State != DownloadState.Done && e.Job.FinalPath is not null).Select(e => e.Job.FinalPath!),
                    StringComparer.OrdinalIgnoreCase);
            }

            // The job's own stored name may hold its complete file with the state file a kill left beside it.
            Disk("the names in the folder");
            resolution = await CollisionPolicy.ResolveAsync(
                    folder, safe, job.Request.CollisionSuffix, job.Request.Sha256, reserved.Contains, ct, job.FinalPath, _options.HeldFileRetry)
                .ConfigureAwait(false);

            if (!resolution.InUse)
            {
                // The name changed (the old one was taken meanwhile): the old part goes, or it would stay for good.
                if (job.FinalPath is { } old && !string.Equals(old, resolution.TargetPath, StringComparison.OrdinalIgnoreCase))
                {
                    Disk("an old part's delete");
                    try { _transport.DeletePartial(old); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }

                lock (_gate)
                {
                    entry.Job = entry.Job with { FinalPath = resolution.TargetPath };
                    Publish();
                }

                Save();
            }
        }
        finally
        {
            _naming.Release();
        }

        // Its own name holds a file another program has open: not right now. It keeps the name; "Try again" looks again.
        if (resolution.InUse)
        {
            Fail(entry, DownloadFailureKind.Other, InUse(resolution.TargetPath));
            return null;
        }

        return resolution;
    }

    private async Task<string?> KeyAsync(DownloadAuth auth, CancellationToken ct)
    {
        Disk("the keys");
        return await KeyCoreAsync(auth, ct).ConfigureAwait(false);
    }

    /// <summary>What the transport needs from outside: the free bytes of the folder's drive (a seam; asks Windows).</summary>
    private long? Free(string folder)
    {
        Disk("the free space");
        return _options.FreeSpace(folder);
    }

    /// <summary>The drive a sentence names ("D:"): asks the disk (junctions followed), so never under the lock.</summary>
    private string DriveOf(string folder)
    {
        Disk("the drive of a folder");
        return DownloadFailure.DriveOf(folder);
    }

    private async Task<string?> KeyCoreAsync(DownloadAuth auth, CancellationToken ct) => auth switch
    {
        DownloadAuth.Civitai => await _keys.GetAsync(ApiKeyKind.Civitai, ct).ConfigureAwait(false),
        DownloadAuth.HuggingFace => await _keys.GetAsync(ApiKeyKind.HuggingFace, ct).ConfigureAwait(false),
        _ => null,
    };

    /// <summary>The file is at its final place: the handler runs, then the job is done whatever it answered.</summary>
    private async Task FinishAsync(Entry entry, string finalPath, string? sha256)
    {
        // What the job leaves on the disk, so it is tied to this file and not only to its path: the size, and the hash when
        // one was checked. Read before the lock.
        var size = SizeOf(finalPath);
        var sha = string.IsNullOrWhiteSpace(sha256) ? null : sha256.Trim().ToUpperInvariant();

        DownloadJob job;
        lock (_gate)
        {
            entry.Arrived = true;
            entry.HandingOver = true;
            entry.Job = entry.Job with { FinalPath = finalPath, BytesPerSecond = 0, FileSize = size, FileSha256 = sha };
            job = entry.Job;
            Publish();
        }

        _log.Arrived(entry.Step, job);
        entry.Step = null;

        // Saved before the handler runs: Studio closed meanwhile must never download the file a second time. The slot is
        // free from here on: the next job starts while the handler works.
        Save();
        Raise();

        var (message, pending) = await ArriveAsync(job, finalPath, sha256).ConfigureAwait(false);
        _log.HandedOver(job, message);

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
            Disk("the handler");
            var message = await handler.ArrivedAsync(job, finalPath, sha256, CancellationToken.None).ConfigureAwait(false);
            return (message, message is not null);
        }
        catch (Exception ex)
        {
            return (DownloadFailure.NotFinished(ex.Message), true);
        }
    }

    private void Fail(Entry entry, DownloadFailureKind kind, string message, Exception? exception = null)
    {
        _log.Failed(entry.Step, entry.Job, kind, message, exception);
        entry.Step = null;

        // What the part holds, read before the lock.
        var (path, bytes) = PartOf(entry);
        lock (_gate)
        {
            entry.Arrived = false;
            entry.HandingOver = false;
            entry.Job = WithPart(entry.Job, path, bytes) with
            {
                State = DownloadState.Failed,
                Failure = kind,
                Message = message,
                BytesPerSecond = 0,
            };
            if (entry.Job.FinalPath is null)
                entry.Job = entry.Job with { BytesDone = 0 };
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

    /// <summary>Paused, with the bytes it counts already (memory only: it is used under the lock).</summary>
    private static DownloadJob Paused(DownloadJob job) => job with { State = DownloadState.Paused, BytesPerSecond = 0 };

    /// <summary>The job's part and what it holds, read from the disk (outside the lock); the path is null when it has none.</summary>
    private (string? Path, long Bytes) PartOf(Entry entry)
    {
        string? path;
        lock (_gate)
            path = entry.Job.FinalPath;

        return path is null ? (null, 0) : (path, SafePartialBytes(path));
    }

    /// <summary>Under the lock: the bytes read from the part, only if the job still has that part.</summary>
    private static DownloadJob WithPart(DownloadJob job, string? path, long bytes) =>
        path is not null && string.Equals(job.FinalPath, path, StringComparison.OrdinalIgnoreCase) ? job with { BytesDone = bytes } : job;

    private long SafePartialBytes(string path)
    {
        Disk("what a part holds");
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

    /// <summary>
    /// The job as the list keeps it: a transfer whose pause was asked for is saved as paused at once, before it has stopped,
    /// so a pause is never lost to Studio closing meanwhile. Under the lock; memory only.
    /// </summary>
    private static DownloadJob Stored(Entry e) =>
        e.Job.State == DownloadState.Running && e.Stop == StopReason.Pause && !e.GoOnAfterStop && !e.HandingOver
            ? e.Job with { State = DownloadState.Paused, BytesPerSecond = 0 }
            : e.Job;

    /// <summary>
    /// The job as the pages see it: with the marks only the queue keeps. A done job whose hand-over is tried again stays a
    /// finished row: it is not shown as being handed over, so the queue's line never counts a job its list does not show.
    /// </summary>
    private static DownloadJob Shown(Entry e)
    {
        var open = e.ArrivalPending && e.Job.State == DownloadState.Done;
        var handingOver = e.HandingOver && e.Job.State != DownloadState.Done;
        return e.Job.HandOverOpen == open && e.Job.HandingOver == handingOver && e.Job.Checking == e.Verify
            ? e.Job
            : e.Job with { HandOverOpen = open, HandingOver = handingOver, Checking = e.Verify };
    }

    /// <summary>A new snapshot for <see cref="Current"/>; under the lock. Counts a version for the file.</summary>
    private void Publish()
    {
        Volatile.Write(ref _current, new DownloadsSnapshot(
            [.. _entries.Select(Shown)],
            _allPaused, _notice));
        _version++;
    }

    /// <summary>
    /// Writes the list as it is now. Null when this list (or a newer one) is on the disk; else why not. A failed write keeps
    /// the old file; the next change writes again, and without one <see cref="SaveAgainAsync"/> does. A list that could not be
    /// read and not be set aside is never written over: nothing of this session is then on the disk, so null.
    /// </summary>
    /// <param name="ct">The retry's: once it is cancelled nothing is written, and this throws.</param>
    private string? Save(CancellationToken ct = default)
    {
        var problem = SaveCore(ct);
        _log.Saved(problem);
        return problem;
    }

    private string? SaveCore(CancellationToken ct)
    {
        DownloadsFile.Stored list;
        long version;
        lock (_gate)
        {
            if (!_writable)
                return null;

            list = new DownloadsFile.Stored(DownloadsFile.Format, _allPaused,
                [.. _entries.Select(e => new DownloadsFile.StoredJob(Stored(e), e.ArrivalPending, e.Arrived, e.Removing))]);
            version = _version;
        }

        lock (_fileGate)
        {
            // Looked at here, where Dispose waits for a write under way: none of the retry's comes after it.
            ct.ThrowIfCancellationRequested();
            if (version <= _written)
                return null;

            Disk("the list's file");
            try
            {
                _options.BeforeSave?.Invoke(_file.Path);
                _file.Write(list);
                _written = version;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Another program holds the file: the old list stays whole, and this one is owed until it, or a newer one, is
                // written. A retry under way sees the new number before it may end; without one, one begins.
                _refused = Math.Max(_refused, version);
                if (!_savingAgain && !_closing.IsCancellationRequested)
                {
                    _savingAgain = true;
                    _ = Task.Run(SaveAgainAsync);
                }

                return ex.Message;
            }

            _options.Saved?.Invoke(_file.Path);
            return null;
        }
    }

    /// <summary>
    /// Saves again after a refused save (#102), <see cref="DownloadsOptions.SaveRetry"/> apart, until what is on the disk is at
    /// least the newest list that was refused, or the queue is disposed. One at a time; each try is an ordinary save of the list
    /// as it is then. Without it the last change before Studio ends would be lost.
    /// </summary>
    private async Task SaveAgainAsync()
    {
        try
        {
            do
            {
                await Task.Delay(_options.SaveRetry, _options.Clock, _closing.Token).ConfigureAwait(false);
                Save(_closing.Token);
            }
            while (GoesOnSavingAgain());
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
            // The queue was disposed.
        }
        catch (Exception ex)
        {
            // Not expected (a refused save is an answer, not an exception): the next refused save begins a new retry.
            lock (_fileGate)
                _savingAgain = false;

            _log.NotSavedAgain(ex);
        }
    }

    /// <summary>
    /// Whether the retry has to go on. Decided in one step with <see cref="_savingAgain"/> under the file's lock: a save that is
    /// refused meanwhile either comes before it (the retry goes on) or after it (a new one begins), so none is forgotten.
    /// </summary>
    private bool GoesOnSavingAgain()
    {
        // _writable belongs to _gate; read here it is at worst a moment old: the start sets it once, and one more try of a list that
        // must not be written writes nothing (SaveCore looks again under _gate).
        lock (_fileGate)
            return _savingAgain = _writable && _written < _refused;
    }

    /// <summary>
    /// The app closes: transfers stop and save their parts; the list keeps them running, so the next start goes on. A list whose save
    /// was refused is tried once more here (#102): there is no later.
    /// </summary>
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
                // A pause stays a pause: closing never turns it into "go on" at the next start.
                if (entry.Stop != StopReason.Pause)
                    entry.Stop = StopReason.Closing;
                cancels.Add(entry.Cancel!);
            }
        }

        cancels.ForEach(Cancel);

        // The retry ends. One that is writing this moment is waited for (with every other save that waits for the file's lock already):
        // nothing of it reaches the disk after this.
        _closing.Cancel();
        bool owed;
        lock (_fileGate)
            owed = _written < _refused;

        if (owed)
            Save();
    }
}
