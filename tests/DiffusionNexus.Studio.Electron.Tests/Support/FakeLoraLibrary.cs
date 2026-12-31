using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Data.Library;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>
/// An in-memory library: the test sets the cards and the missing files. It counts the card reads and how many ran at
/// once, and a test can hold a read open (<see cref="Gate"/>) to send events while it runs. For the missing-files page
/// it holds the check, the list and the removal with gates the test completes.
/// </summary>
internal sealed class FakeLoraLibrary : ILoraLibrary
{
    private int _running;

    public event Action? CardsChanged;

    /// <summary>How many handlers listen to <see cref="CardsChanged"/>.</summary>
    public int CardsChangedListeners => CardsChanged?.GetInvocationList().Length ?? 0;

    /// <summary>As the real library after a check or a cleanup; the fake's own check and removal raise it when they end.</summary>
    public void RaiseCardsChanged() => CardsChanged?.Invoke();

    public IReadOnlyList<LoraCard> Cards { get; set; } = [];

    /// <summary>When set, every card read throws it.</summary>
    public Exception? CardsError { get; set; }

    /// <summary>When set, a card read waits for it before it answers.</summary>
    public Task? Gate { get; set; }

    public int CardReads { get; private set; }

    public int MaxConcurrentCardReads { get; private set; }

    /// <summary>Every call that reads or writes the library, the missing-files page's included.</summary>
    public int Calls => CardReads + VerifyCalls + MissingListReads + RemoveCalls.Count;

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

