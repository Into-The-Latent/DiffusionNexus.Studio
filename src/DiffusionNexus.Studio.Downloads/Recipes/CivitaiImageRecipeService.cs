using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Settings;

namespace DiffusionNexus.Studio.Downloads.Recipes;

/// <summary>
/// Loads the recipe of one Civitai image (#628):
/// <list type="number">
/// <item>the image from <c>/images?imageId=N&amp;nsfw=X</c> — its rating, size, creator and the version
/// ids of the resources it was made with (without <c>nsfw=X</c> an NSFW image comes back as nothing);</item>
/// <item>each resource's version and model, through the API gateway, one failure per row;</item>
/// <item>the generation data from the original file, which is the only source — the public API's
/// <c>meta</c> was null for every image sampled. A download waits in the store's staging folder until
/// <see cref="RecipeStore.Save"/> adopts it; a saved recipe's original serves later pastes and the preview.</item>
/// </list>
/// Studio's two seams (#48): Civitai's page data and the picture file come through <see cref="ICivitaiSiteClient"/>, and
/// the key from <see cref="IApiKeys"/> (none: the site is not asked).
/// </summary>
public sealed class CivitaiImageRecipeService
{
    internal const string NotFoundText = "not found on Civitai";
    internal const string NoLongerAvailableText = "model no longer available on Civitai";
    internal const string NotAnImageText = "The file Civitai served for this image is not a PNG, JPEG or WebP image.";

    private readonly ICivitaiClient _client;
    private readonly ICivitaiSiteClient _site;
    private readonly IApiKeys _keys;
    private readonly string _cacheDirectory;

    public CivitaiImageRecipeService(ICivitaiClient client, ICivitaiSiteClient site, IApiKeys keys, string cacheDirectory)
    {
        _client = client;
        _site = site;
        _keys = keys;
        _cacheDirectory = cacheDirectory;
    }

    public async Task<CivitaiImageRecipeLoadResult> LoadAsync(long imageId, CancellationToken ct)
    {
        var apiKey = await _keys.GetAsync(ApiKeyKind.Civitai, ct);
        var hasApiKey = !string.IsNullOrWhiteSpace(apiKey);
        // Asked alongside the public call: it needs only the image id.
        var siteTask = hasApiKey ? GetSiteDataAsync(imageId, apiKey!, ct) : Task.FromResult<CivitaiSiteData?>(null);

        var page = await _client.GetImagesAsync(new CivitaiImagesQuery { ImageId = imageId, NsfwLevel = "X" }, apiKey, ct);
        var image = page?.Items.FirstOrDefault(i => i.Id == imageId);
        if (image is null)
        {
            return new(null, $"Civitai has no public image with ID {imageId}.");
        }

        var rating = image.BrowsingLevel ?? image.NsfwLevel;
        var publicIds = image.ModelVersionIds ?? [];

        var site = await siteTask;
        // The public list first; the page's list adds what the public API left out (image 146878246: all six).
        var versionIds = publicIds.Concat(site?.Resources.Select(r => r.VersionId) ?? []).Distinct().ToList();

        var resourcesTask = Task.WhenAll(versionIds.Select(id => LoadResourceAsync(id, apiKey, ct)));
        var originalTask = GetOriginalAsync(image, imageId, ct);
        try
        {
            await Task.WhenAll(resourcesTask, originalTask);
        }
        catch
        {
            // The original may have landed before the load was cancelled; no save will adopt it.
            if (originalTask.IsCompletedSuccessfully) RecipeStore.DiscardStaged(originalTask.Result.Path);
            throw;
        }
        var resources = resourcesTask.Result;
        var (originalPath, data) = originalTask.Result;

        var versions = resources.Where(r => r.Version is not null).Select(r => r.Version!).ToList();
        var match = RecipeResourceMatcher.Match(versions, data.Loras);
        var withUses = resources
            .Select(r => match.ByVersionId.TryGetValue(r.VersionId, out var use) ? r with { Use = use } : r)
            .Select(r => WithSiteWeight(r, site))
            .ToList();

        // The file wins; Civitai's data only stands in when the file carries none.
        if (data.Source == RecipeDataSource.None && site?.Meta is { } meta)
        {
            // A graph that proves the negative zeroed out outranks Civitai's copy of the save node's text (#670).
            data = meta with
            {
                Format = data.Format, Loras = data.Loras, SavedBy = data.SavedBy,
                NegativeZeroedOut = data.NegativeZeroedOut,
                NegativePrompt = data.NegativeZeroedOut ? null : meta.NegativePrompt,
            };
        }


        return new(new CivitaiImageRecipe(imageId, image, rating, originalPath, data, withUses, match.Unlinked, hasApiKey), null);
    }

