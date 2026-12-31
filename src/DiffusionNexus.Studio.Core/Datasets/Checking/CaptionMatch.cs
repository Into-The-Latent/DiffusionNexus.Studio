using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace DiffusionNexus.Studio.Core.Datasets.Checking;

public enum CaptionFit
{
    /// <summary>It has too few words that the tagger knows and that tell these pictures apart, or is not in English.</summary>
    CannotSay,
    Fits,
    Doubtful,

    /// <summary>It fits many of the other pictures better, and speaks against its own. Or nothing of what it says is in it.</summary>
    Wrong
}

/// <summary>What was found of one caption.</summary>
/// <param name="Says">Words that stand together in it and that the tagger does not see in the picture, the least likely first. Only for one that does not fit.</param>
/// <param name="Sees">What the tagger sees in the picture and the caption does not say, what sets it apart first. Only for one that does not fit.</param>
public sealed record CaptionJudgement(string Picture, CaptionFit Fit, IReadOnlyList<string> Says, IReadOnlyList<string> Sees);

/// <summary>
/// Whether each caption is about its own picture (#141): it is held against all pictures of the version, and its own has to be among the ones it fits best. The
/// formula, its limits and what they were measured on are in the design ("A caption against its picture").
/// </summary>
public static partial class CaptionMatch
{
    /// <summary>With fewer pictures the comparison names too many good captions.</summary>
    public const int LeastPictures = 10;
    public const int LeastWords = 3;

    /// <summary>The share of the other pictures its own one has to be better than.</summary>
    public const double LeastShare = 0.75;

    /// <summary>
    /// By so much for each word (in the measure of <see cref="Compared"/>, over the root of their number) another picture has to fit better to count against it: the tagger is never equally sure of two
    /// pictures of one scene, and in a set of two scenes half of the right captions were behind the others of their own. Not for a caption that speaks against its picture: that one may be equally far from all.
    /// </summary>
    private const double Clearly = 0.5;

    /// <summary>With fewer others, because the rest is the same picture, one alone would decide.</summary>
    private const int LeastOthers = 5;

    /// <summary>A caption that says so many things the tagger knows, and on average so little of them is in the picture, is not about it.</summary>
    private const int LeastUnseen = 4;
    private const double Unseen = 0.005;

    private const double LeastSpread = 0.1;
    private const double NotSeen = 0.35, IsSeen = 0.5;
    private const int MostToName = 3;

    // The words of the tagger's words: for thousands of them, and always the same list.
    private static readonly ConditionalWeakTable<IReadOnlyList<string>, WordParts> Parts = [];

    // What was worked out of the pictures. The page judges again at every caption that is left, and the pictures are the same then.
    private static readonly ConditionalWeakTable<WordScores, Holder> Known = [];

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

