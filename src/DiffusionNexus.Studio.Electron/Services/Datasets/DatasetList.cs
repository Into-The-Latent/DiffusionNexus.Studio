using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Settings;

namespace DiffusionNexus.Studio.Electron.Services.Datasets;

/// <summary>The datasets as they were at the last look. Never changed, only replaced.</summary>
/// <param name="Root">The dataset folder of the settings; null when none is set.</param>
/// <param name="RootFound">False when the folder is not there, e.g. on a drive that is off.</param>
/// <param name="Datasets">By name; null before the first look and when the folder cannot be read.</param>
/// <param name="Categories">The names of the categories. A dataset keeps the place of its category in this list.</param>
/// <param name="Error">Why the folder, although there, could not be read.</param>
public sealed record DatasetListState(
    string? Root, bool RootFound, IReadOnlyList<Dataset>? Datasets, IReadOnlyList<string> Categories, string? Error)
{
    /// <summary>False only before the first look: nothing is known yet, not even that no folder is set.</summary>
    public bool IsKnown { get; init; } = true;
}

/// <summary>The one list of datasets: the Datasets page and the search both read it, so they show and count the same.</summary>
public interface IDatasetList
{
    DatasetListState Current { get; }

    /// <summary>Something is different from before. Raised on any thread, never for a look that found nothing new.</summary>
    event Action? Changed;

    /// <summary>Looks at the folders again. The answer shows everything that was there when this was called. Never throws for the folders.</summary>
    Task<DatasetListState> RefreshAsync(CancellationToken ct = default);
}

public sealed class DatasetList(DatasetReader reader, IStudioSettingsStore settings) : IDatasetList
{
    // The old app's, for a Studio without an import.
    private static readonly IReadOnlyList<string> DefaultCategories = ["Character", "Style", "Concept"];

    private readonly Lock _gate = new();
    private DatasetListState _current = new(null, false, null, DefaultCategories, null) { IsKnown = false };

    // One look at a time, and at most one after it: a look that already began may miss what its caller just changed.
    private TaskCompletionSource<DatasetListState>? _running;
    private TaskCompletionSource<DatasetListState>? _next;

    public DatasetListState Current => Volatile.Read(ref _current);

    public event Action? Changed;

    public Task<DatasetListState> RefreshAsync(CancellationToken ct = default)
    {
        TaskCompletionSource<DatasetListState> look;
        lock (_gate)
        {
            if (_running is null)
            {
                look = _running = NewLook();
                _ = Task.Run(() => RunAsync(look), CancellationToken.None);
            }
            else
            {
                look = _next ??= NewLook();
            }
        }

        return look.Task.WaitAsync(ct);
    }

    private static TaskCompletionSource<DatasetListState> NewLook() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private async Task RunAsync(TaskCompletionSource<DatasetListState> look)
    {
        while (true)
        {
            var found = await LookAsync();
            var changed = !Same(found, Current);
            if (changed) Volatile.Write(ref _current, found);

            TaskCompletionSource<DatasetListState>? next;
            lock (_gate)
            {
                next = _running = _next;
                _next = null;
            }

            if (changed) RaiseChanged();
            look.SetResult(Current);
            if (next is null) return;
            look = next;
        }
    }

    private async Task<DatasetListState> LookAsync()
    {
        var categories = DefaultCategories;
        string? root = null;
        try
        {
            var imported = (await settings.LoadAsync()).Settings.Imported;
            if (imported.DatasetCategories is { Count: > 0 } own) categories = [.. own.Select(c => c.Name)];
            if (string.IsNullOrWhiteSpace(imported.DatasetStoragePath)) return new DatasetListState(null, false, null, categories, null);

            root = imported.DatasetStoragePath;
            return new DatasetListState(root, true, reader.ReadAll(root), categories, null);
        }
        catch (DirectoryNotFoundException)
        {
            return new DatasetListState(root, false, null, categories, null);
        }
        catch (Exception ex)
        {
            // A path Windows cannot use, access denied, a network that fails in the middle: the page says what it was.
            return new DatasetListState(root, root is not null && Directory.Exists(root), null, categories, ex.Message);
        }
    }

    // Records compare their lists by reference, so the lists are compared here.
    private static bool Same(DatasetListState a, DatasetListState b) =>
        (a.Root, a.RootFound, a.Error, a.IsKnown) == (b.Root, b.RootFound, b.Error, b.IsKnown)
        && a.Categories.SequenceEqual(b.Categories)
        && (ReferenceEquals(a.Datasets, b.Datasets)
            || (a.Datasets is not null && b.Datasets is not null && a.Datasets.Count == b.Datasets.Count
                && a.Datasets.Zip(b.Datasets).All(p => Same(p.First, p.Second))));

    internal static bool Same(Dataset a, Dataset b) => a.Versions.SequenceEqual(b.Versions) && a with { Versions = b.Versions } == b;

    private void RaiseChanged()
    {
        foreach (var handler in Changed?.GetInvocationList() ?? [])
        {
            try
            {
                ((Action)handler)();
            }
            catch (Exception)
            {
                // The others still hear of it; the component that threw has its own error handling.
            }
        }
    }
}
