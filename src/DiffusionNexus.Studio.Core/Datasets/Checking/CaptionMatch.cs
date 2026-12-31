using System.Runtime.CompilerServices;

namespace DiffusionNexus.Studio.Core.Datasets.Checking;

public enum CaptionFit
{
    /// <summary>It has too few words that the tagger knows and that tell these pictures apart.</summary>
    CannotSay,
    Fits,
    Doubtful,

    /// <summary>It fits many of the other pictures better, and speaks against its own.</summary>
    Wrong
}

/// <summary>What was found of one caption.</summary>
/// <param name="Says">Words of it that the tagger does not see in the picture, the least likely first. Only for one that does not fit.</param>
/// <param name="Sees">What the tagger sees in the picture and the caption does not say, what sets it apart first. Only for one that does not fit.</param>
public sealed record CaptionJudgement(string Picture, CaptionFit Fit, IReadOnlyList<string> Says, IReadOnlyList<string> Sees);

/// <summary>
/// Whether each caption is about its own picture (#141): it is held against all pictures of the version, and its own has to be among the ones it fits best. The
/// formula, its limits and what they were measured on are in the design ("A caption against its picture").
/// </summary>
public static class CaptionMatch
{
    /// <summary>With fewer pictures the comparison names too many good captions.</summary>
    public const int LeastPictures = 10;
    public const int LeastWords = 3;

    /// <summary>The share of the other pictures its own one has to be better than.</summary>
    public const double LeastShare = 0.75;

    private const double LeastSpread = 0.1;
    private const double NotSeen = 0.35, IsSeen = 0.5;
    private const int MostToName = 3;

    // The words of the tagger's words: for thousands of them, and always the same list.
    private static readonly ConditionalWeakTable<IReadOnlyList<string>, string[][]> Parts = [];

    /// <param name="pictures">The judged ones. Those without scores are left out here.</param>
    /// <param name="scores">What the tagger sees in them.</param>
    /// <param name="pairs">What is the same picture twice: a caption fits both.</param>
    /// <param name="trigger">The trigger word; null when there is none or it is not decided.</param>
    /// <returns>One for each caption that could be compared, in the order of the pictures. None for fewer than <see cref="LeastPictures"/> pictures.</returns>
    public static IReadOnlyList<CaptionJudgement> Judge(IReadOnlyList<CheckedPicture> pictures, WordScores scores, IReadOnlyList<SamePair> pairs, string? trigger)
    {
        ArgumentNullException.ThrowIfNull(pictures);
        ArgumentNullException.ThrowIfNull(scores);
        ArgumentNullException.ThrowIfNull(pairs);

        var there = pictures.Where(p => p.IsJudged && scores.Has(p.Name)).ToList();
        if (there.Count < LeastPictures) return [];

        var seen = scores.Seen;
        var parts = Parts.GetValue(scores.Words, words => [.. words.Select(w => w.Length > 2 ? WordsOf(w).ToArray() : [])]);
        var values = there.Select(p => scores.Of(p.Name)!).Select(all => seen.Select(w => (double)all[w]).ToArray()).ToArray();
        var (against, spread) = Compared(values, seen.Count);

        var place = there.Select((p, i) => (p.Name, i)).ToDictionary(p => p.Name, p => p.i, StringComparer.OrdinalIgnoreCase);
        var same = pairs.Where(p => place.ContainsKey(p.A) && place.ContainsKey(p.B)).SelectMany(p => new[] { (A: place[p.A], B: place[p.B]), (A: place[p.B], B: place[p.A]) }).ToLookup(p => p.A, p => p.B);

        return [.. Enumerable.Range(0, there.Count).Where(i => IsCaption(there[i].Caption, trigger)).Select(Of)];

        CaptionJudgement Of(int own)
        {
            var (picture, said) = (there[own], WordsOf(there[own].Caption!));
            int[] named = [.. Enumerable.Range(0, seen.Count).Where(w => parts[seen[w]] is { Length: > 0 } p && p.All(said.Contains))];
            if (named.Count(w => spread[w] > LeastSpread) < LeastWords) return new CaptionJudgement(picture.Name, CaptionFit.CannotSay, [], []);

            var fit = FitOf(own);
            var others = Enumerable.Range(0, there.Count).Where(i => i != own && !same[own].Contains(i)).ToList();
            if (others.Count == 0 || others.Count(i => FitOf(i) < fit) >= LeastShare * others.Count) return new CaptionJudgement(picture.Name, CaptionFit.Fits, [], []);

            return new CaptionJudgement(
                picture.Name, fit < 0 ? CaptionFit.Wrong : CaptionFit.Doubtful,
                Named(named.Where(w => values[own][w] < NotSeen).OrderBy(w => values[own][w])),
                Named(Enumerable.Range(0, seen.Count).Where(w => values[own][w] >= IsSeen && !named.Contains(w)).OrderByDescending(w => against[own][w])));

            // Divided by the root, so that a long caption is no better than a short one.
            double FitOf(int at)
            {
                var sum = 0.0;
                foreach (var w in named) sum += against[at][w];
                return sum / Math.Sqrt(named.Length);
            }
        }

        // "shirt" and "white shirt" are one thing to say.
        List<string> Named(IEnumerable<int> which)
        {
            List<int> chosen = [];
            foreach (var w in which.Where(w => parts[seen[w]].Length > 0))
            {
                if (chosen.Count == MostToName) break;
                if (!chosen.Exists(c => parts[seen[c]].All(parts[seen[w]].Contains) || parts[seen[w]].All(parts[seen[c]].Contains))) chosen.Add(w);
            }

            return [.. chosen.Select(w => scores.Words[seen[w]].Replace('_', ' '))];
        }
    }

    /// <summary>Something that was written about the picture: not blank, and not a model's refusal.</summary>
    internal static bool IsCaption(string? caption, string? trigger) => !string.IsNullOrWhiteSpace(caption) && !CaptionRules.IsRefusal(caption, trigger);

    /// <summary>The words of a text: letters alone, small, singular as far as that can be told.</summary>
    internal static HashSet<string> WordsOf(string text)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < text.Length; i++)
        {
            if (!char.IsAsciiLetter(text[i])) continue;

            var start = i;
            while (i < text.Length && char.IsAsciiLetter(text[i])) i++;
            words.Add(Singular(text[start..i].ToLowerInvariant()));
        }

        return words;
    }

    private static string Singular(string word) =>
        word.Length > 4 && word.EndsWith("ies", StringComparison.Ordinal) ? word[..^3] + "y"
        : word.Length > 3 && word[^1] == 's' && word[^2] != 's' ? word[..^1]
        : word;

    // How much more likely each word is in this picture than in the others (the logit against the mean of all), and how much it differs between them.
    private static (double[][] Against, double[] Spread) Compared(double[][] values, int words)
    {
        var against = values.Select(v => v.Select(p => Math.Clamp(p, 0.0001, 0.9999)).Select(p => Math.Log(p / (1 - p))).ToArray()).ToArray();
        var spread = new double[words];
        for (var w = 0; w < words; w++)
        {
            double middle = 0, mean = 0, squares = 0;
            for (var i = 0; i < values.Length; i++)
            {
                middle += against[i][w] / values.Length;
                mean += values[i][w] / values.Length;
            }

            for (var i = 0; i < values.Length; i++)
            {
                against[i][w] -= middle;
                squares += (values[i][w] - mean) * (values[i][w] - mean);
            }

            spread[w] = Math.Sqrt(squares / values.Length);
        }

        return (against, spread);
    }
}
