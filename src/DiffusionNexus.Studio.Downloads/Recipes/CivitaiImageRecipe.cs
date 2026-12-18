using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Library;

namespace DiffusionNexus.Studio.Downloads.Recipes;

/// <summary>
/// One resource Civitai lists as used for the image, as far as it could be loaded.
/// </summary>
/// <param name="VersionId">The id from the image's <c>modelVersionIds</c>.</param>
/// <param name="Version">The version (the model's own entry when it lists it); null when Civitai has none.</param>
/// <param name="Model">The full model, for a browser card; null when it could not be loaded or is gone.</param>
/// <param name="Use">The image file's entry for it (weight, hash); null when none matched.</param>
/// <param name="LoadError">Why <paramref name="Model"/> is missing; null when it loaded.</param>
public sealed record CivitaiRecipeResource(
    int VersionId, CivitaiModelVersion? Version, CivitaiModel? Model, RecipeLoraUse? Use, string? LoadError)
{
    /// <summary>Civitai answered that the resource is gone, as opposed to a failure that may pass (429, timeout).</summary>
    public bool IsDefiniteFailure =>
        LoadError is CivitaiImageRecipeService.NotFoundText or CivitaiImageRecipeService.NoLongerAvailableText;
}

/// <summary>
/// Everything the recipe view shows for one Civitai image (#628). The rating is Civitai's — the
/// images call's <c>browsingLevel</c> — judged by <see cref="LoraNsfwRules"/> (the old app's <c>NsfwPolicy</c>), so a recipe is SFW or
/// NSFW by the same rule as every other picture in the app.
/// </summary>
/// <param name="Rating">Civitai's bitmask (1 PG, 2 PG-13, 4 R, 8 X, 16 XXX); null when unrated.</param>
/// <param name="OriginalFilePath">The cached original file; null for a video or a failed download.</param>
/// <param name="UnlinkedLoras">LoRAs the file names that match no listed resource (private or deleted).</param>
/// <param name="HasApiKey">Whether Civitai's site data was asked for (it needs the user's API key).</param>
public sealed record CivitaiImageRecipe(
    long ImageId,
    CivitaiModelImage Image,
    int? Rating,
    string? OriginalFilePath,
    ImageRecipeData Data,
    IReadOnlyList<CivitaiRecipeResource> Resources,
    IReadOnlyList<RecipeLoraUse> UnlinkedLoras,
    bool HasApiKey = false)
{
    /// <summary>PG / PG-13. Unrated counts as NSFW, as everywhere in the app.</summary>
    public bool IsSafe => LoraNsfwRules.IsSafe((NsfwLevel)(Rating ?? 0));

    /// <summary>The strongest level, as Civitai names it ("PG-13", "X", "unrated").</summary>
    public string RatingLabel => RatingLabelOf((NsfwLevel)(Rating ?? 0));

    /// <summary>The image page; NSFW images live on civitai.red.</summary>
    public string CivitaiUrl => $"https://{(IsSafe ? "civitai.com" : "civitai.red")}/images/{ImageId}";

    /// <summary>The old app's <c>NsfwPolicy.RatingLabel</c>: the strongest level, as Civitai names it.</summary>
    private static string RatingLabelOf(NsfwLevel rating) => rating switch
    {
        _ when rating.HasFlag(NsfwLevel.Blocked) => "Blocked",
        _ when rating.HasFlag(NsfwLevel.XXX) => "XXX",
        _ when rating.HasFlag(NsfwLevel.X) => "X",
        _ when rating.HasFlag(NsfwLevel.R) => "R",
        _ when rating.HasFlag(NsfwLevel.PG13) => "PG-13",
        _ when rating.HasFlag(NsfwLevel.PG) => "PG",
        _ => "unrated",
    };
}

/// <summary>Result of <see cref="CivitaiImageRecipeService.LoadAsync"/>: the recipe, or why there is none.</summary>
public sealed record CivitaiImageRecipeLoadResult(CivitaiImageRecipe? Recipe, string? Message);
