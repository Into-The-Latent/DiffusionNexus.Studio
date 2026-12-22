using System.Globalization;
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
    IReadOnlyList<string> NotReachable, int FoldersNotRead, string? Error)
{
    /// <summary>The full paths of the files with a star (#77), without regard to case. The same stars are the same instance.</summary>
    public IReadOnlySet<string> Favorites { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// The one list of the gallery's pictures and videos (#74). The folders are the data: nothing is kept in a database, and
/// nothing is read before somebody asks. It owns the favorites too (#77), reads and writes: so every window shows the same stars, and
/// a look that began earlier takes none back that was saved meanwhile.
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

    /// <summary>
    /// Makes these files favorites, or takes that back, in the <c>.favorites.json</c> of each one's folder. Every folder is tried;
    /// what was saved is in <see cref="Current"/> when this returns, also when it throws. When some could not be saved a look at the
    /// folders begins, which nobody waits for: a file that is gone would fail every further try. Writes on the caller's thread.
    /// </summary>
    /// <param name="paths">Full paths, as the files are listed.</param>
    /// <exception cref="GalleryFileException">Some could not be saved. The message is a sentence for the user.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/>, looked at only before anything is written.</exception>
    Task SetFavoritesAsync(IReadOnlyCollection<string> paths, bool favorite, CancellationToken ct = default);
}

/// <inheritdoc />
public sealed class GalleryList : IGalleryList
{
    private readonly IStudioSettingsStore _settings;
    private readonly Func<IReadOnlyList<string>, GalleryRead> _read;
    private readonly Func<string, GalleryFavorites.Loaded> _readFavorites;

    private readonly Lock _gate = new();
    private GalleryListState _current = new(GalleryStatus.NotRead, [], 0, 0, [], 0, null);

    // One look at a time, and at most one after it: a look that already began may miss what its caller just changed.
    private TaskCompletionSource<GalleryListState>? _running;
    private TaskCompletionSource<GalleryListState>? _next;

    // The folders the last look read. Only the look itself uses it, and there is one at a time.
    private IReadOnlyList<string> _lastRead = [];

    // Whether anybody ever wanted the list: before that, a change of the folders in the settings reads nothing.
    private bool _asked;

    // Whoever has the turn reads or writes favorites files, and nobody else replaces Current. A look has it from before it reads the
    // lists until it has replaced Current, a save from before it reads its file until then: so a look that listed the folders before
    // a star was saved cannot take it back. The folders are listed without it: that takes seconds, the favorites milliseconds.
    private readonly SemaphoreSlim _turn = new(1, 1);

    /// <summary>The favorites of one folder.</summary>
    /// <param name="Seen">
    /// The size and time of the file they are from: with the same ones it is not read again. Null: saved here since the last look
    /// ended, so one that runs now may have listed the folder before, and only the file itself says what is true.
    /// </param>
    private sealed record KnownFavorites(IReadOnlySet<string> Names, (long Length, DateTime LastWriteUtc)? Seen);

    // By folder. Only with the turn.
    private readonly Dictionary<string, KnownFavorites> _favorites = new(StringComparer.OrdinalIgnoreCase);

    public GalleryList(IStudioSettingsStore settings, GalleryFolderChanges folders)
        : this(settings, folders, paths => GalleryFiles.Read(paths))
    {
    }

    /// <param name="read">How the folders are read. Tests hold it, or let it fail.</param>
    /// <param name="readFavorites">How a folder's favorites are read; null: from its file. Tests count it.</param>
    internal GalleryList(
        IStudioSettingsStore settings, GalleryFolderChanges folders, Func<IReadOnlyList<string>, GalleryRead> read,
        Func<string, GalleryFavorites.Loaded>? readFavorites = null)
    {
        _settings = settings;
        _read = read;
        _readFavorites = readFavorites ?? GalleryFavorites.Load;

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

    public async Task SetFavoritesAsync(IReadOnlyCollection<string> paths, bool favorite, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var failed = new List<Exception>();
        bool isChanged;
        await _turn.WaitAsync(ct);
        try
        {
            foreach (var folder in paths.GroupBy(p => Path.GetDirectoryName(p) ?? "", StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var names = GalleryFavorites.Set(folder.Key, [.. folder.Select(p => Path.GetFileName(p))], favorite);
                    _favorites[folder.Key] = new KnownFavorites(names, null);
                }
                catch (Exception ex)
                {
                    failed.Add(ex);
                }
            }

            isChanged = Replace(Current);
        }
        finally
        {
            _turn.Release();
        }

        if (isChanged) RaiseChanged();
        if (failed.Count == 0) return;

        _ = RefreshAsync(CancellationToken.None);
        throw new GalleryFileException(
            failed.Count == 1
                ? $"The favorites could not be saved: {failed[0].Message}"
                : string.Create(CultureInfo.InvariantCulture, $"The favorites of {failed.Count:N0} folders could not be saved. The first reason: {failed[0].Message}"),
            failed[0]);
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
            var changed = await LookAsync();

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

    /// <summary>One look at the folders and their favorites.</summary>
    /// <returns>Whether <see cref="Current"/> is another one now.</returns>
    private async Task<bool> LookAsync()
    {
        var (state, lists, error) = await ReadAsync();
        await _turn.WaitAsync();
        try
        {
            try
            {
                if (error is null) ReadFavorites(lists);
            }
            catch (Exception ex)
            {
                (state, error) = (null, ex.Message);
            }

            // The files of the last good look stay after one that failed: it says nothing about them.
            return Replace(state ?? Current with { Error = error });
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>Lists the folders. Never throws.</summary>
    /// <returns>Without its favorites what was found, or why the look failed as a whole.</returns>
    private async Task<(GalleryListState? State, IReadOnlyList<GalleryFavoriteList> Lists, string? Error)> ReadAsync()
    {
        try
        {
            var load = await _settings.LoadAsync();
            var folders = load.Settings.Imported.GalleryFolders;

            // A settings file that cannot be read loads as an empty one: "no folder is set" would be wrong, and the tiles
            // would go for it.
            if (load.WasReset && folders is null)
                return (null, [], "Studio's settings could not be read, so the gallery folders are not known.");

            var paths = (folders ?? []).Where(f => f.Enabled && !string.IsNullOrWhiteSpace(f.Path)).Select(f => f.Path).ToList();
            var isSame = AreSame(paths, _lastRead);
            _lastRead = paths;
            if (paths.Count == 0) return (new GalleryListState(GalleryStatus.NoFolders, [], 0, 0, [], 0, null), [], null);

            // Other folders than before: "no folder is set", or that there is nothing in them, is not true of these. A state with
            // files stays; it shows something while the look runs.
            if (!isSame && Current is { Files.Count: 0, Status: not GalleryStatus.NotRead })
            {
                await _turn.WaitAsync();
                try
                {
                    Replace(new GalleryListState(GalleryStatus.NotRead, [], 0, 0, [], 0, null));
                }
                finally
                {
                    _turn.Release();
                }

                RaiseChanged();
            }

            var read = _read(paths);
            return (new GalleryListState(
                read.NotReachable.Count == paths.Count ? GalleryStatus.NoneReachable : GalleryStatus.Ready,
                read.Files, read.Pictures, read.Videos, read.NotReachable, read.FoldersNotRead, null), read.FavoriteLists, null);
        }
        catch (Exception ex)
        {
            return (null, [], ex.Message);
        }
    }

    /// <summary>Reads the favorites files that are new or changed since they were read last. With the turn.</summary>
    private void ReadFavorites(IReadOnlyList<GalleryFavoriteList> lists)
    {
        var listed = lists.ToDictionary(l => l.Folder, l => (l.Length, l.LastWriteUtc), StringComparer.OrdinalIgnoreCase);
        foreach (var folder in _favorites.Keys.Union(listed.Keys, StringComparer.OrdinalIgnoreCase).ToList())
        {
            (long, DateTime)? seen = listed.TryGetValue(folder, out var file) ? file : null;
            if (_favorites.TryGetValue(folder, out var known) && known.Seen is not null)
            {
                if (known.Seen == seen) continue;
                if (seen is null)
                {
                    // The file is gone, or the folder is not shown any more.
                    _favorites.Remove(folder);
                    continue;
                }
            }

            var read = _readFavorites(folder);
            if (read.State == GalleryFavorites.FileState.Missing)
            {
                _favorites.Remove(folder);
            }
            else if (read.State != GalleryFavorites.FileState.Unreadable)
            {
                // Saved after this look had listed the folder, there is no size and time for it: the next look, which begins after
                // the save, reads it once more or finds it gone.
                _favorites[folder] = new KnownFavorites(read.Names, seen ?? default((long, DateTime)));
            }

            // One in use keeps what was known of its folder, and the next look tries it again.
        }
    }

    /// <summary>
    /// The one place that replaces <see cref="Current"/>: always with the favorites as they are known now, whatever
    /// <paramref name="state"/> holds. With the turn.
    /// </summary>
    /// <returns>False: it says the same, and <see cref="Current"/> stays the same instance.</returns>
    private bool Replace(GalleryListState state)
    {
        var before = Current;
        var starred = _favorites.SelectMany(f => f.Value.Names.Select(n => Path.Join(f.Key, n))).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // What is equal stays the same instance: with another list of files a window works everything out anew.
        var after = state with
        {
            Favorites = starred.SetEquals(before.Favorites) ? before.Favorites : starred,
            Files = AreSame(state.Files, before.Files) ? before.Files : state.Files
        };
        if (Same(after, before)) return false;

        Volatile.Write(ref _current, after);
        return true;
    }

    private static bool AreSame(IReadOnlyList<string> a, IReadOnlyList<string> b) =>
        a.All(x => b.Any(y => FolderPaths.Same(x, y))) && b.All(x => a.Any(y => FolderPaths.Same(x, y)));

    private static bool AreSame(IReadOnlyList<GalleryFile> a, IReadOnlyList<GalleryFile> b) =>
        ReferenceEquals(a, b) || (a.Count == b.Count && a.SequenceEqual(b));

    // Records compare their lists by reference, so the lists are compared here; the files themselves compare by value.
    private static bool Same(GalleryListState a, GalleryListState b) =>
        (a.Status, a.Pictures, a.Videos, a.FoldersNotRead, a.Error) == (b.Status, b.Pictures, b.Videos, b.FoldersNotRead, b.Error)
        && a.NotReachable.SequenceEqual(b.NotReachable)
        && (ReferenceEquals(a.Favorites, b.Favorites) || a.Favorites.SetEquals(b.Favorites))
        && AreSame(a.Files, b.Files);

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
