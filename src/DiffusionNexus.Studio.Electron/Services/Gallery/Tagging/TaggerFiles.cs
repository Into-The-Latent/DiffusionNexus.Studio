using System.Security.Cryptography;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Downloads;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;

/// <summary>The tagger's files are not there, and why, in a sentence for the page that names no file.</summary>
public sealed class TaggerNotThereException(string sentence) : Exception(sentence);

/// <summary>Where the tagger's two files lie. Both have the size and the hash they must have.</summary>
public sealed record TaggerPaths(string Model, string Words);

/// <summary>Finds the tagger's files, or has them fetched (#82). An interface so the run's tests need neither files nor a queue.</summary>
public interface ITaggerFiles
{
    /// <summary>
    /// How many bytes would have to be fetched first; 0 when the files are there. By their sizes alone, so a page can ask: the hashes are looked at
    /// when they are needed.
    /// </summary>
    long BytesToFetch();

    /// <summary>
    /// Looks at the files and hands what is missing or damaged to the download queue, then waits for it. Throws <see cref="TaggerNotThereException"/>
    /// when the queue does not bring them. When <paramref name="ct"/> ends the wait, what is still being fetched is paused, unless somebody else waits for it.
    /// </summary>
    /// <param name="progress">Bytes that are there, and all of them, while something is fetched.</param>
    Task<TaggerPaths> GetAsync(Action<long, long> progress, CancellationToken ct);
}

/// <inheritdoc />
internal sealed class TaggerFiles : ITaggerFiles
{
    internal const string Cancelled = "The download of the picture tagger was cancelled.";
    internal const string Paused = "The download of the picture tagger is paused. Continue it, or start again.";
    internal const string AllPaused = "All downloads are paused. Continue them, then start again.";
    internal const string Failed = "The picture tagger could not be downloaded. The Downloads panel says why.";
    internal const string Held = "The picture tagger's files cannot be read right now. Another program may hold them. Try again; the console says which file.";
    internal const string Damaged = "The picture tagger was downloaded, but its files are not what they should be.";

    private readonly IDownloads _downloads;
    private readonly string _folder;
    private readonly IReadOnlyList<TaggerFile> _files;
    private readonly ILogger _log;

    // How many wait for the downloads: the Gallery and the check of a dataset may at the same time (#141).
    private readonly Lock _gate = new();
    private int _waiting;

    public TaggerFiles(IDownloads downloads, ILogger<TaggerFiles>? logger = null)
        : this(downloads, Path.Combine(StudioPaths.ToolModelsFolder, "tagger"), TaggerModel.Model, TaggerModel.Words, logger)
    {
    }

    internal TaggerFiles(IDownloads downloads, string folder, TaggerFile model, TaggerFile words, ILogger<TaggerFiles>? logger = null) =>
        (_downloads, _folder, _files, _log) = (downloads, folder, [model, words], logger ?? NullLogger<TaggerFiles>.Instance);

    public long BytesToFetch() => _files.Where(f => !Places(f).Any(p => HasItsSize(p, f) != false)).Sum(f => f.Size);

    public async Task<TaggerPaths> GetAsync(Action<long, long> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(progress);

        // The list of downloads knows where the files went.
        await _downloads.StartAsync(ct);

        var paths = await FindAsync(ct);
        if (paths.Contains(null))
        {
            await FetchAsync([.. _files.Where((_, i) => paths[i] is null)], progress, ct);
            paths = await FindAsync(ct);
            if (paths.Contains(null)) throw new TaggerNotThereException(Damaged);
        }

        return new TaggerPaths(paths[0]!, paths[1]!);
    }

    // Where the queue says it put it: a name may have got a suffix. Else in its folder, under its own name or with a suffix: "Clear list" takes the
    // job, not the file.
    private IEnumerable<string> Places(TaggerFile file) =>
        _downloads.Current.Jobs
            .Where(j => j.Request.Key == file.Key && j.State == DownloadState.Done && j.FinalPath is not null)
            .Select(j => j.FinalPath!)
            .Append(Path.Combine(_folder, file.Name))
            .Concat(WithSuffix(file))
            .Distinct(StringComparer.OrdinalIgnoreCase);

