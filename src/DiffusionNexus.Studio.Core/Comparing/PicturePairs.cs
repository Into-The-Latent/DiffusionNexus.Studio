using System.Text.RegularExpressions;
using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Core.Comparing;

/// <summary>Two pictures the Image Comparer lays over each other.</summary>
public sealed record PicturePair(DatasetMedia Before, DatasetMedia After);

/// <summary>What the names of two lists say.</summary>
/// <param name="Pairs">By After's name, then Before's.</param>
/// <param name="UnpairedBefore">Those in no pair, in the order they were given.</param>
/// <param name="UnpairedAfter">The same instance as <paramref name="UnpairedBefore"/> when both sides are one list.</param>
public sealed record PairResult(IReadOnlyList<PicturePair> Pairs, IReadOnlyList<DatasetMedia> UnpairedBefore, IReadOnlyList<DatasetMedia> UnpairedAfter);

/// <summary>
/// The one place that decides which pictures belong together (#113). A name is compared without its extension and without regard to case.
/// <list type="bullet">
/// <item>In two sources the same name is a pair: an upscale into a new version keeps the name.</item>
/// <item>A result belongs to its original: <c>x_upscaled</c>, <c>x_edited_001</c>, <c>x-upscale2</c>. Endings are taken off one at a time, and the
/// nearest that exists is the partner. It does not matter which side holds the result.</item>
/// <item>A bare number is no ending (<c>x_2</c>): ComfyUI numbers everything it makes, and strangers would be matched.</item>
/// </list>
/// </summary>
public static partial class PicturePairs
{
    [GeneratedRegex(@"[ _-](?:upscaled?|edit(?:ed)?)(?:[ _-]?[0-9]+)?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ResultEnding { get; }

    /// <summary>The pairs between two different sources.</summary>
    public static PairResult Between(IReadOnlyList<DatasetMedia> before, IReadOnlyList<DatasetMedia> after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        var (inBefore, inAfter) = (new Names(before), new Names(after));
        var pairs = new Pairs();
        foreach (var picture in after)
        {
            if ((inBefore.Find(BaseOf(picture), picture) ?? NearestOriginal(picture, inBefore)) is { } partner) pairs.Add(partner, picture);
        }

        // Before holds the results.
        foreach (var picture in before)
        {
            if (!pairs.Holds(picture) && NearestOriginal(picture, inAfter) is { } original) pairs.Add(picture, original);
        }

        return new PairResult(pairs.InOrder(), pairs.Without(before), pairs.Without(after));
    }

    /// <summary>The pairs in one source: only a result and its original belong together there.</summary>
    public static PairResult Within(IReadOnlyList<DatasetMedia> pictures)
    {
        ArgumentNullException.ThrowIfNull(pictures);

        var names = new Names(pictures);
        var pairs = new Pairs();
        foreach (var picture in pictures)
        {
            if (NearestOriginal(picture, names) is { } original) pairs.Add(original, picture);
        }

        var unpaired = pairs.Without(pictures);
        return new PairResult(pairs.InOrder(), unpaired, unpaired);
    }

    /// <summary>Two pictures the user put together himself: a pair whatever their names. A result is After, else the older file is Before.</summary>
    public static PicturePair OfTwo(DatasetMedia first, DatasetMedia second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);

        if (IsResultOf(second, first)) return new PicturePair(first, second);
        return IsResultOf(first, second) || second.LastWriteUtc < first.LastWriteUtc ? new PicturePair(second, first) : new PicturePair(first, second);
    }

    /// <summary>Two paths of one file, as far as the texts say.</summary>
    public static bool IsSame(DatasetMedia a, DatasetMedia b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return string.Equals(a.Path, b.Path, StringComparison.OrdinalIgnoreCase);
    }

    private static string BaseOf(DatasetMedia media) => DatasetFiles.BaseName(media.Name);

    private static bool IsResultOf(DatasetMedia result, DatasetMedia original) =>
        OriginalsOf(BaseOf(result)).Contains(BaseOf(original), StringComparer.OrdinalIgnoreCase);

    // "x_edited_001_upscaled": "x_edited_001", then "x".
    private static IEnumerable<string> OriginalsOf(string name)
    {
        while (ResultEnding.Match(name) is { Success: true, Index: > 0 } ending) yield return name = name[..ending.Index];
    }

    private static DatasetMedia? NearestOriginal(DatasetMedia result, Names among) =>
        OriginalsOf(BaseOf(result)).Select(name => among.Find(name, result)).FirstOrDefault(found => found is not null);

    /// <summary>A list by the names of its files.</summary>
    private sealed class Names(IReadOnlyList<DatasetMedia> pictures)
    {
        private readonly ILookup<string, DatasetMedia> _byName = pictures.ToLookup(BaseOf, StringComparer.OrdinalIgnoreCase);

        /// <summary>The file of this name: the one with the same extension as <paramref name="seeker"/>, else the first by name. Never the seeker itself.</summary>
        public DatasetMedia? Find(string name, DatasetMedia seeker) => _byName[name]
            .Where(m => !IsSame(m, seeker))
            .OrderByDescending(m => string.Equals(Path.GetExtension(m.Name), Path.GetExtension(seeker.Name), StringComparison.OrdinalIgnoreCase))
            .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }

    private sealed class Pairs
    {
        private readonly List<PicturePair> _pairs = [];
        private readonly HashSet<string> _paths = new(StringComparer.OrdinalIgnoreCase);

        public void Add(DatasetMedia before, DatasetMedia after)
        {
            _pairs.Add(new PicturePair(before, after));
            _paths.Add(before.Path);
            _paths.Add(after.Path);
        }

        public bool Holds(DatasetMedia media) => _paths.Contains(media.Path);

        public IReadOnlyList<DatasetMedia> Without(IReadOnlyList<DatasetMedia> all) => [.. all.Where(m => !Holds(m))];

        public IReadOnlyList<PicturePair> InOrder() =>
        [
            .. _pairs.OrderBy(p => p.After.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Before.Name, StringComparer.OrdinalIgnoreCase)
        ];
    }
}
