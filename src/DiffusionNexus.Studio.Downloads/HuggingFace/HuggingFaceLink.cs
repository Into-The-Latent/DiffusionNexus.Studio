namespace DiffusionNexus.Studio.Downloads.HuggingFace;

/// <summary>
/// A link to one file: <c>huggingface.co/{owner}/{repository}/(blob|resolve|raw)/{revision}/{path…}</c>, with or without a
/// query (#46).
/// </summary>
/// <param name="Repository">"{owner}/{repository}".</param>
/// <param name="Revision">A branch, tag or commit, URL-decoded.</param>
/// <param name="Path">The file's path in the repository, URL-decoded, with "/" between its folders; never "." or "..".</param>
/// <param name="FileName">The last part of <paramref name="Path"/>, made safe (<see cref="DownloadNames.Safe"/>).</param>
public sealed record HuggingFaceFile(string Repository, string Revision, string Path, string FileName)
{
    /// <summary><c>https://huggingface.co/{Repository}/resolve/{Revision}/{Path}</c>, each part escaped; no query.</summary>
    public string ResolveUrl =>
        $"{HuggingFaceLink.Origin}/{EscapePath(Repository)}/resolve/{Uri.EscapeDataString(Revision)}/{EscapePath(Path)}";

    /// <summary><c>https://huggingface.co/{Repository}</c>: where its terms are accepted.</summary>
    public string PageUrl => $"{HuggingFaceLink.Origin}/{EscapePath(Repository)}";

    private static string EscapePath(string path) => string.Join('/', path.Split('/').Select(Uri.EscapeDataString));
}

/// <summary>What a text is to Hugging Face: nothing, a link to one file, or a link that names no file.</summary>
public enum HuggingFaceLinkKind
{
    None,
    File,

    /// <summary>A link to huggingface.co that names no file: a repository, a folder, a page.</summary>
    Repository,

    /// <summary>A link to a dataset or a space (review round 1 of #46): Studio downloads model files.</summary>
    Other,
}

/// <summary>
/// Hugging Face links (#46): the old app's <c>HuggingFaceUrl</c> helpers (ported with their tests), and the parse of a
/// pasted link into the one file it names. Read from the text itself, never through <see cref="Uri"/>'s normalising, which
/// would quietly fold a <c>..</c> away.
/// </summary>
public static class HuggingFaceLink
{
    /// <summary>The one host a request with the Hugging Face key ever goes to.</summary>
    public const string Host = "huggingface.co";

    internal const string Origin = "https://" + Host;

    /// <summary>What a link to a dataset or a space gets (<see cref="HuggingFaceLinkKind.Other"/>).</summary>
    public const string OtherText = "This link is to a dataset or a space. Studio downloads model files.";

    private static readonly string[] FileWords = ["blob", "resolve", "raw"];

    // Hosts a pasted link may name (review round 1 of #46: hf.co is Hugging Face's short host). Every request still goes to
    // huggingface.co (Origin).
    private static readonly string[] Hosts = [Host, "www." + Host, "hf.co"];

    // The first part of a dataset's or a space's path; a model's has none.
    private static readonly string[] OtherParts = ["datasets", "spaces"];

    /// <summary>
    /// Repository: a link to huggingface.co that names no file (or names one in a way that is not safe). Other: a dataset's
    /// or a space's link.
    /// </summary>
    public static HuggingFaceLinkKind KindOf(string? text)
    {
        if (Segments(text) is not { } segments)
            return HuggingFaceLinkKind.None;

        if (segments.Count > 0 && OtherParts.Contains(segments[0], StringComparer.OrdinalIgnoreCase))
            return HuggingFaceLinkKind.Other;

        return FileOf(segments) is null ? HuggingFaceLinkKind.Repository : HuggingFaceLinkKind.File;
    }

    /// <summary>The file a link names; null unless <see cref="KindOf"/> is <see cref="HuggingFaceLinkKind.File"/>.</summary>
    public static HuggingFaceFile? Parse(string? text) => KindOf(text) == HuggingFaceLinkKind.File ? FileOf(Segments(text)!) : null;

    /// <summary>
    /// The URL-decoded path segments of a link to huggingface.co (with or without <c>www.</c>, or hf.co; scheme http, https
    /// or none); null for any other text. Empty segments are kept: a trailing slash names no file.
    /// </summary>
    private static List<string>? Segments(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var rest = text.Trim();
        foreach (var scheme in new[] { "https://", "http://" })
        {
            if (rest.StartsWith(scheme, StringComparison.OrdinalIgnoreCase))
            {
                rest = rest[scheme.Length..];
                break;
            }
        }

        var end = rest.IndexOfAny(['/', '?', '#']);
        var host = end < 0 ? rest : rest[..end];
        if (!Hosts.Contains(host, StringComparer.OrdinalIgnoreCase))
            return null;

        var path = end < 0 ? "" : rest[end..];
        var cut = path.IndexOfAny(['?', '#']);
        if (cut >= 0)
            path = path[..cut];

        // "/a/b" → "a", "b"; the leading slash is not a segment.
        return path.Length <= 1 ? [] : [.. path[1..].Split('/').Select(Unescape)];
    }