    private string[] WithSuffix(TaggerFile file)
    {
        try
        {
            return Directory.GetFiles(_folder, $"{Path.GetFileNameWithoutExtension(file.Name)}_*{Path.GetExtension(file.Name)}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // There is no such folder before the first download.
            return [];
        }
    }

    /// <summary>
    /// The first place that holds the very file; null: none does. Throws when a file that may be it cannot be read right now and no other place has it:
    /// that is no reason to fetch 361 MB again.
    /// </summary>
    private async Task<string?> PlaceOfAsync(TaggerFile file, CancellationToken ct)
    {
        var isHeld = false;
        foreach (var place in Places(file))
        {
            var answer = await IsItAsync(place, file, ct);
            if (answer == Answer.Yes) return place;
            isHeld |= answer == Answer.NotNow;
        }

        return isHeld ? throw new TaggerNotThereException(Held) : null;
    }

    /// <summary>
    /// False too when its folder or its drive cannot be asked: Windows' answer is then that there is no such file. Null in the one case that it is there and
    /// its size cannot be had.
    /// </summary>
    private static bool? HasItsSize(string path, TaggerFile file)
    {
        try
        {
            var there = new FileInfo(path);
            return there.Exists && there.Length == file.Size;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private enum Answer
    {
        /// <summary>It is the file: size and hash.</summary>
        Yes,

        /// <summary>There is none, or another one.</summary>
        No,

        /// <summary>Nobody can say: it cannot be read right now.</summary>
        NotNow
    }

    private async Task<string?[]> FindAsync(CancellationToken ct)
    {
        var step = _log.Step("Looking at the tagger's files", _folder);
        try
        {
            var paths = new string?[_files.Count];
            for (var i = 0; i < _files.Count; i++) paths[i] = await PlaceOfAsync(_files[i], ct);

            var missing = paths.Count(p => p is null);
            step.Done(missing == 0 ? "they are there" : $"{missing} of {_files.Count} missing", LogText.List(paths.OfType<string>()));
            return paths;
        }
        catch (Exception ex) when (ex is OperationCanceledException or TaggerNotThereException)
        {
            step.Stopped();
            throw;
        }
        catch (Exception ex)
        {
            step.Failed(ex);
            throw;
        }
    }

    private async Task<Answer> IsItAsync(string path, TaggerFile file, CancellationToken ct)
    {
        try
        {
            if (HasItsSize(path, file) == false) return Answer.No;

            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1 << 20, FileOptions.SequentialScan | FileOptions.Asynchronous);
            if (Convert.ToHexString(await SHA256.HashDataAsync(stream, ct)).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase)) return Answer.Yes;

            _log.Warning("A file of the tagger is damaged.", path);
            return Answer.No;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // It went between the two questions.
            return Answer.No;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning("A file of the tagger cannot be read right now.", path, ex);
            return Answer.NotNow;
        }
    }

    private async Task FetchAsync(IReadOnlyList<TaggerFile> missing, Action<long, long> progress, CancellationToken ct)
    {
        var step = _log.Step("Fetching the tagger", LogText.List(missing.Select(f => f.Name)), startLevel: LogLevel.Information);

        // Not disposed: an event that is on its way may still come, and it holds nothing that has to be released.
        var news = new SemaphoreSlim(0);
        void Wake()
        {
            // Two at once are one too many at most, and cost a look.
            if (news.CurrentCount == 0) news.Release();
        }

        _downloads.Changed += Wake;
        _downloads.Progressed += Wake;
        Guid[] ids = [];

        // However this ended: when nobody waits for them any more they are paused, and the next start continues them. The queue leaves alone what is done,
        // failed or gone. Both in one lock: two who give up at once would each take the other for one who still waits, and one who begins to wait right now
        // asks for them after they were paused.
        var isWaiting = true;
        void Leave(bool withPause)
        {
            using var _ = _gate.EnterScope();
            if (!isWaiting) return;

            isWaiting = false;
            if (--_waiting > 0 || !withPause) return;
            foreach (var id in ids)
            {
                try
                {
                    _downloads.Pause(id);
                }
                catch (Exception ex)
                {
                    // Why the run ended is what has to be told, not this.
                    _log.Warning("A download of the tagger could not be paused.", exception: ex);
                }
            }
        }

        lock (_gate) _waiting++;
        try
        {
            var jobs = await _downloads.AddAsync([.. missing.Select(f => f.Request(_folder))], ct);
            ids = [.. jobs.Select(j => j.Id)];

            // One he paused, or that this class paused when a run was stopped: he has just asked for it again. Every one is told, because a transfer
            // that is still ending after a pause says that it runs. The queue leaves alone what waits, runs or is done.
            foreach (var id in ids) _downloads.Resume(id);

            var arrived = new bool[ids.Length];
            while (!await IsDoneAsync(ids, missing, arrived, progress, ct)) await news.WaitAsync(ct);
            step.Done();
        }
        catch (TaggerNotThereException ex)
        {
            // Why a transfer failed is the queue's own line. That it was paused or cancelled there is no fault.
            Leave(withPause: true);
            step.Stopped();
            _log.Warning("The tagger did not arrive.", ex.Message);
            throw;
        }
        catch (OperationCanceledException)
        {
            Leave(withPause: true);
            step.Stopped();
            throw;
        }
        catch (Exception ex)
        {
            Leave(withPause: true);
            step.Failed(ex);
            throw;
        }
        finally
        {
            Leave(withPause: false);
            _downloads.Changed -= Wake;
            _downloads.Progressed -= Wake;
        }
    }

    /// <param name="arrived">Which of them left the list and were found in the folder: looked at once, a hash of 361 MB each time.</param>
    private async Task<bool> IsDoneAsync(Guid[] ids, IReadOnlyList<TaggerFile> missing, bool[] arrived, Action<long, long> progress, CancellationToken ct)
    {
        var now = _downloads.Current;
        long there = 0;
        var isDone = true;
        for (var i = 0; i < ids.Length; i++)
        {
            var job = now.Jobs.FirstOrDefault(j => j.Id == ids[i]);
            if (job is null)
            {
                // Out of the list: "Clear list" after it had arrived, or it was cancelled. Its file knows.
                if (!arrived[i] && await PlaceOfAsync(missing[i], ct) is null) throw new TaggerNotThereException(Cancelled);
                arrived[i] = true;
                there += missing[i].Size;
                continue;
            }

            switch (job.State)
            {
                case DownloadState.Failed: throw new TaggerNotThereException(Failed);
                case DownloadState.Paused: throw new TaggerNotThereException(now.AllPaused ? AllPaused : Paused);
                case DownloadState.Queued when now.AllPaused: throw new TaggerNotThereException(AllPaused);
                case DownloadState.Done:
                    there += missing[i].Size;
                    break;
                default:
                    there += Math.Min(job.BytesDone, missing[i].Size);
                    isDone = false;
                    break;
            }
        }

        progress(there, missing.Sum(f => f.Size));
        return isDone;
    }
}
