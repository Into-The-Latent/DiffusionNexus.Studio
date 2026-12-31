using System.Collections.Concurrent;
using System.Diagnostics;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Services.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using SkiaSharp;
using Xunit;
using Xunit.Abstractions;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Datasets.Checking;

/// <summary>
/// The limits of the check (#139) on real training sets: how many good pictures a check names, and how much of a damage it finds. Opt-in, because the repository is
/// public and holds no real set: <c>STUDIO_TESTS_CHECK_SETS</c> names a folder with datasets in it. Give it copies, and run it with <c>-c Release</c> (a minute instead of four). It writes nothing there and prints what the design's
/// table holds.
/// </summary>
public sealed class CheckRealSetsTests(ITestOutputHelper output) : IDisposable
{
    private const string Variable = "STUDIO_TESTS_CHECK_SETS";

    /// <summary>One of so many is damaged on purpose; all are looked at as they are.</summary>
    private const int EachDamaged = 3;

    private static readonly ParallelOptions Some = new() { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 8) };

    private readonly string _temp = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "dn-studio-check", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private sealed record Seen(DatasetItem Item, PictureMeasure Measure, PictureLook? Look);

    private static readonly (string Name, Func<SKBitmap, SKBitmap> Do, CheckKind Kind)[] Damages =
    [
        ("blurred by 2 px", b => MadePictures.Blurred(b, 2), CheckKind.Soft),
        ("enlarged from 512 px", FromSmall, CheckKind.Soft),
        ("JPEG 50 as PNG", b => MadePictures.ThroughJpeg(b, 50), CheckKind.JpegDamage),
        ("JPEG 75 as PNG", b => MadePictures.ThroughJpeg(b, 75), CheckKind.JpegDamage),
        ("orange", b => MadePictures.Tinted(b, 1.25f, 1, .65f), CheckKind.ColourCast),
        ("blue", b => MadePictures.Tinted(b, .7f, .95f, 1.3f), CheckKind.ColourCast)
    ];

    [RealSetsFact]
    public void OnRealSets_GoodPicturesAreLeftAlone_AndDamagedOnesFound()
    {
        var root = Environment.GetEnvironmentVariable(Variable)!;
        var reader = new DatasetReader();
        var sets = Directory.GetDirectories(root).Order(StringComparer.OrdinalIgnoreCase).Select(f => reader.Read(root, Path.GetFileName(f))!).Select(Look).ToList();
        var all = sets.Sum(s => s.Count);
        output.WriteLine($"{sets.Count} sets, {all} pictures");

        // As they are. The captions as if the word many begin with had been confirmed.
        var named = new List<(CheckKind Kind, CheckWeight Weight, string Names)>();
        foreach (var set in sets)
        {
            var pictures = Pictures(set);
            var trigger = CaptionRules.ProposedTrigger(pictures.Select(p => p.Caption ?? "")) ?? "";
            var findings = CheckRules.Judge(pictures, [], CheckSettings.Default with { Trigger = trigger }, LoraKind.Character);
            named.AddRange(findings.SelectMany(f => f.Pictures.DefaultIfEmpty("(the set)").Select(n => (f.Kind, f.Weight, $"{SetOf(set)}/{n}"))));
        }

        foreach (var kind in named.GroupBy(n => (n.Kind, n.Weight)).OrderBy(g => g.Key.Kind))
            output.WriteLine($"  {kind.Key.Kind,-18} {kind.Key.Weight,-5} {kind.Count(),4}   {string.Join(", ", kind.Take(12).Select(n => n.Names))}");

        var found = Damaged(sets);
        Same(sets);

        int Of(CheckKind kind, CheckWeight weight) => named.Count(n => (n.Kind, n.Weight) == (kind, weight));
        foreach (var kind in new[] { CheckKind.Soft, CheckKind.JpegDamage, CheckKind.ColourCast }) Of(kind, CheckWeight.Look).Should().BeLessThanOrEqualTo(all / 100 + 1, $"{kind} is a Look");
        foreach (var kind in new[] { CheckKind.JpegDamage, CheckKind.CutOff, CheckKind.MixedStyle }) Of(kind, CheckWeight.Note).Should().BeLessThanOrEqualTo(all / 25, $"{kind} is a Note");
        found["blurred by 2 px"].Should().BeGreaterThan(.97);
        found["enlarged from 512 px"].Should().BeGreaterThan(.7);
        found["JPEG 50 as PNG"].Should().BeGreaterThan(.95);
    }

    private static List<Seen> Look(Dataset dataset)
    {
        var items = new DatasetReader().ReadContent(dataset.Versions.MaxBy(v => v.Number)!).Items.Where(i => !i.Media.IsVideo).ToList();
        var seen = new Seen[items.Count];
        Parallel.For(0, items.Count, Some, i =>
        {
            var measured = PictureMeasurer.Measure(items[i].Media, CancellationToken.None);
            seen[i] = new Seen(items[i], measured.Measure, measured.Grey is { } grey ? PictureLook.Of(measured.Content, grey) : null);
        });
        return [.. seen];
    }

    private static List<CheckedPicture> Pictures(IEnumerable<Seen> set) =>
        [.. set.Select(s => new CheckedPicture(s.Item.Media.Name, s.Item.Media.Length, s.Item.Media.LastWriteUtc, s.Item.Caption, s.Measure))];

    // ---------- damaged on purpose, one picture of its set at a time ----------

    private Dictionary<string, double> Damaged(List<List<Seen>> sets)
    {
        var results = new ConcurrentBag<(string Damage, string Set, CheckWeight? Weight, double Grid)>();
        foreach (var set in sets)
        {
            var good = Pictures(set);
            Parallel.For(0, (set.Count + EachDamaged - 1) / EachDamaged, Some, n =>
            {
                var at = n * EachDamaged;
                if (set[at].Measure.State != MeasureState.Measured) return;

                using var picture = At1024(set[at].Item.Media.Path);
                foreach (var (name, damage, kind) in Damages)
                {
                    var measure = Measured(damage(picture));
                    List<CheckedPicture> pictures = [.. good];
                    pictures[at] = good[at] with { Measure = measure };
                    var finding = CheckRules.Judge(pictures, [], CheckSettings.Default, LoraKind.Character).FirstOrDefault(f => f.Kind == kind && f.Pictures.Contains(good[at].Name));
                    results.Add((name, SetOf(set), finding?.Weight, measure.Grid));
                }
            });
        }

        foreach (var (name, _, _) in Damages)
        {
            var of = results.Where(r => r.Damage == name).ToList();
            output.WriteLine($"  {name,-22} Look {of.Count(r => r.Weight == CheckWeight.Look),3}, Note {of.Count(r => r.Weight == CheckWeight.Note),3} of {of.Count}   grid: middle {of.Select(r => r.Grid).Order().ElementAt(of.Count / 2):F2}, least {of.Min(r => r.Grid):F2}   missed: {string.Join(", ", of.Where(r => r.Weight is null).GroupBy(r => r.Set).Select(g => $"{g.Key} {g.Count()}"))}");
        }

        return Damages.ToDictionary(d => d.Name, d => (double)results.Count(r => r.Damage == d.Name && r.Weight is not null) / results.Count(r => r.Damage == d.Name));
    }

    private PictureMeasure Measured(SKBitmap picture)
    {
        var path = Path.Combine(_temp, $"{Guid.NewGuid():N}.png");
        using (picture)
        using (var pixels = picture.PeekPixels())
        using (var file = File.Create(path))
            pixels.Encode(file, new SKPngEncoderOptions(SKPngEncoderFilterFlags.NoFilters, 1)).Should().BeTrue();

        var info = new FileInfo(path);
        var measure = PictureMeasurer.Measure(new DatasetMedia(info.Name, path, false, info.Length, info.LastWriteTimeUtc, null), CancellationToken.None).Measure;
        info.Delete();
        return measure;
    }

    private static string SetOf(List<Seen> set) => Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(set[0].Item.Media.Path)))!;

    // So that a blur of 2 px is the same for all of them.
    private static SKBitmap At1024(string path)
    {
        using var picture = SKBitmap.Decode(path);
        var scale = Math.Min(1, 1024.0 / Math.Max(picture.Width, picture.Height));
        return picture.Resize(new SKImageInfo((int)(picture.Width * scale), (int)(picture.Height * scale)), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
    }

    private static SKBitmap FromSmall(SKBitmap picture)
    {
        var scale = 512.0 / Math.Max(picture.Width, picture.Height);
        var cubic = new SKSamplingOptions(SKCubicResampler.Mitchell);
        using var small = picture.Resize(new SKImageInfo((int)(picture.Width * scale), (int)(picture.Height * scale)), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        return small.Resize(new SKImageInfo(picture.Width, picture.Height), cubic);
    }

    // ---------- the same picture twice ----------

    private void Same(List<List<Seen>> sets)
    {
        var pairs = new ConcurrentBag<string>();
        var (compared, watch) = (0, Stopwatch.StartNew());
        foreach (var set in sets)
        {
            var with = set.Where(s => s.Look is not null).ToList();
            Parallel.For(0, with.Count, Some, i =>
            {
                for (var j = i + 1; j < with.Count; j++)
                {
                    Interlocked.Increment(ref compared);
                    if (SamePictures.Compare(with[i].Look!, with[j].Look!) is { } how) pairs.Add($"{how}: {with[i].Item.Media.Name} = {with[j].Item.Media.Name}");
                }
            });
        }

        output.WriteLine($"  the same twice, among the pictures as they are: {pairs.Count} of {compared} pairs, in {watch.Elapsed.TotalSeconds:F1} s. {string.Join("; ", pairs)}");

        var many = sets.SelectMany(s => s).Where(s => s.Look is not null).Take(160).ToList();
        watch.Restart();
        Parallel.For(0, many.Count, Some, i =>
        {
            for (var j = i + 1; j < many.Count; j++) SamePictures.Compare(many[i].Look!, many[j].Look!);
        });
        output.WriteLine($"  {many.Count} pictures compared with each other in {watch.Elapsed.TotalSeconds:F1} s");
    }

    private sealed class RealSetsFactAttribute : FactAttribute
    {
        public RealSetsFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(Variable))) Skip = $"Needs real datasets: set {Variable} to a folder with copies of some.";
        }
    }
}
