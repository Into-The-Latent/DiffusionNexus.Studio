using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DiffusionNexus.Studio.Core.Settings;
using Moq;

namespace DiffusionNexus.Studio.Downloads.Tests.Support;

/// <summary>
/// The keys of the guarantee tests: each its own content, size and hash; k1/k2, k3/k4 and k5/k6 share a file name (so the
/// collision rule picks names), and k6 has no hash (only its size tells its file apart).
/// </summary>
internal static class Keys
{
    public static readonly string[] All = ["k1", "k2", "k3", "k4", "k5", "k6"];

    public static string Content(string key) => $"content of {key} " + new string('#', int.Parse(key[1..]) * 3);

    /// <summary>What another program wrote over a key's finished file: never a key's content, never its size, never twice the same.</summary>
    public static string Stranger(string key, int step) => $"another program's file {step} where {key} lay, of another size";

    public static DownloadRequest Request(string key, string folder) => new()
    {
        Key = key,
        Title = key,
        Detail = "d",
        Kind = DownloadKind.Lora,
        Url = "https://fixture.invalid/" + key,
        FileName = key switch { "k1" or "k2" => "shared.safetensors", "k3" or "k4" => "other.safetensors", _ => "pair.safetensors" },
        CollisionSuffix = key,
        TargetDirectory = folder,
        SizeBytes = Content(key).Length,
        Sha256 = key == "k6" ? null : Wait.Sha256(Content(key)),
        AskedBy = "a test",
    };

    /// <summary>A held file is read again ten times this far apart: short, so a held file costs the runs little time.</summary>
    public static readonly TimeSpan HeldFileRetry = TimeSpan.FromMilliseconds(5);

    /// <summary>A refused save is tried again this soon (#102): short, so the retries land between the runs' calls.</summary>
    public static readonly TimeSpan SaveRetry = TimeSpan.FromMilliseconds(5);

    public static IStudioSettingsStore Settings(int limit)
    {
        var settings = new Mock<IStudioSettingsStore>();
        settings.Setup(s => s.LoadAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new SettingsLoad(new StudioSettings(UpdateChannel.Stable, DownloadsAtOnce: limit), WasReset: false));
        return settings.Object;
    }
}

/// <summary>A handler that notes any file it is handed that does not hold its key's content; it can be held, and it can refuse.</summary>
internal sealed class CheckingHandler(int seed) : IDownloadKindHandler
{
    private readonly Random _random = new(seed);

    public DownloadKind Kind => DownloadKind.Lora;

    public volatile TaskCompletionSource? Gate;

    public volatile bool Chaos = true;

    /// <summary>Without chaos: what it answers (null: added).</summary>
    public volatile string? Answer;

    /// <summary>The drive is away a moment (the test moved the finished files aside): a file not found is not handed over wrongly.</summary>
    public volatile bool Away;

    /// <summary>Its process was killed: from now on it hands nothing over and reads nothing (a killed process does nothing).</summary>
    public volatile bool Dead;

    public ConcurrentQueue<string> Wrong { get; } = new();

    public async Task<string?> ArrivedAsync(DownloadJob job, string finalPath, string? sha256, CancellationToken ct)
    {
        if (Dead)
            return "The file is saved, but Studio could not add it to the library: Studio was killed.";

        string? text = null;
        try { text = File.ReadAllText(finalPath); }
        catch (IOException ex) when (ex is not (FileNotFoundException or DirectoryNotFoundException) || Away)
        {
            // Another program holds it, or its drive went away after the queue looked: the library could not read it now,
            // as the real handler would say. Not a wrong file.
            return "The file is saved, but Studio could not add it to the library: it could not be read right now.";
        }
        catch (IOException) { }

        if (text != Keys.Content(job.Request.Key))
            Wrong.Enqueue($"{job.Request.Key} was handed {Path.GetFileName(finalPath)} holding '{text}'");

        if (Gate is { } gate)
            await gate.Task;

        int draw;
        lock (_random)
            draw = _random.Next(10);

        if (!Chaos)
            return Answer;

        return draw switch
        {
            0 => throw new InvalidOperationException("The library refused it."),
            1 => "The file is saved, but Studio could not add it to the library: not yet.",
            _ => null,
        };
    }
}

