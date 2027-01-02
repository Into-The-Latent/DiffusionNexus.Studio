using System.Collections.Concurrent;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Electron.Services.Datasets.Checking;

/// <inheritdoc cref="IDatasetChecks"/>
public sealed class DatasetChecks(DatasetReader reader, ITaggerFiles files, IPictureTagger tagger, TaggerScores scores, ILogger<DatasetChecks>? logger = null) : IDatasetChecks, IDisposable
{
    internal const string NotLoadedText = "The picture tagger could not be started. The console says why.";
    internal const string NoneShownText = "None of the pictures could be shown to the picture tagger. The console says why.";
    internal const string SomeNotShownText = "Some pictures could not be shown to the picture tagger. The console says which.";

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

    public long BytesToFetch() => files.BytesToFetch();

    public bool IsTaggerDeclined { get; set; }

    public bool Start(DatasetVersion version, LoraKind kind, bool withTagger)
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
        _ = Task.Run(() => RunAsync(version, kind, withTagger, ct), CancellationToken.None);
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

    private async Task RunAsync(DatasetVersion version, LoraKind kind, bool withTagger, CancellationToken ct)
    {
        var step = _log.Step("The check of a dataset", version.Folder);
        try
        {
            // Trash is not trained with. A video is another matter altogether.
            var (pictures, videos) = ContentOf(version);
            var seen = Look(version.Folder, [.. pictures.Select(i => i.Media)], ct);
            var pairs = Compare(version.Folder, pictures, seen, ct);
            if (!Directory.Exists(version.Folder)) throw new DirectoryNotFoundException();

            var isComplete = !ct.IsCancellationRequested;
            var stills = pictures.Where(p => seen.TryGetValue(DatasetMediaKeys.KeyOf(p.Media), out var look) && look.Measure.State == MeasureState.Measured).ToList();
            var known = scores.Read(stills.Select(p => p.Media));
            var (result, problem) = Keep(version.Folder, pictures, seen, pairs, kind, known, isComplete, videos);
            if (problem is not null) _log.Warning("The result of a dataset's check could not be saved.", problem);

            // The quick part is over: whoever shows it need not wait for the tagger.
            string? notCompared = null;
            var isToRead = stills.Where(p => !known.Has(p.Media.Name)).Select(p => p.Media).ToList();
            if (withTagger && isComplete && isToRead.Count > 0 && (stills.Count >= VarietyRules.LeastPictures || pictures.Any(p => p.CaptionError is null && !string.IsNullOrWhiteSpace(p.Caption))))
            {
                Set(run => run with { Phase = CheckPhase.Loading, Done = 0, Total = isToRead.Count, Problem = problem, Result = result, Scores = known });
                notCompared = await ReadAsync(isToRead, ct);
                known = scores.Read(stills.Select(p => p.Media));
                (result, problem) = CountAgain(version, result, problem, kind, known);
            }

            var text = $"{LogText.Count(seen.Count, "picture", "pictures")}, {result.Last!.Fixes} to fix, {result.Last.Looks} to look at, {result.Last.Notes} notes";
            var wasStopped = ct.IsCancellationRequested;
            if (wasStopped) step.Stopped(text);
            else step.Done(text);
            Set(run => run with { End = wasStopped ? CheckEnd.Stopped : CheckEnd.Done, Problem = problem, Result = result, Scores = known, NotCompared = notCompared });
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

    private (List<DatasetItem> Pictures, int Videos) ContentOf(DatasetVersion version)
    {
        var items = reader.ReadContent(version, CancellationToken.None).Items;
        return ([.. items.Where(i => !i.Media.IsVideo && i.Rating != ImageRating.Trash)], items.Count(i => i.Media.IsVideo));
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

    // ---------- what the tagger sees ----------

    /// <returns>Why they were not read, as a sentence; null when they were, or when it was stopped. What was read by then is kept.</returns>
    private async Task<string?> ReadAsync(List<DatasetMedia> pictures, CancellationToken ct)
    {
        var step = _log.Step("The comparison of captions with their pictures", LogText.Count(pictures.Count, "picture", "pictures"));
        try
        {
            var paths = await files.GetAsync((there, all) => Set(run => run with { Phase = CheckPhase.Fetching, Done = (int)there, Total = (int)all }), ct);
            Set(run => run with { Phase = CheckPhase.Loading, Done = 0, Total = pictures.Count });
            await using var use = await tagger.UseAsync(paths.Model, paths.Words, Math.Max(1, Environment.ProcessorCount / 2), ct);

            Set(run => run with { Phase = CheckPhase.Reading, Done = 0, Total = pictures.Count });
            var unread = new List<string>();
            foreach (var picture in pictures)
            {
                if (await ReadAsync(use, picture, ct) is { } why) unread.Add($"{picture.Name}: {why}");
                Set(run => run with { Done = run.Done + 1 });
            }

            if (unread.Count > 0) _log.Warning($"{LogText.Count(unread.Count, "picture", "pictures")} could not be shown to the tagger.", LogText.List(unread));
            step.Done(LogText.Count(pictures.Count - unread.Count, "picture", "pictures"));
            return unread.Count == 0 ? null : unread.Count == pictures.Count ? NoneShownText : SomeNotShownText;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            step.Stopped();
            return null;
        }
        catch (TaggerNotThereException ex)
        {
            step.Stopped(detail: ex.Message);
            return ex.Message;
        }
        catch (Exception ex)
        {
            step.Failed(ex);
            return NotLoadedText;
        }
    }

    /// <returns>Why it could not be read; null when it was.</returns>
    private async Task<string?> ReadAsync(ITaggerUse use, DatasetMedia picture, CancellationToken ct)
    {
        try
        {
            if (!DatasetMediaKeys.IsAsListed(picture)) return "it is another file by now, or gone";

            var said = await use.ScoreAsync(picture.Path, ct);
            if (!DatasetMediaKeys.IsAsListed(picture)) return "it changed while it was read";

            scores.Save(picture, use.Words, said);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return ex.Message;
        }
    }

    // ---------- what is kept ----------

    // The tagger takes a minute or more. The numbers of this check are of the captions and ratings as they are at its end. Its time stays: it is the same check.
    private (CheckRecord Record, string? Problem) CountAgain(DatasetVersion version, CheckRecord result, string? problem, LoraKind kind, WordScores known)
    {
        try
        {
            var (pictures, videos) = ContentOf(version);
            return (CheckFile.Change(version.Folder, before =>
            {
                var now = before.Last?.AtUtc == result.Last!.AtUtc ? before : result.Into(before);
                return now.WithLine(Count(result.Last.AtUtc, Checked(pictures, now.Pictures), now.Pairs, now, kind, known, videos));
            }), null);
        }
        catch (Exception ex) when (ex is DatasetFileException or IOException or UnauthorizedAccessException)
        {
            // The quick part's numbers are kept, or cannot be: that was said.
            _log.Debug("The numbers of a dataset's check could not be counted again.", ex.Message);
            return (result, problem);
        }
    }

    private static List<CheckedPicture> Checked(List<DatasetItem> pictures, IReadOnlyDictionary<string, PictureMeasure> measures) =>
    [
        .. pictures.Select(p => new CheckedPicture(
            p.Media.Name, p.Media.Length, p.Media.LastWriteUtc, p.CaptionError is null ? p.Caption : null,
            measures.GetValueOrDefault(p.Media.Name) is { } m && m.Length == p.Media.Length && m.LastWriteUtc == p.Media.LastWriteUtc ? m : null))
    ];

    private static CheckedOnce Count(DateTime at, List<CheckedPicture> pictures, IReadOnlyList<SamePair> pairs, CheckRecord of, LoraKind kind, WordScores known, int videos)
    {
        var (findings, _, variety, belongs) = CheckRules.JudgeAll(pictures, pairs, of.Settings, of.Settings.Kind ?? kind, known);
        var sum = CheckSummary.Of(pictures, findings, of.Fine, everythingWasChecked: false);
        var rating = CheckRating.Of(pictures, findings, pairs, of.Fine, variety, everyCaptionWasCompared: false, of.IsComplete, videos, belongs).Level;
        return new CheckedOnce(at, null, sum.Fixes, findings.Count(f => f.Weight == CheckWeight.Look && !of.Fine.Contains(f.Fingerprint)), sum.Notes, rating);
    }

    private static (CheckRecord Record, string? Problem) Keep(
        string folder, List<DatasetItem> pictures, Dictionary<string, Measured> seen, List<SamePair> pairs, LoraKind kind, WordScores known, bool isComplete, int videos)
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
            return before with
            {
                Pictures = measures, Pairs = all, IsComplete = isComplete, History = [.. before.History, Count(DateTime.UtcNow, Checked(pictures, measures), all, before with { IsComplete = isComplete }, kind, known, videos)]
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
