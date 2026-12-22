using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;

namespace DiffusionNexus.Studio.Electron.Services.Gallery;

public enum GalleryStatus
{
    /// <summary>No look has succeeded yet: nothing is known, not even that no folder is set.</summary>
    NotRead,

    /// <summary>The folders that are there were read, also when they hold no picture.</summary>
    Ready,

    /// <summary>No gallery folder is set and switched on.</summary>
    NoFolders,

    /// <summary>Gallery folders are switched on, and none of them can be read.</summary>
    NoneReachable
}

/// <summary>The gallery as it was at the last look. Never changed, only replaced.</summary>
/// <param name="Files">Newest first.</param>
/// <param name="NotReachable">The switched-on folders that were not there, or could not be read, as the settings spell them.</param>
/// <param name="FoldersNotRead">How many folders inside the others could not be read: their pictures are missing in <paramref name="Files"/>.</param>
/// <param name="Error">Why the last look failed as a whole; the rest is then what the last good look found.</param>
public sealed record GalleryListState(
    GalleryStatus Status, IReadOnlyList<GalleryFile> Files, int Pictures, int Videos,
    IReadOnlyList<string> NotReachable, int FoldersNotRead, string? Error);

/// <summary>
/// The one list of the gallery's pictures and videos (#74). The folders are the data: nothing is kept in a database, and
/// nothing is read before somebody asks.
/// </summary>
/// <remarks>All events are raised on any thread: a component marshals to its own dispatcher.</remarks>
public interface IGalleryList
{
    GalleryListState Current { get; }

    /// <summary>A look is under way.</summary>
    bool IsReading { get; }

    /// <summary><see cref="Current"/> or <see cref="IsReading"/> is different. A look that found nothing new leaves <see cref="Current"/> the same instance.</summary>
    event Action? Changed;

    /// <summary>Looks at the folders again. The answer shows everything that was there when this was called. Never throws for the folders.</summary>
    Task<GalleryListState> RefreshAsync(CancellationToken ct = default);
}

/// <inheritdoc />
public sealed class GalleryList : IGalleryList
{
    private readonly IStudioSettingsStore _settings;
    private readonly Func<IReadOnlyList<string>, GalleryRead> _read;

    private readonly Lock _gate = new();
    private GalleryListState _current = new(GalleryStatus.NotRead, [], 0, 0, [], 0, null);

    // One look at a time, and at most one after it: a look that already began may miss what its caller just changed.
    private TaskCompletionSource<GalleryListState>? _running;
    private TaskCompletionSource<GalleryListState>? _next;

    // The folders the last look read. Only the look itself uses it, and there is one at a time.
    private IReadOnlyList<string> _lastRead = [];

    // Whether anybody ever wanted the list: before that, a change of the folders in the settings reads nothing.
    private bool _asked;

    public GalleryList(IStudioSettingsStore settings, GalleryFolderChanges folders)
        : this(settings, folders, paths => GalleryFiles.Read(paths))
    {
    }

    /// <param name="read">How the folders are read. Tests hold it, or let it fail.</param>
    internal GalleryList(IStudioSettingsStore settings, GalleryFolderChanges folders, Func<IReadOnlyList<string>, GalleryRead> read)
    {
        _settings = settings;
        _read = read;

        // Never unsubscribed: both are singletons and live as long as the app.
        folders.Changed += OnFoldersChanged;
    }

    public GalleryListState Current => Volatile.Read(ref _current);

    public bool IsReading
    {
        get { lock (_gate) return _running is not null; }
    }

    public event Action? Changed;

    public Task<GalleryListState> RefreshAsync(CancellationToken ct = default)
    {
        TaskCompletionSource<GalleryListState> look;
        lock (_gate)
        {
            _asked = true;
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

    private void OnFoldersChanged()
    {
        lock (_gate)
        {
            if (!_asked) return;
        }

        _ = RefreshAsync();
    }

    private static TaskCompletionSource<GalleryListState> NewLook() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private async Task RunAsync(TaskCompletionSource<GalleryListState> look)
    {
        RaiseChanged(); // IsReading
        while (true)
        {
            var found = await LookAsync();
            var changed = !Same(found, Current);
            if (changed) Volatile.Write(ref _current, found);

            TaskCompletionSource<GalleryListState>? next;
            lock (_gate)
            {
                next = _running = _next;
                _next = null;
            }

            if (changed || next is null) RaiseChanged();
            look.SetResult(Current);
            if (next is null) return;
            look = next;
        }
    }

    private async Task<GalleryListState> LookAsync()
    {
        try
        {
            var load = await _settings.LoadAsync();
            var folders = load.Settings.Imported.GalleryFolders;

            // A settings file that cannot be read loads as an empty one: "no folder is set" would be wrong, and the tiles
            // would go for it.
            if (load.WasReset && folders is null)
                return Current with { Error = "Studio's settings could not be read, so the gallery folders are not known." };

            var paths = (folders ?? []).Where(f => f.Enabled && !string.IsNullOrWhiteSpace(f.Path)).Select(f => f.Path).ToList();
            var isSame = AreSame(paths, _lastRead);
            _lastRead = paths;
            if (paths.Count == 0) return new GalleryListState(GalleryStatus.NoFolders, [], 0, 0, [], 0, null);

            // Other folders than before: "no folder is set", or that there is nothing in them, is not true of these. A state with
            // files stays; it shows something while the look runs.
            if (!isSame && Current is { Files.Count: 0, Status: not GalleryStatus.NotRead })
            {
                Volatile.Write(ref _current, new GalleryListState(GalleryStatus.NotRead, [], 0, 0, [], 0, null));
                RaiseChanged();
            }

            var read = _read(paths);
            return new GalleryListState(
                read.NotReachable.Count == paths.Count ? GalleryStatus.NoneReachable : GalleryStatus.Ready,
                read.Files, read.Pictures, read.Videos, read.NotReachable, read.FoldersNotRead, null);
        }
        catch (Exception ex)
        {
            // The files of the last good look stay: a look that failed says nothing about them.
            return Current with { Error = ex.Message };
        }
    }

    private static bool AreSame(IReadOnlyList<string> a, IReadOnlyList<string> b) =>
        a.All(x => b.Any(y => FolderPaths.Same(x, y))) && b.All(x => a.Any(y => FolderPaths.Same(x, y)));

    // Records compare their lists by reference, so the lists are compared here; the files themselves compare by value.
    private static bool Same(GalleryListState a, GalleryListState b) =>
        (a.Status, a.Pictures, a.Videos, a.FoldersNotRead, a.Error) == (b.Status, b.Pictures, b.Videos, b.FoldersNotRead, b.Error)
        && a.NotReachable.SequenceEqual(b.NotReachable)
        && (ReferenceEquals(a.Files, b.Files) || (a.Files.Count == b.Files.Count && a.Files.SequenceEqual(b.Files)));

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
