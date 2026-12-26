using System.Globalization;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using Microsoft.Extensions.Logging.Abstractions;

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
/// a look that began earlier takes none back that was saved meanwhile. And it owns the deleting (#79), for the same two reasons.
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

    /// <summary>
    /// Moves these files to the Recycle Bin, one after the other; nothing is ever deleted for good. Only what is in <see cref="Current"/>
    /// when its turn comes, and never a folder. When this returns, <see cref="Current"/> is without the files that went, and
    /// <see cref="Changed"/> was raised once for all of them; a look at the folders begins, which nobody waits for. A star and an NSFW mark
    /// are taken back right after their file went, before the next one is tried: whatever is said of the next file of that name later stays.
    /// Neither failing is an error. Asks the disk on the caller's thread.
    /// </summary>
    /// <param name="paths">Full paths, as the files are listed.</param>
    /// <param name="done">How many of them are done, moved or not; after each.</param>
    /// <param name="toBin">
    /// Told of each file: true right before the Recycle Bin is asked to take it, and false when it did not. So whoever listens knows at every
    /// moment which files the bin has from this call; one that merely leaves the list meanwhile is not among them. On any thread.
    /// </param>
    /// <param name="ct">Stops before the next file. That is no error: what was moved stays moved, and the answer is about what was tried.</param>
    /// <returns>
    /// The files that could not be moved. They are still there and still listed. One that was gone already is not among them: the look
    /// takes it out.
    /// </returns>
    Task<IReadOnlyList<string>> DeleteAsync(
        IReadOnlyList<string> paths, IProgress<int>? done = null, Action<string, bool>? toBin = null, CancellationToken ct = default);
}

/// <inheritdoc />
public sealed class GalleryList : IGalleryList
{
    private readonly IStudioSettingsStore _settings;
    private readonly IRecycleBin _bin;
    private readonly IGalleryMarks _marks;
    private readonly ILogger _log;
    private readonly Func<IReadOnlyList<string>, GalleryRead> _read;
    private readonly Func<string, GalleryFavorites.Loaded> _readFavorites;
    private readonly Func<string, IReadOnlyCollection<string>, bool, IReadOnlySet<string>> _setFavorites;

    private readonly Lock _gate = new();
    private GalleryListState _current = new(GalleryStatus.NotRead, [], 0, 0, [], 0, null);

    // One look at a time, and at most one after it: a look that already began may miss what its caller just changed.
    private TaskCompletionSource<GalleryListState>? _running;
    private TaskCompletionSource<GalleryListState>? _next;

    // The folders the last look read. Only the look itself uses it, and there is one at a time.
    private IReadOnlyList<string> _lastRead = [];

    // What the last look could not read, as far as the log has said it; null: nothing, or the log said that all can be read. Only the look
    // itself uses it.
    private (IReadOnlySet<string> Folders, int Inside)? _saidUnread;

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

    // How many looks have begun to list the folders, and for each file that was moved to the Recycle Bin that number at the moment it was
    // gone: a look that had begun by then may still have seen it. Under the lock.
    private int _listings;
    private readonly Dictionary<string, int> _moved = new(StringComparer.OrdinalIgnoreCase);

    public GalleryList(
        IStudioSettingsStore settings, GalleryFolderChanges folders, IRecycleBin bin, IGalleryMarks marks, ILogger<GalleryList>? logger = null)
        : this(settings, folders, bin, marks, paths => GalleryFiles.Read(paths), logger: logger)
    {
    }

