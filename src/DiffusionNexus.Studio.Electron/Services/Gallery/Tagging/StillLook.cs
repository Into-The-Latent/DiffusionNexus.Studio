using System.Threading.Channels;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;

/// <summary>
/// Finds out which rated pictures are still (#101): a rating the import brought over is of a picture's first frame alone, and until somebody has
/// looked whether there are others, "safe" does not count (<see cref="GalleryNsfwRules.Counts"/>). One look per rated file; what it found is on the
/// rating. It follows the list of files and the library by itself, from the moment it is made: by the first window that opens the Gallery, never at
/// the start of the app. A singleton.
/// </summary>
public interface IStillLook
{
    /// <summary>
    /// Every rated picture there is right now was looked at when this ends, but for those that cannot be read. Nothing to look at while the files or
    /// the library are not known. Never throws for a file or for the library.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/>: nobody waits any more; the look goes on.</exception>
    Task LookAsync(CancellationToken ct = default);
}

/// <summary>A file as it is on the disk right now, as far as that is known without opening it.</summary>
/// <param name="IsOnThisPc">False: a cloud folder keeps it online only, and whoever opens it downloads it.</param>
internal readonly record struct SeenFile(long Length, DateTime LastWriteUtc, bool IsOnThisPc)
{
    // Windows' "recall on open" and "recall on data access", which .NET has no names for.
    private const FileAttributes OnlineOnly = FileAttributes.Offline | (FileAttributes)0x00040000 | (FileAttributes)0x00400000;

    /// <exception cref="FileNotFoundException">It is gone.</exception>
    public static SeenFile Of(string path)
    {
        var file = new FileInfo(path);
        return file.Exists
            ? new SeenFile(file.Length, file.LastWriteTimeUtc, IsHere(file.Attributes))
            : throw new FileNotFoundException("it is not there any more");
    }

    /// <summary>What a file with these attributes holds is on this PC.</summary>
    internal static bool IsHere(FileAttributes attributes) => (attributes & OnlineOnly) == 0;
}

/// <inheritdoc cref="IStillLook" />
/// <remarks>
/// One pass at a time, and at most one after it, however many changes arrive meanwhile. A pass that notes something changes the library, so one more
/// follows; one that notes nothing changes nothing, so a file that can never be read does not keep it going. After a pass that found nothing to look
/// at, the next ones only ask whether the files and the ratings are still the same.
/// </remarks>
internal sealed class StillLook : IStillLook, IDisposable
{
    /// <summary>What was found is saved when it is this much, or this long after the last save.</summary>
    internal const int BatchSize = 500;

    internal static readonly TimeSpan BatchAge = TimeSpan.FromSeconds(2);

    /// <summary>A look reads a few bytes: four at once keep a slow drive busy, and leave the thread pool to the windows.</summary>
    internal const int LooksAtOnce = 4;

    private readonly IGalleryList _list;
    private readonly IGalleryMarks _marks;
    private readonly IStudioDatabase _database;
    private readonly TimeProvider _clock;
    private readonly ILogger _log;
    private readonly Func<string, PictureKind> _kindOf;
    private readonly Func<string, SeenFile> _seen;

    private readonly Lock _gate = new();

    // Never disposed: it holds nothing (no timer), and a pass may still look at it.
    private readonly CancellationTokenSource _life = new();

    // The pass that runs, and the one that is owed after it: what changes during a pass may be news to it. Under the lock.
    private TaskCompletionSource? _running;
    private TaskCompletionSource? _next;
    private bool _isDisposed;

    // The rest belongs to the one pass that runs.

    // Where each file stands in the list. By the list's files, which stay the same instance until they change.
    private (IReadOnlyList<GalleryFile> Files, Dictionary<string, int> Places)? _places;

    // The files and the ratings nobody has looked at, when the last pass found nothing to look at; null: it did, or it failed. Every focus of the window, every
    // star and every batch of the tagger makes a pass, and reading all ratings for each of them would cost 200 ms with 50,000 (review round 1).
    private (IReadOnlyList<GalleryFile> Files, RatingsNotLookedAt NotLookedAt)? _settled;

    // What the last pass could not look at: the same again is no news.
    private HashSet<string> _notRead = new(StringComparer.OrdinalIgnoreCase);
    private readonly FirstOfARow _reads = new();
    private readonly FirstOfARow _saves = new();