/// <summary>
/// What the user had asked of jobs at a kill point, which a fresh queue must keep: the jobs paused (and not continued since),
/// and the jobs whose Remove was pressed while their part held bytes (with that number).
/// </summary>
internal sealed record Asked(IReadOnlyDictionary<Guid, string> Paused, IReadOnlyDictionary<Guid, (string Key, long Bytes)> Removed)
{
    public static Asked None { get; } = new(new Dictionary<Guid, string>(), new Dictionary<Guid, (string, long)>());

    public string Signature =>
        string.Join(",", Paused.Keys.Order()) + ";" + string.Join(",", Removed.Keys.Order());
}

/// <summary>
/// Kill points: the list and the LoRA folder, taken after every disk change of the transport and every save of the list
/// (identical ones once), with what the user had asked by then (<see cref="Asked"/>). Each is replayed: a fresh queue on that
/// disk must keep every guarantee against what the list said and what the user asked.
/// </summary>
internal sealed class KillReplay(string root, string loras, string list)
{
    public sealed record Moment(string List, Dictionary<string, string> Files, Asked Asked);

    private readonly object _gate = new();
    private readonly List<Moment> _moments = [];
    private readonly HashSet<string> _seen = [];
    private readonly Dictionary<Guid, string> _paused = [];
    private readonly Dictionary<Guid, (string Key, long Bytes)> _removed = [];
    private volatile bool _suspended;

    public List<Moment> Moments
    {
        get { lock (_gate) return [.. _moments]; }
    }

    /// <summary>No kill point is taken meanwhile (the test moved or holds a file: no disk Studio could be killed on).</summary>
    public bool Suspended
    {
        get => _suspended;
        set => _suspended = value;
    }

    // ---------- what the user asked ----------

    /// <summary>Pause was pressed on a job that ran or waited, and its save went through: from now on it must stay paused.</summary>
    public void Paused(Guid id, string key)
    {
        lock (_gate) _paused[id] = key;
    }

    /// <summary>Continue (or Try again) was pressed on a job: its pause and its removal no longer bind.</summary>
    public void Resumed(Guid id)
    {
        lock (_gate)
        {
            _paused.Remove(id);
            _removed.Remove(id);
        }
    }

    public void ResumedAll()
    {
        lock (_gate) _paused.Clear();
    }

    /// <summary>
    /// A key was asked for: a failed job of it is queued again, and a new job of it may come. A job of it that is paused now
    /// stays paused (an add never continues a paused job), so its pause still binds; any other pause of the key no longer does.
    /// </summary>
    public void Added(string key, IReadOnlyList<DownloadJob> now)
    {
        lock (_gate)
        {
            foreach (var id in _paused.Where(p => p.Value == key).Select(p => p.Key).ToList())
            {
                if (now.FirstOrDefault(j => j.Id == id) is not { State: DownloadState.Paused })
                    _paused.Remove(id);
            }

            foreach (var id in _removed.Where(r => r.Value.Key == key).Select(r => r.Key).ToList())
                _removed.Remove(id);
        }
    }

    /// <summary>Remove was pressed on a job whose part held bytes: a kill from now on never brings it back without them.</summary>
    public void RemovePressed(Guid id, string key, long bytes)
    {
        lock (_gate)
        {
            // A removal that fails leaves the job failed, and an add then queues it again: its pause no longer binds.
            _paused.Remove(id);
            if (bytes > 0)
                _removed[id] = (key, bytes);
        }
    }

    /// <summary>The end of a run: what comes now (settling) is the test's doing, not the user's.</summary>
    public void Forget()
    {
        lock (_gate)
        {
            _paused.Clear();
            _removed.Clear();
        }
    }

    public Asked Now()
    {
        lock (_gate)
            return new Asked(new Dictionary<Guid, string>(_paused), new Dictionary<Guid, (string, long)>(_removed));
    }

    /// <summary>The bytes of a job's part on the disk (the part and its state are there), read under the disk's lock.</summary>
    public static long PartBytes(DownloadJob job)
    {
        if (job.State == DownloadState.Done || job.FinalPath is not { } path)
            return 0;

        try
        {
            var part = new FileInfo(path + ".part");
            return part.Exists && File.Exists(path + ".part.json") ? part.Length : 0;
        }
        catch (IOException)
        {
            return 0;
        }
    }

