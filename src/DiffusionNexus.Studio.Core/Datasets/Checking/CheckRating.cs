namespace DiffusionNexus.Studio.Core.Datasets.Checking;

/// <summary>The five things a dataset is rated by (#200), in the order of the page.</summary>
public enum RatingPart
{
    Amount,
    Variety,

    /// <summary>Whether all pictures show the same one.</summary>
    Belongs,
    Captions,
    Quality
}

/// <param name="Level">Null: not checked.</param>
public sealed record PartRating(RatingPart Part, DatasetLevel? Level);

/// <summary>
/// The rating of a version as a word (#200). Its weakest part decides: sharp pictures do not make up for pictures that are all alike, which is how the old app's mean came to praise
/// mediocre sets. Of the dataset alone, never of the LoRA. The limits are in the plan (<c>docs/superpowers/plans/2027-01-02-dataset-rating.md</c>).
/// </summary>
/// <param name="Level">Null: not enough was looked at for a word.</param>
/// <param name="Parts">All five.</param>
/// <param name="HeldBackBy">The part that keeps it under Good; of several the one that is put right most easily. Null: none does.</param>
/// <param name="Different">Judged pictures, each that is there several times counted once.</param>
public sealed record CheckRating(DatasetLevel? Level, IReadOnlyList<PartRating> Parts, RatingPart? HeldBackBy, int Different)
{
    private const int Plenty = 20, Enough = 12, Few = 6;
    private const double LittleWrong = 0.05, MuchWrong = 0.15;

    private static readonly RatingPart[] EasiestFirst = [RatingPart.Captions, RatingPart.Quality, RatingPart.Belongs, RatingPart.Variety, RatingPart.Amount];

    /// <param name="findings">All of them, also what was called fine.</param>
    /// <param name="fine">The fingerprints of what the user called fine. For the variety that changes nothing: the pictures are no different for it.</param>
    /// <param name="everyCaptionWasCompared">Each was held against its picture.</param>
    public static CheckRating Of(
        IReadOnlyList<CheckedPicture> pictures, IReadOnlyList<CheckFinding> findings, IReadOnlyList<SamePair> pairs, IReadOnlySet<string> fine, VarietyReport variety, bool everyCaptionWasCompared)
    {
        ArgumentNullException.ThrowIfNull(pictures);
        ArgumentNullException.ThrowIfNull(findings);
        ArgumentNullException.ThrowIfNull(pairs);
        ArgumentNullException.ThrowIfNull(fine);
        ArgumentNullException.ThrowIfNull(variety);

        var judged = pictures.Where(p => p.IsJudged).ToList();
        var different = CountDifferent(judged, pairs);
        var open = findings.Where(f => f.Weight != CheckWeight.Note && !fine.Contains(f.Fingerprint)).ToLookup(f => f.Group == CheckGroup.Twice ? CheckGroup.Picture : f.Group);
        var readable = judged.Count(p => p.Caption is not null);

        var captions = readable == 0 ? null : LevelOf([.. open[CheckGroup.Caption]], readable);
        PartRating[] parts =
        [
            new(RatingPart.Amount, different switch { 0 => null, >= Plenty => DatasetLevel.Strong, >= Enough => DatasetLevel.Good, >= Few => DatasetLevel.Fair, _ => DatasetLevel.Weak }),
            new(RatingPart.Variety, variety.Level),
            new(RatingPart.Belongs, null),
            new(RatingPart.Captions, captions == DatasetLevel.Strong && !everyCaptionWasCompared ? DatasetLevel.Good : captions),
            new(RatingPart.Quality, judged.Count == 0 ? null : LevelOf([.. open[CheckGroup.Picture]], judged.Count))
        ];

        var level = parts.Min(p => p.Level);

        // "Good" for a set nobody has looked at for what repeats is the very praise that was wrong.
        if (level >= DatasetLevel.Good) level = variety.Level is null ? null : parts.Any(p => p.Level is null) ? DatasetLevel.Good : level;
        return new CheckRating(level, parts, level < DatasetLevel.Good ? EasiestFirst.First(e => parts.Any(p => p.Part == e && p.Level == level)) : null, different);
    }

    private static DatasetLevel? LevelOf(List<CheckFinding> open, int of)
    {
        // Of a picture that is there several times only the others are too many.
        var wrong = open.Where(f => !f.IsAboutSet && f.Kind != CheckKind.SamePicture).SelectMany(f => f.Pictures)
            .Concat(open.Where(f => f.Kind == CheckKind.SamePicture).SelectMany(f => f.Pictures.Skip(1))).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var share = (double)wrong / of;
        var level = wrong == 0 ? DatasetLevel.Strong : share <= LittleWrong ? DatasetLevel.Good : share < MuchWrong ? DatasetLevel.Fair : DatasetLevel.Weak;
        return level > DatasetLevel.Fair && open.Any(f => f.IsAboutSet || f.Weight == CheckWeight.Fix) ? DatasetLevel.Fair : level;
    }

    // Each picture points to another one that is the same, and the last one to itself.
    private static int CountDifferent(List<CheckedPicture> pictures, IReadOnlyList<SamePair> pairs)
    {
        var next = pictures.ToDictionary(p => p.Name, p => p.Name, StringComparer.OrdinalIgnoreCase);
        var count = pictures.Count;
        foreach (var pair in pairs.Where(p => next.ContainsKey(p.A) && next.ContainsKey(p.B)))
        {
            var (a, b) = (LastOf(pair.A), LastOf(pair.B));
            if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) continue;

            next[a] = b;
            count--;
        }

        return count;

        string LastOf(string name)
        {
            while (next[name] != name) name = next[name] = next[next[name]];
            return name;
        }
    }
}
