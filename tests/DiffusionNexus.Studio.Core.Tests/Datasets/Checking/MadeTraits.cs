using DiffusionNexus.Studio.Core.Datasets.Checking;

namespace DiffusionNexus.Studio.Core.Tests.Datasets.Checking;

/// <summary>What a tagger would say of made-up pictures (#199), by its own words.</summary>
internal static class MadeTraits
{
    /// <summary>A woman from the front, to the waist, inside, in a red jacket, standing, calm, by day.</summary>
    public static readonly (string Word, double Score)[] Portrait =
        [("1girl", 0.95), ("looking_at_viewer", 0.8), ("upper_body", 0.6), ("indoors", 0.8), ("red_jacket", 0.8), ("standing", 0.6), ("closed_mouth", 0.6), ("day", 0.6)];

    public static string Name(int picture) => $"{picture:00}.png";

    public static WordScores Of(params (string Word, double Score)[][] pictures)
    {
        string[] words = [.. pictures.SelectMany(p => p.Select(w => w.Word)).Distinct(), "nothing_of_it"];
        return new WordScores(words, pictures.Select((p, i) => (p, i)).ToDictionary(
            p => Name(p.i), p => (Half[])[.. words.Select(w => (Half)p.p.Where(s => s.Word == w).Select(s => s.Score).DefaultIfEmpty(0.01).Max())]));
    }

    /// <summary>The same picture with other words: the ones named first go.</summary>
    public static (string Word, double Score)[] But(this (string Word, double Score)[] picture, string[] without, params string[] with) =>
        [.. picture.Where(w => !without.Contains(w.Word)), .. with.Select(w => (w, 0.8))];

    public static IReadOnlyList<CheckedPicture> Pictures(int count) => [.. Enumerable.Range(0, count).Select(i => CheckRulesTests.Picture(i))];
}
