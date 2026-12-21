using System.Globalization;
using System.Text.RegularExpressions;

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

    /// <summary>The words after a message's fixed head when its reason still names the model (#65 review round 1).</summary>
    public const string ReasonNamesTheModel = "The reason names the model: switch to NSFW mode to read it.";

    /// <summary>A message without a fixed head that still names the model (#65 review round 1).</summary>
    public const string MessageNamesTheModel = "This message names the model: switch to NSFW mode to read it.";

    /// <summary>Words of a name that tell nothing about the model: the last guard does not look for them.</summary>
    public static readonly IReadOnlySet<string> NotTelling = new HashSet<string>(
        ["lora", "locon", "dora", "model", "style", "version", "checkpoint", "safetensors"], StringComparer.OrdinalIgnoreCase);

    // Every regular expression here is made of escaped names; the timeout is a guard all the same (a name is user data).
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(250);

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // What may stand between the words of a model's name where a message quotes it: blanks (also several), "_", "-", "+",
    // ".", "%20", or nothing ("MihailaKrea").
    private const string Between = @"(?:[\s_+\-.]|%20)*";

    // Scripts written without blanks between words: there a name is no "whole word", so it is matched as a piece.
    private static readonly Regex Unspaced = new(
        @"[\p{IsCJKUnifiedIdeographs}\p{IsCJKUnifiedIdeographsExtensionA}\p{IsHiragana}\p{IsKatakana}\p{IsThai}\p{IsLao}\p{IsKhmer}]",
        RegexOptions.CultureInvariant, MatchTimeout);

    private static readonly Regex Run = new(@"[\p{L}\p{N}]{4,}", RegexOptions.CultureInvariant, MatchTimeout);

    /// <summary>
    /// A sentence about a masked item with the model's names in it replaced by the masked <paramref name="name"/> (#65), case
    /// ignored, the longest first (a file name goes before its stem). A blank name and one shorter than three characters are
    /// skipped: they would garble the sentence, and the mask shows two letters anyway.
    /// </summary>
    /// <param name="words">
    /// A model's names (its title, its line, its version's name): replaced only as whole words, never inside a longer word
    /// (review round 1: a title "Load" made "The downLo… failed"). Its words may be joined by blanks, "_", "-", "+", ".",
    /// "%20" or nothing where the sentence quotes it; its escaped form (<see cref="Uri.EscapeDataString"/>) counts too. A
    /// name in a script written without blanks (Chinese, Japanese, Thai, …) is matched as a piece: there is no word edge.
    /// </param>
    /// <param name="pieces">
    /// File names, their stems, paths and addresses: replaced wherever they stand (they are quoted inside longer strings, an
    /// address or <c>name.part</c>), also escaped and with their blanks as "_", "-", "+", "%20" or one blank.
    /// </param>
    /// <param name="keep">Parts of the sentence left as they are (a folder the row shows anyway).</param>
    public static string Scrub(string text, string? name, IEnumerable<string?> words, IEnumerable<string?> pieces, IEnumerable<string?>? keep = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(pieces);

        var masked = Name(name);
        var replacements = Replacements(words, pieces, masked);
        return InFreeParts(text, keep, part =>
        {
            foreach (var replace in replacements)
                part = replace(part);

            return part;
        });
    }

    /// <summary>
    /// The words of a name that would tell the model: every run of four or more letters or digits, without
    /// <see cref="NotTelling"/>.
    /// </summary>
    public static IReadOnlyList<string> TellingWords(params IEnumerable<string?> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return [.. names.Where(n => !string.IsNullOrWhiteSpace(n))
            .SelectMany(n => Run.Matches(n!).Select(m => m.Value))
            .Where(w => !NotTelling.Contains(w))
            .Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Whether the sentence holds one of <paramref name="telling"/> as a whole word (case ignored; in a script written
    /// without blanks anywhere), outside the parts it keeps.
    /// </summary>
    public static bool Tells(string text, IEnumerable<string> telling, IEnumerable<string?>? keep = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(telling);

        var words = telling.ToList();
        var found = false;
        InFreeParts(text, keep, part =>
        {
            found |= words.Any(w => Unspaced.IsMatch(w)
                ? part.Contains(w, StringComparison.OrdinalIgnoreCase)
                : Regex.IsMatch(part, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(w)}(?![\p{{L}}\p{{N}}])", Options, MatchTimeout));
            return part;
        });

        return found;
    }

    /// <summary>
    /// A masked row's sentence (#65 review round 1): Studio's fixed head (up to the first ": ") as it is, its reason through
    /// <see cref="Scrub"/>; then the last guard. When the reason still holds a telling word of <paramref name="tellers"/>
    /// (the title, the version's name; <see cref="TellingWords"/>) outside the parts it keeps, the reason is not shown:
    /// "{head}. The reason names the model: switch to NSFW mode to read it.", or without a head "This message names the
    /// model: switch to NSFW mode to read it.". The head is left out of both steps: it holds no name, and a title such as
    /// "Download Helper" would otherwise mask or refuse "The download failed" itself.
    /// </summary>
    public static string Sentence(
        string text, string? name, IEnumerable<string?> words, IEnumerable<string?> pieces, IEnumerable<string?> tellers,
        IEnumerable<string?>? keep = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(tellers);

        var colon = text.IndexOf(": ", StringComparison.Ordinal);
        var head = colon < 0 ? null : text[..colon];
        var reason = colon < 0 ? text : text[(colon + 2)..];
        var keeping = keep?.ToList();
        try
        {
            var scrubbed = Scrub(reason, name, words, pieces, keeping);
            if (!Tells(scrubbed, TellingWords(tellers), keeping))
                return head is null ? scrubbed : $"{head}: {scrubbed}";
        }
        catch (RegexMatchTimeoutException)
        {
            // Not sure what it says: it is not shown.
        }

        return head is null ? MessageNamesTheModel : $"{head}. {ReasonNamesTheModel}";
    }

    private static List<Func<string, string>> Replacements(IEnumerable<string?> words, IEnumerable<string?> pieces, string masked)
    {
        var all = new List<(int Length, bool Piece, Func<string, string> Replace)>();
        var literal = masked.Replace("$", "$$", StringComparison.Ordinal);

        foreach (var word in Usable(words))
        {
            foreach (var form in new[] { word, Uri.EscapeDataString(word) }.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (Unspaced.IsMatch(form))
                {
                    all.Add((form.Length, true, part => part.Replace(form, masked, StringComparison.OrdinalIgnoreCase)));
                    continue;
                }

                var pattern = @"(?<![\p{L}\p{N}])"
                    + string.Join(Between, Regex.Split(form, @"\s+").Where(t => t.Length > 0).Select(Regex.Escape))
                    + @"(?![\p{L}\p{N}])";
                all.Add((form.Length, false, part => Regex.Replace(part, pattern, literal, Options, MatchTimeout)));
            }
        }

        foreach (var piece in Usable(pieces))
        {
            string[] forms =
            [
                piece, Uri.EscapeDataString(piece),
                .. new[] { "_", "-", "+", "%20", " " }.Select(blank => Regex.Replace(piece, @"\s+", blank, RegexOptions.None, MatchTimeout)),
            ];
            foreach (var form in forms.Distinct(StringComparer.OrdinalIgnoreCase))
                all.Add((form.Length, true, part => part.Replace(form, masked, StringComparison.OrdinalIgnoreCase)));
        }

        // The longest first; at the same length a piece first (a file name before a title that is part of it).
        return [.. all.OrderByDescending(r => r.Length).ThenByDescending(r => r.Piece).Select(r => r.Replace)];
    }

    private static IEnumerable<string> Usable(IEnumerable<string?> names) =>
        names.Select(n => n?.Trim()).Where(n => n is { Length: >= 3 }).Select(n => n!).Distinct(StringComparer.OrdinalIgnoreCase);

    // Applies the change to every part of the text that is not one of the kept strings (case ignored, the longest first).
    private static string InFreeParts(string text, IEnumerable<string?>? keep, Func<string, string> change)
    {
        var kept = keep?.Select(k => k?.Trim()).Where(k => k is { Length: >= 3 }).Select(k => k!)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(k => k.Length).ToList() ?? [];
        if (kept.Count == 0)
            return change(text);

        var result = new System.Text.StringBuilder();
        var free = 0;
        var at = 0;
        while (at < text.Length)
        {
            var hit = kept.FirstOrDefault(k => at + k.Length <= text.Length
                && string.Compare(text, at, k, 0, k.Length, StringComparison.OrdinalIgnoreCase) == 0);
            if (hit is null)
            {
                at++;
                continue;
            }

            result.Append(change(text[free..at])).Append(text, at, hit.Length);
            at += hit.Length;
            free = at;
        }

        return result.Append(change(text[free..])).ToString();
    }
}
