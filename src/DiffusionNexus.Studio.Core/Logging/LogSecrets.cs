using System.Text.Json;
using System.Text.RegularExpressions;

namespace DiffusionNexus.Studio.Core.Logging;

/// <summary>
/// Keeps keys out of the log (#99): the provider sends the message, the detail and an exception's text through <see cref="Redact"/> before
/// a line is kept or written. A value that was registered is replaced wherever it stands; what looks like a key by its name
/// ("token=…", "Authorization: …") is replaced whatever its value.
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

            // As it stands in an address and in a JSON text, too.
            _values = [.. _values.Append(secret).Append(Uri.EscapeDataString(secret)).Append(JsonEncodedText.Encode(secret).ToString())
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

    // Everything up to the end of the line: the header's value may have several parts.
    [GeneratedRegex(@"(?<name>Authorization[ \t]*:[ \t]*)[^\r\n]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AuthorizationHeader();

    // "Bearer abc", "ApiKey abc", "x-api-key: abc".
    [GeneratedRegex(@"\b(?<name>(?:Bearer|ApiKey)[ \t]+|Api[-_]?Key[ \t]*:[ \t]*)[^\s""'&<>]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Scheme();

    // Every name that ends in "token" or "key": token=, access_token=, electronAuthToken=, key=, api_key=, apikey=. No pattern for what
    // stands before it: looking for the start of a name again and again would take for ever in a long text. An address inside another one
    // has %3D for the sign.
    [GeneratedRegex(@"(?<name>(?:token|key)(?:=|%3D))(?:""[^""\r\n]*""|'[^'\r\n]*'|[^\s""'&<>]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Assignment();
}
