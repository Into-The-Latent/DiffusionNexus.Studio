using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Data.Library;
using Microsoft.AspNetCore.Diagnostics;

namespace DiffusionNexus.Studio.Electron.Services.Library;

/// <summary>What the picture endpoint answers for one request.</summary>
public abstract record PictureAnswer;

/// <summary>Serve this file from disk.</summary>
/// <param name="Path">A full path named by the picture's database row, never by the request.</param>
/// <param name="ContentType">From the file's extension.</param>
/// <param name="CacheForever">
/// True for a thumbnail in the cache folder: its GUID name never changes. A local preview can change on disk.
/// </param>
public sealed record FileAnswer(string Path, string ContentType, bool CacheForever) : PictureAnswer;

/// <summary>Send the browser to this absolute http(s) URL (302).</summary>
public sealed record RedirectAnswer(string Url) : PictureAnswer;

/// <summary>Nothing to show: the page shows "No preview".</summary>
public sealed record NotFoundAnswer : PictureAnswer;

/// <summary>
/// <c>GET /library/images/{imageId}?size=thumb|full</c>: the one endpoint that serves library pictures to the pages.
/// It serves only pictures that exist in the database, by ID; nothing from the request is used as a path or a URL.
/// </summary>
public static class LibraryImageEndpoint
{
    public const string Route = "/library/images/{imageId:int}";

    private const string CacheForeverHeader = "public, max-age=31536000, immutable";

    private const string OctetStream = "application/octet-stream";

    /// <summary>
    /// Which source answers. <c>thumb</c> (anything but <c>full</c>): the thumbnail file, the local preview, the
    /// Civitai CDN thumbnail. <c>full</c>: the local preview, the web original (a poster for video), the thumbnail
    /// file. A file deleted by hand falls through to the next source, and so does a web URL that cannot be used.
    /// </summary>
    public static PictureAnswer Decide(PictureSource? source, string? size, Func<string, bool> fileExists)
    {
        ArgumentNullException.ThrowIfNull(fileExists);

        if (source is null)
            return new NotFoundAnswer();

        var answer = string.Equals(size, "full", StringComparison.OrdinalIgnoreCase)
            ? LocalPreview(source.LocalFilePath, fileExists)
              // A web URL that cannot be used (a video without a poster, a scheme other than http(s)) moves on
              // to the thumbnail rather than ending in 404 (approved in the task 8 review).
              ?? WebRedirect(source, full: true)
              // Beyond the design's "else 404" on purpose: a picture that only has its imported thumbnail must not
              // show "No preview" in the viewer. Never cached for good here: the browser caches ?size=full by URL,
              // and the real source may only be offline for a moment (a NAS, a removable drive).
              ?? ExistingFile(source.ThumbnailFilePath, cacheForever: false, fileExists)
            : ExistingFile(source.ThumbnailFilePath, cacheForever: true, fileExists)
              ?? LocalPreview(source.LocalFilePath, fileExists)
              ?? WebRedirect(source, full: false);

        return answer ?? new NotFoundAnswer();
    }

    /// <summary>The content type of a served file, from its extension; unknown ones are <c>application/octet-stream</c>.</summary>
    public static string ContentTypeFor(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            ".avif" => "image/avif",
            ".mp4" => "video/mp4",
            ".webm" => "video/webm",
            _ => OctetStream,
        };

