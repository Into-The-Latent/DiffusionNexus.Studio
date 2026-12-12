using System.Net;
using System.Text.RegularExpressions;

namespace DiffusionNexus.Studio.Core.Library;

/// <summary>
/// Civitai's description HTML as plain text for the detail panel. The result is shown as text, never rendered
/// as HTML: rendering it would be script injection in an Electron window, and no sanitizer package is used.
/// </summary>
/// <remarks>
/// Every pattern runs with <see cref="RegexOptions.NonBacktracking"/>, which is linear in the input length,
/// so malformed or very long HTML cannot hang or time out. Tags without a closing <c>&gt;</c> never match
/// and stay in the text as typed.
/// </remarks>
public static partial class DescriptionText
{
    private const RegexOptions Options =
        RegexOptions.NonBacktracking | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>The text of a description, with <c>\n</c> line breaks; empty for null or blank input.</summary>
    public static string ToPlainText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return string.Empty;

        var text = html.Replace("\r\n", "\n").Replace('\r', '\n');

        // 1. Script and style content is code, not description.
        text = ScriptOrStyleBlock().Replace(text, string.Empty);

        // 2. Block tags become line breaks. A list item starts a bulleted line; Civitai's editor wraps the
        // item's text in a paragraph, which must not push the text off the bullet's line.
        text = ListItemStart().Replace(text, "\n• ");
        text = ListItemEnd().Replace(text, string.Empty);
        text = LineBreakTag().Replace(text, "\n");
        text = ParagraphTag().Replace(text, "\n\n");
        text = BlockTag().Replace(text, "\n");

        // 3. Every other tag goes.
        text = AnyTag().Replace(text, string.Empty);

        // 4. Entities last, so escaped markup ("&lt;b&gt;") stays text.
        text = WebUtility.HtmlDecode(text);

        // 5. Blanks around a line break are left-overs of the markup; more than one empty line is too.
        text = BlanksAroundLineBreak().Replace(text, "\n");
        text = ManyLineBreaks().Replace(text, "\n\n");

        // 6.
        return text.Trim();
    }

    [GeneratedRegex(@"<script\b[^>]*>.*?</script\s*>|<style\b[^>]*>.*?</style\s*>", Options | RegexOptions.Singleline)]
    private static partial Regex ScriptOrStyleBlock();

    [GeneratedRegex(@"<li\b[^>]*>(\s*<p\b[^>]*>)?", Options)]
    private static partial Regex ListItemStart();

    [GeneratedRegex(@"(</p\s*>\s*)?</li\s*>", Options)]
    private static partial Regex ListItemEnd();

    [GeneratedRegex(@"<br\b[^>]*>", Options)]
    private static partial Regex LineBreakTag();

    [GeneratedRegex(@"</?(p|h[1-6]|blockquote|pre)\b[^>]*>", Options)]
    private static partial Regex ParagraphTag();

    [GeneratedRegex(@"</?(div|table|tr)\b[^>]*>|<hr\b[^>]*>|</(ul|ol)\s*>", Options)]
    private static partial Regex BlockTag();

    // A tag starts with a letter, "/", "!" or "?" right after "<", so "a < b > c" is left alone.
    [GeneratedRegex(@"<[a-z/!?][^>]*>", Options)]
    private static partial Regex AnyTag();

    [GeneratedRegex(@"[^\S\n]*\n[^\S\n]*", Options)]
    private static partial Regex BlanksAroundLineBreak();

    [GeneratedRegex(@"\n{3,}", Options)]
    private static partial Regex ManyLineBreaks();
}
