using System.Text.RegularExpressions;

namespace DiffusionNexus.Studio.Core.Datasets.Checking;

public enum CaptionStyle
{
    /// <summary>Too short to say.</summary>
    Unknown,
    Tags,
    Sentences
}

/// <summary>What can be said about a caption without looking at its picture (#139). Nothing here changes one.</summary>
public static partial class CaptionRules
{
    /// <summary>How often a word or phrase stands in the caption: as a whole word, in any case. "Mychar's" has "mychar".</summary>
    public static int Count(string caption, string word)
    {
        ArgumentNullException.ThrowIfNull(caption);
        ArgumentException.ThrowIfNullOrWhiteSpace(word);

        // Not \b: it finds no end behind a word like "(blue)".
        return Regex.Count(caption, $@"(?<!\w){Regex.Escape(word.Trim())}(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    /// <summary>
    /// The word that at least half of the captions begin with, before a comma, a colon or a full stop. Only a proposal: in a set of tags it may be "1girl". Never what the engine is told to call a character. Null: there is none.
    /// </summary>
    public static string? ProposedTrigger(IEnumerable<string> captions)
    {
        ArgumentNullException.ThrowIfNull(captions);

        var texts = captions.Where(c => !string.IsNullOrWhiteSpace(c)).ToList();
        var most = texts.Select(t => FirstWord().Match(t).Groups[1].Value).Where(w => w.Length > 0 && !CaptionAsk.PlainWords.Contains(w, StringComparer.OrdinalIgnoreCase)).GroupBy(w => w, StringComparer.OrdinalIgnoreCase).MaxBy(g => g.Count());
        return most is not null && most.Count() >= 2 && most.Count() * 2 >= texts.Count ? most.First() : null;
    }

    /// <summary>The model refused to write a caption, and what it said was saved as one.</summary>
    public static bool IsRefusal(string caption, string? trigger) => Refusal().IsMatch(Behind(caption, trigger));

    /// <summary>It begins with words about the picture as a picture, which the LoRA would learn along.</summary>
    public static bool IsBoilerplate(string caption, string? trigger) => AboutThePicture().IsMatch(Behind(caption, trigger));

    public static CaptionStyle StyleOf(string caption)
    {
        ArgumentNullException.ThrowIfNull(caption);

        var words = caption.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(CaptionText.Words).ToList();
        if (words.Count >= 3 && words.Average() <= 3.5) return CaptionStyle.Tags;
        return words.Any(w => w > 3) ? CaptionStyle.Sentences : CaptionStyle.Unknown;
    }

    /// <summary>It has an end: a full stop, or what else may stand there.</summary>
    public static bool HasAnEnd(string caption)
    {
        ArgumentNullException.ThrowIfNull(caption);
        return caption.TrimEnd() is { Length: > 0 } text && ".!?…\"'”’)".Contains(text[^1]);
    }

    /// <summary>The same for two captions that differ only in blanks and in capital letters.</summary>
    internal static string Plain(string caption) => Blanks().Replace(caption, " ").Trim().ToUpperInvariant();

    private static string Behind(string caption, string? trigger)
    {
        ArgumentNullException.ThrowIfNull(caption);

        var text = caption.Trim();
        return !string.IsNullOrWhiteSpace(trigger) && text.StartsWith(trigger, StringComparison.OrdinalIgnoreCase) ? text[trigger.Length..].TrimStart(' ', ',', ':', '.', '\r', '\n') : text;
    }

    private const string Can = @"(?:can(?:['’]t|not| not)|won['’]t|will not|(?:am|['’]m) (?:unable|not able) to)";

    [GeneratedRegex(
        $@"^(?:(?:i['’]?m|i am|we['’]?re|we are) (?:very |so )?sorry\b|sorry, (?:but )?i\b|unfortunately, i {Can}|i ?{Can} (?:\w+ )?(?:help|assist|describe|provide|identify|view|see|process|fulfill|comply|generate|create|caption|discuss|engage)\b|as an ai\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Refusal();

    [GeneratedRegex(
        @"^(?:(?:in )?(?:the|this|the provided) (?:image|picture|photo|photograph)\b|(?:here is|here['’]s) (?:a |the |your )?(?:\w+ )?(?:caption|description)\b|caption:|sure[,!])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AboutThePicture();

    // "mychar.v2" is one word.
    [GeneratedRegex(@"^\s*([^\s,:.]+)\s*(?:,|[:.](?:\s|$))")]
    private static partial Regex FirstWord();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Blanks();
}
