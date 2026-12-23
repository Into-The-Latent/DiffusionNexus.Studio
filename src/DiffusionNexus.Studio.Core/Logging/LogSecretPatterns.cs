using System.Buffers;
using System.Text;
using System.Text.RegularExpressions;

namespace DiffusionNexus.Studio.Core.Logging;

/// <summary>
/// Finds keys by the name that stands before them (#99, rules of review round 2): the second net behind the registered values of
/// <see cref="LogSecrets"/>. Narrow on purpose, because whatever it hides wrongly is missing when a fault is looked for:
/// <list type="bullet">
/// <item>A name is a whole word: never the "key" in "monkey", and not "PublicKeyToken". The bare word "key" counts in an address's query only.</item>
/// <item>In a query, <c>?token=…</c>, up to the next <c>&amp;</c> or <c>#</c>; also in an address that stands encoded inside another one.</item>
/// <item>An assignment, <c>token = "…"</c>. A value in quotes goes whole, with them.</item>
/// <item>JSON, <c>"token": "…"</c>, also inside a JSON string. The quotes stay, so it keeps its shape.</item>
/// <item>The headers <c>Authorization:</c> and <c>X-Api-Key:</c> to the end of the line, and <c>Bearer</c>, <c>ApiKey</c> and <c>Basic</c> with
/// what follows.</item>
/// </list>
/// "token: something" in a sentence is no form of these and stays.
/// </summary>
/// <remarks>
/// A pattern finds where a value begins; code finds where it ends, because that depends on the quote and on how deep the text is nested. Every
/// place of the text is looked at a fixed number of times, so a long one takes no longer than its length.
/// </remarks>
internal static partial class LogSecretPatterns
{
    private const string Names =
        "(?:(?:access_|refresh_|id_)?token|(?:x-)?api[-_]?key|authorization|electronAuthToken|(?:x-amz-)?signature|sig|x-amz-security-token)";

    // Not the end of a longer word. "--token" is a word of its own, "X-Auth-Token" is another one.
    private const string Word = @"(?<!\w|\w-)";

