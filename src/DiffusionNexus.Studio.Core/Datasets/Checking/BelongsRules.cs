using System.Runtime.CompilerServices;

namespace DiffusionNexus.Studio.Core.Datasets.Checking;

/// <summary>How it is with something that may have to be the same in every picture.</summary>
public enum BelongsState
{
    /// <summary>Too few pictures, or the tagger does not see it in enough of them.</summary>
    CannotTell,

    /// <summary>Nobody has said that it always belongs to it.</summary>
    MayChange,
    Same,

    /// <summary>In a few pictures, and these are named.</summary>
    Differs,

    /// <summary>In so many that it is not the pictures: it may not belong to it at all.</summary>
    DiffersMuch
}

/// <param name="Values">What the pictures show, the most frequent first.</param>
/// <param name="Unknown">The pictures in which it cannot be told. They never differ.</param>
/// <param name="Differ">The pictures that are surely different from most.</param>
/// <param name="Word">The tagger's word, for the thing of a concept alone.</param>
public sealed record BelongsTrait(SetTraits Trait, IReadOnlyList<VarietyValue> Values, IReadOnlyList<string> Unknown, bool IsTicked, IReadOnlyList<string> Differ, BelongsState State, string? Word = null)
{
    /// <summary>The user has said something of it. What nobody has said is captioned as usual, so "may change" would not be true.</summary>
    public bool IsSaid { get; init; } = true;

    public VarietyValue? Top => Values.Count > 0 ? Values[0] : null;

    public int Known => Values.Sum(v => v.Pictures.Count);

    /// <summary>Whether it says that all pictures show the same. The eyes that differ in many say nothing: their colour is read by the light.</summary>
    public bool IsJudged => State is BelongsState.Same or BelongsState.Differs || (State == BelongsState.DiffersMuch && Trait != SetTraits.Eyes);
}

/// <summary>What has to be the same in all pictures of a version, and whether it is (#215).</summary>
/// <param name="IsAnswered">The user has said what belongs to it, or of everything that it may change. A style has one look without being asked.</param>
public sealed record BelongsReport(IReadOnlyList<BelongsTrait> Traits, bool IsAnswered, LoraKind Kind)
{
    public static BelongsReport None { get; } = new([], false, LoraKind.Character);

    public int Judged => Traits.Count(t => t.IsJudged);
}

/// <summary>
/// The picture that does not belong (#215): "green eyes here, blue in 25 of 26". By the tagger's words alone, so it says nothing of whose face it is. The limits were measured on real sets; the plan
/// (<c>docs/superpowers/plans/2027-01-02-what-belongs.md</c>) has the numbers.
/// </summary>
public static class BelongsRules
{
    /// <summary>In so many pictures it has to be seen.</summary>
    public const int LeastKnown = 10;

    /// <summary>With more that differ it is not the pictures.</summary>
    public const double Few = 0.1;

    private const double IsSure = 0.5, IsSurelyNot = 0.2, IsNotThere = 0.1, LeastSurer = 0.3;
    private const double IsPhoto = 0.6, IsDrawn = 0.05;
    private const double IsSeen = 0.35, NearlyAll = 0.7;
    private const int MostThings = 4;

    private static readonly SetTraits[] OfACharacter = [SetTraits.Hair, SetTraits.Eyes, SetTraits.Skin, SetTraits.Body, SetTraits.Clothing, SetTraits.Accessories], OfAStyle = [SetTraits.DrawnAs, SetTraits.Colours];

    private static readonly string[] Dark = ["dark_skin", "dark-skinned_female", "dark-skinned_male"], Coloured = ["colored_skin", "blue_skin", "green_skin", "grey_skin", "red_skin", "purple_skin"],
        Glasses = ["glasses", "sunglasses", "eyewear"], Hats = ["hat", "helmet", "hood_up", "headwear"], Photo = ["realistic", "photorealistic"], NoColour = ["greyscale", "monochrome"];

