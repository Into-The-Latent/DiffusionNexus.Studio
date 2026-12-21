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

/// <summary>What keeping (or moving back to History) did (#49).</summary>
/// <param name="Done">Recipes changed.</param>
/// <param name="NewerFormatLeft">Recipes a newer Studio saved: left as they are.</param>
/// <param name="Problem">"Could not change the recipe: {reason}" for the first that failed; null when none did.</param>
public sealed record RecipeChange(int Done, int NewerFormatLeft, string? Problem);

/// <summary>What deleting did (#49).</summary>
/// <param name="Deleted">Recipe folders this call deleted (one another Studio deleted meanwhile is not counted).</param>
/// <param name="BytesFreed">What they held.</param>
/// <param name="Problem">"Could not delete {N recipes}: {reason}", one such sentence per reason with the number of recipes that
/// have it, the open files first, joined by a blank (review round 3); null when every one went. No sentence names a path or
/// holds an error's own text ("a file of them is open in another program. Try again in a moment.", "they could not be
/// removed from disk. Try again in a moment.").</param>
public sealed record RecipeDelete(int Deleted, long BytesFreed, string? Problem);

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

    /// <summary>
    /// Brings the old app's recipes over, once (#49; <see cref="OldAppRecipes"/>): the first call runs it, a second gets the
    /// running one. Asks Civitai nothing and never throws; what could not be asked is tried again at the next start.
    /// </summary>
    Task StartAsync(CancellationToken ct = default);

    /// <summary>
    /// The old app's recipes are being brought over right now (review round 1 of #49): from the start of the copy until it
    /// ended, whatever way it ended. Never set for a start that has nothing to bring over.
    /// </summary>
    bool IsBringingOldRecipesOver { get; }

    /// <summary><see cref="IsBringingOldRecipesOver"/> changed; not on the UI thread.</summary>
    event Action? BringingOldRecipesOverChanged;

    /// <summary>Every saved recipe, unreadable ones included; read off the caller's thread. Unchanged recipes are not parsed again.</summary>
    Task<IReadOnlyList<StoredRecipe>> ListAsync(CancellationToken ct = default);

    /// <summary>
    /// Keeps the recipes, or moves them back to History. A failure on one does not stop the others; a recipe a newer Studio
    /// saved, and one that cannot be read, is not changed.
    /// </summary>
    Task<RecipeChange> SetKeptAsync(IReadOnlyCollection<long> imageIds, bool kept, CancellationToken ct = default);

    /// <summary>Deletes the recipes' folders, unreadable ones too. A failure on one does not stop the others. Only after the user said yes.</summary>
    Task<RecipeDelete> DeleteAsync(IReadOnlyCollection<long> imageIds, CancellationToken ct = default);

    /// <summary>A recipe was saved, changed, deleted or brought over (each as it lands); not on the UI thread.</summary>
    event Action<long>? Changed;
}
