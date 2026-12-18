using DiffusionNexus.Studio.Downloads.Recipes;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>The recipes as the test sets them (#48): a saved copy and an answer per picture; the calls are recorded.</summary>
internal sealed class FakeRecipes : IRecipes
{
    public Dictionary<long, CivitaiImageRecipe> Saved { get; } = [];

    public Dictionary<long, RecipeOpened> Answers { get; } = [];

    /// <summary>An opening of that picture waits for its gate. It ignores the caller's token on purpose: a late answer is the page's to drop.</summary>
    public Dictionary<long, TaskCompletionSource> Gates { get; } = [];

    public Dictionary<long, string> Pictures { get; } = [];

    public List<long> Opens { get; } = [];

    public List<long> SavedReads { get; } = [];

    public List<CivitaiImageRecipe> Retries { get; } = [];

    /// <summary>What a retry answers; null gives the recipe back as it was.</summary>
    public Func<CivitaiImageRecipe, CivitaiImageRecipe>? RetryAnswer { get; set; }

    /// <summary>When set, a retry waits for it.</summary>
    public TaskCompletionSource? RetryGate { get; set; }

    public event Action<long>? Changed;

    public void RaiseChanged(long imageId) => Changed?.Invoke(imageId);

    public async Task<RecipeOpened> OpenAsync(long imageId, CancellationToken ct = default)
    {
        Opens.Add(imageId);
        if (Gates.TryGetValue(imageId, out var gate))
            await gate.Task;

        return Answers.TryGetValue(imageId, out var answer)
            ? answer
            : new RecipeOpened(null, RecipeOpenProblem.NotFound, $"Civitai has no public image with ID {imageId}.", false);
    }

    public Task<CivitaiImageRecipe?> SavedAsync(long imageId, CancellationToken ct = default)
    {
        SavedReads.Add(imageId);
        return Task.FromResult(Saved.GetValueOrDefault(imageId));
    }

    public async Task<CivitaiImageRecipe> RetryFailedAsync(CivitaiImageRecipe recipe, CancellationToken ct = default)
    {
        Retries.Add(recipe);
        if (RetryGate is { } gate)
            await gate.Task;

        return RetryAnswer?.Invoke(recipe) ?? recipe;
    }

    public string? PictureFile(long imageId) => Pictures.GetValueOrDefault(imageId);

    public Task StartAsync(CancellationToken ct = default) => Task.CompletedTask;

    public Task<IReadOnlyList<StoredRecipe>> ListAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<StoredRecipe>>([]);

    public Task<RecipeChange> SetKeptAsync(IReadOnlyCollection<long> imageIds, bool kept, CancellationToken ct = default) =>
        Task.FromResult(new RecipeChange(0, 0, null));

    public Task<RecipeDelete> DeleteAsync(IReadOnlyCollection<long> imageIds, CancellationToken ct = default) =>
        Task.FromResult(new RecipeDelete(0, 0, null));
}
