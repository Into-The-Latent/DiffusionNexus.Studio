using DiffusionNexus.Studio.Core.Logging;

namespace DiffusionNexus.Studio.Electron.Services.Datasets;

/// <summary>
/// The queue in front of Windows for the preview pictures of videos (#93): a few at a time, one call per video however many tiles ask, and
/// nothing is done for a tile that is gone.
/// </summary>
/// <remarks>
/// Nothing can stop a call to Windows. One that takes longer than <see cref="Limit"/> gives its turn to the next video and goes on by itself;
/// what it brings is kept for a later look. Only so many of them may be alive: that alone limits what they cost.
/// </remarks>
internal sealed class VideoReads(ILogger log, TimeProvider clock)
{
    /// <summary>How many videos are read at a time, and how many reads that took too long may still be alive before no new one is started.</summary>
    internal const int AtOnce = 3;

    /// <summary>
    /// How long a tile waits for its video once it is that one's turn. A drive that has to start up may need more than ten seconds, and nothing else
    /// waits for it.
    /// </summary>
    internal static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    private sealed class Work
    {
        public int Waiting;
        public Task<string?> Answer = null!;
    }

    private readonly SemaphoreSlim _turns = new(AtOnce, AtOnce);
    private readonly FirstOfARow _faults = new();

    // Guards the three below.
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Work> _works = [];
    private int _overdue;

    /// <summary>Null: there is no picture, or it takes too long. Throws only when <paramref name="ct"/> says so.</summary>
    /// <param name="key">The video's own. Who asks for one that is asked for already waits for the same read.</param>
    /// <param name="path">For the log.</param>
    /// <param name="make">Asks Windows and keeps the picture. On a thread of its own.</param>
    /// <param name="ct">Whoever asked is gone. When nobody else waits for the video and it is not its turn yet, it is not read at all.</param>
    public async Task<string?> GetAsync(string key, string path, Func<string?> make, CancellationToken ct)
    {
        Work? work;
        lock (_gate)
        {
            if (!_works.TryGetValue(key, out work))
            {
                work = _works[key] = new Work();
                var mine = work;
                work.Answer = Task.Run(() => RunAsync(key, path, mine, make), CancellationToken.None);
            }

            work.Waiting++;
        }

        try
        {
            return await work.Answer.WaitAsync(ct);
        }
        finally
        {
            lock (_gate) work.Waiting--;
        }
    }

    private async Task<string?> RunAsync(string key, string path, Work work, Func<string?> make)
    {
        await _turns.WaitAsync();
        try
        {
            lock (_gate)
            {
                // In one step with the look: whoever asks from now on starts a new one.
                if (work.Waiting == 0 || _overdue >= AtOnce)
                {
                    _works.Remove(key);
                    return null;
                }
            }

            var read = Task.Factory.StartNew(() => Safely(make, path), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            try
            {
                var made = await read.WaitAsync(Limit, clock);
                lock (_gate) _works.Remove(key);
                return made;
            }
            catch (TimeoutException)
            {
                bool isFirst;
                lock (_gate) isFirst = _overdue++ == 0;
                if (isFirst) log.Warning("Making the preview picture of a video takes too long.", path);

                // Until it ends, whoever asks for this video hears at once that there is nothing yet.
                _ = read.ContinueWith(_ =>
                {
                    lock (_gate)
                    {
                        _overdue--;
                        _works.Remove(key);
                    }
                }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
                return null;
            }
        }
        catch (Exception ex)
        {
            // Not even begun, for one because there is no memory for another thread. An entry that stayed would give this answer for good.
            lock (_gate) _works.Remove(key);
            if (_faults.Failed()) log.Warning("The preview picture of a video could not be made.", path, ex);
            return null;
        }
        finally
        {
            _turns.Release();
        }
    }

    private string? Safely(Func<string?> make, string path)
    {
        try
        {
            var made = make();
            if (made is not null) _faults.Worked();
            return made;
        }
        catch (Exception ex)
        {
            // Whatever comes out of Windows, or out of the codec of somebody else, costs only this preview.
            if (_faults.Failed()) log.Warning("The preview picture of a video could not be made.", path, ex);
            return null;
        }
    }
}
