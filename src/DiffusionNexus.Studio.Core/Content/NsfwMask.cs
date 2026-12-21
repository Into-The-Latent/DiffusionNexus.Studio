using System.Globalization;

namespace DiffusionNexus.Studio.Core.Content;

/// <summary>
/// The one mask for an NSFW name (#65, owner on 2026-12-21: "the first 2 letters and then a NSFW label"). The Downloads
/// panel, its footer cell and its questions do not hide an NSFW download or waitlist entry in SFW mode: everything there
/// is something the user put there himself, and he must be able to watch and steer it. They show it masked instead: the
/// first two letters of its name, "…", and an "NSFW" badge, and nothing else that names it; no free text either (review
/// round 2: a masked row shows only Studio's fixed sentences, chosen by the entry's state). The recipe page masks the
/// names of a recipe's NSFW models the same way until they are opened (#69). Every other page keeps
/// <see cref="ContentRules"/>: SFW hides.
/// </summary>
public static class NsfwMask
{
    /// <summary>The badge after a masked name.</summary>
    public const string Badge = "NSFW";

    /// <summary>
    /// "Mi…" for "Mihaila Krea": the first two text elements of the trimmed name (<see cref="StringInfo"/>, so a surrogate
    /// pair or a combined character is never cut), then "…". A name of one or two is followed by "…" as well ("ab…"), so
    /// the row never says whether more follows; a blank name is "…".
    /// </summary>
    public static string Name(string? name)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return "…";

        var info = new StringInfo(trimmed);
        return info.SubstringByTextElements(0, Math.Min(2, info.LengthInTextElements)) + "…";
    }

    /// <summary>Whether an item is shown masked: an NSFW one in SFW mode.</summary>
    public static bool Applies(bool isNsfw, ContentMode mode) => isNsfw && mode == ContentMode.Sfw;
}
