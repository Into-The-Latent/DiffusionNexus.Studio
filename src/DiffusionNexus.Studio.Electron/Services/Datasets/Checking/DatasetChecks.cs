using System.Collections.Concurrent;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Selection;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Electron.Services.Datasets.Checking;

/// <inheritdoc cref="IDatasetChecks"/>
public sealed class DatasetChecks(DatasetReader reader, ILogger<DatasetChecks>? logger = null) : IDatasetChecks, IDisposable
{
    // A picture of 50 megapixels takes 200 MB while it is looked at, and the PC is used for other things meanwhile.
    private static readonly int Threads = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);

    private readonly ILogger _log = logger ?? NullLogger<DatasetChecks>.Instance;
    private readonly Lock _gate = new();
    private volatile CheckRun? _current;
    private CancellationTokenSource? _stop;
    private int _measures;

    // Of the version that was checked last, so that "Check again" looks only at what changed. Only the one run touches it.
    private Known _known = new("", new Dictionary<string, Measured>(), new HashSet<string>(), []);

    /// <param name="Pictures">By <see cref="DatasetMediaKeys.KeyOf"/>: another file under the name is another key.</param>
    /// <param name="Compared">The keys of the pictures that were all compared with each other.</param>
    /// <param name="Pairs">By key too.</param>
    private sealed record Known(string Folder, IReadOnlyDictionary<string, Measured> Pictures, IReadOnlySet<string> Compared, IReadOnlyList<SamePair> Pairs);

    public CheckRun? Current => _current;

    public event Action? Changed;

    /// <summary>For the tests: how many pictures were looked at.</summary>
    internal int Measures => Volatile.Read(ref _measures);

    /// <summary>For the tests: after a picture was looked at, and before its file is compared with the one that was listed.</summary>
    internal Action<DatasetMedia>? BeforeLastLook { get; set; }

    public bool Start(DatasetVersion version, LoraKind kind)
    {
        ArgumentNullException.ThrowIfNull(version);

        CancellationToken ct;
        lock (_gate)
        {
            if (_current is { End: CheckEnd.None }) return false;

            _stop?.Dispose();
            _stop = new CancellationTokenSource();
            ct = _stop.Token;
            _current = new CheckRun((_current?.Id ?? 0) + 1, version.Folder, CheckPhase.Looking, 0, version.Pictures, CheckEnd.None, null, null);
        }

        Changed?.Invoke();
        _ = Task.Run(() => Run(version, kind, ct), CancellationToken.None);
        return true;
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (_current is { End: CheckEnd.None }) _stop?.Cancel();
        }
    }

    public void Dispose() => Stop();

    private void Run(DatasetVersion version, LoraKind kind, CancellationToken ct)
    {
        var step = _log.Step("The check of a dataset", version.Folder);
        try
        {
            // Trash is not trained with. A video is another matter altogether.
            var pictures = reader.ReadContent(version, CancellationToken.None).Items.Where(i => !i.Media.IsVideo && i.Rating != ImageRating.Trash).ToList();
            var seen = Look(version.Folder, [.. pictures.Select(i => i.Media)], ct);
            var pairs = Compare(version.Folder, pictures, seen, ct);
            if (!Directory.Exists(version.Folder)) throw new DirectoryNotFoundException();

            var wasStopped = ct.IsCancellationRequested;
            var (result, problem) = Keep(version.Folder, pictures, seen, pairs, kind, !wasStopped);
            if (problem is not null) _log.Warning("The result of a dataset's check could not be saved.", problem);

            var text = $"{LogText.Count(seen.Count, "picture", "pictures")}, {result.Last!.Fixes} to fix, {result.Last.Looks} to look at, {result.Last.Notes} notes";
            if (wasStopped) step.Stopped(text);
            else step.Done(text);
            Set(run => run with { End = wasStopped ? CheckEnd.Stopped : CheckEnd.Done, Problem = problem, Result = result });
        }
        catch (Exception ex)
        {
            step.Failed(ex);
            Set(run => run with
            {
                End = CheckEnd.Failed,
                Problem = ex is DirectoryNotFoundException ? "The check ended: the folder of this version is no longer there." : $"The check ended: {ex.Message}"
            });
        }
    }

    // ---------- each picture by itself ----------

    private Dictionary<string, Measured> Look(string folder, List<DatasetMedia> pictures, CancellationToken ct)
    {
        var known = string.Equals(_known.Folder, folder, StringComparison.OrdinalIgnoreCase) ? _known : new Known(folder, new Dictionary<string, Measured>(), new HashSet<string>(), []);
        var seen = new ConcurrentDictionary<string, Measured>();
        var unread = new ConcurrentQueue<string>();
        Set(run => run with { Total = pictures.Count });

        Each(pictures, ct, media =>
        {
            var key = DatasetMediaKeys.KeyOf(media);
            if (known.Pictures.TryGetValue(key, out var before)) seen[key] = before;
            else if (Measure(media, unread, ct) is { } measured) seen[key] = measured;
            Set(run => run with { Done = run.Done + 1 });
        });

        if (!unread.IsEmpty && Directory.Exists(folder))
            _log.Warning($"{LogText.Count(unread.Count, "picture", "pictures")} could not be read for the check of a dataset.", LogText.List(unread.Order(StringComparer.OrdinalIgnoreCase)));

        _known = known with { Pictures = seen };
        return new Dictionary<string, Measured>(seen);
    }

    /// <returns>Null: nothing can be said of this file right now.</returns>
    private Measured? Measure(DatasetMedia media, ConcurrentQueue<string> unread, CancellationToken ct)
    {
        try
        {
            Interlocked.Increment(ref _measures);
            var measured = PictureMeasurer.Measure(media, ct);
            BeforeLastLook?.Invoke(media);

            // What was seen is of the file that was listed, or of none.
            return DatasetMediaKeys.IsAsListed(media) ? measured : null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            // In use, on a drive that dropped out, or too large for the memory that is left (Skia says so with a plain exception): no fault of the picture.
            unread.Enqueue($"{media.Name}: {ex.Message}");
            return null;
        }
    }

    // ---------- each with the others ----------

    private List<SamePair> Compare(string folder, List<DatasetItem> pictures, Dictionary<string, Measured> seen, CancellationToken ct)
    {
        var names = pictures.Select(p => (p.Media.Name, Key: DatasetMediaKeys.KeyOf(p.Media))).Where(p => seen.ContainsKey(p.Key)).ToList();
        var nameOf = names.ToDictionary(p => p.Key, p => p.Name);
        var compared = names.Select(p => p.Key).Where(_known.Compared.Contains).ToHashSet();
        var pairs = new ConcurrentBag<SamePair>(_known.Pairs.Where(p => compared.Contains(p.A) && compared.Contains(p.B)));

        // The new ones first: each of them is compared with everything behind it, and the old ones among each other were compared before.
        var order = names.Where(p => seen[p.Key].Grey is not null).OrderBy(p => compared.Contains(p.Key)).Select(p => p.Key).ToList();
        var fresh = order.Count(k => !compared.Contains(k));
        if (fresh > 0 && !ct.IsCancellationRequested)
        {
            Set(run => run with { Phase = CheckPhase.Comparing, Done = 0, Total = order.Count });
            var looks = new PictureLook[order.Count];
            Each(Enumerable.Range(0, order.Count), ct, i => looks[i] = PictureLook.Of(seen[order[i]].Content, seen[order[i]].Grey!));
            Set(run => run with { Total = fresh });
            Each(Enumerable.Range(0, fresh), ct, i =>
            {
                for (var j = i + 1; j < order.Count && !ct.IsCancellationRequested; j++)
                {
                    var how = seen[order[i]].Measure.IsEmpty || seen[order[j]].Measure.IsEmpty
                        ? looks[i].Content.AsSpan().SequenceEqual(looks[j].Content) ? SameHow.File : null
                        : SamePictures.Compare(looks[i], looks[j]);
                    if (how is { } same) pairs.Add(new SamePair(order[i], order[j], same));
                }

                Set(run => run with { Done = run.Done + 1 });
            });
        }

        // A stopped one has not compared all the new ones, so they are new again the next time.
        if (!ct.IsCancellationRequested) compared = [.. nameOf.Keys];
        _known = _known with { Compared = compared, Pairs = [.. pairs.Where(p => compared.Contains(p.A) && compared.Contains(p.B))] };
        return
        [
            .. pairs.Select(p => (A: nameOf[p.A], B: nameOf[p.B], p.How))
                .Select(p => StringComparer.OrdinalIgnoreCase.Compare(p.A, p.B) <= 0 ? new SamePair(p.A, p.B, p.How) : new SamePair(p.B, p.A, p.How))
                .OrderBy(p => p.A, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.B, StringComparer.OrdinalIgnoreCase)
        ];
    }

    // ---------- what is kept ----------

    private static (CheckRecord Record, string? Problem) Keep(
        string folder, List<DatasetItem> pictures, Dictionary<string, Measured> seen, List<SamePair> pairs, LoraKind kind, bool isComplete)
    {
        try
        {
            return (CheckFile.Change(folder, With), null);
        }
        catch (DatasetFileException ex)
        {
            return (With(CheckFile.Read(folder).Record), ex.Message);
        }

        CheckRecord With(CheckRecord before)
        {
            // What a stopped run did not reach is known from the time before, as long as it is the same file. What a whole one could not open is not: it was compared with
            // nothing, and its old measure would let it pass for a picture without a double.
            var measures = new Dictionary<string, PictureMeasure>(StringComparer.OrdinalIgnoreCase);
            foreach (var media in pictures.Select(p => p.Media))
            {
                if (seen.TryGetValue(DatasetMediaKeys.KeyOf(media), out var now)) measures[media.Name] = now.Measure;
                else if (!isComplete && before.Pictures.TryGetValue(media.Name, out var then) && then.Length == media.Length && then.LastWriteUtc == media.LastWriteUtc) measures[media.Name] = then;
            }

            var all = isComplete ? pairs : pairs.Union(before.Pairs.Where(p => IsTheSame(p.A) && IsTheSame(p.B))).ToList();
            var checkedPictures = pictures.Select(p => new CheckedPicture(
                p.Media.Name, p.Media.Length, p.Media.LastWriteUtc, p.CaptionError is null ? p.Caption : null, measures.GetValueOrDefault(p.Media.Name))).ToList();
            var findings = CheckRules.Judge(checkedPictures, all, before.Settings, before.Settings.Kind ?? kind);
            var sum = CheckSummary.Of(checkedPictures, findings, before.Fine, everythingWasChecked: false);
            var looks = findings.Count(f => f.Weight == CheckWeight.Look && !before.Fine.Contains(f.Fingerprint));
            return before with
            {
                Pictures = measures, Pairs = all, IsComplete = isComplete, History = [.. before.History, new CheckedOnce(DateTime.UtcNow, sum.Number, sum.Fixes, looks, sum.Notes)]
            };

            bool IsTheSame(string name) => measures.TryGetValue(name, out var now) && before.Pictures.TryGetValue(name, out var then) && now == then;
        }
    }

    // ---------- helpers ----------

    // A stop ends it without an exception: what is there by then is used.
    private static void Each<T>(IEnumerable<T> items, CancellationToken ct, Action<T> work)
    {
        try
        {
            Parallel.ForEach(items, new ParallelOptions { MaxDegreeOfParallelism = Threads, CancellationToken = ct }, work);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Set(Func<CheckRun, CheckRun> change)
    {
        lock (_gate) _current = change(_current!);
        Changed?.Invoke();
    }
}
