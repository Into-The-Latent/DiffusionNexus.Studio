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
            "animal", "animals", "dog", "dogs", "cat", "cats", "horse", "horses", "bird", "birds", "car", "cars", "house", "houses", "tree", "trees", "flower", "flowers", "object", "thing",
            "robot", "sword", "dragon", "monster", "dress", "hat", "building", "landscape",
            "style", "art", "artwork", "pixel", "oil", "watercolor", "watercolour", "painting", "drawing", "sketch", "illustration", "picture", "image", "photo", "photograph", "anime", "manga", "cartoon", "comic", "realistic"
        ], StringComparer.OrdinalIgnoreCase);

    // They add nothing to an everyday word: "the red car" is still a car.
    private static readonly HashSet<string> Beside = new(
        ["a", "an", "the", "my", "of", "in", "1", "old", "young", "big", "small", "new", "cute", "beautiful", "pretty", "red", "green", "blue", "black", "white", "brown", "yellow"], StringComparer.OrdinalIgnoreCase);

    public static TriggerDoubt Of(string? word)
    {
        var pieces = (word ?? "").Split([' ', ',', '.', '_', '-', '(', ')', '!', '?', ':', ';', '"', '\''], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (pieces.Any(Everyday.Contains) && pieces.All(p => Everyday.Contains(p) || Beside.Contains(p))) return TriggerDoubt.KnownWord;
        return pieces.Any(IsRandom) ? TriggerDoubt.Random : TriggerDoubt.None;
    }

    // Letters and digits in turns without anything that could be a vowel ("xq7zk9w"). Names are written like that as well: "porsche911gt3rs", "m4r15s4", and "jnnfr" without its vowels. Most random strings
    // pass for that reason: a warning for a good name would do more harm than silence, which promises nothing.
    private static bool IsRandom(string piece) => piece.Length >= 6 && piece.All(char.IsAsciiLetterOrDigit) && !piece.Any(IsVowel)
        && piece.Zip(piece.Skip(1)).Count(p => char.IsAsciiDigit(p.First) != char.IsAsciiDigit(p.Second)) >= 4;

    // 0, 1, 3 and 4 stand for o, i, e and a.
    private static bool IsVowel(char sign) => "aeiouy0134".Contains(char.ToLowerInvariant(sign));
}
