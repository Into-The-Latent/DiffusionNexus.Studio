using System.Runtime.CompilerServices;

namespace DiffusionNexus.Studio.Core.Datasets.Checking;

/// <summary>
/// What repeats in the pictures of a version (#199): a LoRA learns that as a part of its subject. Read from the pictures, by the words of the tagger, never from the captions. No
/// quota: nobody agrees on how many close-ups are right, so it says what there is and what is missing. The limits are in the plan (<c>2027-01-02-dataset-rating.md</c>).
/// </summary>
public static class VarietyRules
{
    /// <summary>With fewer pictures nothing repeats or varies.</summary>
    public const int LeastPictures = 10;

    /// <summary>Of so many pictures the tagger has to tell it, and always of half of them. It cannot for about one in four: with ten, a small set lost its faults.</summary>
    public const int LeastKnown = 6;

    /// <summary>From here on it is asked whether the clothes belong to the character.</summary>
    public const double Mostly = 0.7;

    private const double NearlyAlways = 0.9, Half = 0.5;
    private const double MostUnknownForAGap = 0.1, MostUnknownForNoDoubt = 0.25;

    private static readonly VarietyAspect[] OfACharacter =
        [VarietyAspect.Distance, VarietyAspect.View, VarietyAspect.Background, VarietyAspect.Outfit, VarietyAspect.Pose, VarietyAspect.Expression, VarietyAspect.Light];

    private static readonly VarietyAspect[] OfTheOthers = [VarietyAspect.Subject, VarietyAspect.Background, VarietyAspect.Distance, VarietyAspect.Light];

    private sealed record Result(string[] Names, int Seen, LoraKind Kind, ClothingAnswer? Clothing, VarietyReport Report);

    private sealed class Holder
    {
        public volatile Result? Last;
    }

    private static readonly ConditionalWeakTable<WordScores, Holder> Known = [];

    /// <param name="pictures">All that are to be trained with. What nobody has measured, what moves and what cannot be read is left out here.</param>
    /// <param name="scores">What the tagger sees in them. A picture it has not seen is one of which nothing is known: what differs in a few of them is no praise for all.</param>
    /// <param name="clothing">What the user says of a character's clothes; null: nothing yet.</param>
    public static VarietyReport Judge(IReadOnlyList<CheckedPicture> pictures, WordScores scores, LoraKind kind, ClothingAnswer? clothing)
    {
        ArgumentNullException.ThrowIfNull(pictures);
        ArgumentNullException.ThrowIfNull(scores);

        string[] all = [.. pictures.Where(p => p.Measure?.State == MeasureState.Measured).Select(p => p.Name)];
        string[] notSeen = [.. all.Where(p => !scores.Has(p))];

        // No caption has a say in it, and it is asked for at each one that is edited.
        var holder = Known.GetOrCreateValue(scores);
        if (holder.Last is { } last && (last.Kind, last.Clothing) == (kind, clothing) && last.Seen == all.Length - notSeen.Length && last.Names.AsSpan().SequenceEqual(all)) return last.Report;

        // Somebody may be in the ones nobody has seen.
        string[] people = [.. all.Where(p => !scores.Has(p) || PictureTraits.HasPerson(p, scores))];
        var report = new VarietyReport([.. (kind == LoraKind.Character ? OfACharacter : OfTheOthers).Select(Axis)], all.Length - notSeen.Length, notSeen.Length, kind);
        holder.Last = new Result(all, report.Seen, kind, clothing, report);
        return report;

        VarietyAxis Axis(VarietyAspect aspect)
        {
            var of = aspect is VarietyAspect.Background or VarietyAspect.Light or VarietyAspect.Subject ? all : people;
            var clothes = aspect == VarietyAspect.Outfit ? PictureTraits.ClothesIn(of, scores) : [];
            var (values, unknown) = aspect == VarietyAspect.Outfit ? Outfits(of, clothes) : Grouped(of, aspect, scores);
            var known = of.Length - unknown.Count;

            // Most of all pictures have to be known, not only most of those with somebody in them: how close ten people are says nothing of the trees and houses beside them.
            if (all.Length < LeastPictures || known < LeastKnown || known * 2 < all.Length || IsItself(aspect, kind)) return new VarietyAxis(aspect, values, unknown, null, [], false, false);

            // A face close up shows no clothes. So both are asked of the pictures that do, or one more of them would take the question away, and the answer with it.
            var top = (double)values[0].Pictures.Count;
            var isOneOutfit = aspect == VarietyAspect.Outfit && top / known >= Mostly;

            // Of other clothes it was not said.
            var isAnswered = clothing is not null && isOneOutfit && BelongsRules.IsOfThese(clothing, values[0], scores);
            if (isOneOutfit && isAnswered && clothing!.Belongs) return new VarietyAxis(aspect, values, unknown, DatasetLevel.Strong, [], false, IsSettled: true) { IsAnswered = true };

            // The ones nobody can tell may be others: that speaks for the set, but only a little.
            var (strict, mild) = (LevelOf(top / known), LevelOf(top / of.Length));
            var level = mild > strict ? strict + 1 : strict;

            string[] missing = kind == LoraKind.Character ? [.. Wanted(aspect).Where(w => !w.Any(k => values.Any(v => v.Key == k))).Select(w => w[0])] : [];
            if (unknown.Count > MostUnknownForAGap * of.Length)
            {
                // What is missing may be among those nobody can tell, so it is not named. Two gaps in all the others are a doubt all the same.
                if (missing.Length > 1 && unknown.Count <= MostUnknownForNoDoubt * of.Length) level = Lower(level, DatasetLevel.Good);
                missing = [];
            }

            if (missing.Length > 0) level = Lower(level, missing.Length > 1 ? DatasetLevel.Fair : DatasetLevel.Good);

            var isAsked = isOneOutfit && !isAnswered;
            if (isAsked || IsNeverWeak(aspect)) level = Higher(level, DatasetLevel.Fair);
            return new VarietyAxis(aspect, values, unknown, level, missing, isAsked, false) { IsAnswered = isAnswered };
        }
    }

