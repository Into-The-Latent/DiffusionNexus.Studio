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

    /// <summary>
    /// A longer text is cut here before anything is looked for: it is done on the thread that logs, and an exception may hold a whole answer of a
    /// server. A line keeps far less of it anyway (<see cref="StudioLogProvider.LongestDetail"/>).
    /// </summary>
    public const int LongestText = 1_000_000;

    // Electron.NET sends 32 hexadecimal characters. "true" is no token, and hiding it would leave no line readable.
    private const int ShortestElectronToken = 16;

    // At least so much goes from the end of a text that was cut.
    private const int LongestRest = 512;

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

        var isCut = text.Length > LongestText;
        if (isCut) text = text[..LongestText];

        var values = _values;
        foreach (var value in values)
            text = text.Replace(value, Hidden, StringComparison.Ordinal);

        text = LogSecretPatterns.Redact(text);
        if (!isCut) return text;

        // The cut may have left the first half of a key, which nothing above knows. It is at the very end, and shorter than the longest one.
        var rest = Math.Max(LongestRest, values.Length == 0 ? 0 : values[0].Length);
        return text.Length <= rest ? Hidden : text[..^rest];
    }

    /// <summary>The same for the end of a text somebody is still writing (#170): the first half of a key at its very end goes too, which <see cref="Redact"/> does not know for one.</summary>
    public string RedactUnfinished(string text)
    {
        text = Redact(text) ?? "";
        foreach (var value in _values)
        {
            for (var length = Math.Min(value.Length - 1, text.Length); length >= ShortestSecret; length--)
            {
                if (text.AsSpan().EndsWith(value.AsSpan(0, length), StringComparison.Ordinal)) return text[..^length] + Hidden;
            }
        }

        return Unfinished().Replace(text, Hidden);
    }

    /// <summary>
    /// Registers the token Electron.NET hands to this process on its command line (<c>/electronAuthToken=…</c>): with it anybody on this PC
    /// could speak to Electron.
    /// </summary>
    public void RegisterFrom(IEnumerable<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        const string name = "electronAuthToken=";
        foreach (var argument in arguments)
        {
            var option = argument.TrimStart('/', '-');
            if (!option.StartsWith(name, StringComparison.OrdinalIgnoreCase)) continue;

            var token = option[name.Length..].Trim('"').Trim();
            if (token.Length >= ShortestElectronToken) Register(token);
        }
    }

    // A token of Hugging Face nobody has registered.
    [GeneratedRegex(@"\bhf_[A-Za-z0-9]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex Unfinished();

    // "%2B" in an address.
    [GeneratedRegex("%[0-9A-F]{2}", RegexOptions.CultureInvariant)]
    private static partial Regex Escape();
}
