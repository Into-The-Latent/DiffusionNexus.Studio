using System.Runtime.CompilerServices;

namespace DiffusionNexus.Studio.Core.Datasets.Checking;

/// <summary>
/// What the tagger's words say of one picture (#199): how close, from where, and so on. The rules and their limits were made on real pictures that were looked at; the plan
/// (<c>docs/superpowers/plans/2027-01-02-dataset-rating.md</c>) has the numbers. What it cannot tell is null, never the most likely.
/// </summary>
internal static class PictureTraits
{
    private const double IsSomebody = 0.35, IsNobody = 0.35;
    private const double LeastDistance = 0.1;
    private const double IsTurned = 0.35, IsFront = 0.3, LeastOther = 0.3;
    private const double IsWorn = 0.35;

    private static readonly string[] Somebody = ["1girl", "1boy", "2girls", "2boys", "multiple_girls", "multiple_boys"];

    private static readonly string[] Footwear =
        ["shoes", "boots", "high_heels", "sneakers", "sandals", "knee_boots", "thigh_boots", "high_heel_boots", "armored_boots", "feet", "black_footwear", "brown_footwear", "white_footwear", "red_footwear"];

    private static readonly string[] Below = ["pants", "jeans", "skirt", "miniskirt", "shorts", "thighhighs", "pantyhose"];

    private static readonly (string Key, string[] Words)[] Backgrounds =
    [
        ("plain",
        [
            "simple_background", "white_background", "black_background", "grey_background", "gradient_background", "blue_background", "brown_background", "yellow_background", "red_background",
            "green_background", "pink_background", "orange_background", "purple_background", "two-tone_background", "transparent_background", "dark_background"
        ]),
        ("inside", ["indoors"]), ("outside", ["outdoors"])
    ];

    private static readonly (string Key, string[] Words)[] Poses =
    [
        ("standing", ["standing"]), ("sitting", ["sitting"]), ("lying", ["lying", "on_back", "on_stomach", "on_side"]), ("kneeling", ["kneeling", "all_fours"]), ("crouching", ["squatting", "crouching"]),
        ("moving", ["walking", "running", "jumping", "dancing", "fighting_stance"])
    ];

    private static readonly (string Key, string[] Words)[] Expressions =
    [
        ("smiling", ["smile", "grin", "laughing", "smirk"]), ("open_mouth", ["open_mouth", "screaming", "surprised", "scared"]), ("calm", ["closed_mouth", "expressionless", "serious"]),
        ("angry", ["frown", "angry", "clenched_teeth", "v-shaped_eyebrows"]), ("sad", ["sad", "crying", "tears"]), ("closed_eyes", ["closed_eyes"])
    ];

    private static readonly (string Key, string[] Words)[] Lights =
    [
        ("day", ["day", "sunlight", "blue_sky"]), ("evening", ["sunset", "dusk", "twilight", "evening", "orange_sky"]), ("night", ["night", "night_sky", "moonlight"]),
        ("dark", ["dark", "spotlight", "candlelight", "neon_lights"])
    ];

    private static readonly (string Key, string[] Words)[] Subjects =
    [
        ("people", ["2girls", "2boys", "multiple_girls", "multiple_boys"]), ("woman", ["1girl"]), ("man", ["1boy"]), ("animal", ["animal", "dog", "cat", "bird", "horse", "dragon", "fish"]), ("robot", ["robot", "mecha"]),
        ("vehicle", ["motor_vehicle", "car", "motorcycle", "ship", "boat", "aircraft", "train", "spacecraft"]), ("building", ["building", "house", "castle", "tower", "architecture", "church"]),
        ("nature", ["scenery", "tree", "mountain", "forest", "flower", "nature"]), ("food", ["food", "fruit", "cake"]), ("weapon", ["weapon", "sword", "gun"]),
        ("thing", ["still_life", "book", "cup", "machine", "computer", "monitor"])
    ];

    private static readonly HashSet<string> Colours = ["black", "white", "red", "blue", "green", "yellow", "brown", "pink", "purple", "grey", "orange", "silver", "aqua"];

    // Of these the colour says which one it is: a shirt alone can be any.
    private static readonly HashSet<string> Garments =
    [
        "dress", "shirt", "skirt", "jacket", "coat", "pants", "shorts", "bodysuit", "sweater", "hoodie", "cape", "cloak", "kimono", "robe", "vest", "leotard", "bikini", "one-piece_swimsuit", "swimsuit", "armor", "bra",
        "tank_top", "crop_top", "suit", "jumpsuit", "corset"
    ];

    private static readonly HashSet<string> Telling =
    [
        "armor", "dress", "kimono", "hoodie", "sweater", "suit", "bodysuit", "bikini", "cape", "cloak", "robe", "jumpsuit", "leotard", "overalls", "school_uniform", "military_uniform", "maid", "uniform", "lab_coat", "swimsuit",
        "apron", "nude", "completely_nude", "lingerie", "underwear_only", "latex", "plate_armor", "shoulder_armor", "business_suit", "denim_jacket", "leather_jacket", "track_suit", "spacesuit", "topless"
    ];

    // Of thousands of words, and the list is always the same one.
    private static readonly ConditionalWeakTable<IReadOnlyList<string>, string[]> OfClothes = [];

