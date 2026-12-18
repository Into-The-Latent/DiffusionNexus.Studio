using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Downloads.Tests.Support;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;

namespace DiffusionNexus.Studio.Downloads.Tests;

/// <summary>
/// What the queue must guarantee, attacked as a whole (review round 3 of #43): one job per key, never more transfers than
/// the limit, never a transfer for a job that is not in the list, a removed job stays removed, a file is downloaded once,
/// and what the list says survives Studio ending at any moment. New queue behaviour must pass these.
/// </summary>
internal static class Guarantees
{
    public const string Content = "the bytes";

    public static DownloadQueue Queue(FakeTransport transport, IDownloadKindHandler handler, string listFile, int limit) =>
        new(transport, Settings(limit), new FakeKeys(), [handler], new DownloadsOptions(listFile) { FreeSpace = _ => long.MaxValue / 4 });

    private static IStudioSettingsStore Settings(int limit)
    {
        var settings = new Mock<IStudioSettingsStore>();
        settings.Setup(s => s.LoadAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new SettingsLoad(new StudioSettings(UpdateChannel.Stable, DownloadsAtOnce: limit), WasReset: false));
        return settings.Object;
    }

    public static DownloadRequest Request(string key, string folder) => new()
    {
        Key = key,
        Title = key,
        Detail = "d",
        Kind = DownloadKind.Lora,
        Url = "https://fixture.invalid/" + key,
        FileName = key + ".safetensors",
        TargetDirectory = folder,
        SizeBytes = Content.Length,
        AskedBy = "a test",
    };

    /// <summary>
    /// The invariants that hold at every moment. The fetches are read before and after the list: a fetch open at both reads
    /// was open while the list was read, and a fetch never opens again.
    /// </summary>
    public static IEnumerable<string> Broken(DownloadQueue queue, FakeTransport transport, int limit)
    {
        var before = transport.Open;
        var jobs = queue.Current.Jobs;
        var after = transport.Open;
        var open = before.Where(f => after.Contains(f)).ToList();

        if (before.Count > limit)
            yield return $"{before.Count} open transfers, the limit is {limit}";

        if (before.GroupBy(f => f.Request.DestinationPath, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } two)
            yield return $"two transfers into {two.Key}";

        if (jobs.GroupBy(j => j.Request.Key).FirstOrDefault(g => g.Count() > 1) is { } twice)
            yield return $"two jobs with the key {twice.Key}: {string.Join(", ", twice.Select(j => j.State))}";

        foreach (var fetch in open)
        {
            if (!jobs.Any(j => j.State == DownloadState.Running && !j.HandingOver
                && string.Equals(j.FinalPath, fetch.Request.DestinationPath, StringComparison.OrdinalIgnoreCase)))
            {
                yield return $"a transfer into {Path.GetFileName(fetch.Request.DestinationPath)} for a job that is not in the list as running";
            }
        }
    }
}

/// <summary>A handler whose answer is drawn from the seed: added, a sentence, or it throws; it can be held.</summary>
internal sealed class RandomHandler(int seed) : IDownloadKindHandler
{
    private readonly Random _random = new(seed);

    public DownloadKind Kind => DownloadKind.Lora;

    public volatile TaskCompletionSource? Gate;

    public volatile bool Chaos = true;

    public async Task<string?> ArrivedAsync(DownloadJob job, string finalPath, string? sha256, CancellationToken ct)
    {
        if (Gate is { } gate)
            await gate.Task;

        int draw;
        lock (_random)
            draw = _random.Next(10);

        if (!Chaos)
            return null;

        return draw switch
        {
            0 => throw new InvalidOperationException("The library refused it."),
            1 => "The file is saved, but Studio could not add it to the library: not yet.",
            _ => null,
        };
    }
}

/// <summary>The seeds that kill and restart the queue from its saved file in the middle (even seeds).</summary>
public sealed class DownloadQueueRandomOperationWithRestartTests : DownloadQueueRandomOperationTests
{
    public static TheoryData<int> Seeds() => [.. Enumerable.Range(1, 20).Select(i => 2 * i)];

    [Theory]
    [MemberData(nameof(Seeds))]
    public Task RandomCalls_KeepEveryGuarantee(int seed) => RunAsync(seed);
}

