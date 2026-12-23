using System.Text.Json;
using System.Text.RegularExpressions;

namespace DiffusionNexus.Studio.Core.Logging;

/// <summary>
/// Keeps keys out of the log (#99): the provider sends the message, the detail and an exception's text through <see cref="Redact"/> before
/// a line is kept or written. A value that was registered is replaced wherever it stands; what looks like a key by its name
/// ("token=…", "api_key": "…", "Authorization: …") is replaced whatever its value.
/// </summary>
public sealed partial class LogSecrets
{
    /// <summary>What stands in the place of a key.</summary>
    public const string Hidden = "***";

    /// <summary>A shorter text is no key, and replacing it everywhere would leave no line readable.</summary>
    public const int ShortestSecret = 4;

    private readonly Lock _gate = new();

    // The longest first: a key that begins with another one goes whole.
    private volatile string[] _values = [];

    /// <summary>From now on this value never gets into the log. Called before a plain key is handed out.</summary>
    public void Register(string? secret)
    {
        secret = secret?.Trim();
        if (secret is null || secret.Length < ShortestSecret)
            return;

        lock (_gate)
        {
            if (_values.Contains(secret, StringComparer.Ordinal))
                return;

            // As it stands in an address, its signs in either case, and in a JSON text, too.
            var inAddress = Uri.EscapeDataString(secret);
            _values = [.. _values.Append(secret).Append(inAddress).Append(Escape().Replace(inAddress, e => e.Value.ToLowerInvariant()))
                .Append(JsonEncodedText.Encode(secret).ToString())
                .Distinct(StringComparer.Ordinal).OrderByDescending(v => v.Length)];
        }
    }

    /// <summary>The text without any key; null for null.</summary>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(text))]
    public string? Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return text;

        foreach (var value in _values)
            text = text.Replace(value, Hidden, StringComparison.Ordinal);

        text = AuthorizationHeader().Replace(text, "${name}" + Hidden);
        text = Scheme().Replace(text, "${name}" + Hidden);
        return Assignment().Replace(text, "${name}" + Hidden);
    }

    // "%2B" in an address.
    [GeneratedRegex("%[0-9A-F]{2}", RegexOptions.CultureInvariant)]
    private static partial Regex Escape();

    // Everything up to the end of the line: the header's value may have several parts.
    [GeneratedRegex(@"(?<name>Authorization\\?[""']?[ \t]*:[ \t]*)[^\r\n]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AuthorizationHeader();

    // "Bearer abc", "ApiKey abc", "x-api-key: abc".
    [GeneratedRegex(@"\b(?<name>(?:Bearer|ApiKey)[ \t]+|Api[-_]?Key[ \t]*:[ \t]*)[^\s""'&<>]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Scheme();

    // Every name that ends in one of these: token=, access_token=, electronAuthToken=, key=, api_key=, X-Amz-Signature=, sig=, and the same
    // as JSON or a header: "token":"x", api_key: x. An address inside another one has %3D for the sign.
    // No pattern for what stands before the name: looking for its start again and again would take for ever in a long text. For the same
    // reason a value never gives back what it took ((?>…)). In quotes it goes to the closing one, or without one to the end of the line; a
    // quote with a backslash before it belongs to a JSON text inside another text.
    [GeneratedRegex(
        @"(?<name>(?:token|key|signature|sig)(?:=|%3D|\\?[""']?[ \t]*:[ \t]*))"
        + @"(?:\\""(?>[^""\\\r\n]*)(?:\\"")?|""(?>(?:[^""\\\r\n]+|\\[^\r\n])*)""?|'(?>(?:[^'\\\r\n]+|\\[^\r\n])*)'?|[^\s""'&<>]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Assignment();
}
