using System.Diagnostics;
using System.Text.RegularExpressions;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Services.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;
using FluentAssertions;
using SkiaSharp;
using Xunit;
using Xunit.Abstractions;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Datasets.Checking;

/// <summary>
/// The limits of the comparison of captions with their pictures (#141) on real training sets and with the real tagger. Opt-in: <c>STUDIO_TESTS_CHECK_SETS</c> names a folder with copies of datasets,
/// <c>STUDIO_TESTS_TAGGER</c> one with model.onnx and selected_tags.csv. Run it with <c>-c Release</c>. What the tagger saw is kept in "scores" beside the model: only the first run takes minutes. It writes nothing
/// into the sets, and prints numbers alone.
/// </summary>
public sealed class CheckRealCaptionsTests(ITestOutputHelper output) : IDisposable
{
    private const string Sets = "STUDIO_TESTS_CHECK_SETS", Tagger = "STUDIO_TESTS_TAGGER";

    /// <summary>Into one of so many pictures something is written.</summary>
    private const int EachWritten = 12;

    private readonly string _temp = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "dn-studio-check", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private sealed record Set(List<DatasetMedia> Media, List<CheckedPicture> Pictures, WordScores Scores, string Trigger);

    [RealCaptionsFact]
    public async Task OnRealSets_GoodCaptionsAreLeftAlone_AndWrongOnesFound()
    {
        var (root, folder) = (Environment.GetEnvironmentVariable(Sets)!, Environment.GetEnvironmentVariable(Tagger)!);
        await using var tagger = new Lazily(() => new OnnxPictureTagger().UseAsync(
            Path.Combine(folder, "model.onnx"), Path.Combine(folder, "selected_tags.csv"), Math.Max(1, Environment.ProcessorCount / 2), CancellationToken.None));
        var cache = new TaggerScores(Path.Combine(folder, "scores"), TaggerModel.Revision);

        var reader = new DatasetReader();
        var sets = new List<Set>();
        var (tagged, watch) = (0, new Stopwatch());
        foreach (var name in Directory.GetDirectories(root).Order(StringComparer.OrdinalIgnoreCase).Select(Path.GetFileName))
        {
            var items = reader.ReadContent(reader.Read(root, name!)!.Versions.MaxBy(v => v.Number)!).Items.Where(i => !i.Media.IsVideo).ToList();
            var known = cache.Read(items.Select(i => i.Media));
            foreach (var media in items.Select(i => i.Media).Where(m => !known.Has(m.Name)))
            {
                var use = await tagger.Get();
                watch.Start();
                cache.Save(media, use.Words, await use.ScoreAsync(media.Path, CancellationToken.None));
                watch.Stop();
                tagged++;
            }

            List<CheckedPicture> pictures = [.. items.Select(i => new CheckedPicture(i.Media.Name, i.Media.Length, i.Media.LastWriteUtc, i.Caption,
                new PictureMeasure(i.Media.Length, i.Media.LastWriteUtc, MeasureState.Measured, 1024, 1024, 1, 1, null, 0, 0, false)))];
            sets.Add(new Set([.. items.Select(i => i.Media)], pictures, cache.Read(items.Select(i => i.Media)), CaptionRules.ProposedTrigger(pictures.Select(p => p.Caption ?? "")) ?? ""));
        }

        var all = sets.Sum(s => s.Pictures.Count);
        output.WriteLine($"{sets.Count} sets, {all} pictures{(tagged > 0 ? $", {tagged} tagged now, {watch.Elapsed.TotalSeconds / tagged:F2} s each" : "")}");

        // As they are.
        var asIs = sets.Select(s => Judge(s, s.Pictures)).ToList();
        var captions = asIs.Sum(j => j.Captions.Count);
        output.WriteLine($"  as they are: {captions} captions judged, {asIs.Sum(j => j.Captions.Count(c => c.Fit == CaptionFit.CannotSay))} of them cannot be told");
        CheckKind[] kinds = [CheckKind.WrongCaption, CheckKind.WrongColour, CheckKind.Writing, CheckKind.Shared];
        var named = asIs.SelectMany((j, i) => j.Findings.Where(f => kinds.Contains(f.Kind)).Select(f => (Set: i, f.Kind, f.Weight))).ToList();
        foreach (var of in named.GroupBy(n => (n.Kind, n.Weight)).OrderBy(g => g.Key.Kind).ThenByDescending(g => g.Key.Weight))
            output.WriteLine($"  {of.Key.Kind,-14} {of.Key.Weight,-5} {of.Count(),4}   per set: {string.Join(", ", of.GroupBy(n => n.Set).Select(g => $"{g.Key:00}: {g.Count()}"))}");

        // One caption of its set at a time is that of another picture.
        var neighbours = Swapped(sets, asIs, by: _ => 1);
        var further = Swapped(sets, asIs, by: s => Math.Max(2, s.Pictures.Count / 2));
        output.WriteLine($"  the neighbour's caption: {neighbours}");
        output.WriteLine($"  one from further away:   {further}");
        var foreign = Foreign(sets);
        output.WriteLine($"  one of another set:      {foreign}");
        output.WriteLine($"  another colour:          {Recoloured(sets)}");
        var writing = await WritingAsync(sets, tagger);
        output.WriteLine($"  written into a picture:  {writing}");

        var largest = sets.MaxBy(s => s.Pictures.Count)!;
        watch.Restart();
        for (var i = 0; i < 5; i++) Judge(largest, largest.Pictures);
        output.WriteLine($"  judging {largest.Pictures.Count} pictures takes {watch.ElapsedMilliseconds / 5} ms");

        int Of(CheckKind kind, CheckWeight weight) => named.Count(n => (n.Kind, n.Weight) == (kind, weight));
        Of(CheckKind.WrongCaption, CheckWeight.Look).Should().BeLessThanOrEqualTo(all / 100 + 1);
        foreach (var kind in new[] { CheckKind.WrongCaption, CheckKind.WrongColour }) Of(kind, CheckWeight.Note).Should().BeLessThanOrEqualTo(all / 25, $"{kind} is a Note");
        neighbours.Share.Should().BeGreaterThan(.55);
        further.Share.Should().BeGreaterThan(.7);
        foreign.Share.Should().BeGreaterThan(.55);
    }