/// <summary>The seeds that run one queue throughout (odd seeds). A class of their own, so the two halves run side by side.</summary>
public sealed class DownloadQueueRandomOperationWithoutRestartTests : DownloadQueueRandomOperationTests
{
    public static TheoryData<int> Seeds() => [.. Enumerable.Range(0, 20).Select(i => 2 * i + 1)];

    [Theory]
    [MemberData(nameof(Seeds))]
    public Task RandomCalls_KeepEveryGuarantee(int seed) => RunAsync(seed);
}

/// <summary>
/// Random calls of every public method and every fake event, from a fixed list of seeds; the even seeds restart the queue
/// from its saved file in the middle. The invariants are checked after every step; at the end every call must have
/// returned, everything must settle, and every done job's file must be there. A failure names the seed and its last steps.
/// </summary>
public abstract class DownloadQueueRandomOperationTests
{
    private const int Steps = 200;

    protected static async Task RunAsync(int seed)
    {
        var root = Path.Combine(Path.GetTempPath(), $"dn-studio-random-{Guid.NewGuid():N}");
        var loras = Path.Combine(root, "loras");
        Directory.CreateDirectory(loras);
        Directory.CreateDirectory(Path.Combine(root, "data"));

        var random = new Random(seed);
        var limit = 1 + seed % 3;
        var restarts = seed % 2 == 0;
        var handler = new RandomHandler(seed * 7);
        var transport = new FakeTransport();
        var listFile = Path.Combine(root, "data", "downloads.json");
        var queue = Guarantees.Queue(transport, handler, listFile, limit);
        var restarted = false;
        var log = new List<string>();
        var calls = new List<Task>();
        var broken = new List<string>();
        var keys = Enumerable.Range(1, 6).Select(i => $"k{i}").ToArray();

        try
        {
            await queue.StartAsync();
            for (var step = 0; step < Steps && broken.Count == 0; step++)
            {
                var jobs = queue.Current.Jobs;
                var pick = jobs.Count == 0 ? null : jobs[random.Next(jobs.Count)];
                var what = await StepAsync(random.Next(restarts ? 17 : 16), step);
                log.Add($"{step}: {what}");

                // Mostly a yield, sometimes a real pause (about 15 ms on Windows), so background work lands between steps.
                if (random.Next(8) == 0)
                    await Task.Delay(1);
                else
                    await Task.Yield();
                broken.AddRange(Guarantees.Broken(queue, transport, limit).Select(b => $"step {step} ({what}): {b}"));

                async Task<string> StepAsync(int operation, int at)
                {
                    switch (operation)
                    {
                        case 0 or 1:
                        {
                            var requests = keys.OrderBy(_ => random.Next()).Take(1 + random.Next(3)).Select(k => Guarantees.Request(k, loras)).ToList();
                            var into = queue;

                            // Now and then the caller gives up a moment later (a dialog closed): only its own wait ends.
                            var givesUp = random.Next(4) == 0 ? random.Next(4) : -1;
                            calls.Add(Task.Run(async () =>
                            {
                                using var cancel = givesUp < 0 ? new CancellationTokenSource() : new CancellationTokenSource(TimeSpan.FromMilliseconds(givesUp));
                                try { await into.AddAsync(requests, cancel.Token); }
                                catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
                            }));
                            return "add " + string.Join(",", requests.Select(r => r.Key)) + (givesUp < 0 ? "" : $", giving up after {givesUp} ms");
                        }

                        case 2:
                            if (pick is not null) queue.Pause(pick.Id);
                            return $"pause {pick?.Request.Key}";

                        case 3:
                            if (pick is not null) queue.Resume(pick.Id);
                            return $"resume {pick?.Request.Key}";

                        case 4:
                            queue.PauseAll();
                            return "pause all";

                        case 5:
                            queue.ResumeAll();
                            return "continue all";

                        case 6:
                        {
                            if (pick is null)
                                return "remove nothing";

                            var (into, id) = (queue, pick.Id);

                            // Now and then with a token that is cancelled already: the removal still runs to its end.
                            var cancelled = random.Next(3) == 0;
                            calls.Add(Task.Run(async () =>
                            {
                                using var cancel = new CancellationTokenSource();
                                if (cancelled)
                                    await cancel.CancelAsync();

                                try { await into.RemoveAsync(id, cancel.Token); }
                                catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
                            }));
                            return $"remove {pick.Request.Key}{(cancelled ? " with a cancelled token" : "")}";
                        }

                        case 7 or 8 or 9:
                        {
                            var open = transport.Open;
                            if (open.Count == 0)
                                return "no transfer to end";

                            var fetch = open[random.Next(open.Count)];
                            var how = random.Next(5);
                            try
                            {
                                if (how <= 2) fetch.Complete(Guarantees.Content);
                                else if (how == 3) fetch.Fail();
                                else fetch.Throw(new IOException("The disk went away."));
                            }
                            catch (IOException)
                            {
                            }

                            return $"transfer {Path.GetFileName(fetch.Request.DestinationPath)} ends {(how <= 2 ? "complete" : how == 3 ? "failed" : "throwing")}";
                        }

                        case 10:
                            handler.Gate ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                            return "the handler is held";

                        case 11:
                            Interlocked.Exchange(ref handler.Gate, null)?.TrySetResult();
                            return "the handler goes on";

                        case 12:
                            calls.Add(queue.ClearFinishedAsync());
                            return "clear finished";

                        case 13:
                        {
                            if (pick is null)
                                return "add to library: nothing";

                            var (into, id) = (queue, pick.Id);
                            calls.Add(Task.Run(() => into.RetryArrivalAsync(id)));
                            return $"add to library {pick.Request.Key}";
                        }

                        case 14:
                            transport.DeleteFailures = random.Next(3);
                            return $"{transport.DeleteFailures} deletes fail";

                        case 15 when restarts && !restarted && at > 60:
                        {
                            // Studio is killed now: the next start reads what is on the disk at this moment.
                            restarted = true;
                            var copy = Path.Combine(root, "data", "downloads-after-the-kill.json");
                            for (var attempt = 1; ; attempt++)
                            {
                                try { File.Copy(listFile, copy); break; }
                                catch (IOException) when (attempt < 100) { await Task.Delay(5); }
                            }

                            queue.Dispose();
                            transport = new FakeTransport();
                            listFile = copy;
                            queue = Guarantees.Queue(transport, handler, copy, limit);
                            await queue.StartAsync();
                            return "kill and start again";
                        }

                        default:
                        {
                            var into = queue;
                            calls.Add(Task.Run(into.RetryOpenArrivalsAsync));
                            return "the library opened";
                        }
                    }
                }
            }

            if (broken.Count == 0)
                await SettleAsync();
        }
        finally
        {
            queue.Dispose();
            try { Directory.Delete(root, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        Assert.True(broken.Count == 0,
            $"Seed {seed} (limit {limit}{(restarts ? ", restarts" : "")}) broke a guarantee:\n{string.Join("\n", broken.Take(5))}\nIts last steps:\n{string.Join("\n", log.TakeLast(30))}");

        async Task SettleAsync()
        {
            handler.Chaos = false;
            Interlocked.Exchange(ref handler.Gate, null)?.TrySetResult();
            transport.DeleteFailures = 0;

            var all = Task.WhenAll(calls);
            if (await Task.WhenAny(all, Task.Delay(TimeSpan.FromSeconds(15))) != all)
            {
                broken.Add($"the end: {calls.Count(c => !c.IsCompleted)} calls never returned");
                return;
            }

            if (all.IsFaulted)
                broken.Add($"the end: a call threw {all.Exception!.Flatten().InnerExceptions[0]}");

            queue.ResumeAll();
            var until = DateTime.UtcNow.AddSeconds(10);
            while (DateTime.UtcNow < until)
            {
                foreach (var fetch in transport.Open)
                {
                    try { fetch.Complete(Guarantees.Content); }
                    catch (IOException) { }
                }

                foreach (var failed in queue.Current.Jobs.Where(j => j.State == DownloadState.Failed))
                    queue.Resume(failed.Id);

                await Task.Delay(20);
                broken.AddRange(Guarantees.Broken(queue, transport, limit).Select(b => $"settling: {b}"));
                if (broken.Count > 0 || (transport.Open.Count == 0 && queue.Current.Jobs.All(j => j.State == DownloadState.Done)))
                    break;
            }

            var end = queue.Current.Jobs;
            if (end.Any(j => j.State != DownloadState.Done))
                broken.Add("the end: not everything finished: " + string.Join(", ", end.Select(j => $"{j.Request.Key}={j.State}{(j.HandingOver ? " (handing over)" : "")} '{j.Message}'")));

            foreach (var done in end.Where(j => j.State == DownloadState.Done))
            {
                if (done.FinalPath is null || !File.Exists(done.FinalPath))
                    broken.Add($"the end: {done.Request.Key} is done without its file {done.FinalPath}");
                else if (done.FileSize is { } size && new FileInfo(done.FinalPath).Length != size)
                    broken.Add($"the end: {done.Request.Key} is done, but the file at {done.FinalPath} is not the one it left");
            }
        }
    }
}

/// <summary>
/// A scenario through every kind of change (add, run, progress, pause, resume, a failure, a retry, an arrival with a held
/// hand-over, a hand-over that stays open and is tried again, a removal whose part is held a moment). After each save of
/// the list a copy is kept, with the disk as it was then. Each copy is started like Studio after a kill twice: right after
/// that save (the disk then), and right before the next one (the disk as the next save found it: a part already deleted, a
/// file already renamed).
/// </summary>
public sealed class DownloadQueueKillAtEverySaveTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"dn-studio-kills-{Guid.NewGuid():N}");
    private readonly List<DownloadQueue> _queues = [];
    private readonly ITestOutputHelper _output;

    public DownloadQueueKillAtEverySaveTests(ITestOutputHelper output)
    {
        _output = output;
        Directory.CreateDirectory(Loras);
        Directory.CreateDirectory(Path.Combine(_root, "data"));
        Directory.CreateDirectory(Path.Combine(_root, "kills"));
    }

    private string Loras => Path.Combine(_root, "loras");

    public void Dispose()
    {
        foreach (var queue in _queues)
            queue.Dispose();

        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>The LoRA folder's files and the parts the transport kept, at one moment.</summary>
    private sealed record Disk(Dictionary<string, string> Files, Dictionary<string, long> Partials);

    /// <summary>One save: the list's text and the disk at that moment.</summary>
    private sealed record Moment(int Number, string List, Disk Disk);

    private sealed class HeldHandler : IDownloadKindHandler
    {
        public DownloadKind Kind => DownloadKind.Lora;

        public volatile TaskCompletionSource? Gate;

        public volatile string? Answer;

        public int Calls;

        public async Task<string?> ArrivedAsync(DownloadJob job, string finalPath, string? sha256, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            if (Gate is { } gate)
                await gate.Task;
            return Answer;
        }
    }

    [Fact]
    public async Task AKillAtEverySave_LosesNothing_BringsNothingBack_AndDownloadsNothingTwice()
    {
        var (moments, atTheEnd) = await RunTheScenarioAsync();
        moments.Count.Should().BeGreaterThan(10, "the scenario saves the list at every change");

        var broken = new List<string>();
        for (var i = 0; i < moments.Count; i++)
        {
            var moment = moments[i];
            var beforeTheNext = i + 1 < moments.Count ? moments[i + 1].Disk : atTheEnd;
            broken.AddRange((await StartAfterAKillAtAsync(moment, moment.Disk)).Select(b => $"right after save {moment.Number}: {b}"));
            broken.AddRange((await StartAfterAKillAtAsync(moment, beforeTheNext)).Select(b => $"right before save {moment.Number + 1}: {b}"));
        }

        _output.WriteLine($"{moments.Count} saves, each started after a kill twice.");
        Assert.True(broken.Count == 0, "A kill broke a guarantee:\n" + string.Join("\n", broken));
    }

    private async Task<(List<Moment> Moments, Disk AtTheEnd)> RunTheScenarioAsync()
    {
        var moments = new ConcurrentQueue<Moment>();
        var transport = new FakeTransport();
        var handler = new HeldHandler();
        var list = Path.Combine(_root, "data", "downloads.json");
        var number = 0;
        var queue = new DownloadQueue(transport, SettingsWithLimit(2), new FakeKeys(), [handler], new DownloadsOptions(list)
        {
            FreeSpace = _ => long.MaxValue / 4,
            Saved = path => moments.Enqueue(new Moment(++number, File.ReadAllText(path), DiskNow(transport))),
        });
        _queues.Add(queue);
        await queue.StartAsync();

        // Add three: a and b run, c waits.
        var jobs = await queue.AddAsync([.. new[] { "a", "b", "c" }.Select(k => Guarantees.Request(k, Loras))]);
        await transport.FetchNumberAsync(2);
        FakeFetch Of(string key) => transport.Open.Single(f => Path.GetFileName(f.Request.DestinationPath) == key + ".safetensors");
        var a = Of("a");
        var b = Of("b");

        // a moves bytes (the first progress is saved); then it is paused and c gets its slot.
        transport.Partials[a.Request.DestinationPath] = 5;
        a.Progress.Report(new TransportProgress(5, Guarantees.Content.Length, 5));
        queue.Pause(jobs[0].Id);
        await StateIs(queue, "a", DownloadState.Paused);
        await transport.FetchNumberAsync(3);
        var c = Of("c");

        // b fails; a continues into its part.
        b.Fail(status: 404);
        await StateIs(queue, "b", DownloadState.Failed);
        queue.Resume(jobs[0].Id);
        await transport.FetchNumberAsync(4);
        var a2 = Of("a");

        // c arrives while its hand-over is held, then the hand-over stays open, and is tried again.
        handler.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        handler.Answer = "The file is saved, but Studio could not add it to the library: not yet.";
        c.Complete(Guarantees.Content);
        await Wait.Until(() => handler.Calls == 1, "c's hand-over to begin");
        Interlocked.Exchange(ref handler.Gate, null)!.SetResult();
        await Wait.Until(() => queue.Current.Jobs.Any(j => j.Request.Key == "c" && j.HandOverOpen), "c's hand-over to stay open");
        handler.Answer = null;
        await queue.RetryArrivalAsync(jobs[2].Id);

        // b is tried again and arrives.
        queue.Resume(jobs[1].Id);
        (await transport.FetchNumberAsync(5)).Complete(Guarantees.Content);
        await StateIs(queue, "b", DownloadState.Done);

        // a is removed while it runs; its part is held a moment.
        transport.Partials[a2.Request.DestinationPath] = 7;
        transport.DeleteFailures = 2;
        await queue.RemoveAsync(jobs[0].Id);

        // The last save is done (a save runs before the event that says what changed).
        await Wait.Until(() => !queue.Current.Jobs.Any(j => j.Request.Key == "a"), "a to be removed");
        queue.Dispose();
        return ([.. moments], DiskNow(transport));
    }

    private Disk DiskNow(FakeTransport transport) => new(FilesIn(Loras), new Dictionary<string, long>(transport.Partials));

    /// <summary>Studio starts after a kill: the list as that save wrote it, the disk as it was at the kill.</summary>
    private async Task<List<string>> StartAfterAKillAtAsync(Moment moment, Disk disk)
    {
        var broken = new List<string>();

        foreach (var file in Directory.GetFiles(Loras))
            File.Delete(file);
        foreach (var (name, content) in disk.Files)
            File.WriteAllText(Path.Combine(Loras, name), content);

        var transport = new FakeTransport();
        foreach (var (path, bytes) in disk.Partials)
            transport.Partials[path] = bytes;

        var handler = new HeldHandler();
        var list = Path.Combine(_root, "kills", $"downloads-{moment.Number}-{Guid.NewGuid():N}.json");
        File.WriteAllText(list, moment.List);
        var queue = new DownloadQueue(transport, SettingsWithLimit(2), new FakeKeys(), [handler], new DownloadsOptions(list) { FreeSpace = _ => long.MaxValue / 4 });
        _queues.Add(queue);
        await queue.StartAsync();

        // What the list said at the kill.
        var stored = JsonNode.Parse(moment.List)!["jobs"]!.AsArray().Select(j => new
        {
            Key = (string)j!["job"]!["request"]!["key"]!,
            State = (string)j["job"]!["state"]!,
            FinalPath = (string?)j["job"]!["finalPath"],
            BytesDone = (long?)j["job"]!["bytesDone"] ?? 0,
            Removing = (bool?)j["removing"] ?? false,
            Arrived = (bool?)j["arrived"] ?? false,
        }).ToList();

        // It settles: every transfer the start began is completed, until nothing runs.
        var until = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < until)
        {
            broken.AddRange(Guarantees.Broken(queue, transport, 2));
            foreach (var fetch in transport.Open)
                fetch.Complete(Guarantees.Content);

            await Task.Delay(20);
            if (transport.Open.Count == 0 && queue.Current.Jobs.All(j => j.State != DownloadState.Running))
                break;
        }

        var jobs = queue.Current.Jobs;
        if (jobs.Any(j => j.State == DownloadState.Running))
            broken.Add("it did not settle: " + string.Join(", ", jobs.Select(j => $"{j.Request.Key}={j.State}")));

        var fetched = transport.Fetches.GroupBy(f => Path.GetFileNameWithoutExtension(f.Request.DestinationPath).Split('_')[0])
            .ToDictionary(g => g.Key, g => g.Count());

        foreach (var job in stored)
        {
            var times = fetched.GetValueOrDefault(job.Key);
            var now = jobs.FirstOrDefault(j => j.Request.Key == job.Key);

            if (job.Removing)
            {
                // A removed job stays removed, and is never downloaded again.
                if (now is not null) broken.Add($"{job.Key} was being removed and came back as {now.State}");
                if (times > 0) broken.Add($"{job.Key} was being removed and was downloaded again");
                continue;
            }

            // Nothing that was in the list and not removed is forgotten.
            if (now is null)
            {
                broken.Add($"{job.Key} ({job.State}) was forgotten");
                continue;
            }

            // A file that is there (done, arrived, or complete under its name) is never downloaded again.
            var fileThere = job.FinalPath is not null && disk.Files.ContainsKey(Path.GetFileName(job.FinalPath));
            if ((job.State == "Done" || job.Arrived || fileThere) && times > 0)
                broken.Add($"{job.Key} ({job.State}{(job.Arrived ? ", arrived" : "")}{(fileThere ? ", its file there" : "")}) was downloaded again");

            // Bytes that had arrived and whose part is gone (only a removal deletes one): fetched again, they would come
            // a second time, from zero.
            var partGone = job.FinalPath is not null && job.BytesDone > 0 && !disk.Partials.ContainsKey(job.FinalPath) && !fileThere;
            if (partGone && times > 0)
                broken.Add($"{job.Key} ({job.State}, {job.BytesDone} bytes, its part deleted) was downloaded again from zero");

            if ((job.Arrived || fileThere) && now.State != DownloadState.Done)
                broken.Add($"{job.Key}'s file was there, but it is {now.State}: '{now.Message}'");

            if (times > 1)
                broken.Add($"{job.Key} was downloaded {times} times");
        }

        foreach (var job in jobs)
        {
            if (!stored.Any(s => s.Key == job.Request.Key))
                broken.Add($"{job.Request.Key} is in the list, but was not in the list at the kill");

            if (job.State == DownloadState.Done && (job.FinalPath is null || !File.Exists(job.FinalPath)))
                broken.Add($"{job.Request.Key} is done without its file");
        }

        queue.Dispose();
        await Task.Delay(20);
        return broken;
    }

    private static Dictionary<string, string> FilesIn(string folder)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.GetFiles(folder))
        {
            try { files[Path.GetFileName(file)] = File.ReadAllText(file); }
            catch (IOException) { }
        }

        return files;
    }

    private static IStudioSettingsStore SettingsWithLimit(int limit)
    {
        var settings = new Mock<IStudioSettingsStore>();
        settings.Setup(s => s.LoadAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new SettingsLoad(new StudioSettings(UpdateChannel.Stable, DownloadsAtOnce: limit), WasReset: false));
        return settings.Object;
    }

    private static Task StateIs(IDownloads queue, string key, DownloadState state) =>
        Wait.Until(() => queue.Current.Jobs.Any(j => j.Request.Key == key && j.State == state), $"{key} to be {state}");
}
