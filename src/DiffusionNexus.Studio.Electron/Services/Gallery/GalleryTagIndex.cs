using System.Collections.Frozen;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Electron.Services.Gallery;

public enum GalleryTagsStatus
{
    /// <summary>They are read for the first time, or nobody has asked for them yet.</summary>
    Reading,

    Known,

    /// <summary>The last try to read them failed. What was read before is kept for the next one, and nobody may rely on it until then.</summary>
    Unreadable,

    /// <summary>Studio's library opens, or could not be opened.</summary>
    LibraryNotOpen
}

/// <summary>
/// The tags of every picture that was ever checked, as of one moment (#83). Never changed: another state is another value. It says nothing
/// about whether a file is still the one that was checked: that is <see cref="GalleryItem.Check"/>, and only with that very rating do its tags count.
/// </summary>
/// <param name="Version">Rises with every read that brought something.</param>
public sealed record GalleryTagsKnown(GalleryTagsStatus Status, int Version)
{
    public static GalleryTagsKnown Nothing { get; } = new(GalleryTagsStatus.Reading, 0);

    // By path, the way the list tells files apart.
    internal IReadOnlyDictionary<string, GalleryTaggedFile> Files { get; init; } = FrozenDictionary<string, GalleryTaggedFile>.Empty;

    internal IReadOnlyDictionary<int, string> Names { get; init; } = FrozenDictionary<int, string>.Empty;

    internal IReadOnlyDictionary<string, int> Numbers { get; init; } = FrozenDictionary<string, int>.Empty;

    /// <summary>
    /// The tags of this rating of the file at this path, ascending. None while another one's are held: the library is followed a moment later than
    /// the ratings may be (review round 1).
    /// </summary>
    public ReadOnlySpan<int> TagsOf(string path, GalleryCheck check) => Files.TryGetValue(path, out var file) && file.AreOf(check) ? file.TagIds : [];

    /// <summary>The number of the tag of this very name; null: no picture ever had it.</summary>
    public int? NumberOf(string name) => Numbers.TryGetValue(name, out var number) ? number : null;

    /// <summary>What was known, and what a further read brought.</summary>
    internal GalleryTagsKnown And(GalleryTagsRead read)
    {
        if (read.Files.Count == 0) return Status == GalleryTagsStatus.Known ? this : this with { Status = GalleryTagsStatus.Known };

        // Copied: a view may be made of the old one right now. For 30,000 files that is about a millisecond.
        var files = new Dictionary<string, GalleryTaggedFile>(Files, StringComparer.OrdinalIgnoreCase);
        foreach (var file in read.Files) files[file.Path] = file;
        return this with
        {
            Status = GalleryTagsStatus.Known,
            Version = Version + 1,
            Files = files,
            Names = read.Names,
            Numbers = read.Names.ToDictionary(n => n.Value, n => n.Key, StringComparer.Ordinal)
        };
    }
}

/// <summary>
/// The tags of all files, in memory and one for the whole app (#83): a mark and a switch of the content mode make the Gallery's view new at
/// once, and must not ask the library. Nothing is read until somebody asks; from then on it follows the library until Studio ends.
/// </summary>
public interface IGalleryTagIndex
{
    /// <summary>What is known. Any thread.</summary>
    GalleryTagsKnown Current { get; }

    /// <summary><see cref="Current"/> is another one. Raised on any thread.</summary>
    event Action? Changed;

    /// <summary>
    /// Somebody needs the tags: they are read in the background, unless they are known. After a failure this is also the way to try again.
    /// Never throws, and waits for nothing.
    /// </summary>
    void Ask();
}

/// <inheritdoc />
internal sealed class GalleryTagIndex(IGalleryMarks marks, IStudioDatabase database, ILogger<GalleryTagIndex>? logger = null) : IGalleryTagIndex, IDisposable
{
    private const string ReadingText = "Reading the gallery's tags";

    private readonly ILogger _log = logger ?? NullLogger<GalleryTagIndex>.Instance;
    private readonly Lock _gate = new();

    // Never disposed: it holds nothing (no timer), and a read may still look at it.
    private readonly CancellationTokenSource _life = new();

    private GalleryTagsKnown _current = GalleryTagsKnown.Nothing;

