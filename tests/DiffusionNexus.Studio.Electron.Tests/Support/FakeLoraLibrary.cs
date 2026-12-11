using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Data.Library;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>
/// An in-memory library: the test sets the cards and the missing count. It counts the card reads and how many ran at
/// once, and a test can hold a read open (<see cref="Gate"/>) to send events while it runs.
/// </summary>
internal sealed class FakeLoraLibrary : ILoraLibrary
{
    private int _running;

    public IReadOnlyList<LoraCard> Cards { get; set; } = [];

    public int MissingCount { get; set; }

    /// <summary>When set, every card read throws it.</summary>
    public Exception? CardsError { get; set; }

    /// <summary>When set, a card read waits for it before it answers.</summary>
    public Task? Gate { get; set; }

    public int CardReads { get; private set; }

    public int MissingReads { get; private set; }

    public int MaxConcurrentCardReads { get; private set; }

    public int Calls => CardReads + MissingReads;

    public async Task<IReadOnlyList<LoraCard>> GetCardsAsync(CancellationToken ct = default)
    {
        CardReads++;
        var running = Interlocked.Increment(ref _running);
        MaxConcurrentCardReads = Math.Max(MaxConcurrentCardReads, running);
        try
        {
            if (Gate is { } gate)
                await gate;

            if (CardsError is not null)
                throw CardsError;

            return Cards;
        }
        finally
        {
            Interlocked.Decrement(ref _running);
        }
    }

    public Task<int> CountMissingFilesAsync(CancellationToken ct = default)
    {
        MissingReads++;
        return Task.FromResult(MissingCount);
    }

    /// <summary>
    /// Holds and answers detail reads per card key. A held read ignores its token on purpose: a test can let a read
    /// the page already gave up on finish late, and check that it changes nothing.
    /// </summary>
    public async Task<LoraDetail?> GetDetailAsync(LoraCard card, CancellationToken ct = default)
    {
        DetailReads.Add(card.Key);
        DetailTokens[card.Key] = ct;

        if (DetailGates.TryGetValue(card.Key, out var gate))
            await gate.Task;

        if (DetailErrors.TryGetValue(card.Key, out var error))
            throw error;

        return Details.GetValueOrDefault(card.Key);
    }

    /// <summary>The detail of each card, by its key; a card without an entry answers null ("no longer in the library").</summary>
    public Dictionary<string, LoraDetail> Details { get; } = new(StringComparer.Ordinal);

    /// <summary>A read of these cards throws.</summary>
    public Dictionary<string, Exception> DetailErrors { get; } = new(StringComparer.Ordinal);

    /// <summary>A read of these cards waits until the test completes the source.</summary>
    public Dictionary<string, TaskCompletionSource> DetailGates { get; } = new(StringComparer.Ordinal);

    /// <summary>The card keys read, in order.</summary>
    public List<string> DetailReads { get; } = [];

    /// <summary>The token of each card's last read.</summary>
    public Dictionary<string, CancellationToken> DetailTokens { get; } = new(StringComparer.Ordinal);

    public Task<PictureSource?> GetPictureSourceAsync(int imageId, CancellationToken ct = default) => Task.FromResult<PictureSource?>(null);

    public Task VerifyFilesAsync(IProgress<(int Done, int Total)>? progress, CancellationToken ct = default) => Task.CompletedTask;

    public Task<IReadOnlyList<MissingFile>> GetMissingFilesAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<MissingFile>>([]);

    public Task<RemoveResult> RemoveMissingFilesAsync(IReadOnlyCollection<int> fileIds, CancellationToken ct = default) =>
        Task.FromResult(new RemoveResult(0, 0, 0));
}
