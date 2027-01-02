namespace DiffusionNexus.Studio.Core.Datasets.Checking;

public enum TriggerDoubt
{
    None,

    /// <summary>An everyday word: what it means to the model would change.</summary>
    KnownWord,

    /// <summary>A long string without a sense: it is torn into pieces, and works no better than an everyday word.</summary>
    Random
}

/// <summary>
/// What speaks against a trigger word (#201): the two things that were tested, on an older kind of model (DreamBooth, 2022). <b>A hint, never a refusal</b>, so it stays silent
/// where it cannot know: whether the model knows somebody of a name is nothing a program can tell.
/// </summary>
public static class TriggerAdvice
{
    private static readonly HashSet<string> Everyday = new(
        [
            .. CaptionAsk.PlainWords, "women", "men", "girls", "boys", "1girl", "1boy", "person", "people", "human", "child", "kid", "baby", "lady", "guy", "male", "female", "character", "face", "portrait",
            "animal", "dog", "cat", "horse", "bird", "car", "house", "tree", "flower", "object", "thing",
            "style", "art", "artwork", "painting", "drawing", "sketch", "illustration", "picture", "image", "photo", "photograph", "anime", "manga", "cartoon", "comic", "realistic"
        ], StringComparer.OrdinalIgnoreCase);

    // They add nothing to an everyday word: "the red car" is still a car.
    private static readonly HashSet<string> Beside = new(
        ["a", "an", "the", "my", "of", "in", "1", "old", "young", "big", "small", "new", "red", "green", "blue", "black", "white", "brown", "yellow"], StringComparer.OrdinalIgnoreCase);

    public static TriggerDoubt Of(string? word)
    {
        var pieces = (word ?? "").Split([' ', ',', '.', '_', '-'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (pieces.Any(Everyday.Contains) && pieces.All(p => Everyday.Contains(p) || Beside.Contains(p))) return TriggerDoubt.KnownWord;
        return word?.Trim() is { Length: >= 6 } piece && IsRandom(piece) ? TriggerDoubt.Random : TriggerDoubt.None;
    }

    // Letters and digits in turns ("xq7zk9w"), or nothing that could be spoken ("xkcdqwz").
    private static bool IsRandom(string piece)
    {
        if (!piece.All(char.IsAsciiLetterOrDigit)) return false;

        var turns = piece.Zip(piece.Skip(1)).Count(p => char.IsAsciiDigit(p.First) != char.IsAsciiDigit(p.Second));

        // "Porsche911GT3RS" is a name, and "j3nn1f3r" too: there the digits stand for letters.
        if (turns >= 4 && !piece.Any(char.IsAsciiLetterUpper) && piece.Any(p => char.IsAsciiDigit(p) && !"0134".Contains(p))) return true;

        var (most, run) = (0, 0);
        foreach (var sign in piece) most = Math.Max(most, run = char.IsAsciiDigit(sign) || IsVowel(sign) ? 0 : run + 1);
        return most >= 6 && !piece.Any(IsVowel);
    }

    private static bool IsVowel(char sign) => "aeiouy".Contains(char.ToLowerInvariant(sign));
}
