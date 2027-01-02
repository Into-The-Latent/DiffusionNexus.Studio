using System.Collections.Concurrent;
using System.IO;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Services.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Datasets.Checking;

/// <summary>
/// The rating (#200) on real datasets, as they are and damaged on purpose. Opt-in, with the variables of <see cref="CheckRealCaptionsTests"/>, which has to run first: it makes the tagger's scores.
/// Sets have numbers here, no names.
/// </summary>
public class CheckRealRatingsTests(ITestOutputHelper output)
{
    private const string Sets = "STUDIO_TESTS_CHECK_SETS", Tagger = "STUDIO_TESTS_TAGGER";

    private sealed record Set(List<CheckedPicture> Pictures, List<SamePair> Pairs, WordScores Scores, string Trigger);

    [RealRatingsFact]
    public void ADamagedSet_IsNeverRatedHigher()
    {
        var (root, folder) = (Environment.GetEnvironmentVariable(Sets)!, Environment.GetEnvironmentVariable(Tagger)!);
        var cache = new TaggerScores(Path.Combine(folder, "scores"), TaggerModel.Revision);
        var reader = new DatasetReader();
        var sets = Directory.GetDirectories(root).Order(StringComparer.OrdinalIgnoreCase).Select(f => reader.Read(root, Path.GetFileName(f))!).Select(Look).ToList();

        foreach (var kind in new[] { LoraKind.Character, LoraKind.Style })
        {
            output.WriteLine($"as a {kind}:");
            for (var i = 0; i < sets.Count; i++)
            {
                var rating = Rate(sets[i], kind);
                var axes = VarietyRules.Judge(sets[i].Pictures, sets[i].Scores, kind, null).Axes;
                output.WriteLine($"  {i:00} {sets[i].Pictures.Count,4}  {rating.Level?.ToString() ?? "-",-7} by {rating.HeldBackBy?.ToString() ?? "-",-8} {string.Join(" ", rating.Parts.Select(p => $"{p.Part}:{p.Level?.ToString() ?? "-"}"))} | "
                    + string.Join(" ", axes.Select(a => $"{a.Aspect}:{(a.IsAsked ? "asked" : a.Level?.ToString() ?? "-")}")));
            }
        }

        // What would not belong to it (#215), when everything a character usually is was ticked. Counted, never named.
        foreach (var (set, at) in sets.Select((s, i) => (s, i + 1)))
        {
            var said = CheckSettings.Default with { Trigger = set.Trigger, Belongs = new Belonging(LoraKind.Character, SetTraits.Hair | SetTraits.Eyes | SetTraits.Skin | SetTraits.Body | SetTraits.Accessories) };
            var report = CheckRules.JudgeAll(set.Pictures, set.Pairs, said, LoraKind.Character, set.Scores).Belongs;
            output.WriteLine($"  set {at,2}, {set.Pictures.Count,3} pictures: {string.Join(", ", report.Traits.Where(t => t.IsTicked).Select(t => $"{t.Trait} {t.State} {t.Differ.Count}/{t.Known}"))}");
        }

        var worse = new Dictionary<string, (int Lower, int Same, int Higher)>();
        foreach (var set in sets)
        {
            var before = Rate(set, LoraKind.Character).Level;
            foreach (var (name, damaged) in Damaged(set))
            {
                var after = Rate(damaged, LoraKind.Character).Level;
                var (lower, same, higher) = worse.GetValueOrDefault(name);
                worse[name] = (lower + (after < before ? 1 : 0), same + (after == before ? 1 : 0), higher + (after > before ? 1 : 0));
            }
        }

        foreach (var (name, (lower, same, higher)) in worse) output.WriteLine($"  {name,-40} lower {lower,2}, the same {same,2}, higher {higher,2}");
        worse.Should().OnlyContain(w => w.Value.Higher == 0);

        Set Look(Dataset dataset)
        {
            var items = reader.ReadContent(dataset.Versions.MaxBy(v => v.Number)!).Items.Where(i => !i.Media.IsVideo).ToList();
            var seen = new (CheckedPicture Picture, PictureLook? Look)[items.Count];
            var some = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };
            Parallel.For(0, items.Count, some, i =>
            {
                var measured = PictureMeasurer.Measure(items[i].Media, CancellationToken.None);
                seen[i] = (new CheckedPicture(items[i].Media.Name, items[i].Media.Length, items[i].Media.LastWriteUtc, items[i].Caption, measured.Measure), measured.Grey is { } grey ? PictureLook.Of(measured.Content, grey) : null);
            });

            var pairs = new ConcurrentBag<SamePair>();
            Parallel.For(0, seen.Length, some, i =>
            {
                for (var j = i + 1; j < seen.Length; j++)
                    if (seen[i].Look is { } a && seen[j].Look is { } b && SamePictures.Compare(a, b) is { } how) pairs.Add(new SamePair(seen[i].Picture.Name, seen[j].Picture.Name, how));
            });
            var pictures = seen.Select(s => s.Picture).ToList();
            return new Set(pictures, [.. pairs], cache.Read(items.Select(i => i.Media)), CaptionRules.ProposedTrigger(pictures.Select(p => p.Caption ?? "")) ?? "");
        }
    }

    private static CheckRating Rate(Set set, LoraKind kind)
    {
        var judged = CheckRules.JudgeAll(set.Pictures, set.Pairs, CheckSettings.Default with { Trigger = set.Trigger }, kind, set.Scores);
        return CheckRating.Of(set.Pictures, judged.Findings, set.Pairs, new HashSet<string>(), judged.Variety, everyCaptionWasCompared: true, isComplete: true);
    }

    private static IEnumerable<(string Name, Set Set)> Damaged(Set set)
    {
        var (pictures, count) = (set.Pictures, set.Pictures.Count);
        yield return ("a third blurred", set with { Pictures = Every(3, p => p with { Measure = p.Measure is { } m ? m with { Sharpness = 0.01 } : null }) });
        yield return ("a third without a caption", set with { Pictures = Every(3, p => p with { Caption = "" }) });
        yield return ("half have the next one's caption", set with { Pictures = [.. pictures.Select((p, i) => i % 2 == 0 ? p with { Caption = pictures[(i + 1) % count].Caption } : p)] });
        yield return ("a third is the first picture again", set with { Pairs = [.. set.Pairs, .. Enumerable.Range(1, count / 3).Select(i => new SamePair(pictures[0].Name, pictures[i].Name, SameHow.Picture))] });
        yield return ("every picture looks like the first", set with { Scores = new WordScores(set.Scores.Words, pictures.Where(p => set.Scores.Has(p.Name)).ToDictionary(p => p.Name, _ => RowOf(set, pictures.First(p => set.Scores.Has(p.Name)).Name))) });
        yield return ("only the first 5 pictures", set with { Pictures = [.. pictures.Take(5)], Pairs = [] });

        List<CheckedPicture> Every(int nth, Func<CheckedPicture, CheckedPicture> how) => [.. pictures.Select((p, i) => i % nth == 0 ? how(p) : p)];
    }

    private static Half[] RowOf(Set set, string picture) => [.. set.Scores.Words.Select(w => (Half)(set.Scores.Of(picture, w) ?? 0))];

    private sealed class RealRatingsFactAttribute : FactAttribute
    {
        public RealRatingsFactAttribute()
        {
            if (new[] { Sets, Tagger }.Any(v => string.IsNullOrEmpty(Environment.GetEnvironmentVariable(v)))) Skip = $"Needs real datasets and the tagger: set {Sets} and {Tagger}.";
        }
    }
}