    // In nearly every picture there is, or a matter of how it was taken.
    private static readonly HashSet<string> SaysNothing =
    [
        "solo", "solo_focus", "female_focus", "male_focus", "no_humans", "looking_at_viewer", "looking_away", "lips", "nose", "teeth", "realistic", "photorealistic", "blurry", "blurry_background", "blurry_foreground",
        "depth_of_field", "watermark", "signature", "upper_body", "full_body", "cowboy_shot", "portrait", "close-up", "from_side", "from_behind", "from_above", "from_below", "profile", "facing_viewer", "straight-on",
        "breasts", "medium_breasts", "large_breasts", "small_breasts", "long_hair", "short_hair", "medium_hair", "bangs", "head_out_of_frame", "still_life", "scenery", "day", "night", "standing", "sitting", "closed_mouth",
        "open_mouth", "smile", "indoors", "outdoors", "1girl", "1boy", "2girls", "2boys", "multiple_girls", "multiple_boys", "1other"
    ];

    private sealed record Key(string[] Names, LoraKind Kind, Belonging? Belongs, ClothingAnswer? Clothing, string? Trigger, VarietyReport Variety)
    {
        public bool IsThatOf(Key other) => (Kind, Belongs, Clothing, Trigger) == (other.Kind, other.Belongs, other.Clothing, other.Trigger) && ReferenceEquals(Variety, other.Variety) && Names.AsSpan().SequenceEqual(other.Names);
    }

    private sealed class Holder
    {
        public volatile Tuple<Key, BelongsReport>? Last;
    }

    private static readonly ConditionalWeakTable<WordScores, Holder> Made = [];

    /// <summary>What was seen in a picture, how sure that is, and how sure the other one would be.</summary>
    private readonly record struct Seen(string Value, double Score, Func<string, double> Of);

    /// <param name="pictures">All that are to be trained with.</param>
    /// <param name="variety">What repeats in the same pictures: it knows which clothes they show.</param>
    public static BelongsReport Judge(IReadOnlyList<CheckedPicture> pictures, WordScores scores, LoraKind kind, CheckSettings settings, VarietyReport variety)
    {
        ArgumentNullException.ThrowIfNull(pictures);
        ArgumentNullException.ThrowIfNull(scores);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(variety);

        string[] all = [.. pictures.Where(p => p.Measure?.State == MeasureState.Measured && scores.Has(p.Name)).Select(p => p.Name)];
        if (all.Length == 0) return BelongsReport.None;

        // No caption has a say in it, and it is asked for at each one that is edited.
        var key = new Key(all, kind, settings.Belongs, settings.Clothing, kind == LoraKind.Concept ? settings.Trigger?.Trim() : null, variety);
        var holder = Made.GetOrCreateValue(scores);
        if (holder.Last is { } last && last.Item1.IsThatOf(key)) return last.Item2;

        var said = settings.Belongs?.Kind == kind ? settings.Belongs : null;
        var isCharacter = kind == LoraKind.Character;
        var always = said?.Always ?? (kind == LoraKind.Style ? SetTraits.DrawnAs | SetTraits.Colours : SetTraits.None);
        IEnumerable<BelongsTrait> traits = kind switch
        {
            LoraKind.Character => OfACharacter.Select(t => t == SetTraits.Clothing ? Clothes(all, scores, variety, settings.Clothing, said) : Trait(t, all, always.HasFlag(t), p => Of(t, p, scores)) with { IsSaid = said is not null && (said.Always | said.MayChange).HasFlag(t) }),
            LoraKind.Style => OfAStyle.Select(t => Trait(t, all, always.HasFlag(t), p => Of(t, p, scores))),
            _ => Things(all, scores, said, key.Trigger)
        };
        List<BelongsTrait> made = [.. traits];
        var report = new BelongsReport(made, isCharacter ? made.Any(t => t.IsTicked) || made.All(t => t.IsSaid) : kind == LoraKind.Style || said is not null, kind);
        holder.Last = Tuple.Create(key, report);
        return report;
    }

