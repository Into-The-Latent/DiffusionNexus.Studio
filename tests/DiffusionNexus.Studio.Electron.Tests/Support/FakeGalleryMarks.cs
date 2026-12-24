using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Data.Library;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>The gallery's ratings and marks in memory (#75). A mark is saved and announced as the real one does it, off the caller's thread.</summary>
internal sealed class FakeGalleryMarks : IGalleryMarks
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, GalleryCheck> _checks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> _marks = new(StringComparer.OrdinalIgnoreCase);

    public event Action? Changed;

    public int Listeners => Changed?.GetInvocationList().Length ?? 0;

    /// <summary>The next reads throw it.</summary>
    public Exception? ReadError { get; set; }

    /// <summary>The next marks throw it, and nothing changes.</summary>
    public Exception? SaveError { get; set; }

    /// <summary>When set, a read waits for it before it answers with what was known when it was asked.</summary>
    public Task? ReadGate { get; set; }

    /// <summary>When set, a save waits for it before anything changes.</summary>
    public Task? SaveGate { get; set; }

    /// <summary>When set, each save waits for one release of it before anything changes, or before it fails.</summary>
    public SemaphoreSlim? SaveHold { get; set; }

    /// <summary>When set, a read of tags waits for it before it answers with those there were when it was asked.</summary>
    public Task? TagGate { get; set; }

    /// <summary>
    /// When set, a read of all tags waits for it before it answers with those there were when it was asked. Its errors are <see cref="AllTagsError"/>'s.
    /// </summary>
    public Task? AllTagsGate { get; set; }

    /// <summary>The next reads of all tags throw it.</summary>
    public Exception? AllTagsError { get; set; }

    /// <summary>What each read of all tags asked for: the number after which it wants them.</summary>
    public int[] AllTagsReads
    {
        get
        {
            lock (_gate) return [.. _allTagsReads];
        }
    }

    private readonly List<int> _allTagsReads = [];

    // The number each stored rating has, as the table gives it: one that is stored again gets a new one.
    private readonly Dictionary<string, int> _numbers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _words = new(StringComparer.Ordinal);
    private int _lastNumber;

    /// <summary>The tags by path; a path without any has none. <see cref="RateWith"/> sets them together with the rating.</summary>
    public Dictionary<string, IReadOnlyList<GalleryTag>> Tags { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int Reads => Volatile.Read(ref _reads);

    private int _reads;

    public int TagReads => Volatile.Read(ref _tagReads);

    private int _tagReads;

    /// <summary>How many calls asked for a mark, also those that still wait or failed.</summary>
    public int SavesStarted => Volatile.Read(ref _savesStarted);

    private int _savesStarted;

    /// <summary>Every call that asked for a mark, in the order they were saved.</summary>
    public List<(string[] Paths, bool? IsNsfw)> Saved { get; } = [];

    /// <summary>A rating of the file at <paramref name="path"/> as it is on the disk now. Tell the listeners with <see cref="RaiseChanged"/>.</summary>
    public void Rate(string path, string label)
    {
        var file = new FileInfo(path);
        lock (_gate)
        {
            _checks[path] = new GalleryCheck(label, 0.9, file.Length, file.LastWriteTimeUtc, true);
            _numbers[path] = ++_lastNumber;
        }
    }

    /// <summary>A rating as <see cref="Rate"/> makes it, with these tags.</summary>
    public void RateWith(string path, string label, params string[] tags)
    {
        lock (_gate) Tags[path] = [.. tags.Select(t => new GalleryTag(t, 0.9))];
        Rate(path, label);
    }

    public async Task<GalleryTagsRead> GetTagsAfterAsync(int afterCheckId, CancellationToken ct = default)
    {
        GalleryTagsRead read;
        lock (_gate)
        {
            _allTagsReads.Add(afterCheckId);
            var files = _numbers.Where(n => n.Value > afterCheckId).OrderBy(n => n.Value)
                .Select(n => new GalleryTaggedFile(n.Key, _checks[n.Key].FileSize, _checks[n.Key].FileLastWriteUtc, [.. (Tags.GetValueOrDefault(n.Key) ?? []).Select(t => NumberOf(t.Name)).Order()])).ToList();
            read = new GalleryTagsRead(files, _words.ToDictionary(w => w.Value, w => w.Key), Math.Max(afterCheckId, _lastNumber));
        }

        var error = AllTagsError;
        if (AllTagsGate is { } gate) await gate.WaitAsync(ct);
        return error is null ? read : throw error;

        int NumberOf(string word)
        {
            if (!_words.TryGetValue(word, out var number)) _words.Add(word, number = _words.Count + 1);
            return number;
        }
    }

    public void Unrate(string path)
    {
        lock (_gate)
        {
            _checks.Remove(path);
            _numbers.Remove(path);
        }
    }

    public void Mark(string path, bool isNsfw)
    {
        lock (_gate) _marks[path] = isNsfw;
    }

    public void RaiseChanged() => Changed?.Invoke();

    public async Task<GalleryKnowledge> GetAsync(CancellationToken ct = default)
    {
        Interlocked.Increment(ref _reads);
        GalleryKnowledge known;
        lock (_gate)
        {
            known = new GalleryKnowledge(
                new Dictionary<string, GalleryCheck>(_checks, StringComparer.OrdinalIgnoreCase), new Dictionary<string, bool>(_marks, StringComparer.OrdinalIgnoreCase));
        }

        var error = ReadError;
        if (ReadGate is { } gate) await gate.WaitAsync(ct);
        return error is null ? known : throw error;
    }

    public async Task SetMarkAsync(IReadOnlyCollection<string> paths, bool? isNsfw, CancellationToken ct = default)
    {
        Interlocked.Increment(ref _savesStarted);
        if (SaveGate is { } gate) await gate;
        if (SaveHold is { } hold) await hold.WaitAsync(ct);
        if (SaveError is { } error) throw error;

        var isChanged = false;
        lock (_gate)
        {
            Saved.Add(([.. paths], isNsfw));
            foreach (var path in paths)
            {
                bool? before = _marks.TryGetValue(path, out var mark) ? mark : null;
                isChanged |= before != isNsfw;
                if (isNsfw is { } value) _marks[path] = value;
                else _marks.Remove(path);
            }
        }

        // As the real one: a mark that was there already is no news.
        if (isChanged) RaiseChanged();
    }

    /// <summary>The next batches of checks throw it, and nothing changes.</summary>
    public Exception? CheckSaveError { get; set; }

    /// <summary>When set, a batch of checks waits for one release of it before anything changes, or before it fails.</summary>
    public SemaphoreSlim? CheckSaveHold { get; set; }

    /// <summary>Every batch of checks that was saved, in its order.</summary>
    public List<PictureCheck[]> SavedChecks { get; } = [];

    /// <summary>The paths of all checks that were saved, in their order.</summary>
    public string[] SavedCheckPaths
    {
        get
        {
            lock (_gate) return [.. SavedChecks.SelectMany(b => b).Select(c => c.Path)];
        }
    }

    public async Task SaveChecksAsync(IReadOnlyCollection<PictureCheck> checks, CancellationToken ct = default)
    {
        if (CheckSaveHold is { } hold) await hold.WaitAsync(ct);
        ct.ThrowIfCancellationRequested();
        if (CheckSaveError is { } error) throw error;

        lock (_gate)
        {
            SavedChecks.Add([.. checks]);
            foreach (var check in checks)
            {
                _checks[check.Path] = new GalleryCheck(check.Said.RatingLabel, check.Said.RatingScore, check.FileSize, check.FileLastWriteUtc, true);
                Tags[check.Path] = check.Said.Tags;
                _numbers[check.Path] = ++_lastNumber;
            }
        }

        RaiseChanged();
    }

    public async Task<IReadOnlyList<GalleryTag>> GetTagsAsync(string path, CancellationToken ct = default)
    {
        var tags = Tags.GetValueOrDefault(path) ?? [];
        Interlocked.Increment(ref _tagReads);
        if (TagGate is { } gate) await gate.WaitAsync(ct);
        return ReadError is { } error ? throw error : tags;
    }
}
