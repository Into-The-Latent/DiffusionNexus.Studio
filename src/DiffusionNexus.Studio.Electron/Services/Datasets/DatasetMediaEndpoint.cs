using Microsoft.AspNetCore.Diagnostics;

namespace DiffusionNexus.Studio.Electron.Services.Datasets;

/// <summary>
/// <c>GET /datasets-media/{key}?size=thumb|full</c>: the pictures and videos of the datasets. It serves only files
/// <see cref="DatasetMediaKeys"/> gave an address to; nothing in a request is used as a path. An address is for the file as it was listed:
/// when another one is there by now, it finds nothing (review round 1 of #89), because what a page knows of the file, for one that it is
/// safe, is not true of the new one. The page's next look at the folder gives the new file its own address.
/// </summary>
public static class DatasetMediaEndpoint
{
    private const string OctetStream = "application/octet-stream";

    /// <summary>The video types the window can play itself; a tile shows the others by their type when they have no preview.</summary>
    public static bool IsPlayable(string path) => ContentTypeFor(path).StartsWith("video/", StringComparison.Ordinal);

    public static string ContentTypeFor(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        ".bmp" => "image/bmp",
        ".gif" => "image/gif",

        // Chromium plays a .mov or .m4v with the usual codecs when it is told it is an MP4; they are the same container.
        ".mp4" or ".m4v" or ".mov" => "video/mp4",
        ".webm" => "video/webm",
        _ => OctetStream
    };

    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet($"/{DatasetMediaKeys.BasePath}/{{key}}", async (
            string key, string? size, HttpContext http, DatasetMediaKeys keys, DatasetPreviews previews) =>
        {
            if (keys.Find(key) is { } media)
            {
                var thumb = !string.Equals(size, "full", StringComparison.OrdinalIgnoreCase);
                if (thumb && await previews.GetAtOnceAsync(media) is { } preview && TryOpen(preview) is { } small)
                {
                    if (DatasetMediaKeys.IsAsListed(media)) return Answer(http, small, "image/webp", forGood: true);
                    await small.DisposeAsync();
                }

                // A picture without a preview answers with the file: the window may know the format, and if not, the tile
                // says "No preview". A video is no picture: its tile hears at once that nothing is there, and has the preview made.
                else if ((!thumb || !media.IsVideo) && TryOpen(media.Path) is { } file)
                {
                    // Asked once it is open: from here on another file may take its name, and this one is still answered with.
                    if (DatasetMediaKeys.IsAsListed(media))
                    {
                        // Of a link to a file the attributes are the link's own: the file behind it is not kept for good.
                        var unchanged = file.Length == media.Length && File.GetLastWriteTimeUtc(file.SafeFileHandle) == media.LastWriteUtc;
                        return Answer(http, file, ContentTypeFor(media.Path), forGood: unchanged);
                    }

                    await file.DisposeAsync();
                }
            }

            // Skips the status-code page, which would render the whole not-found page for every picture.
            if (http.Features.Get<IStatusCodePagesFeature>() is { } statusPages) statusPages.Enabled = false;
            return Results.NotFound();
        });
    }

    // The address holds the file's size and time, so what was read under it stays right for good.
    private static IResult Answer(HttpContext http, FileStream file, string contentType, bool forGood)
    {
        http.Response.Headers.CacheControl = forGood ? "private, max-age=31536000, immutable" : "no-cache";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return TypedResults.File(file, contentType, enableRangeProcessing: true);
    }

    // Shared as far as possible: looking at a picture must not stop the user from deleting or replacing it.
    private static FileStream? TryOpen(string path)
    {
        try
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1, FileOptions.Asynchronous);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
