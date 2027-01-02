namespace DiffusionNexus.Studio.Core.Datasets.Checking;

/// <summary>
/// What repeats in the pictures of a version (#199): a LoRA learns that as a part of its subject. Read from the pictures, by the words of the tagger, never from the captions. No
/// quota: nobody agrees on how many close-ups are right, so it says what there is and what is missing. The limits are in the plan (<c>2027-01-02-dataset-rating.md</c>).
/// </summary>
public static class VarietyRules
{
    /// <summary>With fewer pictures, or fewer that are known, nothing repeats or varies.</summary>
    public const int LeastPictures = 10;

    /// <summary>From here on it is asked whether the clothes belong to the character.</summary>
    public const double Mostly = 0.7;

    private const double NearlyAlways = 0.9, Half = 0.5;
    private const double MostUnknownForAGap = 0.1;

    private static readonly VarietyAspect[] OfACharacter =
        [VarietyAspect.Distance, VarietyAspect.View, VarietyAspect.Background, VarietyAspect.Outfit, VarietyAspect.Pose, VarietyAspect.Expression, VarietyAspect.Light];

    private static readonly VarietyAspect[] OfTheOthers = [VarietyAspect.Subject, VarietyAspect.Background, VarietyAspect.Distance, VarietyAspect.Light];

    /// <param name="pictures">All that are to be trained with. What nobody has looked at, or what moves, is left out here.</param>
    /// <param name="scores">What the tagger sees in them.</param>
    /// <param name="clothingBelongs">What the user says of a character's clothes; null: nothing yet.</param>
    public static VarietyReport Judge(IReadOnlyList<CheckedPicture> pictures, WordScores scores, LoraKind kind, bool? clothingBelongs)
    {
        ArgumentNullException.ThrowIfNull(pictures);
        ArgumentNullException.ThrowIfNull(scores);

        string[] all = [.. pictures.Where(p => p.IsJudged && scores.Has(p.Name)).Select(p => p.Name)];
        string[] people = [.. all.Where(p => PictureTraits.HasPerson(p, scores))];
        return new VarietyReport([.. (kind == LoraKind.Character ? OfACharacter : OfTheOthers).Select(Axis)]);

        VarietyAxis Axis(VarietyAspect aspect)
        {
            var of = aspect is VarietyAspect.Background or VarietyAspect.Light or VarietyAspect.Subject ? all : people;
            var (values, unknown) = aspect == VarietyAspect.Outfit ? Outfits(of, scores) : Grouped(of, aspect, scores);
            var known = of.Length - unknown.Count;
            if (known < LeastPictures || known * 2 < of.Length) return new VarietyAxis(aspect, values, unknown, null, [], false, false);

            var top = (double)values[0].Pictures.Count;
            var isOneOutfit = aspect == VarietyAspect.Outfit && top / of.Length >= Mostly;
            if (isOneOutfit && clothingBelongs == true) return new VarietyAxis(aspect, values, unknown, DatasetLevel.Strong, [], false, IsSettled: true);

            // The ones nobody can tell may be others: that speaks for the set, but only a little.
            var (strict, mild) = (LevelOf(top / known), LevelOf(top / of.Length));
            var level = mild > strict ? strict + 1 : strict;

            string[] missing = kind == LoraKind.Character && unknown.Count <= MostUnknownForAGap * of.Length ? [.. Wanted(aspect).Where(w => !w.Any(k => values.Any(v => v.Key == k))).Select(w => w[0])] : [];
            if (missing.Length > 0) level = Lower(level, missing.Length > 1 ? DatasetLevel.Fair : DatasetLevel.Good);

            var isAsked = isOneOutfit && clothingBelongs is null;
            if (isAsked || IsNeverWeak(aspect, kind)) level = Higher(level, DatasetLevel.Fair);
            return new VarietyAxis(aspect, values, unknown, level, missing, isAsked, false);
        }
    }

    private static DatasetLevel LevelOf(double share) => share >= NearlyAlways ? DatasetLevel.Weak : share >= Mostly ? DatasetLevel.Fair : share >= Half ? DatasetLevel.Good : DatasetLevel.Strong;

    private static DatasetLevel Lower(DatasetLevel a, DatasetLevel b) => a < b ? a : b;

    private static DatasetLevel Higher(DatasetLevel a, DatasetLevel b) => a > b ? a : b;

    // "From the front" also holds half from the side, "inside" any room, and who is with a concept may be the concept itself.
    private static bool IsNeverWeak(VarietyAspect aspect, LoraKind kind) => aspect switch
    {
        VarietyAspect.Distance or VarietyAspect.Outfit => false,
        VarietyAspect.Subject => kind == LoraKind.Concept,
        _ => true
    };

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
    private static (IReadOnlyList<VarietyValue> Values, IReadOnlyList<string> Unknown) Outfits(string[] pictures, WordScores scores)
    {
        var words = PictureTraits.ClothesIn(pictures, scores);
        var (values, left) = (new List<VarietyValue>(), pictures.ToList());
        while (left.Count > 0 && words.Count > 0)
        {
            var (word, wear) = words.Select(w => (Word: w, Wear: left.Where(p => PictureTraits.Wears(p, w, scores)).ToList())).MaxBy(w => w.Wear.Count);
            if (wear.Count == 0) break;

            values.Add(new VarietyValue(word, wear));
            left = [.. left.Except(wear, StringComparer.OrdinalIgnoreCase)];
        }

        return (values, left);
    }
}