    /// <param name="kindOf">What a file is; null: <see cref="AnimatedPicture.Of"/>. Tests count it, or hold it.</param>
    /// <param name="seen">A file as it is on the disk; null: <see cref="SeenFile.Of"/>. It must not open the file.</param>
    public StillLook(
        IGalleryList list, IGalleryMarks marks, IStudioDatabase database, TimeProvider clock, ILogger<StillLook>? logger = null,
        Func<string, PictureKind>? kindOf = null, Func<string, SeenFile>? seen = null)
    {
        (_list, _marks, _database, _clock) = (list, marks, database, clock);
        _log = logger ?? NullLogger<StillLook>.Instance;
        _kindOf = kindOf ?? AnimatedPicture.Of;
        _seen = seen ?? SeenFile.Of;

        _list.Changed += Follow;
        _marks.Changed += Follow;
        _database.Changed += Follow;

        // What is there already announces nothing.
        if (_list.Current.Status != GalleryStatus.NotRead) Follow();
    }

    public Task LookAsync(CancellationToken ct = default) => Ask().WaitAsync(ct);

    // On any thread.
    private void Follow() => _ = Ask();

    /// <summary>The pass that begins after this call: only that one is sure to know everything there is by now.</summary>
    private Task Ask()
    {
        TaskCompletionSource pass;
        lock (_gate)
        {
            if (_isDisposed) return Task.CompletedTask;
            if (_running is not null) return (_next ??= NewPass()).Task;

            _running = pass = NewPass();
        }

        _ = Task.Run(() => RunAsync(pass));
        return pass.Task;
    }

    private static TaskCompletionSource NewPass() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private async Task RunAsync(TaskCompletionSource? pass)
    {
        while (pass is not null)
        {
            try
            {
                await PassAsync();
            }
            catch (Exception ex)
            {
                // Whoever waits for it must not wait for ever.
                _log.Warning("Looking which rated pictures are still broke off.", exception: ex);
            }

            var ended = pass;
            lock (_gate) (_running, _next, pass) = (_next, null, _next);

            ended.TrySetResult();
        }
    }

    private async Task PassAsync()
    {
        if (_life.IsCancellationRequested || _database.Status != DatabaseStatus.Ready || _list.Current is not { Status: not GalleryStatus.NotRead } state) return;

        var settled = _settled;
        _settled = null;
        RatingsNotLookedAt notLookedAt;
        GalleryKnowledge known;
        try
        {
            // Before the ratings are read: one that is added in between gives other numbers the next time, and is looked at then.
            notLookedAt = await _marks.GetNotLookedAtAsync(_life.Token);
            if (settled is { } last && ReferenceEquals(last.Files, state.Files) && last.NotLookedAt == notLookedAt)
            {
                _reads.Worked();
                _settled = settled;
                return;
            }

            known = await _marks.GetAsync(_life.Token);
            _reads.Worked();
        }
        catch (Exception ex) when (ex is LibraryNotOpenException || _life.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            if (_reads.Failed()) _log.Warning("Studio could not find out which rated pictures are still. It tries again with the next change.", exception: ex);
            return;
        }

        var due = DueOf(state.Files, known);
        if (due.Count > 0)
        {
            await LookAtAsync(due);
            return;
        }

        _notRead.Clear();
        _settled = (state.Files, notLookedAt);
    }

    /// <summary>A listed picture whose rating belongs to it (no rating belongs to a video), and nobody has looked at it.</summary>
    private readonly record struct Due(DatasetMedia Media, GalleryCheck Check);

    /// <summary>In the list's order: what a page shows first is known first.</summary>
    private List<Due> DueOf(IReadOnlyList<GalleryFile> files, GalleryKnowledge known)
    {
        var places = new List<(int Place, GalleryCheck Check)>();
        foreach (var (path, check) in known.Checks)
        {
            if (check.IsStill is null && PlacesOf(files).TryGetValue(path, out var place) && GalleryNsfwRules.Belongs(check, files[place].Media))
                places.Add((place, check));
        }

        return [.. places.OrderBy(p => p.Place).Select(p => new Due(files[p.Place].Media, p.Check))];
    }

    private Dictionary<string, int> PlacesOf(IReadOnlyList<GalleryFile> files)
    {
        if (_places is { } known && ReferenceEquals(known.Files, files)) return known.Places;

        var places = new Dictionary<string, int>(files.Count, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < files.Count; i++) places.TryAdd(files[i].Media.Path, i);

        _places = (files, places);
        return places;
    }

    /// <summary>What was found, or why nothing was. One of the two.</summary>
    private readonly record struct Looked(string Path, StillFound? Found, string? Why);

