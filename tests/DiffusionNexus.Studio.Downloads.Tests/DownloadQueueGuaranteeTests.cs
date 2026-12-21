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
        var log = new List<string>();
        var broken = new List<string>();
        var handlers = new List<CheckingHandler>();

        void Moment()
        {
            if (replayCap > 0)
                replay.Capture();
        }

        DownloadQueue Make(DiskTransport transport, CheckingHandler handler, string file) =>
            new(transport, Keys.Settings(limit), new FakeKeys(), [handler], new DownloadsOptions(file)
            {
                FreeSpace = _ => long.MaxValue / 4,
                Saved = _ =>
                {
                    lock (disk)
                        Moment();
                },
                BeforeSave = _ =>
                {
                    if (Volatile.Read(ref refusing))
                        throw new IOException("Another program holds the list.");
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
                var what = await StepAsync(random.Next(18), step);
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
                            calls.Add(($"step {at}: add", Task.Run(async () =>
                            {
                                using var cancel = givesUp < 0 ? new CancellationTokenSource() : new CancellationTokenSource(givesUp);
                                try { await into.AddAsync(requests, cancel.Token); }
                                catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
                            })));
                            return "add " + string.Join(",", requests.Select(r => r.Key)) + (givesUp < 0 ? "" : $", giving up after {givesUp} ms");
                        }

                        case 2:
                            if (pick is not null) queue.Pause(pick.Id);
                            return $"pause {pick?.Request.Key}";

                        case 3:
                            if (pick is not null) queue.Resume(pick.Id);
                            return $"continue {pick?.Request.Key}";

                        case 4:
                            queue.PauseAll();
                            return "pause all";

                        case 5:
                            queue.ResumeAll();
                            return "continue all";

                        case 6 or 7:
                        {
                            if (pick is null)
                                return "remove nothing";

                            mustNotFetch.Remove(pick.Request.Key);
                            var (into, id, cancelled) = (queue, pick.Id, random.Next(3) == 0);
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
                                File.WriteAllText(copy, list);
                            }

                            queue.Dispose();
                            calls = []; // a killed process's calls never return
                            Volatile.Write(ref refusing, false);
                            refuseUntil = -1;
                            transport = new DiskTransport(disk, Moment);
                            handler = new CheckingHandler(seed * 13 + killsDone);
                            handlers.Add(handler);
                            listFile = copy;
                            queue = Make(transport, handler, copy);
                            await queue.StartAsync();

                            var (afterStart, mustNot) = KillReplay.AfterTheStart(KillReplay.Parse(list), files, queue);
                            broken.AddRange(afterStart.Select(b => $"step {at} (kill): {b}"));
                            mustNotFetch = mustNot;
                            return "kill and start again";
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
                if (await Task.WhenAny(all, Task.Delay(TimeSpan.FromSeconds(15))) != all)
                {
                    broken.Add("the end: calls that never returned: " + string.Join(", ", calls.Where(c => !c.Task.IsCompleted).Select(c => c.What))
                        + "; the jobs: " + string.Join(", ", queue.Current.Jobs.Select(j => $"{j.Request.Key}={j.State}{(j.HandingOver ? "/handing over" : "")}{(j.Checking ? "/checking" : "")} '{j.Message}'"))
                        + "; open transfers: " + string.Join(", ", transport.Open.Select(f => Path.GetFileName(f.Destination))));
                }
                else if (all.IsFaulted)
                    broken.Add($"the end: a call threw {all.Exception!.Flatten().InnerExceptions[0]}");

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
        var queue = new DownloadQueue(transport, Keys.Settings(2), new FakeKeys(), [handler], new DownloadsOptions(list)
        {
            FreeSpace = _ => long.MaxValue / 4,
            Saved = _ =>
            {
                lock (disk)
                    replay.Capture();
            },
        });

        try
        {
            await queue.StartAsync();
            DiskFetch Of(string key) => transport.Open.Single(f => KillReplay.Owner(queue, f) == key);
            Task StateIs(string key, DownloadState state) =>
                Wait.Until(() => queue.Current.Jobs.Any(j => j.Request.Key == key && j.State == state), $"{key} to be {state}");

            // k1 and k2 share a file name; k6 has no hash. k1 and k2 run, k6 waits.
            var jobs = await queue.AddAsync([Keys.Request("k1", Loras), Keys.Request("k2", Loras), Keys.Request("k6", Loras)]);
            await Wait.Until(() => transport.Open.Count == 2, "two transfers");

            // k1 moves bytes, then is paused: k6 gets its slot.
            Of("k1").Some(Keys.Content("k1"), 5);
            queue.Pause(jobs[0].Id);
            await StateIs("k1", DownloadState.Paused);
            await Wait.Until(() => transport.Open.Count == 2, "k6 to start");

            // k2 fails; k1 continues from its part.
            Of("k2").Fail();
            await StateIs("k2", DownloadState.Failed);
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
            queue.Resume(jobs[1].Id);
            await Wait.Until(() => transport.Open.Any(f => KillReplay.Owner(queue, f) == "k2"), "k2 to run again");
            Of("k2").Complete(Keys.Content("k2"));
            await StateIs("k2", DownloadState.Done);

            // k1 is removed while it runs; its part is held a moment.
            Of("k1").Some(Keys.Content("k1"), 4);
            Interlocked.Exchange(ref transport.DeleteFailures, 2);
            await queue.RemoveAsync(jobs[0].Id);

            // k1 is asked for again and runs; k2's own file is asked for again (done, nothing to fetch).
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
