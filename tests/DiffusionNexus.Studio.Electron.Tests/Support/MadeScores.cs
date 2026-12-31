using DiffusionNexus.Studio.Core.Datasets.Checking;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>What a tagger would see (#141): each picture has four made words of its own, and a caption of them fits it.</summary>
internal static class MadeScores
{
    private const int Own = 4;

    // Letters alone, and no plural: "aabo", "aaco", …
    private static string Word(int picture, int number) => $"{(char)('a' + picture / 26)}{(char)('a' + picture % 26)}{(char)('b' + number)}o";

    public static string CaptionOf(int picture) => string.Join(", ", Enumerable.Range(0, Own).Select(k => Word(picture, k)));

    /// <summary>The made words, and what else a test needs.</summary>
    public static string[] Words(int pictures, params string[] more) => [.. Enumerable.Range(0, pictures).SelectMany(i => Enumerable.Range(0, Own).Select(k => Word(i, k))), .. more];

    public static Half[] Of(int picture, IReadOnlyList<string> words, params string[] sure) =>
        [.. words.Select((word, w) => (Half)(w / Own == picture || sure.Contains(word) ? 0.9 : 0.02))];

    public static WordScores For(IEnumerable<string> names)
    {
        string[] all = [.. names];
        var words = Words(all.Length);
        return new WordScores(words, all.Select((name, i) => (name, i)).ToDictionary(p => p.name, p => Of(p.i, words)));
    }
}
