using DiffusionNexus.Studio.Core.Comparing;
using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Electron.Services.Comparing;

/// <summary>Two pictures by their paths: what the user put together, and what is on the stage.</summary>
internal readonly record struct ComparerPlace(DatasetMedia? Before, DatasetMedia? After)
{
    public ComparerPlace Turned => new(After, Before);

    public bool Is(PicturePair pair) => IsSame(Before, pair.Before) && IsSame(After, pair.After);

    internal static bool IsSame(DatasetMedia? a, DatasetMedia? b) => a is not null && b is not null && PicturePairs.IsSame(a, b);
}

/// <summary>
/// The pictures of both sides and which belong together (#113), whatever the content mode hides of them. Never changed, only replaced.
/// </summary>
internal sealed class ComparerSet
{
    public static ComparerSet Empty { get; } = new([], [], isOnePlace: false, isTurned: false, [], isAlwaysAPair: false);

    private readonly HashSet<string> _paired = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DatasetMedia> _before;
    private readonly Dictionary<string, DatasetMedia> _after;

    /// <param name="before">Empty for a side without a source.</param>
    /// <param name="isOnePlace">Both sides show the same place: only a result and its original belong together.</param>
    /// <param name="isTurned">
    /// The user swapped. Which pictures belong together is asked as if he had not, and the answer is turned: a swap changes no pair and moves nothing
    /// in the strip.
    /// </param>
    /// <param name="kept">The pairs the user made, as they were before any swap. Those whose pictures are not there now are left out.</param>
    /// <param name="isAlwaysAPair">Two pictures were sent or dropped together: they are a pair whatever their names.</param>
    public ComparerSet(
        IReadOnlyList<DatasetMedia> before, IReadOnlyList<DatasetMedia> after, bool isOnePlace, bool isTurned, IReadOnlyList<ComparerPlace> kept, bool isAlwaysAPair)
    {
        _before = ByPath(before);
        _after = isOnePlace ? _before : ByPath(after);

        var found = isTurned ? Found(after, before, isOnePlace, isAlwaysAPair) : Found(before, after, isOnePlace, isAlwaysAPair);
        var byHand = new List<PicturePair>();
        foreach (var place in kept)
        {
            if (Turn(Now(Turn(place))) is { Before: { } one, After: { } other }) byHand.Add(new PicturePair(one, other));
        }

        var handmade = byHand.Select(p => p.After.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Pairs =
        [
            .. found.Where(p => !handmade.Contains(p.After.Path)).Select(p => (Pair: p, IsByHand: false))
                .Concat(byHand.Select(p => (Pair: p, IsByHand: true)))
                .OrderBy(p => p.Pair.After.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.Pair.Before.Name, StringComparer.OrdinalIgnoreCase)
                .Select(p => isTurned ? (new PicturePair(p.Pair.After, p.Pair.Before), p.IsByHand) : p)
        ];

        foreach (var (pair, _) in Pairs)
        {
            _paired.Add(pair.Before.Path);
            _paired.Add(pair.After.Path);
        }

        Before = Row(before, _before);
        After = isOnePlace ? Before : Row(after, _after);

        ComparerPlace Turn(ComparerPlace place) => isTurned ? place.Turned : place;
    }

    /// <summary>By After's name, then Before's; after a swap the other way round.</summary>
    public IReadOnlyList<(PicturePair Pair, bool IsByHand)> Pairs { get; }

    /// <summary>All pictures of the side: those without a partner first, the others in the order of the pairs.</summary>
    public IReadOnlyList<DatasetMedia> Before { get; }

    /// <summary>The same instance as <see cref="Before"/> when both sides are one place.</summary>
    public IReadOnlyList<DatasetMedia> After { get; }

    public bool IsPaired(DatasetMedia media) => _paired.Contains(media.Path);

    /// <summary>The same two pictures as they are now; null for one that is not on its side any more.</summary>
    public ComparerPlace Now(ComparerPlace place) => new(Now(place.Before, _before), Now(place.After, _after));

    /// <summary>Where the pair is in <see cref="Pairs"/>; -1 when the two are none.</summary>
    public int IndexOf(ComparerPlace place)
    {
        for (var index = 0; index < Pairs.Count; index++)
        {
            if (place.Is(Pairs[index].Pair)) return index;
        }

        return -1;
    }

    /// <summary>
    /// What stays on the stage after the pictures became others: the same two; else the one that stayed with the partner of the other's name; else
    /// the one that stayed; else After's name, else Before's; else the pair at the same place of the list.
    /// </summary>
    /// <param name="old">What was on the stage.</param>
    /// <param name="index">Its place among the pairs before, 0 when that says nothing.</param>
    /// <param name="keepsTheUsersTwo">The user put the two on the stage himself, and no source is another one.</param>
    public ComparerPlace StayAt(ComparerPlace old, int index, bool keepsTheUsersTwo)
    {
        var now = Now(old);
        var isThere = (old.Before is null || now.Before is not null) && (old.After is null || now.After is not null);
        if (Pairs.Count == 0 || (isThere && keepsTheUsersTwo)) return now;

        var found =
            Pairs.Select(p => p.Pair).FirstOrDefault(old.Is)
            ?? First(p => (Stayed(p.Before, old.Before) && IsNamed(p.After, old.After)) || (Stayed(p.After, old.After) && IsNamed(p.Before, old.Before)))
            ?? First(p => Stayed(p.Before, old.Before) || Stayed(p.After, old.After))
            ?? First(p => IsNamed(p.After, old.After))
            ?? First(p => IsNamed(p.Before, old.Before))
            ?? Pairs[Math.Clamp(index, 0, Pairs.Count - 1)].Pair;
        return new ComparerPlace(found.Before, found.After);

        PicturePair? First(Func<PicturePair, bool> isIt) => Pairs.Select(p => p.Pair).FirstOrDefault(isIt);
    }

    private static bool Stayed(DatasetMedia picture, DatasetMedia? old) => ComparerPlace.IsSame(picture, old);

    private static bool IsNamed(DatasetMedia picture, DatasetMedia? old) =>
        old is not null && string.Equals(DatasetFiles.BaseName(picture.Name), DatasetFiles.BaseName(old.Name), StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<PicturePair> Found(IReadOnlyList<DatasetMedia> before, IReadOnlyList<DatasetMedia> after, bool isOnePlace, bool isAlwaysAPair)
    {
        if (isOnePlace) return isAlwaysAPair && before.Count == 2 ? [PicturePairs.OfTwo(before[0], before[1])] : PicturePairs.Within(before).Pairs;

        // One picture on each side: there is nothing else the user can have meant.
        return before is [var one] && after is [var other]
            ? PicturePairs.IsSame(one, other) ? [] : [new PicturePair(one, other)]
            : PicturePairs.Between(before, after).Pairs;
    }

    private List<DatasetMedia> Row(IReadOnlyList<DatasetMedia> pictures, Dictionary<string, DatasetMedia> byPath)
    {
        var row = pictures.Where(p => !IsPaired(p)).ToList();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (pair, _) in Pairs)
        {
            foreach (var picture in (DatasetMedia[])[pair.Before, pair.After])
            {
                if (byPath.ContainsKey(picture.Path) && taken.Add(picture.Path)) row.Add(picture);
            }
        }

        return row;
    }

    private static DatasetMedia? Now(DatasetMedia? media, Dictionary<string, DatasetMedia> pictures) =>
        media is null ? null : pictures.GetValueOrDefault(media.Path);

    private static Dictionary<string, DatasetMedia> ByPath(IReadOnlyList<DatasetMedia> pictures)
    {
        var byPath = new Dictionary<string, DatasetMedia>(pictures.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var picture in pictures) byPath.TryAdd(picture.Path, picture);
        return byPath;
    }
}
