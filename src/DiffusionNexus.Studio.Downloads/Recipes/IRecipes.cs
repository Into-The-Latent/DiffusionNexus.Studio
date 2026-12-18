namespace DiffusionNexus.Studio.Downloads.Recipes;

/// <summary>Why <see cref="IRecipes.OpenAsync"/> has no fresh recipe.</summary>
public enum RecipeOpenProblem
{
    None,

    /// <summary>Civitai has no public picture with that id.</summary>
    NotFound,

    /// <summary>Civitai asked to wait ("too many requests").</summary>
    TryLater,

    /// <summary>Anything else: no answer, an answer that could not be read.</summary>
    Failed,
}

/// <summary>What opening a recipe gave.</summary>
/// <param name="Recipe">The loaded or the saved one; null when there is neither.</param>
/// <param name="Problem">Why there is no fresh recipe; <see cref="RecipeOpenProblem.None"/> when it loaded.</param>
/// <param name="Notice">Why a saved copy is shown, why nothing is, or that the recipe could not be saved; null otherwise.</param>
/// <param name="FromSavedCopy">The recipe is the saved copy, because the load failed.</param>
public sealed record RecipeOpened(CivitaiImageRecipe? Recipe, RecipeOpenProblem Problem, string? Notice, bool FromSavedCopy);

/// <summary>
/// The recipes of Civitai pictures (#48): the one service the shell uses. Loading is the old app's
/// (<see cref="CivitaiImageRecipeService"/>), keeping is its store (<see cref="RecipeStore"/>, in
/// <c>StudioPaths.RecipesFolder</c>).
/// </summary>
public interface IRecipes
{
    /// <summary>
    /// Loads the picture's recipe from Civitai, saves it, and returns it. One load per picture at a time: a second call
    /// for the same picture gets the first one's answer. When the load fails and a saved copy exists, that copy.
    /// </summary>
    Task<RecipeOpened> OpenAsync(long imageId, CancellationToken ct = default);

    /// <summary>The saved copy, without asking Civitai; null when there is none or it cannot be read.</summary>
    Task<CivitaiImageRecipe?> SavedAsync(long imageId, CancellationToken ct = default);

    /// <summary>Asks again for the resources that failed for a passing reason, saves, and returns the recipe.</summary>
    Task<CivitaiImageRecipe> RetryFailedAsync(CivitaiImageRecipe recipe, CancellationToken ct = default);

    /// <summary>Where the saved picture of a recipe lies; null when it has none (a video, a failed download).</summary>
    string? PictureFile(long imageId);

    /// <summary>A recipe was saved or changed; not on the UI thread.</summary>
    event Action<long>? Changed;
}