    /// <summary>Takes a kill point; the caller holds the disk's lock (or nothing else writes the folder).</summary>
    public void Capture()
    {
        if (_suspended)
            return;

        // What was asked is read first: a pause noted once its save went through is then on the disk read below.
        var asked = Now();
        string? text = null;
        for (var attempt = 0; attempt < 50 && text is null; attempt++)
        {
            try
            {
                if (!File.Exists(list))
                    return;
                text = File.ReadAllText(list);
            }
            catch (IOException)
            {
                Thread.Sleep(1);
            }
        }

        if (text is null)
            return;

        var files = Snapshot(loras);
        var signature = text + "\n" + string.Join("|", files.OrderBy(f => f.Key).Select(f => f.Key + "=" + f.Value)) + "\n" + asked.Signature;
        lock (_gate)
        {
            if (_seen.Add(signature))
                _moments.Add(new Moment(text, files, asked));
        }
    }

    public static Dictionary<string, string> Snapshot(string folder)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.GetFiles(folder))
        {
            try { files[Path.GetFileName(file)] = File.ReadAllText(file); }
            catch (IOException) { } // gone since it was listed, or held a moment
            catch (UnauthorizedAccessException) { } // its delete is pending (another handle still open): it is going
        }

        return files;
    }

    /// <summary>The invariants of a running queue (open transfers read before and after the list, so the check is strict).</summary>
    public static IEnumerable<string> Broken(DownloadQueue queue, DiskTransport transport, int limit)
    {
        var before = transport.Open;
        var jobs = queue.Current.Jobs;
        var after = transport.Open;

        if (before.Count > limit)
            yield return $"{before.Count} open transfers, the limit is {limit}";
        if (before.GroupBy(f => f.Destination, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } two)
            yield return $"two transfers into {two.Key}";
        if (jobs.GroupBy(j => j.Request.Key).FirstOrDefault(g => g.Count() > 1) is { } twice)
            yield return $"two jobs with the key {twice.Key}";
        foreach (var fetch in before.Where(after.Contains))
        {
            if (!jobs.Any(j => j.State == DownloadState.Running && !j.HandingOver && string.Equals(j.FinalPath, fetch.Destination, StringComparison.OrdinalIgnoreCase)))
                yield return $"a transfer into {Path.GetFileName(fetch.Destination)} for a job that is not running in the list";
        }
    }

    /// <summary>The owner of an open transfer (the job whose name it writes), or null.</summary>
    public static string? Owner(DownloadQueue queue, DiskFetch fetch) =>
        queue.Current.Jobs.FirstOrDefault(j => string.Equals(j.FinalPath, fetch.Destination, StringComparison.OrdinalIgnoreCase))?.Request.Key;

    /// <summary>Completes every transfer, tries failed jobs again (three times each), until nothing runs or waits and no file is read.</summary>
    public static async Task SettleAsync(DownloadQueue queue, DiskTransport transport, int limit, List<string> broken, string where)
    {
        queue.ResumeAll();
        var tries = new Dictionary<Guid, int>();
        var until = DateTime.UtcNow + Wait.Limit; // it ends as soon as all is settled; a busy PC must not fail it (#102)
        while (DateTime.UtcNow < until)
        {
            foreach (var fetch in transport.Open)
            {
                if (Owner(queue, fetch) is { } owner)
                    fetch.Complete(Keys.Content(owner));
            }

            foreach (var failed in queue.Current.Jobs.Where(j => j.State == DownloadState.Failed))
            {
                tries[failed.Id] = tries.GetValueOrDefault(failed.Id) + 1;
                if (tries[failed.Id] <= 3)
                    queue.Resume(failed.Id);
            }

            await Task.Delay(10);
            broken.AddRange(Broken(queue, transport, limit).Select(b => $"{where}: {b}"));
            if (transport.Open.Count == 0
                && queue.Current.Jobs.All(j => j.State == DownloadState.Done || (j.State == DownloadState.Failed && tries.GetValueOrDefault(j.Id) > 3)))
            {
                break;
            }
        }

        var end = queue.Current.Jobs;
        if (end.Any(j => j.State is DownloadState.Running or DownloadState.Queued))
            broken.Add($"{where}: it did not settle: " + string.Join(", ", end.Select(j => $"{j.Request.Key}={j.State} '{j.Message}'")));

        // The start hands open files over again in the background, and an add does too. One hand-over runs at a time, so after this
        // call none reads a file any more, which the next replay deletes (#128).
        try { await queue.RetryOpenArrivalsAsync().WaitAsync(Wait.Limit); }
        catch (TimeoutException) { broken.Add($"{where}: a hand-over never ended"); }
    }

    /// <summary>
    /// Every done job's path holds its key's content, no two done jobs share a path unless their content is the same (two keys
    /// of one content share one file, as decided), no content lies there twice.
    /// </summary>
    public static IEnumerable<string> FilesBroken(string loras, DownloadQueue queue, Dictionary<string, string>? before)
    {
        var files = Snapshot(loras).Where(f => !f.Key.EndsWith(".part", StringComparison.Ordinal) && !f.Key.EndsWith(".part.json", StringComparison.Ordinal)).ToList();
        foreach (var same in files.GroupBy(f => f.Value).Where(g => g.Count() > 1 && g.Key != Keys.Content("k6")))
        {
            // A copy the disk already held twice before is not the queue's doing.
            if (before is null || before.Count(f => f.Value == same.Key && !f.Key.EndsWith(".part", StringComparison.Ordinal)) < 2)
                yield return $"the same file twice ({same.Key}): {string.Join(", ", same.Select(f => f.Key))}";
        }

        foreach (var job in queue.Current.Jobs.Where(j => j.State == DownloadState.Done))
        {
            var text = job.FinalPath is not null && File.Exists(job.FinalPath) ? File.ReadAllText(job.FinalPath) : null;
            if (text != Keys.Content(job.Request.Key))
                yield return $"{job.Request.Key} is done, but its path {Path.GetFileName(job.FinalPath)} holds '{text}'";
        }

        foreach (var shared in queue.Current.Jobs.Where(j => j.State == DownloadState.Done && j.FinalPath is not null)
                     .GroupBy(j => j.FinalPath!, StringComparer.OrdinalIgnoreCase)
                     .Where(g => g.Select(j => Keys.Content(j.Request.Key)).Distinct().Count() > 1))
        {
            yield return $"two done jobs of different content on one path {Path.GetFileName(shared.Key)}";
        }
    }

    /// <summary>
    /// The user asks again for every done job whose file is not its own any more (another program replaced it): the queue
    /// must fetch it again, not answer with the done job.
    /// </summary>
    public static async Task AskAgainForReplacedFilesAsync(DownloadQueue queue, string loras)
    {
        List<DownloadRequest> again = [];
        foreach (var job in queue.Current.Jobs.Where(j => j.State == DownloadState.Done))
        {
            string? text = null;
            try { text = job.FinalPath is null ? null : File.ReadAllText(job.FinalPath); }
            catch (IOException) { }

            if (text != Keys.Content(job.Request.Key))
                again.Add(Keys.Request(job.Request.Key, loras));
        }

        if (again.Count > 0)
            await queue.AddAsync(again);
    }

    /// <summary>What a list says of its jobs.</summary>
    public sealed record StoredJob(Guid Id, string Key, string State, string? FinalPath, bool Removing, bool Arrived);

    public static List<StoredJob> Parse(string list) =>
        [.. JsonNode.Parse(list)!["jobs"]!.AsArray().Select(j => new StoredJob(
            Guid.Parse((string)j!["job"]!["id"]!),
            (string)j["job"]!["request"]!["key"]!,
            (string)j["job"]!["state"]!,
            (string?)j["job"]!["finalPath"],
            (bool?)j["removing"] ?? false,
            (bool?)j["arrived"] ?? false))];

    /// <summary>
    /// Right after a start on a list: nothing being removed is back, nothing else is forgotten, nothing new is there, and
    /// nothing the user paused runs or waits to run. Returns the keys whose file is there (done, arrived, or complete under
    /// its name, and not replaced by another program): they must never be fetched again.
    /// </summary>
    public static (List<string> Broken, HashSet<string> MustNotFetch) AfterTheStart(
        List<StoredJob> stored, Dictionary<string, string> files, DownloadQueue queue, Asked asked)
    {
        var broken = new List<string>();
        var mustNot = new HashSet<string>();
        var jobs = queue.Current.Jobs;
        foreach (var s in stored)
        {
            var now = jobs.FirstOrDefault(j => j.Request.Key == s.Key);
            if (s.Removing)
            {
                if (now is not null)
                    broken.Add($"{s.Key} was being removed and came back as {now.State}");
                continue;
            }

            if (now is null)
            {
                broken.Add($"{s.Key} ({s.State}) was forgotten");
                continue;
            }

            var name = s.FinalPath is null ? null : Path.GetFileName(s.FinalPath);
            string? content = null;
            var there = name is not null && files.TryGetValue(name, out content);
            var ownThere = there && content == Keys.Content(s.Key);
            if (((s.State == "Done" || s.Arrived) && !(there && !ownThere)) || ownThere)
                mustNot.Add(s.Key);
        }

        foreach (var job in jobs.Where(j => !stored.Any(s => s.Key == j.Request.Key)))
            broken.Add($"{job.Request.Key} is in the list, but was not in it at the kill");

        // A pause is kept: the job the user paused neither runs nor waits to run after the kill (its file may have arrived
        // meanwhile, or it failed: both are fine).
        foreach (var (id, key) in asked.Paused)
        {
            if (jobs.FirstOrDefault(j => j.Id == id) is { } now && (now.State == DownloadState.Queued || (now.State == DownloadState.Running && !now.HandingOver)))
            {
                var s = stored.FirstOrDefault(s => s.Id == id);
                broken.Add($"{key} was paused, and after the kill it {(now.State == DownloadState.Queued ? "waits to run" : "runs")} again"
                    + $" (the list said {s?.State}{(s?.Removing == true ? ", being removed" : "")})");
            }
        }

        return (broken, mustNot);
    }

    /// <summary>
    /// Stored jobs whose complete file a kill may have left under their name (not done, not marked arrived or removing, the
    /// file there, no unfinished part beside it): the start checks them. Another program may hold such a file just then.
    /// </summary>
    private static List<string> UnmarkedCompleteFiles(string list, Dictionary<string, string> files) =>
        [.. Parse(list)
            .Where(s => s.State != "Done" && !s.Arrived && !s.Removing && s.FinalPath is not null
                && files.ContainsKey(Path.GetFileName(s.FinalPath)) && !files.ContainsKey(Path.GetFileName(s.FinalPath) + ".part"))
            .Select(s => Path.GetFileName(s.FinalPath!))];

    /// <summary>Another program opens those files without sharing (the caller disposes them); one it cannot open is skipped.</summary>
    public static List<FileStream> HoldUnmarkedCompleteFiles(string loras, string list, Dictionary<string, string> files)
    {
        var held = new List<FileStream>();
        foreach (var name in UnmarkedCompleteFiles(list, files))
        {
            try { held.Add(new FileStream(Path.Combine(loras, name), FileMode.Open, FileAccess.Read, FileShare.None)); }
            catch (IOException) { }
        }

        return held;
    }

    /// <summary>
    /// A fresh queue on the moment's disk and list: it keeps every guarantee and settles. With <paramref name="held"/>,
    /// another program holds the files a kill left complete under their names while the queue starts.
    /// </summary>
    public async Task<List<string>> ReplayAsync(Moment moment, int limit, bool held = false)
    {
        var broken = new List<string>();
        foreach (var file in Directory.GetFiles(loras))
            File.Delete(file);
        foreach (var (name, content) in moment.Files)
            File.WriteAllText(Path.Combine(loras, name), content);

        var listFile = Path.Combine(root, "data", $"replay-{Guid.NewGuid():N}.json");
        File.WriteAllText(listFile, moment.List);
        var transport = new DiskTransport(new object(), () => { });
        var handler = new CheckingHandler(1) { Chaos = false };
        var queue = new DownloadQueue(transport, Keys.Settings(limit), new FakeKeys(), [handler], new DownloadsOptions(listFile) { FreeSpace = _ => long.MaxValue / 4, HeldFileRetry = Keys.HeldFileRetry, SaveRetry = Keys.SaveRetry });
        var holds = held ? HoldUnmarkedCompleteFiles(loras, moment.List, moment.Files) : [];
        try
        {
            var stored = Parse(moment.List);
            List<string> afterStart;
            HashSet<string> mustNot;
            try
            {
                await queue.StartAsync();
                if (holds.Count > 0)
                    await Wait.Until(() => !queue.Current.Jobs.Any(j => j.Checking), "the start's check of the held files");
                (afterStart, mustNot) = AfterTheStart(stored, moment.Files, queue, moment.Asked);
            }
            finally
            {
                holds.ForEach(h => h.Dispose());
            }

            broken.AddRange(afterStart.Select(b => held ? $"(its files held at the start) {b}" : b));

            // The user asks again for what another program replaced; then everything settles.
            await AskAgainForReplacedFilesAsync(queue, loras);
            await SettleAsync(queue, transport, limit, broken, "settling");
            var jobs = queue.Current.Jobs;
            foreach (var fetch in transport.Fetches)
            {
                var owner = jobs.FirstOrDefault(j => string.Equals(j.FinalPath, fetch.Destination, StringComparison.OrdinalIgnoreCase))?.Request.Key;
                if (owner is not null && mustNot.Contains(owner))
                    broken.Add($"{owner}'s file was there, and it was downloaded again into {Path.GetFileName(fetch.Destination)}");
                if (owner is null && stored.FirstOrDefault(s => s.Removing && string.Equals(s.FinalPath, fetch.Destination, StringComparison.OrdinalIgnoreCase)) is { } removed)
                    broken.Add($"{removed.Key} was being removed and was downloaded again");
            }

            // Bytes that had arrived in a part with its state are never fetched again from zero.
            foreach (var s in stored.Where(s => !s.Removing && s.FinalPath is not null))
            {
                var name = Path.GetFileName(s.FinalPath!);
                if (moment.Files.TryGetValue(name + ".part", out var part) && part.Length > 0 && moment.Files.ContainsKey(name + ".part.json")
                    && transport.Fetches.Any(f => f.FromZero && string.Equals(f.Destination, s.FinalPath, StringComparison.OrdinalIgnoreCase)))
                {
                    broken.Add($"{s.Key} had {part.Length} bytes in its part and was fetched again from zero");
                }
            }

            // A Remove pressed on a job with bytes in its part: the kill comes before the removal began (the job and its part
            // are both still there), or after its mark was saved (it is gone). The job never comes back without its bytes. A list
            // that never learned the name (as when its saves were refused since the job began) cannot lead to the part, with or without a
            // Remove: that is no removal's doing (#128).
            foreach (var (id, (key, bytes)) in moment.Asked.Removed)
            {
                if (stored.FirstOrDefault(s => s.Id == id) is not { Removing: false, FinalPath: not null } s)
                    continue;

                if (transport.Fetches.Any(f => f.FromZero && jobs.FirstOrDefault(j => string.Equals(j.FinalPath, f.Destination, StringComparison.OrdinalIgnoreCase))?.Id == id))
                    broken.Add($"{key}'s Remove was pressed with {bytes} bytes in its part; after the kill it came back ({s.State}) and was fetched again from zero");
            }

            broken.AddRange(FilesBroken(loras, queue, moment.Files));
            broken.AddRange(handler.Wrong);
        }
        finally
        {
            queue.Dispose();
        }

        return broken;
    }

    /// <summary>
    /// Every kill point (or an even spread of <paramref name="cap"/> of them) replayed; the problems, each with its point. A
    /// point that left a complete file under a job's name unmarked is replayed once more with that file held at the start.
    /// </summary>
    public async Task<(int Moments, int Replayed, List<string> Broken)> ReplayAllAsync(int limit, int cap)
    {
        var taken = Moments;
        var chosen = taken.Count <= cap ? taken : [.. Enumerable.Range(0, cap).Select(i => taken[i * taken.Count / cap])];
        var broken = new List<string>();
        foreach (var (moment, index) in chosen.Select((m, i) => (m, i)))
        {
            broken.AddRange((await ReplayAsync(moment, limit)).Select(b => $"a kill at point {index}: {b}"));
            if (UnmarkedCompleteFiles(moment.List, moment.Files).Count > 0)
                broken.AddRange((await ReplayAsync(moment, limit, held: true)).Select(b => $"a kill at point {index}: {b}"));
            if (broken.Count > 40)
                break;
        }

        return (taken.Count, chosen.Count, broken);
    }

    /// <summary>"seed 3: …" lines without repeats, for a failure message.</summary>
    public static string Lines(IEnumerable<string> broken) =>
        string.Join("\n", broken.Select(b => Regex.Replace(b, "point [0-9]+", "point N")).Distinct().Take(25));
}
