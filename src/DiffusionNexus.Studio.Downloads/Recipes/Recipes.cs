using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Downloads.Civitai;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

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
    private readonly ILogger _log;

    // The loads running now, one per picture. A load is cancelled only when every caller waiting for it gave up.
    private readonly object _gate = new();
    private readonly Dictionary<long, Load> _loads = [];

    // Where the old app's recipes are (#49), asked once by the start; null reads none.
    private readonly Func<CancellationToken, Task<string?>>? _oldAppRoot;
    private Task? _start;

    /// <param name="oldAppRoot">
    /// The old app's recipes folder (<see cref="OldAppRecipes.OldRoot"/>), asked once by <see cref="StartAsync"/>; null, or a
    /// null answer, brings nothing over.
    /// </param>
    internal Recipes(CivitaiImageRecipeService service, RecipeStore store, TimeProvider clock,
        Func<CancellationToken, Task<string?>>? oldAppRoot = null, ILogger<Recipes>? logger = null)
    {
        _log = logger ?? NullLogger<Recipes>.Instance;
        _service = service;
        _store = store;
        _clock = clock;
        _oldAppRoot = oldAppRoot;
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

    public Task StartAsync(CancellationToken ct = default)
    {
        lock (_gate)
            return _start ??= Task.Run(() => BringOldRecipesOverAsync(ct), CancellationToken.None);
    }

    public bool IsBringingOldRecipesOver => Volatile.Read(ref _bringingOver);

    public event Action? BringingOldRecipesOverChanged;

    private bool _bringingOver;

    /// <summary>
    /// The old app's recipes, once (<see cref="OldAppRecipes"/>); the page is told of each as it lands, and that the copy runs
    /// while it runs (only when the marker names something to bring over).
    /// </summary>
    private async Task BringOldRecipesOverAsync(CancellationToken ct)
    {
        try
        {
            var oldRoot = _oldAppRoot is { } find ? await find(ct).ConfigureAwait(false) : null;
            var result = await OldAppRecipes.CopyAsync(oldRoot, _store.Root, ct,
                copied: id => Changed?.Invoke(id),
                starting: () => SetBringingOver(true)).ConfigureAwait(false);

            if (result.Copied > 0) _log.Info($"{LogText.Count(result.Copied, "recipe", "recipes")} of the old app brought over");
            if (result.OwedIds.Count > 0)
                _log.Warning($"{LogText.Count(result.OwedIds.Count, "recipe", "recipes")} of the old app could not be brought over yet. The next start tries again.", LogText.List(result.OwedReasons));
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested) _log.Warning("The old app's recipes could not be brought over. The next start tries again.", exception: ex);

            // Not done to the end (the settings could not be read, the disk refused the marker, the start was cancelled): the
            // marker names what is left (no marker: nothing was copied), so the next start goes on from there.
        }
        finally
        {
            SetBringingOver(false);
        }
    }

    private void SetBringingOver(bool running)
    {
        lock (_gate)
        {
            if (_bringingOver == running)
                return;

            Volatile.Write(ref _bringingOver, running);
        }

        // Outside the lock: a listener never runs under it.
        BringingOldRecipesOverChanged?.Invoke();
    }

    public Task<IReadOnlyList<StoredRecipe>> ListAsync(CancellationToken ct = default) =>
        Task.Run(() => _store.LoadAll(), ct);

    public Task<RecipeChange> SetKeptAsync(IReadOnlyCollection<long> imageIds, bool kept, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(imageIds);
        var ids = imageIds.Distinct().ToList();
        return Task.Run(() =>
        {
            int done = 0, newer = 0;
            string? problem = null;
            foreach (var id in ids)
            {
                ct.ThrowIfCancellationRequested();
                // One at a time (the old tab's SetKept did all in one call): a file another program holds for a moment
                // costs that recipe, never the others.
                try
                {
                    var current = _store.TryLoad(id);
                    if (current is null) continue;
                    if (current.IsNewerFormat)
                    {
                        newer++;
                        continue;
                    }
                    if (current.Saved is not { } saved)
                    {
                        problem ??= ChangeProblem(current.ReadError ?? "");
                        continue;
                    }
                    if (saved.Kept == kept) continue;
                    _store.SetKept([id], kept);
                    done++;
                    Changed?.Invoke(id);
                }
                catch (Exception ex) when (IsStoreFailure(ex))
                {
                    problem ??= ChangeProblem(ex.Message);
                }
            }
            return new RecipeChange(done, newer, problem);
        }, ct);
    }

    public Task<RecipeDelete> DeleteAsync(IReadOnlyCollection<long> imageIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(imageIds);
        var ids = imageIds.Distinct().ToList();
        return Task.Run(() =>
        {
            var there = ids.Where(id => Directory.Exists(_store.FolderFor(id))).ToList();
            long freed;
            int deleted;
            IReadOnlyList<string> failures;
            try
            {
                // The store goes on after a folder that cannot go, and says why for each.
                freed = _store.Delete(there, out failures, out deleted);
            }
            catch (Exception ex) when (IsStoreFailure(ex))
            {
                // Never the error's own text: it may name a path (review round 3).
                return new RecipeDelete(0, 0, DeleteProblem(there.Count, RecipeStore.NotRemovedReason(there.Count)));
            }
            foreach (var id in there) Changed?.Invoke(id);
            return new RecipeDelete(deleted, freed, failures.Count == 0 ? null : DeleteProblems(failures));
        }, ct);
    }

    internal static string ChangeProblem(string reason) => $"Could not change the recipe: {reason}";

    internal static string DeleteProblem(int count, string reason) => $"Could not delete {RecipeList.Count(count)}: {reason}";

    /// <summary>
    /// One sentence per reason, each with the number of recipes that have it, the open files first, joined by a blank (review
    /// round 3 of #49): "Could not delete 1 recipe: a file of it is open in another program. Try again in a moment. Could not
    /// delete 2 recipes: they could not be removed from disk. Try again in a moment."
    /// </summary>
    private static string DeleteProblems(IReadOnlyList<string> failures) =>
        string.Join(" ", failures
            .GroupBy(f => f)
            .OrderBy(g => g.Key == RecipeStore.HeldReason(1) ? 0 : 1)
            .Select(g => DeleteProblem(g.Count(), ReasonFor(g.Key, g.Count()))));

    /// <summary>The store's reason for one recipe, said for <paramref name="count"/>.</summary>
    private static string ReasonFor(string reason, int count) =>
        reason == RecipeStore.HeldReason(1) ? RecipeStore.HeldReason(count)
        : reason == RecipeStore.NotRemovedReason(1) ? RecipeStore.NotRemovedReason(count)
        : reason;

    /// <summary>What a write to the store can meet: a locked file (antivirus, backup), no access, a newer version's file.</summary>
    private static bool IsStoreFailure(Exception ex) => ex is IOException or UnauthorizedAccessException or InvalidOperationException;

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