    /// <summary>
    /// Loads again the resources of a saved recipe that failed for a reason that may pass (429, timeout).
    /// "Not found" answers are final and are not asked twice. Returns <paramref name="recipe"/> itself when
    /// nothing needed a retry.
    /// </summary>
    public async Task<CivitaiImageRecipe> RetryFailedResourcesAsync(CivitaiImageRecipe recipe, CancellationToken ct)
    {
        var failed = recipe.Resources.Where(r => r.LoadError is not null && !r.IsDefiniteFailure).Select(r => r.VersionId).ToList();
        if (failed.Count == 0) return recipe;
        var apiKey = await _keys.GetAsync(ApiKeyKind.Civitai, ct);

        var reloaded = (await Task.WhenAll(failed.Select(id => LoadResourceAsync(id, apiKey, ct)))).ToDictionary(r => r.VersionId);

        // Only the entries no resource holds yet can be claimed by a newly loaded version.
        var taken = recipe.Resources.Where(r => r.Use is not null && !reloaded.ContainsKey(r.VersionId)).Select(r => r.Use!).ToList();
        var free = recipe.Data.Loras.Where(u => !taken.Contains(u)).ToList();
        var loaded = reloaded.Values.Where(r => r.Version is not null).Select(r => r.Version!).ToList();
        var match = RecipeResourceMatcher.Match(loaded, free);

        var resources = recipe.Resources.Select(old =>
        {
            if (!reloaded.TryGetValue(old.VersionId, out var now)) return old;
            if (now.LoadError is not null) return old with { LoadError = now.LoadError, Version = now.Version ?? old.Version };
            if (!match.ByVersionId.TryGetValue(old.VersionId, out var use)) return now with { Use = old.Use };
            // A weight Civitai's page gave on the first paste stays when the file entry carries none.
            return now with { Use = use.Weight is null && old.Use?.Weight is { } weight ? use with { Weight = weight } : use };
        }).ToList();
        var claimed = match.ByVersionId.Values.ToList();
        var unlinked = recipe.UnlinkedLoras.Where(u => !claimed.Contains(u)).ToList();

        return recipe with { Resources = resources, UnlinkedLoras = unlinked };
    }

    /// <summary>A weight Civitai's page knows, for a resource the file gave none.</summary>
    private static CivitaiRecipeResource WithSiteWeight(CivitaiRecipeResource resource, CivitaiSiteData? site)
    {
        if (resource.Use?.Weight is not null) return resource;
        var strength = site?.Resources.FirstOrDefault(s => s.VersionId == resource.VersionId)?.Strength;
        if (strength is null) return resource;
        var use = resource.Use ?? new RecipeLoraUse(resource.Model?.Name ?? $"Version {resource.VersionId}", null, null, null, resource.VersionId);
        return resource with { Use = use with { Weight = strength } };
    }

    /// <summary>Never fails the recipe: the endpoint is Civitai's website's, not a public API.</summary>
    private async Task<CivitaiSiteData?> GetSiteDataAsync(long imageId, string apiKey, CancellationToken ct)
    {
        try
        {
            var json = await _site.GetGenerationDataJsonAsync(imageId, apiKey, ct);
            var site = json is null ? null : CivitaiSiteDataReader.Parse(json);
            return site;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private async Task<CivitaiRecipeResource> LoadResourceAsync(int versionId, string? apiKey, CancellationToken ct)
    {
        try
        {
            var version = await _client.GetModelVersionAsync(versionId, apiKey, ct);
            if (version is null)
            {
                return new(versionId, null, null, null, NotFoundText);
            }

            var model = await _client.GetModelAsync(version.ModelId, apiKey, ct);
            if (model is null || model.Mode is not null)
            {
                return new(versionId, version, null, null, NoLongerAvailableText);
            }

            var listed = model.ModelVersions.FirstOrDefault(v => v.Id == versionId) ?? version;
            return new(versionId, listed, model, null, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return new(versionId, null, null, null, ex.Message);
        }
    }

    private async Task<(string? Path, ImageRecipeData Data)> GetOriginalAsync(CivitaiModelImage image, long imageId, CancellationToken ct)
    {
        if (string.Equals(image.Type, "video", StringComparison.OrdinalIgnoreCase))
        {
            return (null, ImageRecipeData.Empty(RecipeFileFormat.Video));
        }

        var folder = RecipeStore.FolderPath(_cacheDirectory, imageId);
        var cached = RecipeStore.OriginalNames
            .Select(name => Path.Combine(folder, name))
            .FirstOrDefault(f => File.Exists(f) && new FileInfo(f).Length > 0);
        if (cached is not null)
        {
            return (cached, ImageRecipeReader.Read(cached));
        }

        // Into a staging folder of its own, not the recipe folder: paste + Enter starts two loads of the same
        // image at once, and a load that ends without a save (cancelled, superseded, failed) must leave no
        // recipe folder behind. RecipeStore.Save moves the file into the recipe folder.
        var staging = RecipeStore.NewStagingFolder(_cacheDirectory, imageId);
        var temp = Path.Combine(staging, "original.download");
        try
        {
            Directory.CreateDirectory(staging);
            await using (var file = File.Create(temp))
            {
                // No key goes with the picture (#48): the site client sends none, and only to Civitai's hosts.
                await _site.DownloadImageAsync(image.Url, file, ct);
            }

            var format = ReadFormat(temp);
            var extension = format switch
            {
                RecipeFileFormat.Png => ".png",
                RecipeFileFormat.Jpeg => ".jpg",
                RecipeFileFormat.WebP => ".webp",
                _ => null,
            };
            if (extension is null)
            {
                // An HTML challenge page or an image type nothing here reads: cached, it would answer every
                // later paste of this image with the same nothing.
                TryDeleteFolder(staging);
                return (null, ImageRecipeData.Empty(RecipeFileFormat.Unknown, NotAnImageText));
            }

            var path = Path.Combine(staging, "original" + extension);
            File.Move(temp, path);
            return (path, ImageRecipeReader.Read(path));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            TryDeleteFolder(staging);
            return (null, ImageRecipeData.Empty(RecipeFileFormat.Unknown, $"Could not download the original image file ({ex.Message})."));
        }
        catch
        {
            TryDeleteFolder(staging);
            throw;
        }
    }

    private static RecipeFileFormat ReadFormat(string path)
    {
        Span<byte> head = stackalloc byte[16];
        using var stream = File.OpenRead(path);
        var read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        return RecipeFileReader.DetectFormat(head[..read]);
    }

    private static void TryDeleteFolder(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); } catch { /* best-effort; the store removes it once it is a day old */ }
    }
}
