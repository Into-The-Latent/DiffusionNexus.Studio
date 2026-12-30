using DiffusionNexus.Studio.Downloads.Tests.Support;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace DiffusionNexus.Studio.Downloads.Tests;

/// <summary>
/// What the queue must guarantee, attacked as a whole (review rounds 3 and 4 of #43): one job per key, never more transfers
/// than the limit, never a transfer for a job that is not in the list, a removed job stays removed, a file is downloaded
/// once, and what the list says survives Studio ending at any moment. All of it on a transport that keeps its parts on the
/// disk as the SDK does (<see cref="DiskTransport"/>), with keys of their own content, shared file names and one without a
/// hash. New queue behaviour must pass these.
/// <para>
/// #53: every kill point carries what the user had asked by then (<see cref="Asked"/>: the pauses, and the removals of jobs
/// with bytes), and a fresh queue is compared with it as well as with the list; a kill point is also taken right after each
/// Pause. The random runs meet a drive that is away, a file another program holds, and a file another program replaced.
/// </para>
/// </summary>
public abstract class DownloadQueueRandomOperationTests
{
    private const int Steps = 150;

    /// <param name="kills">Kill the queue (up to twice): the old one is ended for good, a new one starts on what was on the disk.</param>
    /// <param name="refusedSaves">Now and then the list's file refuses to be written for a few steps.</param>
    /// <param name="replayCap">Above 0: every kill point of the run is taken and that many of them replayed afterwards.</param>
    protected static async Task RunAsync(int seed, bool kills, bool refusedSaves, int replayCap = 0, ITestOutputHelper? output = null)
    {
        var root = Path.Combine(Path.GetTempPath(), $"dn-studio-random-{Guid.NewGuid():N}");
        var loras = Path.Combine(root, "loras");
        var data = Path.Combine(root, "data");
        Directory.CreateDirectory(loras);
        Directory.CreateDirectory(data);

        var random = new Random(seed);
        var limit = 1 + seed % 3;
        var disk = new object();
        var listFile = Path.Combine(data, "downloads.json");
        var replay = new KillReplay(root, loras, listFile);
        var refusing = false;
        var saveOpen = false; // the last save of the list began and has not ended well: it is under way, or it was refused
        var away = false;
        var log = new List<string>();
        var broken = new List<string>();
        var handlers = new List<CheckingHandler>();

        // The adds of the running queue still under way, per key (a killed queue's calls never count again), and every job
        // whose Remove was pressed (its removal may run on long after the call returned).
        var adding = new Dictionary<string, int>();
        var removePressed = new HashSet<Guid>();

        Task Counted(Dictionary<string, int> counts, IReadOnlyList<string> keys, Func<Task> call)
        {
            lock (counts)
                keys.ToList().ForEach(k => counts[k] = counts.GetValueOrDefault(k) + 1);

            return Task.Run(async () =>
            {
                try { await call(); }
                finally
                {
                    lock (counts)
                        keys.ToList().ForEach(k => counts[k]--);
                }
            });
        }

        bool Busy(Dictionary<string, int> counts, string key)
        {
            lock (counts)
                return counts.GetValueOrDefault(key) > 0;
        }

        // A pause the user pressed on a job that ran or waited, whose save went through: it must hold from now on. Then a kill
        // point right after the press (the transfer may still be unwinding). A job whose Remove was pressed is left out: while
        // its removal runs, a pause does nothing (and its row looks the same). A real program may refuse its save too: a virus
        // scanner, set on the list by the kill points' own reads (#102). Saves come one at a time, so a flag says how the last one
        // ended; while one is under way the pause is left out too. One case is left, seen once in 118 runs with refusals put in on
        // purpose: the pause's own save is refused by a real program, and a save that took its list before the pause and was already
        // waiting works right after it and clears the flag. The pause then counts as saved though the disk lacks it, and this says
        // "was paused, and after the kill it … (the list said Queued)". The queue is right there: that list is owed and tried again.
        void Paused(DownloadJob? before, bool saving)
        {
            if (saving && !Volatile.Read(ref saveOpen) && before is not null && !Busy(adding, before.Request.Key) && !removePressed.Contains(before.Id)
                && (before.State == DownloadState.Queued || (before.State == DownloadState.Running && !before.HandingOver)))
            {
                replay.Paused(before.Id, before.Request.Key);
            }
        }

        void Moment()
        {
            if (replayCap > 0)
                replay.Capture();
        }

        DownloadQueue Make(DiskTransport transport, CheckingHandler handler, string file) =>
            new(transport, Keys.Settings(limit), new FakeKeys(), [handler], new DownloadsOptions(file)
            {
                FreeSpace = _ => long.MaxValue / 4,
                HeldFileRetry = Keys.HeldFileRetry,
                SaveRetry = Keys.SaveRetry,
                Reachable = _ => !Volatile.Read(ref away),
                Saved = _ =>
                {
                    Volatile.Write(ref saveOpen, false);
                    lock (disk)
                        Moment();
                },
                BeforeSave = _ =>
                {
                    // A killed queue writes no list any more (its transport is cut too: no part, no rename, no delete).
                    if (handler.Dead)
                        throw new IOException("Studio was killed.");
                    if (Volatile.Read(ref refusing))
                        throw new IOException("Another program holds the list.");
                    Volatile.Write(ref saveOpen, true);
                },
            });

        var transport = new DiskTransport(disk, Moment);
        var handler = new CheckingHandler(seed * 13);
        handlers.Add(handler);
        var queue = Make(transport, handler, listFile);
        var calls = new List<(string What, Task Task)>();
        var mustNotFetch = new HashSet<string>();
        var killsDone = 0;
        var refuseUntil = -1;

        try
        {
            await queue.StartAsync();
            for (var step = 0; step < Steps && broken.Count == 0; step++)
            {
                if (step == refuseUntil)
                    Volatile.Write(ref refusing, false);

                var jobs = queue.Current.Jobs;
                var pick = jobs.Count == 0 ? null : jobs[random.Next(jobs.Count)];
                var what = await StepAsync(random.Next(21), step);
                log.Add($"{step}: {what}");

                // Mostly a yield, sometimes a real pause (about 15 ms on Windows), so background work lands between steps.
                if (random.Next(8) == 0)
                    await Task.Delay(1);
                else
                    await Task.Yield();

                broken.AddRange(KillReplay.Broken(queue, transport, limit).Select(b => $"step {step} ({what}): {b}"));
                foreach (var fetch in transport.Fetches)
                {
                    if (KillReplay.Owner(queue, fetch) is { } owner && mustNotFetch.Contains(owner))
                        broken.Add($"step {step}: {owner}'s file was there at the kill, and it was downloaded again");
                }

                async Task<string> StepAsync(int operation, int at)
                {
                    switch (operation)
                    {
                        case 0 or 1:
                        {
                            var requests = Keys.All.OrderBy(_ => random.Next()).Take(1 + random.Next(3)).Select(k => Keys.Request(k, loras)).ToList();
                            var (into, givesUp) = (queue, random.Next(4) == 0 ? random.Next(3) : -1);
                            requests.ForEach(r => replay.Added(r.Key, queue.Current.Jobs));
                            calls.Add(($"step {at}: add", Counted(adding, [.. requests.Select(r => r.Key)], async () =>
                            {
                                using var cancel = givesUp < 0 ? new CancellationTokenSource() : new CancellationTokenSource(givesUp);
                                try { await into.AddAsync(requests, cancel.Token); }
                                catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
                            })));
                            return "add " + string.Join(",", requests.Select(r => r.Key)) + (givesUp < 0 ? "" : $", giving up after {givesUp} ms");
                        }

                        case 2:
                        {
                            if (pick is null)
                                return "pause nothing";

                            var before = queue.Current.Jobs.FirstOrDefault(j => j.Id == pick.Id);
                            var saving = !Volatile.Read(ref refusing);
                            queue.Pause(pick.Id);
                            Paused(before, saving);
                            lock (disk)
                                Moment();
                            return $"pause {pick.Request.Key}";
                        }

                        case 3:
                            if (pick is not null)
                            {
                                replay.Resumed(pick.Id);
                                queue.Resume(pick.Id);
                            }

                            return $"continue {pick?.Request.Key}";

                        case 4:
                        {
                            var before = queue.Current.Jobs;
                            var saving = !Volatile.Read(ref refusing);
                            queue.PauseAll();
                            foreach (var job in before)
                                Paused(job, saving);
                            lock (disk)
                                Moment();
                            return "pause all";
                        }

                        case 5:
                            replay.ResumedAll();
                            queue.ResumeAll();
                            return "continue all";

                        case 6 or 7:
                        {
                            if (pick is null)
                                return "remove nothing";

                            mustNotFetch.Remove(pick.Request.Key);
                            var (into, id, cancelled) = (queue, pick.Id, random.Next(3) == 0);

                            // Its bytes are remembered when no add of its key is under way (one could bring a failed job back,
                            // queued again from what is left); its pause no longer binds either way.
                            long bytes = 0;
                            if (!Busy(adding, pick.Request.Key))
                            {
                                lock (disk)
                                    bytes = KillReplay.PartBytes(pick);
                            }

                            replay.RemovePressed(pick.Id, pick.Request.Key, bytes);

                            removePressed.Add(pick.Id);
                            calls.Add(($"step {at}: remove {pick.Request.Key}", Task.Run(async () =>
                            {
                                using var cancel = new CancellationTokenSource();
                                if (cancelled)
                                    await cancel.CancelAsync();
                                try { await into.RemoveAsync(id, cancel.Token); }
                                catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
                            })));
                            return $"remove {pick.Request.Key}{(cancelled ? " with a cancelled token" : "")}";
                        }

                        case 8 or 9 or 10:
                        {
                            var open = transport.Open;
                            if (open.Count == 0)
                                return "no transfer to move";

                            var fetch = open[random.Next(open.Count)];
                            if (KillReplay.Owner(queue, fetch) is not { } owner)
                                return "a transfer whose job is leaving";

                            var how = random.Next(6);
                            if (how <= 2) fetch.Complete(Keys.Content(owner));
                            else if (how == 3) fetch.Some(Keys.Content(owner), 4);
                            else if (how == 4) fetch.Fail();
                            else fetch.Throw();
                            return $"{owner}'s transfer {(how <= 2 ? "completes" : how == 3 ? "moves on" : how == 4 ? "fails" : "throws")}";
                        }

                        case 11:
                            handler.Gate ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                            return "the handler is held";

                        case 12:
                            Interlocked.Exchange(ref handler.Gate, null)?.TrySetResult();
                            return "the handler goes on";

                        case 13:
                            foreach (var done in queue.Current.Jobs.Where(j => j.State == DownloadState.Done))
                                mustNotFetch.Remove(done.Request.Key);
                            calls.Add(($"step {at}: clear", queue.ClearFinishedAsync()));
                            return "clear finished";

                        case 14:
                        {
                            if (pick is null)
                                return "add to library: nothing";

                            var (into, id) = (queue, pick.Id);
                            calls.Add(($"step {at}: add to library {pick.Request.Key}", Task.Run(() => into.RetryArrivalAsync(id))));
                            return $"add to library {pick.Request.Key}";
                        }

                        case 15:
                            Interlocked.Exchange(ref transport.DeleteFailures, random.Next(12));
                            return "deletes are refused a while";

                        case 16 when refusedSaves:
                            Volatile.Write(ref refusing, true);
                            refuseUntil = at + 1 + random.Next(5);
                            return $"the list's file is held until step {refuseUntil}";

                        case 17 when kills && killsDone < 2 && at > 30:
                        {
                            // Studio is killed now: the old queue is ended for good (its transport writes nothing more), and a
                            // new one starts on what was on the disk at that moment.
                            killsDone++;
                            string list;
                            Dictionary<string, string> files;
                            var copy = Path.Combine(data, $"downloads-after-kill-{killsDone}.json");
                            lock (disk)
                            {
                                list = ReadList(listFile);
                                files = KillReplay.Snapshot(loras);
                                transport.Cut();
                                handler.Dead = true;
                                File.WriteAllText(copy, list);
                            }

                            queue.Dispose();
                            calls = []; // a killed process's calls never return
                            adding = new Dictionary<string, int>();
                            Volatile.Write(ref refusing, false);
                            refuseUntil = -1;
                            transport = new DiskTransport(disk, Moment);
                            handler = new CheckingHandler(seed * 13 + killsDone);
                            handlers.Add(handler);
                            listFile = copy;
                            queue = Make(transport, handler, copy);

                            // Now and then another program holds the files the kill left complete under their names while
                            // Studio starts (a virus scanner, ComfyUI).
                            var held = random.Next(2) == 0 ? KillReplay.HoldUnmarkedCompleteFiles(loras, list, files) : [];
                            List<string> afterStart;
                            HashSet<string> mustNot;
                            replay.Suspended = held.Count > 0;
                            try
                            {
                                await queue.StartAsync();
                                if (held.Count > 0)
                                    await Wait.Until(() => !queue.Current.Jobs.Any(j => j.Checking), "the start's check of the held files");
                                (afterStart, mustNot) = KillReplay.AfterTheStart(KillReplay.Parse(list), files, queue, replay.Now());
                            }
                            finally
                            {
                                held.ForEach(h => h.Dispose());
                                replay.Suspended = false;
                            }

                            broken.AddRange(afterStart.Select(b => $"step {at} (kill{(held.Count > 0 ? ", files held at the start" : "")}): {b}"));
                            mustNotFetch = mustNot;
                            return $"kill and start again{(held.Count > 0 ? $", {held.Count} files held at the start" : "")}";
                        }

                        case 18:
                        {
                            // The drive is away a moment (the finished files are not found, the drive cannot be reached): an
                            // add of their keys and the hand-overs meet it. A file only away is never gone: the done job stays.
                            if (handler.Gate is not null)
                                return "the drive stays: the handler is held";

                            var aside = Path.Combine(root, "away");
                            Directory.CreateDirectory(aside);
                            var gone = new List<(DownloadJob Job, string Aside)>();
                            replay.Suspended = true;
                            handler.Away = true;
                            try
                            {
                                // The drive is away before its files go: an add or a hand-over still under way from an earlier
                                // step may look at a file this moment, and a file not found on a drive that is there is gone
                                // (rightly a new job). On a drive that is away nothing is ever "not found but there".
                                Volatile.Write(ref away, true);
                                lock (disk)
                                {
                                    // Only a done job whose file is its own: one another program replaced is rightly forgotten by
                                    // any add, also one still under way from an earlier step that lands after this choice.
                                    foreach (var done in queue.Current.Jobs
                                                 .Where(j => j.State == DownloadState.Done && j.FinalPath is not null && !removePressed.Contains(j.Id)
                                                     && Holds(j.FinalPath, j.Request.Key))
                                                 .OrderBy(_ => random.Next()).Take(2).ToList())
                                    {
                                        // In its place an empty folder of its name: not a file, so the job's file is not found, and
                                        // still taken, so no other download picks the name meanwhile (on a drive that is away
                                        // nothing could be written either).
                                        var to = Path.Combine(aside, Path.GetFileName(done.FinalPath!));
                                        try
                                        {
                                            File.Move(done.FinalPath!, to);
                                            Directory.CreateDirectory(done.FinalPath!);
                                            gone.Add((done, to));
                                        }
                                        catch (IOException) { } // the queue reads it this moment: it stays
                                    }
                                }

                                if (gone.Count == 0)
                                    return "the drive is away, with no finished file on it";

                                var keys = gone.Select(g => g.Job.Request.Key).ToList();
                                keys.ForEach(k => replay.Added(k, queue.Current.Jobs));
                                var add = queue.AddAsync([.. keys.Select(k => Keys.Request(k, loras))]);
                                var retry = queue.RetryOpenArrivalsAsync();
                                var both = Task.WhenAll(add, retry);
                                calls.Add(($"step {at}: add while the drive is away", both));
                                if (await Task.WhenAny(both, Task.Delay(TimeSpan.FromSeconds(5))) == both && add.IsCompletedSuccessfully)
                                {
                                    foreach (var (job, answer) in gone.Select(g => g.Job).Zip(await add))
                                    {
                                        if (answer.Id != job.Id)
                                            broken.Add($"step {at}: {job.Request.Key}'s file was only away (its drive), and the add made a new job ({answer.State}) instead of keeping the done one");
                                    }
                                }

                                return $"the drive is away a moment: {string.Join(",", keys)}";
                            }
                            finally
                            {
                                lock (disk)
                                {
                                    foreach (var (job, to) in gone)
                                    {
                                        try
                                        {
                                            Directory.Delete(job.FinalPath!);
                                            File.Move(to, job.FinalPath!);
                                        }
                                        catch (IOException ex) { broken.Add($"step {at}: {Path.GetFileName(job.FinalPath)} could not come back: {ex.Message}"); }
                                    }
                                }

                                Volatile.Write(ref away, false);
                                handler.Away = false;
                                replay.Suspended = false;
                            }
                        }

                        case 19:
                        {
                            // Another program holds a finished file a moment: an add of its key and its hand-over meet it. A
                            // held file is not gone: the done job stays (a file another program replaced is not its own, and
                            // is left out).
                            var done = queue.Current.Jobs
                                .Where(j => j.State == DownloadState.Done && j.FinalPath is not null && !removePressed.Contains(j.Id) && Holds(j.FinalPath, j.Request.Key))
                                .ToList();
                            if (done.Count == 0)
                                return "no finished file to hold";

                            var job = done[random.Next(done.Count)];
                            FileStream held;
                            replay.Suspended = true;
                            try
                            {
                                // Under the disk's lock: a kill point being taken this moment is taken before the file is held.
                                lock (disk)
                                {
                                    try { held = new FileStream(job.FinalPath!, FileMode.Open, FileAccess.Read, FileShare.None); }
                                    catch (IOException) { return $"{job.Request.Key}'s file is busy this moment"; }
                                }

                                using (held)
                                {
                                    replay.Added(job.Request.Key, queue.Current.Jobs);
                                    var add = queue.AddAsync([Keys.Request(job.Request.Key, loras)]);
                                    var retry = queue.RetryArrivalAsync(job.Id);
                                    var both = Task.WhenAll(add, retry);
                                    calls.Add(($"step {at}: add while {job.Request.Key}'s file is held", both));
                                    if (await Task.WhenAny(both, Task.Delay(TimeSpan.FromSeconds(5))) == both && add.IsCompletedSuccessfully
                                        && (await add).Single().Id != job.Id)
                                    {
                                        broken.Add($"step {at}: {job.Request.Key}'s file was only held by another program, and the add made a new job");
                                    }
                                }
                            }
                            finally
                            {
                                replay.Suspended = false;
                            }

                            return $"another program holds {job.Request.Key}'s file a moment";
                        }

                        case 20:
                        {
                            // Another program writes over a finished file that was handed over: the done job no longer has its
                            // file, and asking for the key again must fetch it again (checked at the end).
                            var done = queue.Current.Jobs.Where(j => j.State == DownloadState.Done && !j.HandOverOpen && j.FinalPath is not null).ToList();
                            if (done.Count == 0)
                                return "no finished file to replace";

                            var job = done[random.Next(done.Count)];
                            lock (disk)
                            {
                                try
                                {
                                    if (!File.Exists(job.FinalPath))
                                        return $"{job.Request.Key}'s file is not there to replace";

                                    File.WriteAllText(job.FinalPath!, Keys.Stranger(job.Request.Key, at));
                                    Moment();
                                }
                                catch (IOException) { return $"{job.Request.Key}'s file is busy this moment"; }
                            }

                            mustNotFetch.Remove(job.Request.Key);
                            return $"another program replaced {job.Request.Key}'s file";
                        }

                        default:
                        {
                            var into = queue;
                            calls.Add(($"step {at}: library opened", Task.Run(into.RetryOpenArrivalsAsync)));
                            return "the library opened";
                        }
                    }
                }
            }

            if (broken.Count == 0)
            {
                // The end: saves work again, every call returns, everything settles, and the list on the disk is the queue's.
                Volatile.Write(ref refusing, false);
                handler.Chaos = false;
                Interlocked.Exchange(ref handler.Gate, null)?.TrySetResult();
                Interlocked.Exchange(ref transport.DeleteFailures, 0);
                var all = Task.WhenAll(calls.Select(c => c.Task));

                // As long as every other wait: each save goes through to the disk, one at a time, and a busy PC held them for over 15 s.
                if (await Task.WhenAny(all, Task.Delay(Wait.Limit)) != all)
                {
                    broken.Add("the end: calls that never returned: " + string.Join(", ", calls.Where(c => !c.Task.IsCompleted).Select(c => c.What))
                        + "; the jobs: " + string.Join(", ", queue.Current.Jobs.Select(j => $"{j.Request.Key}={j.State}{(j.HandingOver ? "/handing over" : "")}{(j.Checking ? "/checking" : "")} '{j.Message}'"))
                        + "; open transfers: " + string.Join(", ", transport.Open.Select(f => Path.GetFileName(f.Destination))));
                }
                else if (all.IsFaulted)
                    broken.Add($"the end: a call threw {all.Exception!.Flatten().InnerExceptions[0]}");

                // What comes now is the test's doing, not the user's: the user asks again for every file another program
                // replaced, then everything settles.
                replay.Forget();
                await KillReplay.AskAgainForReplacedFilesAsync(queue, loras);
                await KillReplay.SettleAsync(queue, transport, limit, broken, "the end");
                broken.AddRange(KillReplay.FilesBroken(loras, queue, null).Select(b => $"the end: {b}"));

                await Wait.Until(() => ListSaysWhatTheQueueSays(listFile, queue), "the list on the disk to say what the queue says");
            }

            broken.AddRange(handlers.SelectMany(h => h.Wrong));
        }
        finally
        {
            lock (disk)
                transport.Cut();
            queue.Dispose();
        }

        if (replayCap > 0 && broken.Count == 0)
        {
            var (moments, replayed, found) = await replay.ReplayAllAsync(limit, replayCap);
            output?.WriteLine($"seed {seed}: {moments} kill points, {replayed} replayed, {found.Count} problems");
            broken.AddRange(found);
        }

        try { Directory.Delete(root, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        Assert.True(broken.Count == 0,
            $"Seed {seed} (limit {limit}{(kills ? ", kills" : "")}{(refusedSaves ? ", refused saves" : "")}) broke a guarantee:\n"
            + KillReplay.Lines(broken) + $"\nIts last steps:\n{string.Join("\n", log.TakeLast(30))}");
    }

    /// <summary>Whether the file holds the key's content (false when it cannot be read).</summary>
    private static bool Holds(string path, string key)
    {
        try { return File.ReadAllText(path) == Keys.Content(key); }
        catch (IOException) { return false; }
    }

    private static string ReadList(string file)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return File.ReadAllText(file); }
            catch (IOException) when (attempt < 100) { Thread.Sleep(2); }
        }
    }

    private static bool ListSaysWhatTheQueueSays(string file, DownloadQueue queue)
    {
        try
        {
            var stored = KillReplay.Parse(File.ReadAllText(file)).Select(s => $"{s.Key}={s.State}").Order();
            var shown = queue.Current.Jobs.Select(j => $"{j.Request.Key}={j.State}").Order();
            return stored.SequenceEqual(shown);
        }
        catch (IOException)
        {
            return false;
        }
    }
}