    private static HuggingFaceFile? FileOf(List<string> segments)
    {
        // owner / repository / blob|resolve|raw / revision / path…
        if (segments.Count < 5 || !FileWords.Contains(segments[2], StringComparer.OrdinalIgnoreCase))
            return null;

        // A pull request's revision (review round 1 of #46): "refs/pr/3", sent encoded as one part or as three. Its slashes
        // are the revision's own; ResolveUrl escapes them again. Any other "refs" is no revision Studio reads.
        var (revision, pathStart) = segments[3] switch
        {
            var one when PullRequest(one) => (one, 4),
            "refs" when segments.Count > 6 && segments[4] == "pr" && IsNumber(segments[5]) => ($"refs/pr/{segments[5]}", 6),
            _ => (segments[3], 4),
        };

        if (!segments.Take(2).All(IsName) || !(IsName(revision) || PullRequest(revision)) || revision == "refs"
            || segments.Count <= pathStart || !segments.Skip(pathStart).All(IsName))
        {
            return null;
        }

        var path = string.Join('/', segments.Skip(pathStart));
        return new HuggingFaceFile($"{segments[0]}/{segments[1]}", revision, path, DownloadNames.Safe(segments[^1]));
    }

    private static bool PullRequest(string revision) =>
        revision.StartsWith("refs/pr/", StringComparison.Ordinal) && IsNumber(revision["refs/pr/".Length..]);

    private static bool IsNumber(string text) => text.Length > 0 && text.All(char.IsAsciiDigit);

    /// <summary>A segment that names something: not empty, not "." or "..", and no slash once decoded.</summary>
    private static bool IsName(string segment) =>
        segment.Length > 0 && segment is not "." and not ".." && segment.IndexOfAny(['/', '\\']) < 0;

    // An escape that is not one stays as it is ("file%zz" is "file%zz"), as GetFileName reads it.
    private static string Unescape(string segment) => Uri.UnescapeDataString(segment);

    // ---- The old app's helpers (DiffusionNexus.UI.Models.Pipelines.HuggingFaceUrl), ported unchanged ----

    /// <summary>
    /// Extracts the destination filename from a HuggingFace file URL — the last path segment,
    /// with any query string (e.g. <c>?download=true</c>) stripped. Returns an empty string if
    /// the URL cannot be parsed.
    /// </summary>
    /// <example>
    /// <c>.../resolve/main/flux-2-klein-9b-Q4_K_M.gguf?download=true</c> → <c>flux-2-klein-9b-Q4_K_M.gguf</c>
    /// </example>
    public static string GetFileName(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return string.Empty;

        // Strip query/fragment first so '?download=true' never leaks into the filename.
        var withoutQuery = url.Split('?', '#')[0].TrimEnd('/');
        var lastSlash = withoutQuery.LastIndexOf('/');
        var segment = lastSlash >= 0 ? withoutQuery[(lastSlash + 1)..] : withoutQuery;

        return Uri.UnescapeDataString(segment);
    }

    /// <summary>
    /// Normalizes a HuggingFace URL into a direct-download form: rewrites <c>/blob/</c> and
    /// <c>/raw/</c> to <c>/resolve/</c> and ensures a single <c>download=true</c> query.
    /// Idempotent; non-HuggingFace URLs are returned trimmed and unchanged.
    /// </summary>
    public static string NormalizeResolveUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return string.Empty;

        var u = url.Trim();
        var isHuggingFace = u.Contains("huggingface.co", StringComparison.OrdinalIgnoreCase)
            || u.Contains("hf.co", StringComparison.OrdinalIgnoreCase);
        if (!isHuggingFace)
            return u;

        u = u.Replace("/blob/", "/resolve/", StringComparison.OrdinalIgnoreCase)
             .Replace("/raw/", "/resolve/", StringComparison.OrdinalIgnoreCase);

        if (u.Contains("/resolve/", StringComparison.OrdinalIgnoreCase)
            && !u.Contains("download=true", StringComparison.OrdinalIgnoreCase))
        {
            u += (u.Contains('?') ? "&" : "?") + "download=true";
        }

        return u;
    }
}
