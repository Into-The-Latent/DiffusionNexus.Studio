using System.Text;

namespace DiffusionNexus.Studio.Core.Gallery;

/// <summary>What the tagger says about one picture (#82).</summary>
/// <param name="RatingLabel">The tagger's own word. What it means is <see cref="GalleryNsfwRules"/>' answer.</param>
/// <param name="Tags">Strongest first, each name once.</param>
public sealed record PictureTags(string RatingLabel, double RatingScore, IReadOnlyList<GalleryTag> Tags);

/// <summary>
/// The words of the picture tagger, one per number it answers with, and which of them are said of a picture (#82). Ported from the old app's
/// <c>ImageTaggingService</c> with its tests.
/// </summary>
public sealed class TaggerWords
{
    /// <summary>How sure the tagger must be of a tag, 0 to 1. The old app's number.</summary>
    public const float Threshold = 0.35f;

    // The categories of the WD14/SmilingWolf tag lists: tag_id,name,category,count.
    private const string Rating = "9";
    private const string GeneralCategory = "0";
    private const string Character = "4";

    private readonly (string Name, string Category)[] _words;

    private readonly int[] _general;

    private TaggerWords((string Name, string Category)[] words)
    {
        _words = words;
        _general = [.. Enumerable.Range(0, words.Length).Where(i => words[i].Category == GeneralCategory)];
        General = [.. _general.Select(i => words[i].Name)];
    }

    /// <summary>How many numbers the model has to answer with.</summary>
    public int Count => _words.Length;

    /// <summary>The words that can be a rating, in the list's order.</summary>
    public IEnumerable<string> Ratings => _words.Where(w => w.Category == Rating).Select(w => w.Name);

    /// <summary>The words for what is in a picture, in the list's order: neither who it is nor the ratings (#141).</summary>
    public IReadOnlyList<string> General { get; }

    internal IReadOnlyList<(string Name, string Category)> All => _words;

    /// <summary>Reads a <c>selected_tags.csv</c>.</summary>
    /// <exception cref="InvalidDataException">There is no word in it, or none that is a rating: no picture could ever be checked with it.</exception>
    public static TaggerWords Read(TextReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var words = new List<(string, string)>();
        reader.ReadLine(); // The names of the columns.
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;

            var fields = Fields(line);
            if (fields.Count >= 3) words.Add((fields[1].Trim(), fields[2].Trim()));
        }

        if (words.Count == 0) throw new InvalidDataException("The tagger's list of words is empty.");
        if (!words.Exists(w => w.Item2 == Rating)) throw new InvalidDataException("The tagger's list of words has no ratings.");
        return new TaggerWords([.. words]);
    }

    /// <summary>
    /// The strongest rating, and the general and character words from <see cref="Threshold"/> on.
    /// </summary>
    /// <param name="scores">The model's answer: one number per word, in the list's order.</param>
    /// <exception cref="InvalidDataException">The answer does not fit the list, or holds no number for any rating.</exception>
    public PictureTags Choose(ReadOnlySpan<float> scores)
    {
        CheckLength(scores);
        string? rating = null;
        var best = float.NegativeInfinity;
        var tags = new Dictionary<string, float>(StringComparer.Ordinal);
        for (var i = 0; i < _words.Length; i++)
        {
            var (name, category) = _words[i];
            var score = scores[i];
            if (category == Rating)
            {
                // Not a number is greater than nothing, so it never wins.
                if (score > best) (rating, best) = (name, score);
            }
            else if (category is GeneralCategory or Character && score >= Threshold)
            {
                tags[name] = Math.Max(score, tags.GetValueOrDefault(name));
            }
        }

        if (rating is null) throw new InvalidDataException("The tagger answered with no number for any rating.");
        return new PictureTags(
            rating, best,
            [.. tags.OrderByDescending(t => t.Value).ThenBy(t => t.Key, StringComparer.Ordinal).Select(t => new GalleryTag(t.Key, t.Value))]);
    }

    /// <summary>The numbers of the words in <see cref="General"/>, in that order. What is no number is 0.</summary>
    /// <param name="scores">The model's answer: one number per word, in the list's order.</param>
    /// <exception cref="InvalidDataException">The answer does not fit the list.</exception>
    public Half[] GeneralScores(ReadOnlySpan<float> scores)
    {
        CheckLength(scores);
        var general = new Half[_general.Length];
        for (var i = 0; i < general.Length; i++) general[i] = scores[_general[i]] is var score && float.IsNaN(score) ? Half.Zero : (Half)score;
        return general;
    }

    private void CheckLength(ReadOnlySpan<float> scores)
    {
        if (scores.Length != _words.Length) throw new InvalidDataException($"The tagger answered with {scores.Length} numbers for {_words.Length} words.");
    }

    // One of the real words holds quotation marks, so the file quotes it: "don't_say_""lazy""".
    private static List<string> Fields(string line)
    {
        var fields = new List<string>();
        var field = new StringBuilder();
        var isQuoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"')
            {
                if (isQuoted && i + 1 < line.Length && line[i + 1] == '"') field.Append(line[i++]);
                else isQuoted = !isQuoted;
            }
            else if (c == ',' && !isQuoted)
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            else
            {
                field.Append(c);
            }
        }

        fields.Add(field.ToString());
        return fields;
    }
}
