namespace DiffusionNexus.Studio.Core.Library;

/// <summary>
/// Civitai's browsing-level bitmask for a picture, as Civitai sends it and the old app stored it.
/// <see cref="None"/> means unrated. Stored as its number, so the values must never change.
/// </summary>
[Flags]
public enum NsfwLevel
{
    None = 0,
    PG = 1,
    PG13 = 2,
    R = 4,
    X = 8,
    XXX = 16,
    Blocked = 32
}

/// <summary>Why SFW mode hides a LoRA; <see cref="None"/> when it does not. Copied from the old app (#647).</summary>
public enum NsfwHideReason
{
    None = 0,
    RatedNsfwByYou,
    FlaggedByCreator,
    RatedOnCivitai,
    NotRatedYet,
    NoRating,
}

/// <summary><see cref="LoraNsfwRules.Judge"/>'s answer. Copied from the old app (#647).</summary>
/// <param name="Reason">Why the LoRA is hidden, or <see cref="NsfwHideReason.None"/>.</param>
/// <param name="Rating">The Civitai rating behind <see cref="NsfwHideReason.RatedOnCivitai"/>.</param>
public readonly record struct NsfwVerdict(NsfwHideReason Reason, NsfwLevel Rating = NsfwLevel.None)
{
    /// <summary>Whether SFW mode hides the LoRA.</summary>
    public bool IsHidden => Reason != NsfwHideReason.None;

    /// <summary>Whether the LoRA has no rating at all, neither the user's nor Civitai's.</summary>
    public bool IsUnrated => Reason is NsfwHideReason.NotRatedYet or NsfwHideReason.NoRating;
}
