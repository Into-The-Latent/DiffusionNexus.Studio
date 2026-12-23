using System.Text.Json;
using System.Text.RegularExpressions;

namespace DiffusionNexus.Studio.Core.Logging;

/// <summary>
/// Keeps keys out of the log (#99): the provider sends the message, the detail and an exception's text through <see cref="Redact"/> before
/// a line is kept or written. <b>What counts is the value:</b> every key Studio knows is registered, and is replaced wherever it stands. The
/// patterns behind it (<see cref="LogSecretPatterns"/>) are the second net, for a key nobody registered.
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

        return LogSecretPatterns.Redact(text);
    }

    // "%2B" in an address.
    [GeneratedRegex("%[0-9A-F]{2}", RegexOptions.CultureInvariant)]
    private static partial Regex Escape();
}