    // The first that fits, from the left. Basic only with its capital: "basic" is an ordinary word.
    [GeneratedRegex(
        @"(?<query>(?:[?&]|&amp;|\\u0026)(?:" + Names + @"|key)==?(?![ \t]))"
        + @"|(?<encoded>(?:%3F|%26)(?:" + Names + @"|key)%3D)"
        + @"|(?<json>(?<quote>\\{0,7}[""']|\\{1,7}u002[27])" + Names + @"\k<quote>\s*(?<sign>[:=])\s*(?:\[\s*)?)"
        + "|" + Word + @"(?:(?<header>(?:authorization|x-api-key)[ \t]*:)|(?<assignment>" + Names + @"[ \t]*==?[ \t]*)"
        + @"|(?<scheme>(?:Bearer|ApiKey|(?-i:Basic))[ \t]+))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture)]
    private static partial Regex Heads();

    // One of these is in every name. Most lines hold none, and looking for them costs next to nothing.
    private static readonly SearchValues<string> Parts = SearchValues.Create(["token", "key", "auth", "sig", "bearer", "basic"], StringComparison.OrdinalIgnoreCase);

    // More than stands before that part in the longest head: a quote with its backslashes, "x-amz-security-".
    private const int LongestStart = 48;

    private static Match NextHead(string text, int at)
    {
        var part = text.AsSpan(at).IndexOfAny(Parts);
        return part < 0 ? Match.Empty : Heads().Match(text, Math.Max(at, at + part - LongestStart));
    }

    public static string Redact(string text)
    {
        var head = NextHead(text, 0);
        if (!head.Success) return text;

        var clean = new StringBuilder(text.Length);
        var copied = 0;

        // The end of a value that another name was found in: whatever that one's own value is, everything up to here goes.
        var atLeast = 0;
        while (head.Success)
        {
            var start = head.Index + head.Length;
            var value = head.Groups["header"].Success ? RestOfLine(text, start)
                : head.Groups["json"].Success ? InJson(text, start, head.Groups["sign"].ValueSpan[0] == '=', atLeast)
                : ValueAt(text, start, EndsOf(head), atLeast);
            if (value.To < atLeast) value = value with { To = atLeast, Next = Math.Max(value.Next, atLeast) };

            // 'token=token="…"': the second name has its turn, with what stands before it hidden.
            var next = NextHead(text, value.IsBare ? value.From : value.Next);
            if (value.IsBare && next.Success && next.Index < value.To)
            {
                Hide(value.From, next.Index);
                atLeast = value.To;
            }
            else
            {
                Hide(value.From, value.To);

                // 'token=mytoken="…"': the quote belongs to the value.
                if (value.IsBare && value.To > value.From && text[value.To - 1] == '=' && Quote.At(text, value.To) is { } quote)
                {
                    var after = quote.EndOf(text, value.To + quote.Length).After;
                    Hide(value.To, after);
                    next = NextHead(text, after);
                }
            }

            head = next;
        }

        return clean.Append(text, copied, text.Length - copied).ToString();

        void Hide(int from, int to)
        {
            if (from >= to) return;

            // Two that touch are one.
            if (from != copied || clean.Length == 0) clean.Append(text, copied, from - copied).Append(LogSecrets.Hidden);
            copied = to;
        }
    }

    private static string EndsOf(Match head) =>
        head.Groups["query"].Success ? "&#"
        : head.Groups["encoded"].Success ? "&#%"
        : head.Groups["assignment"].Success ? "&,;"
        : "";

    /// <param name="Next">Where the next name may stand.</param>
    /// <param name="IsBare">Without quotes: there may be a name in the value itself.</param>
    private readonly record struct Value(int From, int To, int Next, bool IsBare = false);

    private static Value RestOfLine(string text, int start)
    {
        start = AfterBlanks(text, start);
        var end = start;
        while (end < text.Length && text[end] is not ('\r' or '\n')) end++;
        return new Value(start, end, end);
    }

    private static Value InJson(string text, int start, bool isAssigned, int atLeast)
    {
        if (Quote.At(text, start) is not { } quote)
            // "token": null, or a number: no key. ["token"] = value is an assignment like any other.
            return isAssigned ? ValueAt(text, start, "&,;", atLeast) : new Value(start, start, start);

        var (end, after) = quote.EndOf(text, start + quote.Length);
        return new Value(start + quote.Length, end, after);
    }

    /// <param name="atLeast">The value goes at least this far. Not looked through again: "token=token=token=…" would take for ever.</param>
    private static Value ValueAt(string text, int start, string ends, int atLeast, bool isBehindScheme = false)
    {
        if (Quote.At(text, start) is { } quote)
        {
            var (end, after) = quote.EndOf(text, start + quote.Length);
            return end == start + quote.Length ? new Value(start, start, after) : new Value(start, after, after);
        }

        var to = EndOfBare(text, Math.Max(start, atLeast), ends);

        // "Authorization=basic abc": the scheme is not the value. (With its capital it is a name of its own.)
        if (!isBehindScheme && text.AsSpan(start, to - start).Equals("basic", StringComparison.Ordinal) && AfterBlanks(text, to) is var second && second > to)
        {
            var behind = ValueAt(text, second, ends, atLeast, isBehindScheme: true);
            return behind.From < behind.To ? behind with { From = start } : new Value(start, to, to);
        }

        return new Value(start, to, to, IsBare: true);
    }

    private static int AfterBlanks(string text, int at)
    {
        while (at < text.Length && text[at] is ' ' or '\t') at++;
        return at;
    }

    /// <summary>The end of a value without quotes: a blank, a quote, however it is written, or one of <paramref name="ends"/> ("%": "%26", "%23").</summary>
    private static int EndOfBare(string text, int at, string ends)
    {
        while (at < text.Length)
        {
            var c = text[at];
            if (char.IsWhiteSpace(c) || c is '"' or '\'') return at;

            if (c == '%' && ends.Contains('%'))
            {
                if (text.AsSpan(at).StartsWith("%26") || text.AsSpan(at).StartsWith("%23")) return at;
            }
            else if (ends.Contains(c))
            {
                return at;
            }

            if (c != '\\')
            {
                at++;
                continue;
            }

            // Backslashes belong to the quote, or the "\u0026", behind them.
            var after = at;
            while (after < text.Length && text[after] == '\\') after++;
            if (after < text.Length && text[after] is '"' or '\'') return at;
            if (text.AsSpan(after) is ['u', '0', '0', '2', '2' or '3' or '6' or '7', ..]) return at;
            at = after;
        }

        return at;
    }

    /// <summary>
    /// A quote as it stands in the text: <c>"</c> or <c>'</c>, in a JSON string <c>\"</c>, one level deeper <c>\\\"</c>, or, as .NET writes it
    /// there, <c>\u0022</c>.
    /// </summary>
    private readonly record struct Quote(char Sign, int Backslashes, bool IsCode)
    {
        public int Length => Backslashes + (IsCode ? 5 : 1);

        public static Quote? At(string text, int at)
        {
            var sign = at;
            while (sign < text.Length && text[sign] == '\\') sign++;
            if (sign == text.Length) return null;
            if (text[sign] is '"' or '\'') return new Quote(text[sign], sign - at, false);

            return sign > at && text.AsSpan(sign) is ['u', '0', '0', '2', '2' or '7', ..]
                ? new Quote(text[sign + 4] == '2' ? '"' : '\'', sign - at, true)
                : null;
        }

        /// <summary>
        /// Where the text in these quotes ends, and where the quotes do. Without a closing one it ends with the line, or with the text it is
        /// nested in.
        /// </summary>
        public (int End, int After) EndOf(string text, int at)
        {
            while (at < text.Length && text[at] is not ('\r' or '\n'))
            {
                var sign = at;
                while (sign < text.Length && text[sign] == '\\') sign++;
                var backslashes = sign - at;
                if (sign == text.Length) return (sign, sign);

                var isCode = backslashes > 0 && text.AsSpan(sign).StartsWith(Sign == '"' ? "u0022" : "u0027");
                if (isCode == IsCode && (isCode || text[sign] == Sign))
                {
                    if (backslashes < Backslashes) return (at, at);
                    if (IsClosing(backslashes)) return (sign - Backslashes, sign + (isCode ? 5 : 1));
                }
                else if (IsCode && text[sign] == '"' && backslashes % 2 == 0)
                {
                    return (at, at);
                }

                at = sign == at || text[sign] is not ('\r' or '\n') ? sign + 1 : sign;
            }

            return (at, at);
        }

        // With n backslashes before the outer quote, one that belongs to the text has 2n + 1 (as a code 2n). There may be more: a backslash of the
        // text itself, right before the closing quote, stands there as 2n + 2 of them (as a code 4n). Whatever does not add up is not taken for
        // the end: too much hidden is better than half a key shown.
        private bool IsClosing(int backslashes)
        {
            if (IsCode) return backslashes % (4 * Backslashes) == Backslashes;
            var level = Backslashes + 1;
            return (backslashes + 1) % level == 0 && (backslashes + 1) / level % 2 == 1;
        }
    }
}
