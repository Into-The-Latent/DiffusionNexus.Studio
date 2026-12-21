using System.Globalization;

namespace DiffusionNexus.Studio.Core.Content;

/// <summary>
/// The one mask for an NSFW name (#65, owner on 2026-12-21: "the first 2 letters and then a NSFW label"). The Downloads
/// panel, its footer cell and its questions do not hide an NSFW download or waitlist entry in SFW mode: everything there
/// is something the user put there himself, and he must be able to watch and steer it. They show it masked instead: the
/// first two letters of its name, "…", and an "NSFW" badge, and nothing else that names it. Every other page keeps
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

    /// <summary>
    /// A sentence about a masked item with every one of <paramref name="names"/> in it replaced by the masked
    /// <paramref name="name"/> (case ignored, the longest first, so a file name goes before its stem): a message that quotes
    /// a file's name or path must not name the model. A blank name and one shorter than three characters are skipped; they
    /// would garble the sentence, and the mask shows two letters anyway.
    /// </summary>
    public static string Scrub(string text, string? name, params IEnumerable<string?> names)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(names);

        var masked = Name(name);
        foreach (var each in names.Select(n => n?.Trim()).Where(n => n is { Length: >= 3 }).Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderByDescending(n => n!.Length))
        {
            text = text.Replace(each!, masked, StringComparison.OrdinalIgnoreCase);
        }

        return text;
    }
}
