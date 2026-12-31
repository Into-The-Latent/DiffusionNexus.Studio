namespace DiffusionNexus.Studio.Core.Datasets.Checking;

/// <summary>How sure the picture tagger is of each word it knows, for the pictures of a version (#141). Never changed.</summary>
public sealed class WordScores
{
    /// <summary>A word that is in none of the pictures says nothing about them, and most of the thousands are in none.</summary>
    private const float LeastSeen = 0.25f;

    private readonly Dictionary<string, Half[]> _pictures;
    private readonly Lazy<Dictionary<string, int>> _index;
    private readonly Lazy<int[]> _seen;

    /// <param name="words">The tagger's, with underscores: "red_hair".</param>
    /// <param name="pictures">By file name: one number from 0 to 1 per word, in the words' order.</param>
    /// <exception cref="ArgumentException">Some numbers do not fit the words.</exception>
    public WordScores(IReadOnlyList<string> words, IReadOnlyDictionary<string, Half[]> pictures)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(pictures);
        if (pictures.Values.Any(p => p.Length != words.Count)) throw new ArgumentException("A picture has another number of scores than there are words.", nameof(pictures));

        Words = words;
        _pictures = new Dictionary<string, Half[]>(pictures, StringComparer.OrdinalIgnoreCase);
        _index = new(() => Words.Select((word, i) => (word, i)).DistinctBy(w => w.word).ToDictionary(w => w.word, w => w.i, StringComparer.Ordinal));
        _seen = new(() => [.. Enumerable.Range(0, Words.Count).Where(w => _pictures.Values.Any(p => (float)p[w] > LeastSeen))]);
    }

    public static WordScores None { get; } = new([], new Dictionary<string, Half[]>());

    public IReadOnlyList<string> Words { get; }

    public int Count => _pictures.Count;

    public bool Has(string picture) => _pictures.ContainsKey(picture);

    /// <summary>All its scores; null when it has none.</summary>
    public Half[]? Of(string picture) => _pictures.GetValueOrDefault(picture);

    /// <summary>The numbers of the words that are in at least one of the pictures.</summary>
    internal IReadOnlyList<int> Seen => _seen.Value;

    /// <summary>Null: the tagger does not know the word, or not the picture.</summary>
    internal double? Of(string picture, string word) => _index.Value.TryGetValue(word, out var at) && _pictures.TryGetValue(picture, out var scores) ? (double)scores[at] : null;
}
