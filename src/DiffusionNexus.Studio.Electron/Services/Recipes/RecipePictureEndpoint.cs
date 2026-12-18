using System.Globalization;
using DiffusionNexus.Studio.Downloads.Recipes;
using Microsoft.AspNetCore.Diagnostics;

namespace DiffusionNexus.Studio.Electron.Services.Recipes;

/// <summary>
/// <c>GET /recipes/pictures/{imageId}</c>: the picture of a saved recipe (#48), as <see cref="IRecipes.PictureFile"/> names it
/// for the id. Nothing from the request is used as a path (as <c>LibraryImageEndpoint</c> serves the library's pictures).
/// With <c>?size=thumb</c> (#49) the card's small picture (<see cref="RecipePreviews"/>, made from that same file), never the
/// original: no small picture is a 404.
/// </summary>
public static class RecipePictureEndpoint
{
    public const string BasePath = "recipes/pictures";

    /// <summary>The address of a recipe's picture, for an <c>img</c>.</summary>
    public static string Url(long imageId) => $"/{BasePath}/{imageId.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The address of a recipe's small picture, for a card (#49).</summary>
    public static string ThumbUrl(long imageId) => $"{Url(imageId)}?size=thumb";

    /// <summary>The types the recipes keep (<c>original.png|jpg|webp</c>); any other file is not served.</summary>
    public static string? ContentTypeFor(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        _ => null,
    };

    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet($"/{BasePath}/{{imageId:long}}", async (long imageId, string? size, HttpContext http, IRecipes recipes, RecipePreviews previews) =>
        {
            var thumb = string.Equals(size, "thumb", StringComparison.Ordinal);
            var path = thumb ? await previews.GetAsync(imageId) : recipes.PictureFile(imageId);
            if (path is not null
                && Path.IsPathFullyQualified(path)
                && ContentTypeFor(path) is { } contentType
                && TryOpen(path) is { } file)
            {
                // A later paste of the picture may bring another original under the same address: asked again each time,
                // answered 304 while it is the same file.
                http.Response.Headers.CacheControl = "no-cache";
                http.Response.Headers.XContentTypeOptions = "nosniff";
                return TypedResults.File(
                    file, contentType, lastModified: new DateTimeOffset(File.GetLastWriteTimeUtc(file.SafeFileHandle)), enableRangeProcessing: true);
            }

            // Skips the status-code page, which would render the whole not-found page for a picture.
            if (http.Features.Get<IStatusCodePagesFeature>() is { } statusPages) statusPages.Enabled = false;
            return (IResult)Results.NotFound();
        });
    }

    // Shared, so a picture being shown never stops a later save from replacing it.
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