    /// <param name="read">How the folders are read. Tests hold it, or let it fail.</param>
    /// <param name="readFavorites">How a folder's favorites are read; null: from its file. Tests count it.</param>
    /// <param name="setFavorites">How they are changed; null: <see cref="GalleryFavorites.Set(string, IReadOnlyCollection{string}, bool)"/>. Tests count it.</param>
    internal GalleryList(
        IStudioSettingsStore settings, GalleryFolderChanges folders, IRecycleBin bin, IGalleryMarks marks,
        Func<IReadOnlyList<string>, GalleryRead> read, Func<string, GalleryFavorites.Loaded>? readFavorites = null,
        Func<string, IReadOnlyCollection<string>, bool, IReadOnlySet<string>>? setFavorites = null, ILogger<GalleryList>? logger = null)
    {
        _log = logger ?? NullLogger<GalleryList>.Instance;
        _settings = settings;
        _bin = bin;
        _marks = marks;
        _read = read;
        _readFavorites = readFavorites ?? GalleryFavorites.Load;
        _setFavorites = setFavorites ?? GalleryFavorites.Set;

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
                    var names = _setFavorites(folder.Key, [.. folder.Select(p => Path.GetFileName(p))], favorite);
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

    public async Task<IReadOnlyList<string>> DeleteAsync(
        IReadOnlyList<string> paths, IProgress<int>? done = null, Action<string, bool>? toBin = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var step = _log.Step("Moving files to the Recycle Bin", LogText.List(paths));
        var (moved, refusals) = (0, new List<string>());
        var marked = await MarkedAsync(paths, ct);
        var left = new List<string>();
        var (isTried, isMoved, isChanged, count) = (false, false, false, 0);
        IReadOnlyList<GalleryFile>? files = null;
        HashSet<string> listed = [];
        foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (ct.IsCancellationRequested) break;

            // Asked again for each file: a long deletion outlives a look at the folders.
            if (Current.Files is var now && !ReferenceEquals(now, files))
            {
                files = now;
                listed = now.Select(f => f.Media.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            }

            if (listed.Contains(path))
            {
                isTried = true;
                var (hasStar, hasMark) = (Current.Favorites.Contains(path), marked.Contains(path));
                toBin?.Invoke(path, true);
                var refusal = await MoveAsync(path);
                if (refusal is null)
                {
                    isMoved = true;
                    moved++;

                    // It leaves the list in the same step: without its mark it would count as a file nobody has checked, which SFW mode shows.
                    if (hasStar || hasMark) isChanged |= await TakeOutAsync(hasStar ? path : null);
                    if (hasMark) await TakeMarkBackAsync(path);
                }
                else
                {
                    toBin?.Invoke(path, false);
                    if (!IsGone(path)) left.Add(path);
                    refusals.Add($"{path}: {refusal}");
                }
            }

            done?.Report(++count);
        }

        if (isMoved) isChanged |= await TakeOutAsync(starOf: null);
        if (isChanged) RaiseChanged();
        if (isTried) _ = RefreshAsync(CancellationToken.None);

        var counts = $"{paths.Count} asked, {moved} taken, {refusals.Count} refused";
        if (ct.IsCancellationRequested) step.Stopped(counts, LogText.List(refusals));
        else step.Done(counts, LogText.List(refusals), refusals.Count > 0 ? LogLevel.Warning : LogLevel.Information);
        return left;
    }

    /// <summary>A path that is a folder by now is left alone, with everything in it.</summary>
    /// <returns>Null: it is in the Recycle Bin. Else the file is where it was, and this says why, for the log.</returns>
    private async Task<string?> MoveAsync(string path)
    {
        try
        {
            if (Directory.Exists(path)) return "a folder has this name now";
            if (!await _bin.MoveAsync(path, CancellationToken.None)) return IsGone(path) ? "it was gone already" : "the Recycle Bin did not take it";
        }
        catch (Exception ex)
        {
            // Nobody knows what became of it: "not moved" is the safe thing to say, and the look says what is true.
            return ex.Message;
        }

        lock (_gate) _moved[path] = _listings;
        return null;
    }

    /// <summary>Its folder is there and the file is not: somebody else was quicker. Not true when the folder, or its drive, is away.</summary>
    private static bool IsGone(string path)
    {
        try
        {
            _ = File.GetAttributes(path);
            return false;
        }
        catch (Exception ex)
        {
            return ex is FileNotFoundException;
        }
    }

    /// <summary>Which of these have a mark, asked once for a whole deletion. None when the library cannot be asked: then none can be taken back.</summary>
    private async Task<IReadOnlySet<string>> MarkedAsync(IReadOnlyList<string> paths, CancellationToken ct)
    {
        var marked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (paths.Count == 0 || ct.IsCancellationRequested) return marked;

        try
        {
            var marks = (await _marks.GetAsync(ct)).Marks;
            marked.UnionWith(paths.Where(marks.ContainsKey));
        }
        catch (Exception)
        {
            // Not open, not readable, or the user stopped, which the caller sees next.
        }

        return marked;
    }

    /// <summary>Takes what was moved out of <see cref="Current"/>, without a word: that comes at the end of the deletion.</summary>
    /// <param name="starOf">A moved file whose star goes in the same turn; null: none. A star that stays behind goes with the next change in its folder.</param>
    /// <returns>Whether <see cref="Current"/> is another one now.</returns>
    private async Task<bool> TakeOutAsync(string? starOf)
    {
        await _turn.WaitAsync(CancellationToken.None);
        try
        {
            if (starOf is not null)
            {
                var folder = Path.GetDirectoryName(starOf) ?? "";
                try
                {
                    _favorites[folder] = new KnownFavorites(_setFavorites(folder, [Path.GetFileName(starOf)], false), null);
                }
                catch (Exception)
                {
                    // The file is in the Recycle Bin all the same.
                }
            }

            return Replace(WithoutMoved(Current));
        }
        finally
        {
            _turn.Release();
        }
    }

    private async Task TakeMarkBackAsync(string path)
    {
        try
        {
            await _marks.SetMarkAsync([path], null, CancellationToken.None);
        }
        catch (Exception)
        {
            // Known limit: it would count for a later file of the same name.
        }
    }

    /// <summary>
    /// The state less what was moved to the Recycle Bin and may still be in it. With the turn, so whatever is moved from now on is taken
    /// out of <see cref="Current"/> after this.
    /// </summary>
    /// <param name="listing">Of a look's own state: which look it was, counted as they begin to list the folders.</param>
    private GalleryListState WithoutMoved(GalleryListState state, int listing = 0)
    {
        List<GalleryFile> files;
        lock (_gate)
        {
            // This look, and every later one, saw the folder without them. One of that name now is another file.
            foreach (var path in _moved.Where(m => m.Value < listing).Select(m => m.Key).ToList()) _moved.Remove(path);
            if (_moved.Count == 0) return state;

            files = [.. state.Files.Where(f => !_moved.ContainsKey(f.Media.Path))];
        }

        if (files.Count == state.Files.Count) return state;

        var videos = files.Count(f => f.Media.IsVideo);
        return state with { Files = files, Pictures = files.Count - videos, Videos = videos };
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
        var step = _log.Step("Looking at the gallery folders");
        var (state, lists, listing, error, cause) = await ReadAsync();
        await _turn.WaitAsync();
        try
        {
            try
            {
                if (error is null) ReadFavorites(lists);
            }
            catch (Exception ex)
            {
                (state, error, cause) = (null, ex.Message, ex);
            }

            if (state is null) step.Failed(cause, LogText.List([error!, .. _lastRead]));
            else step.Done(ResultOf(state), LogText.List([.. _lastRead, .. state.NotReachable.Select(f => $"Not read: {f}")]));
            if (state is not null) SayUnread(state);

            // The files of the last good look stay after one that failed: it says nothing about them.
            return Replace(state is null ? Current with { Error = error } : WithoutMoved(state, listing));
        }
        finally
        {
            _turn.Release();
        }
    }

    private static string ResultOf(GalleryListState state) => state.Status == GalleryStatus.NoFolders
        ? "no folder is set"
        : string.Join(", ", LogText.Count(state.Pictures, "picture", "pictures"), LogText.Count(state.Videos, "video", "videos"),
            $"{LogText.Count(state.NotReachable.Count + state.FoldersNotRead, "folder", "folders")} not read");

    /// <summary>
    /// A warning with the gallery folders that could not be read (#107), once for what is new: every focus of the window is a look, and
    /// one each would fill the console.
    /// </summary>
    private void SayUnread(GalleryListState state)
    {
        if (state.NotReachable.Count == 0 && state.FoldersNotRead == 0)
        {
            // "Switched on" and "now", not "again": the folder may have come back, or the user removed it or switched it off (the note's
            // button leads there). With no folder set there is nothing to read, and nothing is said.
            if (_saidUnread is not null && state.Status != GalleryStatus.NoFolders)
                _log.Info("Every gallery folder that is switched on can be read now.");
            _saidUnread = null;
            return;
        }

        // Fewer than before is no warning (review round 1): whoever removes dead folders one by one would see the footer's count climb
        // with every step that makes it better. The look's own line has the number and the names each time.
        var isWorse = _saidUnread is not { } said || state.FoldersNotRead > said.Inside || !state.NotReachable.All(said.Folders.Contains);
        _saidUnread = (state.NotReachable.ToHashSet(StringComparer.OrdinalIgnoreCase), state.FoldersNotRead);
        if (isWorse) _log.Warning(UnreadTextOf(state), LogText.List(state.NotReachable));
    }

    private static string UnreadTextOf(GalleryListState state) => string.Join(" ", new[]
    {
        state.NotReachable.Count > 0 ? $"{LogText.Count(state.NotReachable.Count, "gallery folder", "gallery folders")} could not be read." : null,
        state.FoldersNotRead > 0 ? $"{LogText.Count(state.FoldersNotRead, "folder", "folders")} inside the gallery folders could not be read." : null
    }.OfType<string>());

    /// <summary>Lists the folders. Never throws.</summary>
    /// <returns>Without its favorites what was found, or why the look failed as a whole.</returns>
    private async Task<(GalleryListState? State, IReadOnlyList<GalleryFavoriteList> Lists, int Listing, string? Error, Exception? Cause)> ReadAsync()
    {
        var listing = 0;
        try
        {
            var load = await _settings.LoadAsync();
            var folders = load.Settings.Imported.GalleryFolders;

            // A settings file that cannot be read loads as an empty one: "no folder is set" would be wrong, and the tiles
            // would go for it.
            if (load.WasReset && folders is null)
                return (null, [], listing, "Studio's settings could not be read, so the gallery folders are not known.", null);

            var paths = (folders ?? []).Where(f => f.Enabled && !string.IsNullOrWhiteSpace(f.Path)).Select(f => f.Path).ToList();
            var isSame = AreSame(paths, _lastRead);
            _lastRead = paths;
            if (paths.Count == 0) return (new GalleryListState(GalleryStatus.NoFolders, [], 0, 0, [], 0, null), [], listing, null, null);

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

            lock (_gate) listing = ++_listings;
            var read = _read(paths);
            return (new GalleryListState(
                read.NotReachable.Count == paths.Count ? GalleryStatus.NoneReachable : GalleryStatus.Ready,
                read.Files, read.Pictures, read.Videos, read.NotReachable, read.FoldersNotRead, null), read.FavoriteLists, listing, null, null);
        }
        catch (Exception ex)
        {
            return (null, [], listing, ex.Message, ex);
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