    private static BelongsTrait Trait(SetTraits trait, string[] pictures, bool isTicked, Func<string, Seen?> see, string? word = null)
    {
        var seen = pictures.Select(p => (Picture: p, Seen: see(p))).ToList();
        List<VarietyValue> values = [.. seen.Where(s => s.Seen is not null).GroupBy(s => s.Seen!.Value.Value).Select(g => new VarietyValue(g.Key, [.. g.Select(s => s.Picture)]))
            .OrderByDescending(v => v.Pictures.Count).ThenBy(v => v.Key, StringComparer.Ordinal)];

        // What the thing of a concept should be is that it is there, also when it mostly is not, or never.
        if (word is not null && values.Count > 0) values = [values.FirstOrDefault(v => v.Key == "seen") ?? new VarietyValue("seen", []), .. values.Where(v => v.Key != "seen")];
        string[] unknown = [.. seen.Where(s => s.Seen is null).Select(s => s.Picture)];
        var known = pictures.Length - unknown.Length;
        string[] differ = values.Count == 0 ? [] : [.. seen.Where(s => s.Seen is { } it && it.Value != values[0].Key && !IsMixedUp(trait, it.Value, values[0].Key) && it.Score - it.Of(values[0].Key) >= LeastSurer).Select(s => s.Picture)];
        return new BelongsTrait(trait, values, unknown, isTicked, differ, StateOf(isTicked, known, differ.Length), word);
    }

    private static BelongsState StateOf(bool isTicked, int known, int differ) =>
        !isTicked ? BelongsState.MayChange : known < LeastKnown ? BelongsState.CannotTell : differ == 0 ? BelongsState.Same : differ <= Few * known ? BelongsState.Differs : BelongsState.DiffersMuch;

    private static Seen? Of(SetTraits trait, string picture, WordScores scores)
    {
        if (trait == SetTraits.DrawnAs) return Photo.Max(Score) switch { >= IsPhoto and var a => Two("photo", a), <= IsDrawn and var a => Two("drawn", 1 - a), _ => null };
        if (trait == SetTraits.Colours) return NoColour.Max(Score) switch { >= IsPhoto and var a => Two("black_and_white", a), <= IsNotThere and var a => Two("colour", 1 - a), _ => null };
        if (!PictureTraits.HasPerson(picture, scores)) return null;

        switch (trait)
        {
            case SetTraits.Hair:
                return Colour("hair");
            case SetTraits.Eyes:
                return IsNear() ? Colour("eyes") : null;
            case SetTraits.Body:
                var (woman, man) = (Score("1girl"), Score("1boy"));
                return Math.Max(woman, man) < IsSure ? null : new Seen(woman >= man ? "woman" : "man", Math.Max(woman, man), v => v == "woman" ? woman : man);
            case SetTraits.Skin:
                var (dark, coloured) = (Dark.Max(Score), Coloured.Max(Score));
                var most = Math.Max(dark, coloured);
                return most is < IsSure and >= IsSurelyNot ? null : new Seen(most < IsSure ? "light" : dark >= coloured ? "dark" : "coloured", most < IsSure ? 1 - most : most, v => v switch { "dark" => dark, "coloured" => coloured, _ => 1 - most });
            default:
                if (!IsNear() || Worn(Glasses) is not { } glasses || Worn(Hats) is not { } hat) return null;

                // Both are clear by now.
                return new Seen((glasses, hat) switch { (true, true) => "glasses_and_hat", (true, _) => "glasses", (_, true) => "hat", _ => "none" }, 1, _ => 0);
        }

        double Score(string word) => scores.Of(picture, word) ?? 0;

        // From further away their colour is a guess.
        bool IsNear() => PictureTraits.Of(VarietyAspect.Distance, picture, scores) is "face" or "upper";

        bool? Worn(string[] words) => words.Max(Score) switch { >= IsSure => true, < IsNotThere => false, _ => null };

        Seen? Colour(string thing)
        {
            var colour = PictureWords.Colours.MaxBy(c => Score($"{c}_{thing}"))!;
            return Score($"{colour}_{thing}") is >= IsSure and var score ? new Seen(colour, score, c => Score($"{c}_{thing}")) : null;
        }

        static Seen? Two(string value, double score) => new Seen(value, score, _ => 1 - score);
    }

    private static bool IsMixedUp(SetTraits trait, string a, string b) => trait switch
    {
        SetTraits.Hair or SetTraits.Eyes => PictureWords.MixedUp.Contains((a, b)),
        SetTraits.Skin => a != "light" && b != "light",
        _ => false
    };

