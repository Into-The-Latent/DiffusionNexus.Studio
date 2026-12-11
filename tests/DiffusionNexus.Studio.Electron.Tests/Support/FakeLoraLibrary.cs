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

    public Task<LoraDetail?> GetDetailAsync(LoraCard card, CancellationToken ct = default) => Task.FromResult<LoraDetail?>(null);

    public Task<PictureSource?> GetPictureSourceAsync(int imageId, CancellationToken ct = default) => Task.FromResult<PictureSource?>(null);

    public Task VerifyFilesAsync(IProgress<(int Done, int Total)>? progress, CancellationToken ct = default) => Task.CompletedTask;

    public Task<IReadOnlyList<MissingFile>> GetMissingFilesAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<MissingFile>>([]);

    public Task<RemoveResult> RemoveMissingFilesAsync(IReadOnlyCollection<int> fileIds, CancellationToken ct = default) =>
        Task.FromResult(new RemoveResult(0, 0, 0));
}