/// <summary>The even seeds: each is killed twice, and every fourth refuses saves now and then.</summary>
public sealed class DownloadQueueRandomOperationWithKillsTests : DownloadQueueRandomOperationTests
{
    public static TheoryData<int> Seeds() => [.. Enumerable.Range(1, 15).Select(i => 2 * i)];

    [Theory]
    [MemberData(nameof(Seeds))]
    public Task RandomCalls_KeepEveryGuarantee(int seed) => RunAsync(seed, kills: true, refusedSaves: seed % 4 == 0);
}

/// <summary>The odd seeds: one queue throughout; every other one refuses saves now and then.</summary>
public sealed class DownloadQueueRandomOperationWithoutKillsTests : DownloadQueueRandomOperationTests
{
    public static TheoryData<int> Seeds() => [.. Enumerable.Range(0, 15).Select(i => 2 * i + 1)];

    [Theory]
    [MemberData(nameof(Seeds))]
    public Task RandomCalls_KeepEveryGuarantee(int seed) => RunAsync(seed, kills: false, refusedSaves: seed % 4 == 1);
}

/// <summary>A few seeds whose every kill point (after each disk change and each save) is replayed with a fresh queue.</summary>
public sealed class DownloadQueueRandomRunReplayTests(ITestOutputHelper output) : DownloadQueueRandomOperationTests
{
    public static TheoryData<int> Seeds() => [3, 8, 16];

