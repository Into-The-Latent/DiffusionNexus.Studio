namespace DiffusionNexus.Studio.Core.Datasets.Checking;

/// <summary>The five things a dataset is rated by (#200), in the order of the page.</summary>
public enum RatingPart
{
    Amount,
    Variety,

    /// <summary>Whether all pictures show the same one (#215).</summary>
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
/// <param name="Different">Pictures that can be read, each that is there several times counted once.</param>
public sealed record CheckRating(DatasetLevel? Level, IReadOnlyList<PartRating> Parts, RatingPart? HeldBackBy, int Different)
{
    private const int Plenty = 20, Enough = 12, Few = 6;
    private const double LittleWrong = 0.05, MuchWrong = 0.15;

    private static readonly RatingPart[] EasiestFirst = [RatingPart.Captions, RatingPart.Quality, RatingPart.Belongs, RatingPart.Variety, RatingPart.Amount];

    /// <param name="findings">All of them, also what was called fine.</param>
    /// <param name="fine">The fingerprints of what the user called fine. For the variety that changes nothing: the pictures are no different for it.</param>
    /// <param name="everyCaptionWasCompared">Each was held against its picture.</param>
    /// <param name="isComplete">The check was not stopped.</param>
    /// <param name="videos">When there are more of them than pictures there is no word: the few pictures say nothing about what is trained.</param>
    /// <param name="belongs">What has to be the same in all of them (#215). Null: nobody has looked.</param>
    public static CheckRating Of(
        IReadOnlyList<CheckedPicture> pictures, IReadOnlyList<CheckFinding> findings, IReadOnlyList<SamePair> pairs, IReadOnlySet<string> fine, VarietyReport variety, bool everyCaptionWasCompared, bool isComplete, int videos = 0,
        BelongsReport? belongs = null)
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

        // A word of praise is for all of them. What is wrong already stays wrong, whatever the others are like.
        var notMeasured = pictures.Count(p => p.Measure is null);
        var isMeasured = isComplete && IsNearlyAll(notMeasured, judged.Count + notMeasured);

        var captions = readable == 0 ? null : LevelOf([.. open[CheckGroup.Caption]], readable);
        if (captions == DatasetLevel.Strong && (!everyCaptionWasCompared || judged.All(p => string.IsNullOrWhiteSpace(p.Caption)))) captions = DatasetLevel.Good;

        // The ones nobody has looked at may make it enough.
        var amount = AmountOf(different);
        if (amount < AmountOf(different + notMeasured) && amount < DatasetLevel.Good) amount = null;
        PartRating[] parts =
        [
            new(RatingPart.Amount, If(isMeasured, amount)),
            new(RatingPart.Variety, If(isMeasured && IsNearlyAll(variety.NotSeen, variety.Seen + variety.NotSeen), variety.Level)),
            new(RatingPart.Belongs, If(isMeasured && IsNearlyAll(variety.NotSeen, variety.Seen + variety.NotSeen), belongs is null ? null : BelongsOf(belongs, open[CheckGroup.Belongs].Any()))),
            new(RatingPart.Captions, If(isMeasured && IsNearlyAll(judged.Count - readable, judged.Count), captions)),
            new(RatingPart.Quality, If(isMeasured, judged.Count == 0 ? null : LevelOf([.. open[CheckGroup.Picture]], judged.Count)))
        ];

        var level = parts.Min(p => p.Level);

        if (videos > pictures.Count) level = null;

        // "Good" for a set nobody has looked at for what repeats is the very praise that was wrong. Only whether all belong together may be open.
        if (level >= DatasetLevel.Good) level = parts.Any(p => p.Level is null && p.Part != RatingPart.Belongs) ? null : parts.Any(p => p.Level is null) ? DatasetLevel.Good : level;
        return new CheckRating(level, parts, level < DatasetLevel.Good ? EasiestFirst.First(e => parts.Any(p => p.Part == e && p.Level == level)) : null, different);
    }

    /// <summary>Whether so few are missing that what is said of the others holds for all: one new picture takes no word away.</summary>
    public static bool IsNearlyAll(int missing, int of) => missing * 10 <= of;

    private static DatasetLevel? If(bool isNearlyAll, DatasetLevel? level) => isNearlyAll || level < DatasetLevel.Good ? level : null;

    // Good at most: whose face it is nobody compares yet (#203). And never Weak: with a few more that differ it is the trait that may not belong to it, and the set would get better by it.
    private static DatasetLevel? BelongsOf(BelongsReport belongs, bool hasOpen) =>
        belongs.Judged == 0 ? null : hasOpen ? DatasetLevel.Fair : DatasetLevel.Good;

    private static DatasetLevel? AmountOf(int different) =>
        different switch { 0 => null, >= Plenty => DatasetLevel.Strong, >= Enough => DatasetLevel.Good, >= Few => DatasetLevel.Fair, _ => DatasetLevel.Weak };

    /// <summary>How many pictures have a fault. Of one that is there several times only the others are too many.</summary>
    public static int Faulty(IEnumerable<CheckFinding> open)
    {
        ArgumentNullException.ThrowIfNull(open);

        // The one that stays is one without another fault, if there is one: a name decides nothing.
        var (twice, others) = (new List<CheckFinding>(), new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        foreach (var finding in open.Where(f => !f.IsAboutSet))
        {
            if (finding.Kind == CheckKind.SamePicture) twice.Add(finding);
            else others.UnionWith(finding.Pictures);
        }

        var faulty = new HashSet<string>(others, StringComparer.OrdinalIgnoreCase);
        foreach (var finding in twice) faulty.UnionWith(finding.Pictures.OrderBy(others.Contains).Skip(1));
        return faulty.Count;
    }

    private static DatasetLevel? LevelOf(List<CheckFinding> open, int of)
    {
        // No caption anywhere is no better than one that is missing at most pictures.
        if (open.Any(f => f.IsAboutSet)) return DatasetLevel.Weak;

        var wrong = Faulty(open);
        var share = (double)wrong / of;
        var level = wrong == 0 ? DatasetLevel.Strong : share <= LittleWrong ? DatasetLevel.Good : share < MuchWrong ? DatasetLevel.Fair : DatasetLevel.Weak;
        return level > DatasetLevel.Fair && open.Any(f => f.Weight == CheckWeight.Fix) ? DatasetLevel.Fair : level;
    }

    // Each picture points to another one that is the same, and the last one to itself.
    private static int CountDifferent(List<CheckedPicture> pictures, IReadOnlyList<SamePair> pairs)
    {
        var next = pictures.Where(p => p.Measure?.State == MeasureState.Measured).ToDictionary(p => p.Name, p => p.Name, StringComparer.OrdinalIgnoreCase);
        var count = next.Count;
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
