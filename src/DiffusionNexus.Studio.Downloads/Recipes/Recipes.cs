using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Downloads.Civitai;

namespace DiffusionNexus.Studio.Downloads.Recipes;

/// <summary>
/// <see cref="IRecipes"/> (#48): the old browser's steps for a pasted picture link (<c>LoadImageRecipeAsync</c>) without its
/// view model. Load, save with the time now (a re-paste moves the date, as the old store does), on failure the saved copy,
/// and always discard what was staged. A singleton: one load per picture at a time for the whole app.
/// </summary>
public sealed class Recipes : IRecipes
{
    internal static string NotFoundText(long imageId) => $"Civitai has no public image with ID {imageId}.";

    internal static string SavedCopyNotice(string reason) =>
        $"Could not refresh this recipe from Civitai ({reason.TrimEnd('.')}). Showing the saved copy.";

    internal static string NotSavedNotice(string reason) => $"The recipe could not be saved: {reason}";

    private readonly CivitaiImageRecipeService _service;
    private readonly RecipeStore _store;
    private readonly TimeProvider _clock;

    // The loads running now, one per picture. A load is cancelled only when every caller waiting for it gave up.
    private readonly object _gate = new();
    private readonly Dictionary<long, Load> _loads = [];

    internal Recipes(CivitaiImageRecipeService service, RecipeStore store, TimeProvider clock)
    {
        _service = service;
        _store = store;
        _clock = clock;
    }

    public event Action<long>? Changed;

    public Task<RecipeOpened> OpenAsync(long imageId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        Load load;
        lock (_gate)
        {
            if (!_loads.TryGetValue(imageId, out load!) || load.Stop.IsCancellationRequested)
            {
                var fresh = new Load();
                _loads[imageId] = fresh;
                fresh.Running = Task.Run(() => RunAsync(imageId, fresh.Stop.Token));
                _ = fresh.Running.ContinueWith(_ => Forget(imageId, fresh), CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                load = fresh;
            }
            load.Waiters++;
        }
        return WaitAsync(load, ct);
    }

    public Task<CivitaiImageRecipe?> SavedAsync(long imageId, CancellationToken ct = default) =>
        Task.Run(() => Saved(imageId), ct);

    public async Task<CivitaiImageRecipe> RetryFailedAsync(CivitaiImageRecipe recipe, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        var fresh = await _service.RetryFailedResourcesAsync(recipe, ct).ConfigureAwait(false);
        if (ReferenceEquals(fresh, recipe)) return recipe;
        try
        {
            // Update writes only a recipe that is still saved, and keeps its date.
            var stored = await Task.Run(() => _store.Update(fresh), CancellationToken.None).ConfigureAwait(false);
            if (stored?.Saved is { } saved)
            {
                Changed?.Invoke(recipe.ImageId);
                return saved.Recipe;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Shown all the same; the next opening loads and saves it again.
        }
        return fresh;
    }

    public string? PictureFile(long imageId)
    {
        var folder = _store.FolderFor(imageId);
        return RecipeStore.OriginalNames.Select(name => Path.Combine(folder, name)).FirstOrDefault(File.Exists);
    }

    private async Task<RecipeOpened> WaitAsync(Load load, CancellationToken ct)
    {
        try
        {
            return await load.Running.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            lock (_gate)
            {
                if (--load.Waiters == 0) load.Stop.Cancel();
            }
            throw;
        }
    }

    private void Forget(long imageId, Load load)
    {
        lock (_gate)
        {
            if (_loads.TryGetValue(imageId, out var current) && ReferenceEquals(current, load)) _loads.Remove(imageId);
        }
    }

    private async Task<RecipeOpened> RunAsync(long imageId, CancellationToken ct)
    {
        string? staged = null;
        try
        {
            CivitaiImageRecipeLoadResult result;
            try
            {
                result = await _service.LoadAsync(imageId, ct).ConfigureAwait(false);
            }
            catch (CivitaiRateLimitedException)
            {
                return Failed(imageId, RecipeOpenProblem.TryLater, CivitaiOffers.TryLaterText);
            }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
            {
                return Failed(imageId, RecipeOpenProblem.TryLater, CivitaiOffers.TryLaterText);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                return Failed(imageId, RecipeOpenProblem.Failed, CivitaiOffers.FailedText);
            }

            staged = result.Recipe?.OriginalFilePath;
            if (result.Recipe is not { } recipe)
                return Failed(imageId, RecipeOpenProblem.NotFound, result.Message ?? NotFoundText(imageId));

            // Nobody waits any more: what was staged goes (finally), nothing is saved.
            ct.ThrowIfCancellationRequested();
            try
            {
                var stored = _store.Save(recipe, _clock.GetLocalNow());
                Changed?.Invoke(imageId);
                return new RecipeOpened(stored.Saved?.Recipe ?? recipe, RecipeOpenProblem.None, null, FromSavedCopy: false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                return new RecipeOpened(recipe, RecipeOpenProblem.None, NotSavedNotice(ex.Message), FromSavedCopy: false);
            }
        }
        finally
        {
            // Save adopts the downloaded original; a load that ends without a save (cancelled, failed) drops it.
            RecipeStore.DiscardStaged(staged);
        }
    }

    private RecipeOpened Failed(long imageId, RecipeOpenProblem problem, string sentence) =>
        Saved(imageId) is { } saved
            ? new RecipeOpened(saved, problem, SavedCopyNotice(sentence), FromSavedCopy: true)
            : new RecipeOpened(null, problem, sentence, FromSavedCopy: false);

    private CivitaiImageRecipe? Saved(long imageId)
    {
        try
        {
            return _store.TryLoad(imageId)?.Saved?.Recipe;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private sealed class Load
    {
        // Never disposed: it has no timer, and a caller that gives up late may still cancel it.
        public CancellationTokenSource Stop { get; } = new();

        public Task<RecipeOpened> Running { get; set; } = null!;

        public int Waiters { get; set; }
    }
}