    [Theory]
    [MemberData(nameof(Seeds))]
    public Task ARandomRun_ThenAKillAtEveryPoint_KeepsEveryGuarantee(int seed) =>
        RunAsync(seed, kills: false, refusedSaves: seed % 2 == 0, replayCap: 60, output: output);
}

/// <summary>
/// A scenario through every kind of change (add with shared names, bytes, pause, a failure, continue, an arrival with a
/// held hand-over that stays open and is tried again, a retry, a removal whose part is held a moment, the same key again).
/// A kill point is taken after every disk change and every save, and each one is replayed with a fresh queue.
/// </summary>
public sealed class DownloadQueueKillAtEverySaveTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"dn-studio-kills-{Guid.NewGuid():N}");

    private string Loras => Path.Combine(_root, "loras");

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public async Task AKillAtEveryPoint_LosesNothing_BringsNothingBack_AndDownloadsNothingTwice()
    {
        Directory.CreateDirectory(Loras);
        Directory.CreateDirectory(Path.Combine(_root, "data"));
        var list = Path.Combine(_root, "data", "downloads.json");
        var disk = new object();
        var replay = new KillReplay(_root, Loras, list);
        var transport = new DiskTransport(disk, replay.Capture);
        var handler = new CheckingHandler(1) { Chaos = false };
        var away = false;
        var saves = 0;
        var queue = new DownloadQueue(transport, Keys.Settings(2), new FakeKeys(), [handler], new DownloadsOptions(list)
        {
            FreeSpace = _ => long.MaxValue / 4,
            HeldFileRetry = Keys.HeldFileRetry,
            SaveRetry = Keys.SaveRetry,
            Reachable = _ => !Volatile.Read(ref away),
            Saved = _ =>
            {
                Interlocked.Increment(ref saves);
                lock (disk)
                    replay.Capture();
            },
        });

        // Each kill point reads the list, which may set a virus scanner on it: a save it refuses is tried again (#102).
        Task ASaveAfter(int before) => Wait.Until(() => Volatile.Read(ref saves) > before, "a save that works");

        try
        {
            await queue.StartAsync();
            DiskFetch Of(string key) => transport.Open.Single(f => KillReplay.Owner(queue, f) == key);
            Task StateIs(string key, DownloadState state) =>
                Wait.Until(() => queue.Current.Jobs.Any(j => j.Request.Key == key && j.State == state), $"{key} to be {state}");

            // k1 and k2 share a file name; k6 has no hash. k1 and k2 run, k6 waits.
            var jobs = await queue.AddAsync([Keys.Request("k1", Loras), Keys.Request("k2", Loras), Keys.Request("k6", Loras)]);
            await Wait.Until(() => transport.Open.Count == 2, "two transfers");

            // k1 moves bytes, then is paused: k6 gets its slot. Studio is killed right after the press, while the transfer
            // still unwinds: the pause must hold.
            Of("k1").Some(Keys.Content("k1"), 5);
            var unwinding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            transport.CancelsWaitFor = unwinding.Task;
            var savesBefore = Volatile.Read(ref saves);
            queue.Pause(jobs[0].Id);
            await ASaveAfter(savesBefore);
            replay.Paused(jobs[0].Id, "k1");
            lock (disk)
                replay.Capture();
            transport.CancelsWaitFor = null;
            unwinding.SetResult();
            await StateIs("k1", DownloadState.Paused);
            await Wait.Until(() => transport.Open.Count == 2, "k6 to start");

            // k1 is asked for again while paused: an add never continues a paused job, also after a kill.
            replay.Added("k1", queue.Current.Jobs);
            (await queue.AddAsync([Keys.Request("k1", Loras)])).Single().State.Should().Be(DownloadState.Paused);
            lock (disk)
                replay.Capture();

            // k2 fails; k1 continues from its part.
            Of("k2").Fail();
            await StateIs("k2", DownloadState.Failed);
            replay.Resumed(jobs[0].Id);
            queue.Resume(jobs[0].Id);
            await Wait.Until(() => transport.Open.Count == 2, "k1 to continue");

            // k6 arrives while its hand-over is held; the hand-over stays open; "Add it to the library" hands it over.
            handler.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            handler.Answer = "The file is saved, but Studio could not add it to the library: not yet.";
            Of("k6").Complete(Keys.Content("k6"));
            await Wait.Until(() => queue.Current.Jobs.Any(j => j.Request.Key == "k6" && j.HandingOver), "k6's hand-over");
            Interlocked.Exchange(ref handler.Gate, null)!.SetResult();
            await Wait.Until(() => queue.Current.Jobs.Any(j => j.Request.Key == "k6" && j.HandOverOpen), "k6's hand-over to stay open");
            handler.Answer = null;
            await queue.RetryArrivalAsync(jobs[2].Id);

            // k2 is tried again and arrives.
            replay.Resumed(jobs[1].Id);
            queue.Resume(jobs[1].Id);
            await Wait.Until(() => transport.Open.Any(f => KillReplay.Owner(queue, f) == "k2"), "k2 to run again");
            Of("k2").Complete(Keys.Content("k2"));
            await StateIs("k2", DownloadState.Done);

            // k2's drive is away a moment, and k2 is asked for again: a file only away is not gone, the done job stays.
            var k2 = queue.Current.Jobs.Single(j => j.Request.Key == "k2").FinalPath!;
            var aside = Path.Combine(_root, "k2-away");
            replay.Suspended = true;
            handler.Away = true;
            DownloadJob whileAway;
            try
            {
                // Under the disk's lock: a kill point being taken this moment is taken before the file goes.
                Volatile.Write(ref away, true); // away before the file goes, as a real drive
                lock (disk)
                    File.Move(k2, aside);
                whileAway = (await queue.AddAsync([Keys.Request("k2", Loras)])).Single();
            }
            finally
            {
                lock (disk)
                    File.Move(aside, k2);
                Volatile.Write(ref away, false);
                handler.Away = false;
                replay.Suspended = false;
            }

            whileAway.Id.Should().Be(jobs[1].Id, "k2's file was only away: its done job stays");
            transport.Open.Should().NotContain(f => KillReplay.Owner(queue, f) == "k2", "nothing of k2 is fetched again");

            // Another program writes over k6's file: k6 asked for again is fetched again, never answered with the done job.
            lock (disk)
            {
                File.WriteAllText(queue.Current.Jobs.Single(j => j.Request.Key == "k6").FinalPath!, Keys.Stranger("k6", 1));
                replay.Capture();
            }

            (await queue.AddAsync([Keys.Request("k6", Loras)])).Single().Id.Should().NotBe(jobs[2].Id, "k6's file is not its own any more");
            await Wait.Until(() => transport.Open.Any(f => KillReplay.Owner(queue, f) == "k6"), "k6 to be fetched again");
            Of("k6").Complete(Keys.Content("k6"));
            await StateIs("k6", DownloadState.Done);

            // k1 is removed while it runs; its part is held a moment. A kill from the press on never brings it back without
            // its bytes.
            Of("k1").Some(Keys.Content("k1"), 4);
            Interlocked.Exchange(ref transport.DeleteFailures, 2);
            long k1Bytes;
            lock (disk)
                k1Bytes = KillReplay.PartBytes(queue.Current.Jobs.Single(j => j.Id == jobs[0].Id));
            k1Bytes.Should().BeGreaterThan(0);

            // A removal whose mark is refused is given up. A save that works, with no kill point read after it, shows that nobody
            // holds the list (k2 is done: asking for it changes nothing).
            replay.Suspended = true;
            savesBefore = Volatile.Read(ref saves);
            await queue.AddAsync([Keys.Request("k2", Loras)]);
            await ASaveAfter(savesBefore);
            replay.Suspended = false;
            replay.RemovePressed(jobs[0].Id, "k1", k1Bytes);
            await queue.RemoveAsync(jobs[0].Id);

            // k1 is asked for again and runs; k2's own file is asked for again (done, nothing to fetch).
            replay.Added("k1", queue.Current.Jobs);
            replay.Added("k2", queue.Current.Jobs);
            await queue.AddAsync([Keys.Request("k1", Loras), Keys.Request("k2", Loras)]);
            await Wait.Until(() => transport.Open.Any(f => KillReplay.Owner(queue, f) == "k1"), "k1 to run again");
            Of("k1").Some(Keys.Content("k1"), 3);
        }
        finally
        {
            lock (disk)
                transport.Cut();
            queue.Dispose();
        }

        handler.Wrong.Should().BeEmpty();
        var (moments, replayed, broken) = await replay.ReplayAllAsync(2, int.MaxValue);
        output.WriteLine($"{moments} kill points, {replayed} replayed.");
        moments.Should().BeGreaterThan(30, "the scenario changes the disk and the list many times");
        Assert.True(broken.Count == 0, "A kill broke a guarantee:\n" + string.Join("\n", broken));
    }
}
