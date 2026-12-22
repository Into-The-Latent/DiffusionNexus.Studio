using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Electron.Services.Datasets;

namespace DiffusionNexus.Studio.Electron.Services.Gallery;

/// <summary>What the Gallery shows, replaced as one value: the list's state and one item per file, in its order.</summary>
public sealed record GalleryView(GalleryListState State, IReadOnlyList<GalleryItem> Items);

/// <summary>
/// The Gallery page's state in one window (#74, scoped): the layout, the selection and the items. It lives as long as the
/// window, so leaving the page and coming back finds everything as it was. The files come from the one
/// <see cref="IGalleryList"/>; an unchanged file keeps its item.
/// </summary>
public sealed class GallerySession(
    IGalleryList list, IStudioSettingsStore settings, DatasetMediaKeys keys, DatasetPreviews previews) : IDisposable
{
    private readonly Lock _gate = new();

    // By path, the way the list tells files apart.
    private Dictionary<string, GalleryItem> _items = new(StringComparer.OrdinalIgnoreCase);
    private GalleryView? _view;
    private Task? _start;
    private volatile bool _disposed;
    private volatile string? _layoutProblem;
    private bool _layoutChosen;
    private int _layoutSaves;

    // Eight files at a time, however many calls overlap while the user scrolls: a disk gains nothing from more.
    private readonly ParallelOptions _reads = new()
    {
        MaxDegreeOfParallelism = 8,
        TaskScheduler = new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, 8).ConcurrentScheduler
    };

    /// <summary>The page's selection; it outlives the page, so coming back finds it.</summary>
    public SelectionModel<GalleryItem> Selection { get; } = new();

    /// <summary>What the page shows; null until the settings told the layout, so the tiles are never seen one way and then the other.</summary>
    public GalleryView? View => Volatile.Read(ref _view);

    public bool IsReading => list.IsReading;

    public GalleryLayout Layout { get; private set; }

    /// <summary>Why the layout chosen last could not be saved; null when it was.</summary>
    public string? LayoutProblem => _layoutProblem;

    /// <summary><see cref="StartAsync"/> was called.</summary>
    public bool IsStarted => _start is not null;

    /// <summary>Something above changed. Raised on any thread.</summary>
    public event Action? Changed;

    /// <summary>
    /// The first visit in this window: the layout is read, and the files when nobody read them yet. Later calls get the first
    /// call's task. On the window's own thread, as <see cref="SetLayoutAsync"/>.
    /// </summary>
    public Task StartAsync() => _start ??= RunStartAsync();

    private async Task RunStartAsync()
    {
        try
        {
            var layout = (await settings.LoadAsync()).Settings.GalleryLayout;
            if (!_layoutChosen) Layout = layout;
        }
        catch (Exception)
        {
            // The default layout. That the settings cannot be read is said by the list, which needs the folders from them.
        }

        if (_disposed) return;

        list.Changed += OnListChanged;
        OnListChanged();
        if (list.Current.Status == GalleryStatus.NotRead) await RefreshAsync();
    }

    /// <summary>Looks at the folders again.</summary>
    public Task RefreshAsync() => list.RefreshAsync();

    /// <summary>The choice counts at once and for this session, also when it cannot be saved: then <see cref="LayoutProblem"/> says why.</summary>
    public async Task SetLayoutAsync(GalleryLayout layout)
    {
        _layoutChosen = true;
        if (Layout == layout) return;

        Layout = layout;
        var save = ++_layoutSaves;
        string? problem = null;
        try
        {
            await settings.SaveGalleryLayoutAsync(layout, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            problem = ex.Message;
        }

        // The last choice is the one that counts.
        if (save != _layoutSaves || problem == _layoutProblem) return;

        _layoutProblem = problem;
        Raise();
    }

    /// <summary>Reads the sizes of the pictures whose size is not known yet, off the caller's thread.</summary>
    public async Task PrepareAsync(IReadOnlyList<GalleryItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var unknown = items.Where(i => !i.SizeKnown).ToList();
        if (unknown.Count == 0) return;

        await Task.Run(() => Parallel.ForEachAsync(unknown, _reads, (item, _) =>
        {
            item.ReadSize(previews);
            return ValueTask.CompletedTask;
        }));
    }

    // On any thread. The items are made here and not in a render: there are tens of thousands.
    private void OnListChanged()
    {
        lock (_gate)
        {
            if (_disposed) return;

            var state = list.Current;
            if (_view is null || !ReferenceEquals(_view.State, state)) Volatile.Write(ref _view, new GalleryView(state, ItemsOf(state)));
        }

        Raise();
    }

    private IReadOnlyList<GalleryItem> ItemsOf(GalleryListState state)
    {
        if (_view is { } before && ReferenceEquals(before.State.Files, state.Files)) return before.Items;

        var items = new List<GalleryItem>(state.Files.Count);
        var byPath = new Dictionary<string, GalleryItem>(state.Files.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var file in state.Files)
        {
            var item = _items.TryGetValue(file.Media.Path, out var known) && known.File == file ? known : new GalleryItem(file, keys);
            if (byPath.TryAdd(file.Media.Path, item)) items.Add(item);
        }

        _items = byPath;
        return items;
    }

    private void Raise()
    {
        if (!_disposed) Changed?.Invoke();
    }

    public void Dispose()
    {
        lock (_gate) _disposed = true;
        list.Changed -= OnListChanged;
    }
}