    private static CheckJudgement Judge(Set set, IReadOnlyList<CheckedPicture> pictures) =>
        CheckRules.JudgeAll(pictures, [], CheckSettings.Default with { Trigger = set.Trigger }, LoraKind.Character, set.Scores);

    private sealed record Found(int All, int Surely, int Maybe)
    {
        public double Share => All == 0 ? 0 : (double)(Surely + Maybe) / All;

        public override string ToString() => $"{Surely + Maybe} of {All} found ({Share:P0}), {Surely} of them as Look";
    }

    // Only captions that can be judged where they belong: of the others nothing is claimed.
    private static Found Swapped(List<Set> sets, List<CheckJudgement> asIs, Func<Set, int> by)
    {
        var found = new Found(0, 0, 0);
        foreach (var (set, judged) in sets.Zip(asIs))
        {
            var can = judged.Captions.Where(c => c.Fit != CaptionFit.CannotSay).Select(c => c.Picture).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var (count, step) = (set.Pictures.Count, by(set));
            for (var i = 0; i < count; i++)
            {
                var other = set.Pictures[(i + step) % count];
                if (!can.Contains(set.Pictures[i].Name) || !can.Contains(other.Name) || other.Caption == set.Pictures[i].Caption) continue;

                List<CheckedPicture> with = [.. set.Pictures];
                with[i] = with[i] with { Caption = other.Caption };
                var weight = Judge(set, with).Findings.FirstOrDefault(f => f.Kind == CheckKind.WrongCaption && f.Pictures.Contains(with[i].Name))?.Weight;
                found = new Found(found.All + 1, found.Surely + (weight == CheckWeight.Look ? 1 : 0), found.Maybe + (weight == CheckWeight.Note ? 1 : 0));
            }
        }

        return found;
    }

    // Files that were put into the wrong folder. Of all captions, also of those that cannot be told where they belong.
    private static Found Foreign(List<Set> sets)
    {
        var found = new Found(0, 0, 0);
        for (var s = 0; s < sets.Count; s++)
        {
            for (var i = 0; i < sets[s].Pictures.Count; i++)
            {
                foreach (var step in new[] { 1, sets.Count / 2 }.Distinct())
                {
                    var other = sets[(s + step) % sets.Count].Pictures;
                    if (sets.Count < 2 || string.IsNullOrWhiteSpace(other[i % other.Count].Caption)) continue;

                    List<CheckedPicture> with = [.. sets[s].Pictures];
                    with[i] = with[i] with { Caption = other[i % other.Count].Caption };
                    var weight = Judge(sets[s], with).Findings.FirstOrDefault(f => f.Kind == CheckKind.WrongCaption && f.Pictures.Contains(with[i].Name))?.Weight;
                    found = new Found(found.All + 1, found.Surely + (weight == CheckWeight.Look ? 1 : 0), found.Maybe + (weight == CheckWeight.Note ? 1 : 0));
                }
            }
        }

        return found;
    }

