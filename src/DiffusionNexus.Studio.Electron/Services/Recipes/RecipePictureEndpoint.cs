using System.Globalization;
using DiffusionNexus.Studio.Downloads.Recipes;
using Microsoft.AspNetCore.Diagnostics;

namespace DiffusionNexus.Studio.Electron.Services.Recipes;

/// <summary>
/// <c>GET /recipes/pictures/{imageId}</c>: the picture of a saved recipe (#48), as <see cref="IRecipes.PictureFile"/> names it
/// for the id. Nothing from the request is used as a path (as <c>LibraryImageEndpoint</c> serves the library's pictures).
/// </summary>
public static class RecipePictureEndpoint
{
    public const string BasePath = "recipes/pictures";

    /// <summary>The address of a recipe's picture, for an <c>img</c>.</summary>
    public static string Url(long imageId) => $"/{BasePath}/{imageId.ToString(CultureInfo.InvariantCulture)}";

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

        app.MapGet($"/{BasePath}/{{imageId:long}}", (long imageId, HttpContext http, IRecipes recipes) =>
        {
            if (recipes.PictureFile(imageId) is { } path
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