    private async Task LookAtAsync(List<Due> due)
    {
        var step = _log.Step("Looking which rated pictures are still", LogText.Count(due.Count, "picture", "pictures"), _clock);
        var savedAt = _clock.GetTimestamp();
        var looked = Channel.CreateUnbounded<Looked>(new UnboundedChannelOptions { SingleReader = true });
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
        var looks = LookAtAllAsync(due, looked.Writer, stop.Token);

        var waiting = new List<StillFound>();
        var (still, notStill) = (0, 0);
        var notRead = new List<Looked>();
        Exception? error = null;
        try
        {
            await foreach (var one in looked.Reader.ReadAllAsync(stop.Token))
            {
                if (one.Found is { } found) waiting.Add(found);
                else notRead.Add(one);

                if (waiting.Count >= BatchSize || (waiting.Count > 0 && _clock.GetElapsedTime(savedAt) >= BatchAge)) await SaveAsync();
            }

            if (waiting.Count > 0) await SaveAsync();
        }
        catch (Exception ex)
        {
            error = ex;
        }

        // Nobody takes what they would still find.
        await stop.CancelAsync();
        await looks;

        var result = $"{LibraryText.Number(still)} still, {LibraryText.Number(notStill)} not still, {LibraryText.Number(notRead.Count)} could not be read";
        var detail = LogText.List(notRead.Select(n => $"{n.Path}: {n.Why}"));
        if (error is null)
        {
            // Tried again with every change, and as in vain as the last time: that is of use only to find a fault.
            var isNews = still + notStill > 0 || !notRead.All(n => _notRead.Contains(n.Path));
            _notRead = notRead.Select(n => n.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            step.Done(result, detail, isNews ? LogLevel.Information : LogLevel.Debug);
            return;
        }

        // What was not saved is looked at again by the next pass. A library that refuses for hours is said once.
        var isFault = !_life.IsCancellationRequested && error is not LibraryNotOpenException;
        var isFirst = isFault && _saves.Failed();
        if (isFirst) _log.Warning("Which rated pictures are still could not be saved. Studio tries again with the next change.", exception: error);
        step.Stopped(result, detail, isFault && !isFirst ? LogLevel.Debug : LogLevel.Information);

        async Task SaveAsync()
        {
            await _marks.SetStillAsync(waiting, _life.Token);
            _saves.Worked();
            var stillOnes = waiting.Count(f => f.IsStill);
            (still, notStill) = (still + stillOnes, notStill + waiting.Count - stillOnes);
            waiting.Clear();
            savedAt = _clock.GetTimestamp();
        }
    }

    /// <summary>Never throws. The writer is completed at the end, also of one that was stopped.</summary>
    private async Task LookAtAllAsync(List<Due> due, ChannelWriter<Looked> looked, CancellationToken ct)
    {
        try
        {
            var options = new ParallelOptions { MaxDegreeOfParallelism = LooksAtOnce, CancellationToken = ct };
            await Parallel.ForEachAsync(due, options, (one, _) =>
            {
                looked.TryWrite(LookAt(one));
                return ValueTask.CompletedTask;
            });
        }
        catch (OperationCanceledException)
        {
            // Whoever stopped it knows.
        }
        finally
        {
            looked.TryComplete();
        }
    }

    /// <summary>
    /// The file must be the rated one before the look and after it. What is found is said of the rating, by its own size and time: these may be a
    /// fraction of a second away from the file's (<see cref="GalleryNsfwRules.Belongs"/>).
    /// </summary>
    private Looked LookAt(Due due)
    {
        var (media, check) = due;
        try
        {
            var before = _seen(media.Path);

            // Nobody asked for this look, so it must not download a cloud folder.
            if (!before.IsOnThisPc) return new Looked(media.Path, null, "it is not on this PC");

            if (!GalleryNsfwRules.Belongs(check, media with { Length = before.Length, LastWriteUtc = before.LastWriteUtc }))
                return new Looked(media.Path, null, "it is another file than the one that was listed");

            var kind = _kindOf(media.Path);
            return _seen(media.Path) == before
                ? new Looked(media.Path, new StillFound(media.Path, check.FileSize, check.FileLastWriteUtc, kind == PictureKind.Still), null)
                : new Looked(media.Path, null, "it changed while it was looked at");
        }
        catch (Exception ex)
        {
            return new Looked(media.Path, null, ex.Message);
        }
    }

    /// <summary>Ends a pass that runs, without waiting for it.</summary>
    public void Dispose()
    {
        lock (_gate) _isDisposed = true;

        _list.Changed -= Follow;
        _marks.Changed -= Follow;
        _database.Changed -= Follow;
        _life.Cancel();
    }
}