    /// <summary>Every key it can give, but for the outfits: those are the tagger's own words.</summary>
    public static IEnumerable<(VarietyAspect Aspect, string Key)> Keys =>
    [
        .. new[] { "whole", "knees", "upper", "face" }.Select(k => (VarietyAspect.Distance, k)), .. new[] { "front", "side", "behind" }.Select(k => (VarietyAspect.View, k)),
        .. Backgrounds.Select(g => (VarietyAspect.Background, g.Key)), .. Poses.Select(g => (VarietyAspect.Pose, g.Key)), .. Expressions.Select(g => (VarietyAspect.Expression, g.Key)),
        .. Lights.Select(g => (VarietyAspect.Light, g.Key)), .. Subjects.Select(g => (VarietyAspect.Subject, g.Key))
    ];

    /// <summary>Whether anybody is there to have a pose, or clothes.</summary>
    public static bool HasPerson(string picture, WordScores scores) => Most(picture, scores, Somebody) >= IsSomebody && !(Most(picture, scores, "no_humans") >= IsNobody);

    /// <param name="aspect">Any but the outfit: that is a matter of all pictures together.</param>
    /// <returns>A key; null when the tagger does not tell.</returns>
    public static string? Of(VarietyAspect aspect, string picture, WordScores scores) => aspect switch
    {
        VarietyAspect.Background => Strongest(Backgrounds, picture, scores),
        VarietyAspect.Light => Strongest(Lights, picture, scores),
        VarietyAspect.Subject => Strongest(Subjects, picture, scores),
        _ when !HasPerson(picture, scores) => null,
        VarietyAspect.Distance => Distance(picture, scores),
        VarietyAspect.View => View(picture, scores),
        VarietyAspect.Pose => Strongest(Poses, picture, scores),
        VarietyAspect.Expression => Strongest(Expressions, picture, scores),
        _ => throw new ArgumentOutOfRangeException(nameof(aspect), aspect, null)
    };

    /// <summary>The words for clothes that are in at least one of the pictures, and in which. Dresses of several colours are several: a picture then has no "dress" beside its "red_dress".</summary>
    public static List<(string Word, List<string> Wear)> ClothesIn(IReadOnlyList<string> pictures, WordScores scores)
    {
        var all = Worn(pictures, scores);
        foreach (var garment in all.Where(w => Garments.Contains(w.Word)))
        {
            // Mostly one colour, and a few where the tagger does not tell it: that is one dress.
            var coloured = all.Where(w => w.Word != garment.Word && GarmentOf(w.Word) == garment.Word).ToList();
            var with = coloured.SelectMany(w => w.Wear).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (coloured.Count > 1 && coloured.Max(w => w.Wear.Count) < VarietyRules.Mostly * with.Count) garment.Wear.RemoveAll(with.Contains);
        }

        return [.. all.Where(w => w.Wear.Count > 0)];
    }

    private static List<(string Word, List<string> Wear)> Worn(IReadOnlyList<string> pictures, WordScores scores) =>
    [
        .. OfClothes.GetValue(scores.Words, words => [.. words.Where(IsTelling).Distinct()]).Select(w => (Word: w, Wear: pictures.Where(p => scores.Of(p, w) >= IsWorn).ToList())).Where(w => w.Wear.Count > 0)
    ];

    private static bool IsTelling(string word) => Telling.Contains(word) || GarmentOf(word) is not null;

    /// <summary>"dress" of "red_dress". Null: it has no colour, or is no garment.</summary>
    private static string? GarmentOf(string word) => word.IndexOf('_') is > 0 and var at && Colours.Contains(word[..at]) && Garments.Contains(word[(at + 1)..]) ? word[(at + 1)..] : null;

    // The tagger is rarely sure of one of these words, and nearly always right about which of them it is.
    private static string? Distance(string picture, WordScores scores)
    {
        (string Key, double Score)[] all =
        [
            ("whole", Most(picture, scores, "full_body") + Most(picture, scores, Footwear) / 2), ("knees", 1.5 * Most(picture, scores, "cowboy_shot") + 0.3 * Most(picture, scores, Below)),
            ("upper", Most(picture, scores, "upper_body")), ("face", Most(picture, scores, "portrait", "close-up"))
        ];
        var (key, score) = all.MaxBy(a => a.Score);
        return score >= LeastDistance ? key : null;
    }

    private static string? View(string picture, WordScores scores)
    {
        var (side, viewer) = (Most(picture, scores, "from_side") + Most(picture, scores, "profile"), Most(picture, scores, "looking_at_viewer"));
        if (Most(picture, scores, "from_behind", "facing_away") >= IsTurned) return "behind";
        if (side >= IsTurned && side > viewer) return "side";
        return Most(picture, scores, "looking_at_viewer", "straight-on", "facing_viewer") >= IsFront ? "front" : null;
    }

    private static string? Strongest((string Key, string[] Words)[] groups, string picture, WordScores scores)
    {
        var (key, score) = groups.Select(g => (g.Key, Score: Most(picture, scores, g.Words))).MaxBy(g => g.Score);
        return score >= LeastOther ? key : null;
    }

    private static double Most(string picture, WordScores scores, params string[] words) => words.Max(w => scores.Of(picture, w) ?? 0);
}