    // One read at a time, and at most one after it, however many changes arrive meanwhile. Under the lock.
    private bool _isFollowing;
    private bool _isReading;
    private bool _readAgain;
    private bool _isDisposed;

    // The newest rating that was read; null: none was read yet. Only the one read that runs touches these two.
    private int? _lastCheckId;
    private bool _isFailing;

    public GalleryTagsKnown Current => Volatile.Read(ref _current);

    public event Action? Changed;

    /// <summary>For the tests: how many windows listen. This lives as long as the app, and they do not.</summary>
    internal int Listeners => Changed?.GetInvocationList().Length ?? 0;

    public void Ask()
    {
        lock (_gate)
        {
            if (_isDisposed) return;

            // Before the first read begins: what is saved from now on is either in it or announced.
            if (!_isFollowing)
            {
                _isFollowing = true;
                marks.Changed += Read;
                database.Changed += Read;
            }
            else if (_isReading || _current.Status == GalleryTagsStatus.Known)
            {
                // Known, it follows by itself; and a read that runs is the one that is asked for.
                return;
            }
        }

        Read();
    }

    // On any thread: something was saved, the library's status changed, or somebody asked.
    private void Read()
    {
        lock (_gate)
        {
            if (_isDisposed) return;
            if (_isReading)
            {
                _readAgain = true;
                return;
            }

            _isReading = true;
        }

        _ = Task.Run(ReadAsync);
    }

    private async Task ReadAsync()
    {
        while (true)
        {
            var next = await NextAsync();
            bool isChanged, again;
            lock (_gate)
            {
                if (_isDisposed) return;

                isChanged = next != _current;
                if (isChanged) Volatile.Write(ref _current, next);
                again = _readAgain;
                (_isReading, _readAgain) = (again, false);
            }

            if (isChanged) RaiseChanged();
            if (!again) return;
        }
    }

    /// <summary>What is known after one more read, which brings only what came since the last. Never throws.</summary>
    private async Task<GalleryTagsKnown> NextAsync()
    {
        var before = _current;
        if (database.Status != DatabaseStatus.Ready) return before with { Status = GalleryTagsStatus.LibraryNotOpen };

        // Not once more for every try while it fails: the warning has said it.
        var first = _lastCheckId is null && !_isFailing ? _log.Step(ReadingText) : null;
        try
        {
            var read = await marks.GetTagsAfterAsync(_lastCheckId ?? 0, _life.Token);
            var known = before.And(read);
            _lastCheckId = read.LastCheckId;

            var tags = read.Files.Sum(f => f.TagIds.Length);
            var brought = $"{LogText.Count(tags, "tag", "tags")} of {LogText.Count(read.Files.Count, "picture", "pictures")}";
            if (first is not null) first.Done($"{brought}, {LogText.Count(known.Names.Count, "word", "words")}");
            else if (_isFailing) _log.Info($"The gallery's tags can be read again: {brought}");
            else if (read.Files.Count > 0) _log.Debug($"New tags in the gallery: {brought}");
            _isFailing = false;
            return known;
        }
        catch (OperationCanceledException) when (_life.IsCancellationRequested)
        {
            first?.Stopped();
            return before;
        }
        catch (LibraryNotOpenException)
        {
            // It was closed in this very moment.
            first?.Stopped("the library is not open");
            return before with { Status = GalleryTagsStatus.LibraryNotOpen };
        }
        catch (Exception ex)
        {
            // Whoever began a step ends it, or it looks as if it hung. What went wrong is the warning's to say.
            first?.Stopped("they could not be read");
            if (!_isFailing) _log.Warning("The gallery's tags could not be read. Studio tries again with the next change.", exception: ex);
            _isFailing = true;
            return before with { Status = GalleryTagsStatus.Unreadable };
        }
    }

    private void RaiseChanged()
    {
        foreach (var handler in Changed?.GetInvocationList() ?? [])
        {
            try
            {
                ((Action)handler)();
            }
            catch (Exception ex)
            {
                // The others still hear of it.
                _log.Warning("A window could not follow a change of the gallery's tags.", exception: ex);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate) _isDisposed = true;

        _life.Cancel();
        marks.Changed -= Read;
        database.Changed -= Read;
    }
}