    /// <summary>
    /// Holds and answers detail reads per card key. A held read ignores its token on purpose: a test can let a read
    /// the page already gave up on finish late, and check that it changes nothing.
    /// </summary>
    public async Task<LoraDetail?> GetDetailAsync(LoraCard card, CancellationToken ct = default)
    {
        DetailReads.Add(card.Key);
        DetailModelIds.Add(card.ModelIds);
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

    /// <summary>The model rows each detail read was asked with, in order (review round 1 of #45).</summary>
    public List<IReadOnlyList<int>> DetailModelIds { get; } = [];

    /// <summary>The token of each card's last read.</summary>
    public Dictionary<string, CancellationToken> DetailTokens { get; } = new(StringComparer.Ordinal);

    public Task<PictureSource?> GetPictureSourceAsync(int imageId, CancellationToken ct = default) => Task.FromResult<PictureSource?>(null);

    // ---------- downloads ----------

    /// <summary>Every LoRA handed to <see cref="AddDownloadedAsync"/>, in order.</summary>
    public List<LoraToAdd> Added { get; } = [];

    /// <summary>When set, every add throws it and adds nothing (the library is still opening, say).</summary>
    public Exception? AddError { get; set; }

    /// <summary>What <see cref="GetInstalledAsync"/> answers.</summary>
    public InstalledLoras Installed { get; set; } = InstalledLoras.None;

    /// <summary>Every LoRA of the user's own, in order.</summary>
    public List<OwnLora> Own { get; } = [];

    /// <summary>One is taken when this has ended.</summary>
    public Task BeforeOwn { get; set; } = Task.CompletedTask;

    public List<CancellationToken> OwnTokens { get; } = [];

    public Action? OnOwn { get; set; }

    public async Task AddOwnAsync(OwnLora lora, CancellationToken ct = default)
    {
        OwnTokens.Add(ct);
        OnOwn?.Invoke();
        if (AddError is not null)
            throw AddError;

        Own.Add(lora);
        await BeforeOwn;
        RaiseCardsChanged();
    }

    public Task AddDownloadedAsync(LoraToAdd lora, CancellationToken ct = default)
    {
        if (AddError is not null)
            return Task.FromException(AddError);

        Added.Add(lora);
        RaiseCardsChanged();
        return Task.CompletedTask;
    }

    /// <summary>When set, <see cref="GetInstalledAsync"/> throws it (the library is still opening, or could not be opened).</summary>
    public Exception? InstalledError { get; set; }

    /// <summary>When set, <see cref="GetInstalledAsync"/> waits for it first.</summary>
    public Task? InstalledGate { get; set; }

    /// <summary>The next reads throw these, one each, before <see cref="InstalledError"/> and <see cref="Installed"/> apply.</summary>
    public Queue<Exception> InstalledErrorsFirst { get; } = new();

    private int _installedReads;

    public int InstalledReads => Volatile.Read(ref _installedReads);

    public async Task<InstalledLoras> GetInstalledAsync(CancellationToken ct = default)
    {
        Interlocked.Increment(ref _installedReads);
        if (InstalledGate is { } gate)
            await gate;

        lock (InstalledErrorsFirst)
        {
            if (InstalledErrorsFirst.TryDequeue(out var first))
                throw first;
        }

        return InstalledError is { } error ? throw error : Installed;
    }

    // ---------- the copies of the cards' pictures (#51): every picture has one ----------

    public Task<IReadOnlyList<PictureWithoutCopy>> GetCardPicturesWithoutCopyAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<PictureWithoutCopy>>([]);

    public Task<bool> SavePictureCopyAsync(
        PictureWithoutCopy picture, ReadOnlyMemory<byte> bytes, PreviewPictureType type, CancellationToken ct = default) => Task.FromResult(true);

    public Task NotePictureCopyFailedAsync(PictureWithoutCopy picture, string failure, CancellationToken ct = default) => Task.CompletedTask;

    // ---------- the missing-files list (both pages) and the missing-files page ----------

    /// <summary>What the missing-files list answers; the LoRA Viewer's note counts it too.</summary>
    public IReadOnlyList<MissingFile> MissingFiles { get; set; } = [];

    /// <summary>
    /// When set, a check waits for it. The check's token cancels it, as the real check stops at its next file; a test
    /// makes it with <see cref="TaskCreationOptions.RunContinuationsAsynchronously"/>, so nothing runs inside its call.
    /// </summary>
    public TaskCompletionSource? VerifyGate { get; set; }

    /// <summary>When set, every check throws it (after the gate).</summary>
    public Exception? VerifyError { get; set; }

    public int VerifyCalls { get; private set; }

    /// <summary>The progress and the token of the last check, so the test can report and see it cancelled.</summary>
    public IProgress<(int Done, int Total)>? VerifyProgress { get; private set; }

    public CancellationToken VerifyToken { get; private set; }

    /// <summary>The task the last check returned: the page's continuation is queued once it completes.</summary>
    public Task? LastVerify { get; private set; }

    /// <summary>When set, a list read waits for it.</summary>
    public TaskCompletionSource? MissingListGate { get; set; }

    /// <summary>When set, every list read throws it (after the gate).</summary>
    public Exception? MissingListError { get; set; }

    public int MissingListReads { get; private set; }

    /// <summary>When set, a removal waits for it.</summary>
    public TaskCompletionSource? RemoveGate { get; set; }

    /// <summary>When set, every removal throws it (after the gate).</summary>
    public Exception? RemoveError { get; set; }

    /// <summary>What a removal answers.</summary>
    public RemoveResult RemoveAnswer { get; set; } = new(0, 0, 0);

    /// <summary>The file IDs of each removal, in order.</summary>
    public List<int[]> RemoveCalls { get; } = [];

    /// <summary>The token of each removal.</summary>
    public List<CancellationToken> RemoveTokens { get; } = [];

    /// <summary>The task the last removal returned.</summary>
    public Task? LastRemove { get; private set; }

    public Task VerifyFilesAsync(IProgress<(int Done, int Total)>? progress, CancellationToken ct = default)
    {
        VerifyCalls++;
        VerifyProgress = progress;
        VerifyToken = ct;
        return LastVerify = RunVerifyAsync(VerifyGate, ct);
    }

    private async Task RunVerifyAsync(TaskCompletionSource? gate, CancellationToken ct)
    {
        try
        {
            if (gate is not null)
            {
                using (ct.Register(() => gate.TrySetCanceled(ct)))
                    await gate.Task;
            }

            if (VerifyError is not null)
                throw VerifyError;
        }
        finally
        {
            RaiseCardsChanged();
        }
    }

    public async Task<IReadOnlyList<MissingFile>> GetMissingFilesAsync(CancellationToken ct = default)
    {
        MissingListReads++;
        if (MissingListGate is { } gate)
            await gate.Task;

        if (MissingListError is not null)
            throw MissingListError;

        return MissingFiles;
    }

    public Task<RemoveResult> RemoveMissingFilesAsync(IReadOnlyCollection<int> fileIds, CancellationToken ct = default)
    {
        RemoveCalls.Add([.. fileIds]);
        RemoveTokens.Add(ct);
        var removal = RunRemoveAsync(RemoveGate);
        LastRemove = removal;
        return removal;
    }

    private async Task<RemoveResult> RunRemoveAsync(TaskCompletionSource? gate)
    {
        try
        {
            if (gate is not null)
                await gate.Task;

            if (RemoveError is not null)
                throw RemoveError;

            return RemoveAnswer;
        }
        finally
        {
            RaiseCardsChanged();
        }
    }
}