    private static DatasetLevel LevelOf(double share) => share >= NearlyAlways ? DatasetLevel.Weak : share >= Mostly ? DatasetLevel.Fair : share >= Half ? DatasetLevel.Good : DatasetLevel.Strong;

    private static DatasetLevel Lower(DatasetLevel a, DatasetLevel b) => a < b ? a : b;

    private static DatasetLevel Higher(DatasetLevel a, DatasetLevel b) => a > b ? a : b;

    // "From the front" also holds half from the side, and "inside" any room.
    private static bool IsNeverWeak(VarietyAspect aspect) => aspect is not (VarietyAspect.Distance or VarietyAspect.Outfit or VarietyAspect.Subject);

    /// <summary>What all pictures of a concept show may be the concept: that is told, and never judged.</summary>
    public static bool IsItself(VarietyAspect aspect, LoraKind kind) => (aspect, kind) == (VarietyAspect.Subject, LoraKind.Concept);

    // Each with what stands for it as well.
    private static string[][] Wanted(VarietyAspect aspect) => aspect switch
    {
        VarietyAspect.Distance => [["face"], ["upper", "knees"], ["whole"]],
        VarietyAspect.View => [["side"], ["behind"]],
        _ => []
    };

    private static (IReadOnlyList<VarietyValue> Values, IReadOnlyList<string> Unknown) Grouped(string[] pictures, VarietyAspect aspect, WordScores scores)
    {
        var all = pictures.ToLookup(p => PictureTraits.Of(aspect, p, scores));
        return ([.. all.Where(g => g.Key is not null).Select(g => new VarietyValue(g.Key!, [.. g])).OrderByDescending(v => v.Pictures.Count).ThenBy(v => v.Key, StringComparer.Ordinal)], [.. all[null]]);
    }

    // A picture has several words for clothes, and counts once: what most wear first, then what most of the others wear.
    private static (IReadOnlyList<VarietyValue> Values, IReadOnlyList<string> Unknown) Outfits(string[] pictures, List<(string Word, List<string> Wear)> words)
    {
        var (values, left) = (new List<VarietyValue>(), new HashSet<string>(pictures, StringComparer.OrdinalIgnoreCase));
        while (words.Count > 0 && words.MaxBy(w => w.Wear.Count) is { Wear.Count: > 0 } most)
        {
            values.Add(new VarietyValue(most.Word, most.Wear));
            left.ExceptWith(most.Wear);
            words = [.. words.Select(w => (w.Word, Wear: w.Wear.Where(left.Contains).ToList())).Where(w => w.Wear.Count > 0)];
        }

        return (values, [.. pictures.Where(left.Contains)]);
    }
}
