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

    /// <summary>How many handlers listen.</summary>
    public int Listeners => Changed?.GetInvocationList().Length ?? 0;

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

    /// <summary>The saved copy: from <see cref="Saved"/>, else from the store's list (<see cref="Put"/>), as the real one reads both from one store.</summary>
    public Task<CivitaiImageRecipe?> SavedAsync(long imageId, CancellationToken ct = default)
    {
        SavedReads.Add(imageId);
        return Task.FromResult(Saved.GetValueOrDefault(imageId) ?? Stored.FirstOrDefault(r => r.ImageId == imageId)?.Saved?.Recipe);
    }

    public async Task<CivitaiImageRecipe> RetryFailedAsync(CivitaiImageRecipe recipe, CancellationToken ct = default)
    {
        Retries.Add(recipe);
        if (RetryGate is { } gate)
            await gate.Task;

        return RetryAnswer?.Invoke(recipe) ?? recipe;
    }

    public string? PictureFile(long imageId) => Pictures.GetValueOrDefault(imageId);

    // ---------- the list, keep and delete (#49) ----------

    private readonly object _gate = new();
    private readonly List<StoredRecipe> _stored = [];
    private int _listCalls;

    /// <summary>How many times the store was read.</summary>
    public int ListCalls => Volatile.Read(ref _listCalls);

    /// <summary>When set, a read of the store waits for it.</summary>
    public TaskCompletionSource? ListGate { get; set; }

    public int Starts { get; private set; }

    public List<(long[] Ids, bool Kept)> KeptCalls { get; } = [];

    public List<long[]> DeleteCalls { get; } = [];

    /// <summary>Recipes whose file another program holds: keep and delete fail for them, the others are done.</summary>
    public HashSet<long> Locked { get; } = [];

    /// <summary>The stored recipes as the store holds them now.</summary>
    public IReadOnlyList<StoredRecipe> Stored
    {
        get { lock (_gate) return [.. _stored]; }
    }

    /// <summary>Puts a recipe into the store (replacing one with its id) without telling anyone.</summary>
    public void Put(StoredRecipe recipe)
    {
        lock (_gate)
        {
            _stored.RemoveAll(r => r.ImageId == recipe.ImageId);
            _stored.Add(recipe);
        }
    }

    /// <summary>Changes a recipe's Kept flag in the store, as another click would, and raises Changed.</summary>
    public void SetKeptNow(long imageId, bool kept)
    {
        lock (_gate)
        {
            var i = _stored.FindIndex(r => r.ImageId == imageId);
            _stored[i] = _stored[i] with { Saved = _stored[i].Saved! with { Kept = kept } };
        }
        RaiseChanged(imageId);
    }

    public Task StartAsync(CancellationToken ct = default)
    {
        Starts++;
        return Task.CompletedTask;
    }

    public bool IsBringingOldRecipesOver { get; private set; }

    public event Action? BringingOldRecipesOverChanged;

    /// <summary>How many handlers listen to <see cref="BringingOldRecipesOverChanged"/>.</summary>
    public int BringingOverListeners => BringingOldRecipesOverChanged?.GetInvocationList().Length ?? 0;

    /// <summary>
    /// The old app's recipes start or stop coming over, as the real start says it: the flag first, then the event.
    /// <paramref name="say"/> false stops in between (the moment the flag is down and its event not raised yet).
    /// </summary>
    public void SetBringingOver(bool running, bool say = true)
    {
        IsBringingOldRecipesOver = running;
        if (say)
            BringingOldRecipesOverChanged?.Invoke();
    }

    /// <summary>When set, a read of the store fails with it (after its gate).</summary>
    public Exception? ListFails { get; set; }

    public async Task<IReadOnlyList<StoredRecipe>> ListAsync(CancellationToken ct = default)
    {
        Interlocked.Increment(ref _listCalls);
        if (ListGate is { } gate)
            await gate.Task;

        if (ListFails is { } failure)
            throw failure;

        return Stored;
    }

    public Task<RecipeChange> SetKeptAsync(IReadOnlyCollection<long> imageIds, bool kept, CancellationToken ct = default)
    {
        int done = 0, newer = 0;
        string? problem = null;
        var changed = new List<long>();
        lock (_gate)
        {
            KeptCalls.Add(([.. imageIds], kept));
            foreach (var id in imageIds)
            {
                var i = _stored.FindIndex(r => r.ImageId == id);
                if (i < 0) continue;
                if (_stored[i].IsNewerFormat) { newer++; continue; }
                if (_stored[i].Saved is not { } saved || saved.Kept == kept) continue;
                if (Locked.Contains(id))
                {
                    problem ??= $"Could not change the recipe: The process cannot access the file '{id}\\recipe.json' because it is being used by another process.";
                    continue;
                }
                _stored[i] = _stored[i] with { Saved = saved with { Kept = kept } };
                done++;
                changed.Add(id);
            }
        }
        foreach (var id in changed) RaiseChanged(id);
        return Task.FromResult(new RecipeChange(done, newer, problem));
    }

    /// <summary>When set, a delete throws it (a failure the service did not foresee).</summary>
    public Exception? DeleteThrows { get; set; }

    public Task<RecipeDelete> DeleteAsync(IReadOnlyCollection<long> imageIds, CancellationToken ct = default)
    {
        if (DeleteThrows is { } thrown)
            return Task.FromException<RecipeDelete>(thrown);

        int deleted = 0, failed = 0;
        long freed = 0;
        var gone = new List<long>();
        lock (_gate)
        {
            DeleteCalls.Add([.. imageIds]);
            foreach (var id in imageIds)
            {
                var i = _stored.FindIndex(r => r.ImageId == id);
                if (i < 0) continue;
                if (Locked.Contains(id)) { failed++; continue; }
                freed += _stored[i].SizeBytes;
                _stored.RemoveAt(i);
                deleted++;
                gone.Add(id);
            }
        }
        foreach (var id in gone) RaiseChanged(id);
        return Task.FromResult(new RecipeDelete(deleted, freed,
            failed == 0 ? null : $"Could not delete {(failed == 1 ? "1 recipe" : $"{failed} recipes")}: The file is in use."));
    }
}
