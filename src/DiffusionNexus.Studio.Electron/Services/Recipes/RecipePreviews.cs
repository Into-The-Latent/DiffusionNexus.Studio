using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Downloads.Recipes;
using DiffusionNexus.Studio.Electron.Services.Datasets;

namespace DiffusionNexus.Studio.Electron.Services.Recipes;

/// <summary>
/// The small pictures of the Recipes page's cards (#49): a card never loads the full original (a few MB each). Made the way
/// the dataset tiles get theirs (<see cref="DatasetPreviews"/>: SkiaSharp, 480 px WebP, made on first use, kept as files), in
/// a folder of their own. The key is the original's path, size and time, so a replaced original (a re-paste) gets a new one.
/// </summary>
/// <param name="folder">Studio's cache folder for them (<c>StudioPaths.RecipePreviewFolder</c>). May be deleted at any time.</param>
public sealed class RecipePreviews(IRecipes recipes, string folder, ILogger<DatasetPreviews>? logger = null)
{
    private readonly DatasetPreviews _previews = new(folder, logger);

    /// <summary>For the tests: how many small pictures were made.</summary>
    internal int Made => _previews.Made;

    /// <summary>
    /// The small picture of the recipe's original, made when first asked; null when the recipe has no picture (a video, a
    /// failed download) or it is no picture SkiaSharp can read. Never throws for the file.
    /// </summary>
    public async Task<string?> GetAsync(long imageId)
    {
        if (recipes.PictureFile(imageId) is not { } path)
            return null;

        FileInfo original;
        try
        {
            original = new FileInfo(path);
            if (!original.Exists) return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }

        return await _previews.GetAsync(
            new DatasetMedia(original.Name, original.FullName, IsVideo: false, original.Length, original.LastWriteTimeUtc, VideoPreviewPath: null));
    }

    /// <summary>Deletes the small pictures nobody asked for in 90 days. Never throws.</summary>
    public Task SweepAsync() => _previews.SweepAsync();
}
