using System.Buffers;
using System.Text;
using System.Text.RegularExpressions;

namespace DiffusionNexus.Studio.Core.Logging;

/// <summary>
/// Finds keys nobody registered (#99, rules of review round 3): the second net behind the registered values of <see cref="LogSecrets"/>.
/// <b>Exact where the text has a structure, greedy where the name can mean nothing else,</b> and nothing for a name that is an ordinary word:
/// <list type="bullet">
/// <item>Names that can only be a secret (<c>api_key</c>, <c>accessToken</c>, <c>Authorization</c>, …): behind <c>:</c>, <c>=</c> or <c>=&gt;</c>
/// everything goes to the end of the line. In JSON only the value goes, so it keeps its shape.</item>
/// <item>Names that are words elsewhere (<c>token</c>, <c>key</c>, <c>sig</c>, <c>password</c>, …): in an address's query only, <c>?token=…</c>,
/// also when the address stands encoded inside another one. "token=sks woman" is a prompt and stays.</item>
/// <item><c>Bearer</c> with a run of at least 16 characters of a token, <b>where a value begins</b>: at the start of a line, behind a quote,
/// <c>,</c>, <c>[</c>, <c>(</c>, <c>:</c> or <c>=</c>. "Shield Bearer Illustrious_v2_final.safetensors" is a file.</item>
/// <item>Two shapes that are a key by themselves: a Hugging Face token and a JWT. A Civitai key looks like any hash.</item>
/// </list>
/// </summary>
/// <remarks>Every place of the text is looked at a fixed number of times, so a long one takes no longer than its length.</remarks>
internal static partial class LogSecretPatterns
{
    private const string OnlySecrets =
        "(?:(?:x[-_]?)?api[-_]?key|(?:access|refresh|id)[-_]?token|client[-_]?secret|(?:proxy[-_]?)?authorization|electron[-_]?auth[-_]?token)";

    private const string WordsElsewhere = "(?:token|key|sig|signature|password|x-amz-(?:signature|security-token|credential))";

    // Not the end of a longer word. The letter of an escape ("\n", "\u0022", "%26") belongs to no word.
    private const string Word = @"(?:(?<!\w)|(?<=\\[nrtbf]|\\u[0-9a-f]{4}|%[0-9a-f]{2}))";

    // A blank within the line, whatever Unicode has for one, or as a JSON string writes it.
    private const string Blank = @"(?:[\s\u200B\uFEFF-[\r\n]]|\\{1,7}(?:t|u00a0))";

    // Where a value begins, in front of the word that is looked at: also at a line, or a quote, of a JSON string.
    private const string Begin = @"(?:^|[\r\n""',\[(:=]|\\[nr]|\\u002[27])" + Blank + "*";

    // A quote as it may stand in a text, or in a JSON string: ", \", \u0022.
    private const string QuoteSign = @"(?:\\{0,7}[""']|\\{1,7}u002[27])";

    [GeneratedRegex(
        @"(?<query>(?:[?&]|&amp;|\\u0026)" + WordsElsewhere + "=)"
        + "|(?<encoded>%(?:3F|26|23)(?:" + WordsElsewhere + "|" + OnlySecrets + ")%3D)"
        + "|" + Word + "(?:(?<secret>" + OnlySecrets + ")(?<close>" + QuoteSign + ")?(?<index>" + Blank + @"*\])?" + Blank + "*(?<sign>=>|[:=]+)" + Blank + "*"
        + "|(?<bearer>Bearer(?<=" + Begin + "Bearer)" + Blank + @"+)(?=(?>(?:[a-z0-9._~+/=-]|\\{1,7}(?:u002b|/)){16})))"
        + "|(?<hugging>(?-i:hf_[A-Za-z0-9]{20}))"
        + "|(?<jwt>(?-i:eyJ))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture)]
    private static partial Regex Heads();

    // One of these is in every head. Most lines hold none, and looking for them costs next to nothing.
    private static readonly SearchValues<string> Parts = SearchValues.Create(
        ["token", "key", "auth", "sig", "secret", "password", "x-amz-", "bearer", "hf_", "eyJ"], StringComparison.OrdinalIgnoreCase);

    private static readonly SearchValues<char> OfWords = SearchValues.Create("abcdefghijklmnopqrstuvwxyz-/_.");

    // More than stands before that part in the longest head.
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

        // Up to here no JWT begins: this run of its letters was looked at, and it is none. "eyJeyJeyJ…" would take for ever.
        var noJwt = 0;
        while (head.Success)
        {
            var start = head.Index + head.Length;
            int from = start, to;
            if (head.Groups["secret"].Success)
            {
                (from, to) = IsJson(text, head) ? JsonValue(text, start) : (start, EndOfLine(text, start));
            }
            else if (head.Groups["query"].Success || head.Groups["encoded"].Success)
            {
                to = EndOfParameter(text, start, head.Groups["encoded"].Success);
            }
            else if (head.Groups["bearer"].Success)
            {
                to = EndOfToken(text, start);

                // "Bearer authentication/authorization is not supported": words, and no token has so many letters without one large or a digit.
                if (!text.AsSpan(start, to - start).ContainsAnyExcept(OfWords)) to = from;
            }
            else if (head.Groups["hugging"].Success)
            {
                from = head.Index;
                to = start;
                while (to < text.Length && char.IsAsciiLetterOrDigit(text[to])) to++;
            }
            else
            {
                from = head.Index;
                to = head.Index < noJwt ? from : EndOfJwt(text, from, out noJwt);
            }

            // "Bearer x-api-key=…": what the second name says goes further, so that one has its turn, with what stands before it hidden.
            var next = head.Groups["secret"].Success ? null : NextHead(text, start);
            while (next is { Success: true } && next.Index < to && !next.Groups["secret"].Success) next = NextHead(text, next.Index + next.Length);
            if (next is { Success: true } && next.Index < to) to = Math.Max(from, next.Index);
            else next = null;

            if (from < to)
            {
                clean.Append(text, copied, from - copied).Append(LogSecrets.Hidden);
                copied = start = to;
            }

            head = next ?? NextHead(text, start);
        }

        return copied == 0 ? text : clean.Append(text, copied, text.Length - copied).ToString();
    }

    private static int EndOfLine(string text, int at)
    {
        while (at < text.Length && text[at] is not ('\r' or '\n')) at++;
        return at;
    }

    // "name" : …, the same quote on both sides, and no bracket: ["name"] = … is an assignment.
    private static bool IsJson(string text, Match head) =>
        head.Groups["close"].Success && !head.Groups["index"].Success && head.Groups["sign"].ValueSpan is ":"
        && text.AsSpan(0, head.Groups["secret"].Index).EndsWith(head.Groups["close"].ValueSpan);

    /// <summary>What goes of a JSON value: the text in its quotes, a list or an object as a whole, nothing of null, true, false or a number.</summary>
    private static (int From, int To) JsonValue(string text, int start)
    {
        // It may stand on the next line.
        while (start < text.Length && char.IsWhiteSpace(text[start])) start++;
        if (start == text.Length) return (start, start);

        if (Quote.At(text, start) is { } quote)
        {
            var from = start + quote.Length;
            var (end, after) = quote.EndOf(text, from);

            return (from, IsEndOfValue(text, after, quote.Sign) ? end : EndOfLine(text, from));
        }

        if (text[start] is '[' or '{') return (start, EndOfBrackets(text, start));

        // Hidden already, by its value or as a list. What still stands behind it belongs to the secret.
        if (text.AsSpan(start).StartsWith(LogSecrets.Hidden) && IsEndOfValue(text, start + LogSecrets.Hidden.Length)) return (start, start);

        var word = start;
        while (word < text.Length && (char.IsAsciiLetterOrDigit(text[word]) || text[word] is '-' or '+' or '.')) word++;
        var value = text.AsSpan(start, word - start);
        var isPlain = value is "null" or "true" or "false" || double.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out _);
        return (start, isPlain && IsEndOfValue(text, word) ? start : EndOfLine(text, start));
    }