    // What the variety calls an outfit: a picture of another one has nothing of it, and surely something else.
    private static BelongsTrait Clothes(string[] pictures, WordScores scores, VarietyReport variety, ClothingAnswer? answer, Belonging? said)
    {
        var (isTicked, isSaid) = (answer is { Belongs: true }, answer is not null || said?.MayChange.HasFlag(SetTraits.Clothing) == true);
        if (variety.Axes.FirstOrDefault(a => a.Aspect == VarietyAspect.Outfit) is not { Top: { } top } axis) return new BelongsTrait(SetTraits.Clothing, [], pictures, isTicked, [], StateOf(isTicked, 0, 0)) { IsSaid = isSaid };

        // It was given for other clothes: the variety asks again.
        if (answer is not null && !IsOfThese(answer, top, scores)) (isTicked, isSaid) = (false, said?.MayChange.HasFlag(SetTraits.Clothing) == true);

        string[] differ = [.. axis.Values.Skip(1).SelectMany(v => v.Pictures.Where(p => scores.Of(p, v.Key) >= IsSure && scores.Of(p, top.Key) < IsNotThere))];
        return new BelongsTrait(SetTraits.Clothing, axis.Values, axis.Unknown, isTicked, differ, StateOf(isTicked, axis.Values.Sum(v => v.Pictures.Count), differ.Length)) { IsSaid = isSaid };
    }

    /// <summary>Whether an answer about the clothes is about those that most pictures show. They may have another name by now: a jacket and a skirt are seen in the same pictures.</summary>
    public static bool IsOfThese(ClothingAnswer answer, VarietyValue top, WordScores scores)
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(top);
        ArgumentNullException.ThrowIfNull(scores);

        return answer.Outfit.Length == 0 || top.Key == answer.Outfit || top.Pictures.Count(p => scores.Of(p, answer.Outfit) >= IsSeen) * 2 >= top.Pictures.Count;
    }

    // ---------- the thing of a concept ----------

    private static IEnumerable<BelongsTrait> Things(string[] pictures, WordScores scores, Belonging? said, string? trigger)
    {
        List<string> shared = [.. scores.Seen.Select(at => (Word: scores.Words[at], At: at)).Where(w => !IsGeneral(w.Word))
            .Select(w => (w.Word, Count: pictures.Count(p => (double)scores.Of(p)![w.At] >= IsSeen))).Where(w => w.Count >= NearlyAll * pictures.Length)
            .OrderByDescending(w => w.Count).ThenBy(w => w.Word, StringComparer.Ordinal).Select(w => w.Word)];

        // Nobody has said it: then the trigger word may hold it. The longest: a "paper lantern" is a lantern too.
        var named = string.IsNullOrEmpty(trigger) ? null : shared.Where(w => Holds(trigger, w)).MaxBy(w => w.Length);
        var thing = said is null ? named : said.Always.HasFlag(SetTraits.Thing) ? said.Thing : null;

        // These stay, whatever is ticked: a row that went could not be ticked again.
        List<string> stay = [.. new[] { said?.Thing, named }.OfType<string>().Distinct()];
        List<string> offered = [.. stay.Concat(shared.Except(stay).Take(MostThings - stay.Count)).OrderBy(w => shared.IndexOf(w) is >= 0 and var at ? at : int.MaxValue)];
        return offered.Select(word => Trait(SetTraits.Thing, pictures, word == thing, p => scores.Of(p, word) switch
        {
            >= IsSeen and var a => new Seen("seen", a, _ => 1 - a),
            null or < IsNotThere => new Seen("not_seen", 1, _ => 0),
            _ => null
        }, word));
    }

    private static bool IsGeneral(string word) => SaysNothing.Contains(word) || word.EndsWith("_hair", StringComparison.Ordinal) || word.EndsWith("_eyes", StringComparison.Ordinal) || word.EndsWith("_background", StringComparison.Ordinal);

    private static bool Holds(string trigger, string word) => $" {trigger.Replace('_', ' ')} ".Contains($" {word.Replace('_', ' ')} ", StringComparison.OrdinalIgnoreCase);
}