    // The tagger is sure of the colour the caption names; then the caption names one that nobody takes for it.
    private static Found Recoloured(List<Set> sets)
    {
        var (all, found) = (0, 0);
        foreach (var set in sets)
        {
            for (var i = 0; i < set.Pictures.Count; i++)
            {
                var picture = set.Pictures[i];
                var match = Regex.Match(picture.Caption ?? "", @"\b(black|white|red|blue|green|yellow|brown|pink|purple)\s+(hair|eyes|dress|shirt|skirt|jacket|gloves)\b", RegexOptions.IgnoreCase);
                if (!match.Success || !(set.Scores.Of(picture.Name, $"{match.Groups[1].Value.ToLowerInvariant()}_{match.Groups[2].Value.ToLowerInvariant()}") > 0.6)) continue;

                var another = match.Groups[1].Value.ToLowerInvariant() switch { "red" => "green", "green" => "red", "yellow" => "blue", "purple" => "green", "pink" => "green", "blue" => "red", _ => "green" };
                List<CheckedPicture> with = [.. set.Pictures];
                with[i] = picture with { Caption = $"{picture.Caption![..match.Index]}{another} {match.Groups[2].Value}{picture.Caption[(match.Index + match.Length)..]}" };
                all++;
                if (Judge(set, with).Findings.Any(f => f.Kind is CheckKind.WrongColour or CheckKind.WrongCaption && f.Pictures.Contains(picture.Name))) found++;
            }
        }

        return new Found(all, 0, found);
    }

    private async Task<Found> WritingAsync(List<Set> sets, Lazily tagger)
    {
        var (all, found) = (0, 0);
        foreach (var set in sets)
        {
            for (var i = 0; i < set.Media.Count; i += EachWritten)
            {
                var use = await tagger.Get();
                var said = await use.ScoreAsync(Written(set.Media[i].Path), CancellationToken.None);
                var scores = new WordScores(use.Words, new Dictionary<string, Half[]> { [set.Media[i].Name] = said });
                var findings = CheckRules.JudgeAll([set.Pictures[i] with { Caption = "a picture" }], [], CheckSettings.Default, LoraKind.Character, scores).Findings;
                all++;
                if (findings.Any(f => f.Kind == CheckKind.Writing)) found++;
            }
        }

        return new Found(all, 0, found);
    }

    // As a website puts it into a corner.
    private string Written(string path)
    {
        using var picture = SKBitmap.Decode(path);
        using (var canvas = new SKCanvas(picture))
        using (var font = new SKFont(SKTypeface.Default, picture.Height / 22f))
        using (var white = new SKPaint { Color = SKColors.White.WithAlpha(210), IsAntialias = true })
        using (var edge = new SKPaint { Color = SKColors.Black.WithAlpha(150), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2 })
        {
            foreach (var paint in new[] { edge, white }) canvas.DrawText("www.example-pictures.com", picture.Width * .04f, picture.Height * .96f, SKTextAlign.Left, font, paint);
        }

        var to = Path.Combine(_temp, "written.png");
        using (var file = File.Create(to)) picture.Encode(file, SKEncodedImageFormat.Png, 90);
        return to;
    }

    private sealed class Lazily(Func<Task<ITaggerUse>> begin) : IAsyncDisposable
    {
        private ITaggerUse? _use;

        public async Task<ITaggerUse> Get() => _use ??= await begin();

        public async ValueTask DisposeAsync()
        {
            if (_use is not null) await _use.DisposeAsync();
        }
    }

    private sealed class RealCaptionsFactAttribute : FactAttribute
    {
        public RealCaptionsFactAttribute()
        {
            if (new[] { Sets, Tagger }.Any(v => string.IsNullOrEmpty(Environment.GetEnvironmentVariable(v)))) Skip = $"Needs real datasets and the tagger: set {Sets} and {Tagger}.";
        }
    }
}
