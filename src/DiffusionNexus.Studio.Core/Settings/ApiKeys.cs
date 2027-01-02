using DiffusionNexus.Studio.Core.Logging;

namespace DiffusionNexus.Studio.Core.Settings;

/// <summary>The sites Studio keeps a key for (#42).</summary>
public enum ApiKeyKind
{
    Civitai,
    HuggingFace,
}

/// <summary>What the settings hold for one key.</summary>
public enum ApiKeyState
{
    /// <summary>No key, or an empty one.</summary>
    None,

    /// <summary>A key this Windows user can read.</summary>
    Saved,

    /// <summary>A key that cannot be read here: the file came from another PC or another Windows user.</summary>
    Unreadable,

    /// <summary>The settings cannot be read right now (another program holds the file), so nobody knows whether there is one (#182).</summary>
    Unread,
}

/// <summary>
/// Turns a key into the text the settings file keeps, and back. The host's is Windows DPAPI in the old app's format, so a
/// key either app saved reads in the other.
/// </summary>
public interface IKeyProtector
{
    string Protect(string plain);

    /// <summary>The plain key; null when it cannot be read here. Never throws.</summary>
    string? Unprotect(string protectedText);
}

/// <summary>The Civitai and Hugging Face keys. The only way to the plain key: no page reads the protected text itself.</summary>
public interface IApiKeys
{
    /// <summary>After a save or a removal, on the thread that made it.</summary>
    event Action? Changed;

    Task<ApiKeyState> GetStateAsync(ApiKeyKind kind, CancellationToken ct = default);

    /// <summary>The plain key; null for every state but <see cref="ApiKeyState.Saved"/>.</summary>
    Task<string?> GetAsync(ApiKeyKind kind, CancellationToken ct = default);

    /// <summary>
    /// Saves <see cref="ApiKeys.Clean"/> of the text; throws ArgumentException when that is nothing or not
    /// <see cref="ApiKeys.IsPlausible"/>.
    /// </summary>
    Task SaveAsync(ApiKeyKind kind, string plain, CancellationToken ct = default);

    Task RemoveAsync(ApiKeyKind kind, CancellationToken ct = default);
}

/// <summary>
/// The keys, kept protected under the keys the import writes (<c>civitaiApiKeyProtected</c>,
/// <c>huggingfaceApiKeyProtected</c>). The plain key never goes into a message, a log line or <c>ToString()</c>: what
/// this class throws comes from the store or the protector, which never see it in plain text or never print it.
/// </summary>
/// <param name="secrets">Is told every plain key before anybody else gets it, so it can never get into the log (#99). Required: a registration without it would leave
/// the keys unprotected, and nobody would notice.</param>
public sealed class ApiKeys(IStudioSettingsStore store, IKeyProtector protector, LogSecrets secrets) : IApiKeys
{
    public event Action? Changed;

    /// <summary>
    /// A key as typed or pasted: blanks and line breaks around it removed (a copied key often brings one along); null
    /// for null, empty or only blanks.
    /// </summary>
    public static string? Clean(string? typed)
    {
        var trimmed = typed?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    /// <summary>
    /// Whether a cleaned text can be a key at all: printable ASCII without blanks (0x21 to 0x7E). Anything else (a typo
    /// like "ä", an invisible U+200B from a paste, a blank or a line break inside) can never be sent in a header.
    /// </summary>
    public static bool IsPlausible(string cleaned) =>
        !string.IsNullOrEmpty(cleaned) && cleaned.All(c => c is >= '!' and <= '~');

    public async Task<ApiKeyState> GetStateAsync(ApiKeyKind kind, CancellationToken ct = default)
    {
        var load = await store.LoadAsync(ct).ConfigureAwait(false);
        if (load.IsUnread) return ApiKeyState.Unread;
        if (ProtectedIn(load, kind) is not { } protectedText) return ApiKeyState.None;

        return protector.Unprotect(protectedText) is null ? ApiKeyState.Unreadable : ApiKeyState.Saved;
    }

    public async Task<string?> GetAsync(ApiKeyKind kind, CancellationToken ct = default)
    {
        var protectedText = ProtectedIn(await store.LoadAsync(ct).ConfigureAwait(false), kind);
        var plain = protectedText is null ? null : protector.Unprotect(protectedText);
        secrets.Register(plain);
        return plain;
    }

    public async Task SaveAsync(ApiKeyKind kind, string plain, CancellationToken ct = default)
    {
        // The message names no part of the text: it may be a key with a typo.
        var clean = Clean(plain) ?? throw new ArgumentException("The key is empty.", nameof(plain));
        secrets.Register(clean);
        if (!IsPlausible(clean)) throw new ArgumentException("The key holds a character a key cannot have.", nameof(plain));
        await WriteAsync(kind, protector.Protect(clean), ct).ConfigureAwait(false);
        Changed?.Invoke();
    }

    public async Task RemoveAsync(ApiKeyKind kind, CancellationToken ct = default)
    {
        await WriteAsync(kind, null, ct).ConfigureAwait(false);
        Changed?.Invoke();
    }

    // An empty text is no key, as in the old app (its Decrypt answers null for it).
    private static string? ProtectedIn(SettingsLoad load, ApiKeyKind kind)
    {
        var imported = load.Settings.Imported;
        var text = kind switch
        {
            ApiKeyKind.Civitai => imported.CivitaiApiKeyProtected,
            ApiKeyKind.HuggingFace => imported.HuggingfaceApiKeyProtected,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        return string.IsNullOrEmpty(text) ? null : text;
    }

    private Task WriteAsync(ApiKeyKind kind, string? protectedText, CancellationToken ct) => kind switch
    {
        ApiKeyKind.Civitai => store.SaveCivitaiApiKeyProtectedAsync(protectedText, ct),
        ApiKeyKind.HuggingFace => store.SaveHuggingfaceApiKeyProtectedAsync(protectedText, ct),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}
