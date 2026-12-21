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

    public ConcurrentQueue<string> Wrong { get; } = new();

    public async Task<string?> ArrivedAsync(DownloadJob job, string finalPath, string? sha256, CancellationToken ct)
    {
        string? text = null;
        try { text = File.ReadAllText(finalPath); }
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
/// Kill points: the list and the LoRA folder, taken after every disk change of the transport and every save of the list
/// (identical ones once). Each is replayed: a fresh queue on that disk must keep every guarantee against what the list said.
/// </summary>
internal sealed class KillReplay(string root, string loras, string list)
{
    public sealed record Moment(string List, Dictionary<string, string> Files);

    private readonly object _gate = new();
    private readonly List<Moment> _moments = [];
    private readonly HashSet<string> _seen = [];

    public List<Moment> Moments
    {
        get { lock (_gate) return [.. _moments]; }
    }

    /// <summary>Takes a kill point; the caller holds the disk's lock (or nothing else writes the folder).</summary>
    public void Capture()
    {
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
        var signature = text + "\n" + string.Join("|", files.OrderBy(f => f.Key).Select(f => f.Key + "=" + f.Value));
        lock (_gate)
        {
            if (_seen.Add(signature))
                _moments.Add(new Moment(text, files));
        }
    }

    public static Dictionary<string, string> Snapshot(string folder)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.GetFiles(folder))
        {
            try { files[Path.GetFileName(file)] = File.ReadAllText(file); }
            catch (IOException) { }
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

    /// <summary>Completes every transfer, tries failed jobs again (three times each), until nothing runs or waits.</summary>
    public static async Task SettleAsync(DownloadQueue queue, DiskTransport transport, int limit, List<string> broken, string where)
    {
        queue.ResumeAll();
        var tries = new Dictionary<Guid, int>();
        var until = DateTime.UtcNow.AddSeconds(8);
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
    }

    /// <summary>Every done job's path holds its key's content, no two done jobs share a path, no content lies there twice.</summary>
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
                     .GroupBy(j => j.FinalPath!, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            yield return $"two done jobs on one path {Path.GetFileName(shared.Key)}";
        }
    }

    /// <summary>What a list says of its jobs.</summary>
    public sealed record StoredJob(string Key, string State, string? FinalPath, bool Removing, bool Arrived);

    public static List<StoredJob> Parse(string list) =>
        [.. JsonNode.Parse(list)!["jobs"]!.AsArray().Select(j => new StoredJob(
            (string)j!["job"]!["request"]!["key"]!,
            (string)j["job"]!["state"]!,
            (string?)j["job"]!["finalPath"],
            (bool?)j["removing"] ?? false,
            (bool?)j["arrived"] ?? false))];

    /// <summary>
    /// Right after a start on a list: nothing being removed is back, nothing else is forgotten, nothing new is there. Returns
    /// the keys whose file is there (done, arrived, or complete under its name): they must never be fetched again.
    /// </summary>
    public static (List<string> Broken, HashSet<string> MustNotFetch) AfterTheStart(List<StoredJob> stored, Dictionary<string, string> files, DownloadQueue queue)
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
            var ownThere = name is not null && files.TryGetValue(name, out var content) && content == Keys.Content(s.Key);
            if (s.State == "Done" || s.Arrived || ownThere)
                mustNot.Add(s.Key);
        }

        foreach (var job in jobs.Where(j => !stored.Any(s => s.Key == j.Request.Key)))
            broken.Add($"{job.Request.Key} is in the list, but was not in it at the kill");

        return (broken, mustNot);
    }

    /// <summary>A fresh queue on the moment's disk and list: it keeps every guarantee and settles.</summary>
    public async Task<List<string>> ReplayAsync(Moment moment, int limit)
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
        var queue = new DownloadQueue(transport, Keys.Settings(limit), new FakeKeys(), [handler], new DownloadsOptions(listFile) { FreeSpace = _ => long.MaxValue / 4 });
        try
        {
            await queue.StartAsync();
            var stored = Parse(moment.List);
            var (afterStart, mustNot) = AfterTheStart(stored, moment.Files, queue);
            broken.AddRange(afterStart);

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

            broken.AddRange(FilesBroken(loras, queue, moment.Files));
            broken.AddRange(handler.Wrong);
        }
        finally
        {
            queue.Dispose();
        }

        return broken;
    }

    /// <summary>Every kill point (or an even spread of <paramref name="cap"/> of them) replayed; the problems, each with its point.</summary>
    public async Task<(int Moments, int Replayed, List<string> Broken)> ReplayAllAsync(int limit, int cap)
    {
        var taken = Moments;
        var chosen = taken.Count <= cap ? taken : [.. Enumerable.Range(0, cap).Select(i => taken[i * taken.Count / cap])];
        var broken = new List<string>();
        foreach (var (moment, index) in chosen.Select((m, i) => (m, i)))
        {
            broken.AddRange((await ReplayAsync(moment, limit)).Select(b => $"a kill at point {index}: {b}"));
            if (broken.Count > 40)
                break;
        }

        return (taken.Count, chosen.Count, broken);
    }

    /// <summary>"seed 3: …" lines without repeats, for a failure message.</summary>
    public static string Lines(IEnumerable<string> broken) =>
        string.Join("\n", broken.Select(b => Regex.Replace(b, "point [0-9]+", "point N")).Distinct().Take(25));
}