    // In JSON a comma or a bracket follows, or the text it is nested in ends. Anything else was no JSON, and its quotes mean something else.
    private static bool IsEndOfValue(string text, int at, char quote = '\0')
    {
        while (at < text.Length && text[at] is ' ' or '\t') at++;
        return at == text.Length || text[at] is '\r' or '\n' or ',' or '}' or ']' or '\\' || (text[at] is '"' or '\'' && text[at] != quote);
    }

    // Brackets in a text do not count. Without the last one everything goes.
    private static int EndOfBrackets(string text, int at)
    {
        var depth = 0;
        while (at < text.Length)
        {
            if (Quote.At(text, at) is { } quote)
            {
                at = quote.EndOf(text, at + quote.Length).After;
                continue;
            }

            if (text[at] is '[' or '{') depth++;
            if (text[at] is ']' or '}' && --depth == 0) return at + 1;

            // A row of backslashes is one step: it was looked at as a whole.
            do at++;
            while (at < text.Length && text[at - 1] == '\\' && text[at] == '\\');
        }

        return at;
    }

    // Up to the next parameter, a blank or a quote, also as JSON writes them, or encoded.
    private static int EndOfParameter(string text, int at, bool isEncoded)
    {
        while (at < text.Length)
        {
            var c = text[at];
            if (char.IsWhiteSpace(c) || c is '&' or '#' or '"' or '\'') return at;
            if (isEncoded && c == '%' && text.AsSpan(at + 1) is ['2', '3' or '6', ..]) return at;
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

    // A plus stands as "\u002B" in .NET's JSON, a slash as "\/" in others'.
    private static int EndOfToken(string text, int at)
    {
        while (at < text.Length)
        {
            var c = text[at];
            if (char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '~' or '+' or '/' or '=' or '-')
            {
                at++;
                continue;
            }

            var after = at;
            while (after < text.Length && text[after] == '\\') after++;
            if (after > at && text.AsSpan(after) is ['u', '0', '0', '2', 'B' or 'b', ..]) at = after + 5;
            else if (after > at && after < text.Length && text[after] == '/') at = after + 1;
            else break;
        }

        return at;
    }

    /// <param name="noJwt">When it is none: the end of its first part. Whatever begins in that has the same second and third.</param>
    /// <returns>The end; <paramref name="from"/>: it is none.</returns>
    private static int EndOfJwt(string text, int from, out int noJwt)
    {
        noJwt = EndOfPart(text, from);
        if (noJwt == text.Length || text[noJwt] != '.') return from;

        var second = EndOfPart(text, noJwt + 1);
        if (second == noJwt + 1 || second == text.Length || text[second] != '.') return from;

        var third = EndOfPart(text, second + 1);
        return third == second + 1 ? from : third;
    }

    private static int EndOfPart(string text, int at)
    {
        while (at < text.Length && (char.IsAsciiLetterOrDigit(text[at]) || text[at] is '_' or '-')) at++;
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