        var holder = Known.GetOrCreateValue(scores);
        lock (holder)
        {
            string[] names = [.. there.Select(p => p.Name)];
            if (holder.Sight?.IsOf(names, pairs) != true) holder.Sight = new Sight(names, scores, pairs);
            return holder.Sight.Judge([.. there.Select(p => IsCaption(p.Caption, trigger) ? p.Caption : null)]);
        }
    }

    private sealed class Holder
    {
        public Sight? Sight { get; set; }
    }

    /// <summary>The tagger's words in their parts, and the words that begin with each.</summary>
    private sealed class WordParts
    {
        public WordParts(IReadOnlyList<string> words)
        {
            Of = [.. words.Select(w => w.Length > 2 ? WordsOf(w).ToArray() : [])];
            Phrases = [.. words.Select(w => string.Join("", PhrasesOf(w)))];
            StartingWith = Enumerable.Range(0, Of.Length).Where(w => Of[w].Length > 0).ToLookup(w => Of[w][0], StringComparer.Ordinal);
        }

        public string[][] Of { get; }

        /// <summary>As <see cref="PhrasesOf"/> has a caption, so that the one can be looked for in the other.</summary>
        public string[] Phrases { get; }

        public ILookup<string, int> StartingWith { get; }
    }

    /// <summary>What the tagger sees in these pictures, each word against all of them, and how the captions fit that were judged so far.</summary>
    private sealed class Sight
    {
        private readonly string[] _names;
        private readonly WordScores _scores;
        private readonly IReadOnlyList<SamePair> _pairs;
        private readonly WordParts _parts;
        private readonly ILookup<int, int> _same;

        // By word, and in it by picture: a caption names a few words and is held against all pictures. Null: in none of them, or no word to be named.
        private readonly float[]?[] _against;
        private readonly double[] _spread;
        private Dictionary<(int, string), CaptionJudgement> _judged = [];

        public Sight(string[] names, WordScores scores, IReadOnlyList<SamePair> pairs)
        {
            (_names, _scores, _pairs) = (names, scores, pairs);
            _parts = Parts.GetValue(scores.Words, words => new WordParts(words));

            var place = names.Select((n, i) => (n, i)).ToDictionary(p => p.n, p => p.i, StringComparer.OrdinalIgnoreCase);
            _same = pairs.Where(p => place.ContainsKey(p.A) && place.ContainsKey(p.B)).SelectMany(p => new[] { (A: place[p.A], B: place[p.B]), (A: place[p.B], B: place[p.A]) }).ToLookup(p => p.A, p => p.B);
            (_against, _spread) = Compared([.. names.Select(n => scores.Of(n)!)], [.. scores.Seen.Where(w => _parts.Of[w].Length > 0)], scores.Words.Count);
        }

        public bool IsOf(string[] names, IReadOnlyList<SamePair> pairs) => _names.SequenceEqual(names, StringComparer.Ordinal) && (ReferenceEquals(_pairs, pairs) || _pairs.SequenceEqual(pairs));

        /// <param name="captions">One for each picture; null: none.</param>
        public IReadOnlyList<CaptionJudgement> Judge(string?[] captions)
        {
            var now = new Dictionary<(int, string), CaptionJudgement>();
            for (var i = 0; i < captions.Length; i++)
            {
                if (captions[i] is { } caption) now[(i, caption)] = _judged.GetValueOrDefault((i, caption)) ?? Of(i, caption);
            }

            // Those of texts that are gone go with them.
            _judged = now;
            return [.. now.Values];
        }

        private CaptionJudgement Of(int own, string caption)
        {
            var all = WordsOf(caption);
            if (IsForeign(all)) return new CaptionJudgement(_names[own], CaptionFit.CannotSay, [], []);

            // "No hat" says nothing of a hat, but "no humans" is a word of the tagger's own.
            var said = WordsOf(Denied().Replace(caption, " "));
            int[] known = [.. all.SelectMany(s => _parts.StartingWith[s]).Where(w => _parts.Of[w].All(_parts.Of[w].Any(Denying.Contains) ? all.Contains : said.Contains)).Order()];
            int[] named = [.. known.Where(w => _against[w] is not null)];

            // "Blue eyes and white hair" has the words of "blue hair" and does not say it.
            var phrases = PhrasesOf(caption);
            int[] together = [.. known.Where(w => phrases.Exists(p => p.Contains(_parts.Phrases[w], StringComparison.Ordinal)))];
            var seen = _scores.Of(_names[own])!;
            if (named.Count(w => _spread[w] > LeastSpread) < LeastWords)
            {
                // One of quite another dataset has nothing to be compared by: none of these pictures has any of it. The tagger's words begin with the most common ones.
                var things = Things(together);
                return things.Count >= LeastUnseen && things.Average(t => t.Max(w => (double)seen[w])) < Unseen
                    ? new CaptionJudgement(_names[own], CaptionFit.Wrong, NotThere(together.OrderByDescending(w => _parts.Of[w].Length)), Seen())
                    : new CaptionJudgement(_names[own], CaptionFit.CannotSay, [], []);
            }

            // Not divided by the number of words: it is the same for all that are compared here.
            var fits = new float[_names.Length];
            foreach (var w in named) Add(_against[w]!, fits);

            var (others, worse, clearly) = (0, 0, fits[own] + (fits[own] < 0 ? 0 : Clearly * Math.Sqrt(named.Length)));
            var same = _same[own].ToHashSet();
            for (var i = 0; i < fits.Length; i++)
            {
                if (i == own || same.Contains(i)) continue;

                others++;
                if (fits[i] < clearly) worse++;
            }

            if (others < LeastOthers) return new CaptionJudgement(_names[own], CaptionFit.CannotSay, [], []);
            if (worse >= LeastShare * others) return new CaptionJudgement(_names[own], CaptionFit.Fits, [], []);

            return new CaptionJudgement(
                _names[own], fits[own] < 0 ? CaptionFit.Wrong : CaptionFit.Doubtful,
                NotThere(together.Where(w => _against[w] is not null).OrderBy(w => seen[w])),
                Seen());

            List<string> Seen() =>
                [.. InWords(Named(Enumerable.Range(0, seen.Length).Where(w => _against[w] is not null && (double)seen[w] >= IsSeen && Array.BinarySearch(named, w) < 0).OrderByDescending(w => _against[w]![own])))];

            // Nor "2girls" when it sees one. The number is the tagger's, not the caption's.
            List<string> NotThere(IEnumerable<int> which)
            {
                List<int> there = [.. Enumerable.Range(0, seen.Length).Where(w => (double)seen[w] >= NotSeen && _parts.Of[w].Length > 0)];
                return [.. InWords(Named(which.Where(w => !there.Exists(t => _parts.Of[w].All(_parts.Of[t].Contains))))).Select(w => char.IsAsciiDigit(w[0]) ? Singular(w.TrimStart(Numbers)) : w)];
            }
        }

        private IEnumerable<string> InWords(List<int> which) => which.Select(w => _scores.Words[w].Replace('_', ' '));

        // "shirt" and "white shirt" are one thing to say, and so are "1girl" to "6+girls".
        private bool IsOneThing(int a, int b) => _parts.Of[a].All(_parts.Of[b].Contains) || _parts.Of[b].All(_parts.Of[a].Contains);

        // The longest first: "white shirt" and "white hair" are two, whatever "white" by itself is.
        private List<List<int>> Things(int[] which)
        {
            List<List<int>> things = [];
            foreach (var w in which.OrderByDescending(w => _parts.Of[w].Length))
            {
                if (things.Find(t => IsOneThing(t[0], w)) is { } thing) thing.Add(w);
                else things.Add([w]);
            }

            return things;
        }

        private List<int> Named(IEnumerable<int> which)
        {
            List<int> chosen = [];
            foreach (var w in which)
            {
                if (chosen.Count == MostToName) break;
                if (!chosen.Exists(c => IsOneThing(c, w))) chosen.Add(w);
            }

            return chosen;
        }
    }

    private static readonly char[] Numbers = [.. "0123456789+ "];

    private static readonly HashSet<string> Denying = new(StringComparer.Ordinal) { "no", "not", "without" };

    // The two words after it: "without a red hat". More would take along what stands behind it.
    [GeneratedRegex(@"\b(no|not|without)\b(\s+(a|an|any|the|her|his|their|its)\b)*(\s+[a-z-]+){1,2}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Denied();

    // The tagger's words are English, and "hat", "arm" and "hand" are German as well. Only words that are none in English and in no name. In the singular, as WordsOf has them.
    private static readonly HashSet<string> Foreign = [.. new[]
    {
        "der", "das", "ein", "eine", "einem", "einen", "einer", "mit", "und", "auf", "ist", "sind", "im", "vor", "les", "des", "une", "avec", "dans", "sur", "est", "un", "una", "uno", "con", "los", "las", "por", "para",
        "sobre", "della", "che", "sono", "nel", "com", "uma", "em", "seu", "sua", "het", "een", "niet"
    }.Select(Singular)];

    private static readonly HashSet<string> English = [.. new[] { "a", "the", "and", "of", "with", "is", "her", "his", "their", "she", "he", "at", "to", "are", "holding", "wearing", "on", "while", "from", "by" }.Select(Singular)];

    private static bool IsForeign(HashSet<string> words)
    {
        var foreign = words.Count(Foreign.Contains);
        return foreign >= 2 && foreign > words.Count(English.Contains);
    }

    // Thousands of pictures for each word of each caption: as many at once as the processor can.
    private static void Add(float[] from, float[] to)
    {
        var i = 0;
        for (; i <= to.Length - Vector<float>.Count; i += Vector<float>.Count) (new Vector<float>(from, i) + new Vector<float>(to, i)).CopyTo(to, i);
        for (; i < to.Length; i++) to[i] += from[i];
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

    // What may stand between two words that belong together: "holding a sword", "a hand on her hip".
    private static readonly HashSet<string> Small = new(StringComparer.Ordinal) { "a", "an", "the", "her", "his", "their", "its" };

    /// <summary>
    /// The same words in their order, each between two blanks, a text for each part that a sign ends: words that belong together stand beside each other in one of them.
    /// </summary>
    private static List<string> PhrasesOf(string text)
    {
        List<string> phrases = [];
        var phrase = new StringBuilder();
        for (var i = 0; i <= text.Length; i++)
        {
            if (i == text.Length || !(char.IsAsciiLetterOrDigit(text[i]) || char.IsWhiteSpace(text[i]) || text[i] is '-' or '_' or '\'' or '’' or '+'))
            {
                if (phrase.Length > 0) phrases.Add(phrase.ToString());
                phrase.Clear();
                continue;
            }

            if (!char.IsAsciiLetter(text[i])) continue;

            var start = i;
            while (i < text.Length && char.IsAsciiLetter(text[i])) i++;
            var word = text[start..i--].ToLowerInvariant();
            if (!Small.Contains(word)) phrase.Append(' ').Append(Singular(word)).Append(' ');
        }

        return phrases;
    }

    private static string Singular(string word) =>
        word.Length > 4 && word.EndsWith("ies", StringComparison.Ordinal) ? word[..^3] + "y"
        : word.Length > 3 && word[^1] == 's' && word[^2] != 's' ? word[..^1]
        : word;

    // How much more likely each word is in this picture than in the others (the logit against the mean of all), and how much it differs between them.
    private static (float[]?[] Against, double[] Spread) Compared(Half[][] pictures, int[] words, int all)
    {
        var (against, spread) = (new float[]?[all], new double[all]);
        foreach (var w in words)
        {
            var column = new float[pictures.Length];
            double middle = 0, mean = 0, squares = 0;
            for (var i = 0; i < column.Length; i++)
            {
                var logit = LogitOf(pictures[i][w]);
                column[i] = logit;
                middle += logit;
                mean += (double)pictures[i][w];
            }

            (middle, mean) = (middle / column.Length, mean / column.Length);
            for (var i = 0; i < column.Length; i++)
            {
                column[i] -= (float)middle;
                var off = (double)pictures[i][w] - mean;
                squares += off * off;
            }

            (against[w], spread[w]) = (column, Math.Sqrt(squares / column.Length));
        }

        return (against, spread);
    }

    // There are only 15,361 halves from 0 to 1, and millions of scores.
    private static readonly float[] Logits = [.. Enumerable.Range(0, BitConverter.HalfToUInt16Bits(Half.One) + 1).Select(bits =>
    {
        var p = Math.Clamp((double)BitConverter.UInt16BitsToHalf((ushort)bits), 0.0001, 0.9999);
        return (float)Math.Log(p / (1 - p));
    })];

    private static float LogitOf(Half score) => Logits[Half.IsNegative(score) ? 0 : Math.Min(BitConverter.HalfToUInt16Bits(score), Logits.Length - 1)];
}
