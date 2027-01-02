namespace DiffusionNexus.Studio.Core.Datasets.Checking;

/// <summary>How good a part of a dataset is (#200). In this order: the weakest one is the smallest.</summary>
public enum DatasetLevel
{
    Weak,
    Fair,
    Good,
    Strong
}

/// <summary>In what pictures can be alike (#199).</summary>
public enum VarietyAspect
{
    Distance,
    View,
    Background,
    Outfit,
    Pose,
    Expression,
    Light,

    /// <summary>What a style shows, or who is with a concept.</summary>
    Subject
}

/// <param name="Key">"upper", "front", "red_jacket": no word for the screen.</param>
/// <param name="Pictures">By file name.</param>
public sealed record VarietyValue(string Key, IReadOnlyList<string> Pictures);

/// <summary>What is known of one aspect.</summary>
/// <param name="Values">The most frequent first. Each picture is in one of them.</param>
/// <param name="Unknown">The pictures the tagger says nothing about.</param>
/// <param name="Level">Null: too few are known to say, or it may be the concept itself.</param>
/// <param name="Missing">Keys of what a character's set should have and has not.</param>
/// <param name="IsAsked">Nearly all wear the same, and nobody has said whether that belongs to the character.</param>
/// <param name="IsSettled">It belongs to it.</param>
public sealed record VarietyAxis(
    VarietyAspect Aspect, IReadOnlyList<VarietyValue> Values, IReadOnlyList<string> Unknown, DatasetLevel? Level, IReadOnlyList<string> Missing, bool IsAsked, bool IsSettled)
{
    public VarietyValue? Top => Values.Count > 0 ? Values[0] : null;

    /// <summary>Nearly all wear the same, and what the user has said is about these clothes.</summary>
    public bool IsAnswered { get; init; }

    /// <summary>Also those that are not known.</summary>
    public int Total => Values.Sum(v => v.Pictures.Count) + Unknown.Count;
}

/// <summary>What repeats in the pictures of a version.</summary>
/// <param name="Seen">How many pictures the tagger has looked at.</param>
/// <param name="NotSeen">How many it has not, and could.</param>
/// <param name="Kind">What they are to teach. Null: nothing was looked at.</param>
public sealed record VarietyReport(IReadOnlyList<VarietyAxis> Axes, int Seen = 0, int NotSeen = 0, LoraKind? Kind = null)
{
    public static VarietyReport None { get; } = new([]);

    /// <summary>That of the weakest one. But what is known of a few of them is no praise for all: with less than half it is Good at most, and with a single one, or of a character whose distance is not known for half of them, only a fault is said. Of a concept the tagger often tells the place alone, because what it shows is not judged: that is Good at most. Null: nothing can be said.</summary>
    public DatasetLevel? Level
    {
        get
        {
            var (weakest, known) = (Axes.Min(a => a.Level), Axes.Count(a => a.Level is not null));
            if (weakest is null or <= DatasetLevel.Fair) return weakest;

            // Background and light are not what makes the set of a character.
            if (Kind == LoraKind.Character && Axes.Any(a => a is { Aspect: VarietyAspect.Distance, Level: null })) return null;

            return known < 2 && Kind != LoraKind.Concept ? null : known * 2 < Axes.Count ? DatasetLevel.Good : weakest;
        }
    }
}