    /// <summary>Maps the endpoint. Thin on purpose: every rule is in <see cref="Decide"/> and <see cref="Resolve"/>.</summary>
    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(Route, async (int imageId, string? size, HttpContext http, CancellationToken ct) =>
        {
            var library = http.RequestServices.GetRequiredService<ILoraLibrary>();

            PictureSource? source;
            try
            {
                source = await library.GetPictureSourceAsync(imageId, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // The page went away: nobody waits for an answer.
                return Results.Empty;
            }
            catch (Exception)
            {
                // A library that cannot be read (broken or locked file) shows "No preview", never an error page.
                // The app has no logging yet.
                source = null;
            }

            var (answer, opened) = Resolve(source, size, File.Exists, TryOpen);
            switch (answer)
            {
                case FileAnswer file when opened is not null:
                    http.Response.Headers.CacheControl = file.CacheForever ? CacheForeverHeader : "no-cache";
                    http.Response.Headers.XContentTypeOptions = "nosniff";

                    // The framework disposes the stream.
                    return TypedResults.File(opened.Stream, file.ContentType, lastModified: opened.LastModified, enableRangeProcessing: true);

                case RedirectAnswer redirect:
                    return Results.Redirect(redirect.Url);

                default:
                    // A missing picture is common (a grid of LoRAs without previews): skip the status-code page,
                    // which would render the whole not-found page for every <img>.
                    if (http.Features.Get<IStatusCodePagesFeature>() is { } statusPages)
                        statusPages.Enabled = false;
                    return Results.NotFound();
            }
        });
    }

    /// <summary>A file the handler could open, and when it was last written (for Last-Modified and 304s).</summary>
    internal sealed record OpenedFile(Stream Stream, DateTimeOffset LastModified);

    /// <summary>
    /// Decide, open the file, decide again. A file that exists but cannot be opened (gone since the check, locked,
    /// access denied) counts as missing, so the next source answers instead of a 500. Each file source fails at most
    /// once, so the loop ends. <see cref="Decide"/> stays pure; the opening is <paramref name="open"/>.
    /// </summary>
    /// <returns>The answer, and the opened file when the answer is a <see cref="FileAnswer"/>.</returns>
    internal static (PictureAnswer Answer, OpenedFile? File) Resolve(
        PictureSource? source, string? size, Func<string, bool> fileExists, Func<string, OpenedFile?> open)
    {
        var unopenable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool Usable(string path) => !unopenable.Contains(path) && fileExists(path);

        // Two file sources: at most two failed opens, then a third decision that cannot pick a file again.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var answer = Decide(source, size, Usable);
            if (answer is not FileAnswer file)
                return (answer, null);

            if (open(file.Path) is { } opened)
                return (answer, opened);

            unopenable.Add(file.Path);
        }

        return (new NotFoundAnswer(), null);
    }

    // Shared read, so a file another program is writing or deleting does not block it; no buffer of its own, the
    // response copies in its own chunks. Null when it cannot be opened.
    private static OpenedFile? TryOpen(string path)
    {
        FileStream? stream = null;
        try
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1, FileOptions.Asynchronous);
            return new OpenedFile(stream, new DateTimeOffset(File.GetLastWriteTimeUtc(stream.SafeFileHandle)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            stream?.Dispose();
            return null;
        }
    }

    // A file named by the row, when it is a full path and still on disk.
    private static PictureAnswer? ExistingFile(string? path, bool cacheForever, Func<string, bool> fileExists) =>
        path is not null && Path.IsPathFullyQualified(path) && fileExists(path)
            ? new FileAnswer(path, ContentTypeFor(path), cacheForever)
            : null;

    // A file:// row could name any file on disk: only a picture or video type is served from it. (The import's own
    // thumbnails, in Studio's cache folder, may be .bin and go through ExistingFile directly.)
    private static PictureAnswer? LocalPreview(string? path, Func<string, bool> fileExists) =>
        path is not null && ContentTypeFor(path) != OctetStream
            ? ExistingFile(path, cacheForever: false, fileExists)
            : null;

    // Civitai's 450 px thumbnail for a still, its poster for a video; a still on another host as it is. A video
    // without a poster, or any URL that is not absolute http(s), gives no answer: never a redirect to another scheme.
    private static PictureAnswer? WebRedirect(PictureSource source, bool full)
    {
        if (source.WebUrl is null)
            return null;

        var target = source.IsVideo
            ? CivitaiImageUrls.ToVideoPosterUrl(source.WebUrl)
            : full ? source.WebUrl : CivitaiImageUrls.ToThumbnailUrl(source.WebUrl);

        return Uri.TryCreate(target, UriKind.Absolute, out var uri)
               && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            ? new RedirectAnswer(uri.AbsoluteUri)
            : null;
    }
}
