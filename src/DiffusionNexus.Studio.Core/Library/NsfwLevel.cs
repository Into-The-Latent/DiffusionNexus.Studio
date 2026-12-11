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
