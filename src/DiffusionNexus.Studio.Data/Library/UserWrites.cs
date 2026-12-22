namespace DiffusionNexus.Studio.Data.Library;

/// <summary>
/// Lets the user's own write go before the next batch of an import (#75). An import takes the database's write lock again the
/// moment it gave it back, while SQLite's callers ask for it only every 150 ms: a mark waited up to 13 seconds for a gap. So a
/// write says that it is waiting, and the import leaves the gap to it. One for the whole app.
/// </summary>
/// <remarks>Only writes of this process are counted; the lock itself keeps all of them apart, as always.</remarks>
internal sealed class UserWrites(TimeProvider? time = null)
{
    private static readonly TimeSpan LookAgain = TimeSpan.FromMilliseconds(20);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private int _waiting;

    /// <summary>How long an import waits in one gap at most: a write that hangs must never stop it.</summary>
    internal TimeSpan Limit { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How many writes of the user wait for the lock or hold it.</summary>
    internal int Waiting => Volatile.Read(ref _waiting);

    /// <summary>Called before the write asks for the lock; dispose the answer when its transaction has ended, whatever became of it.</summary>
    public IDisposable Begin()
    {
        Interlocked.Increment(ref _waiting);
        return new Turn(this);
    }

    /// <summary>For an import, before each batch and with no transaction open: returns when no write of the user waits, or after <see cref="Limit"/>.</summary>
    public async Task LetThemGoFirstAsync(CancellationToken ct)
    {
        var since = _time.GetTimestamp();
        while (Waiting > 0 && _time.GetElapsedTime(since) < Limit)
            await Task.Delay(LookAgain, _time, ct);
    }

    private sealed class Turn(UserWrites owner) : IDisposable
    {
        private int _ended;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _ended, 1) == 0) Interlocked.Decrement(ref owner._waiting);
        }
    }
}
