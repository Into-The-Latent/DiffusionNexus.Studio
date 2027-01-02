using DiffusionNexus.Studio.Civitai.Training;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>Civitai's trainer, made up (#182): prices like those of the mock-up. Nothing goes anywhere.</summary>
internal sealed class FakeCivitaiTraining : ICivitaiTraining
{
    private readonly Lock _gate = new();
    private readonly List<(TrainingRun Run, BuzzKind Kind)> _asked = [];
    private readonly List<(TrainingRun Run, BuzzKind Kind, TaskCompletionSource<PriceAnswer> Answer, CancellationToken Stop)> _held = [];

    /// <summary>What a price is, by the run and the kind.</summary>
    public Func<TrainingRun, BuzzKind, PriceAnswer> Price { get; set; } = (run, _) => Priced(PriceOf(run));

    public Func<BuzzBalance> Balance { get; set; } = () => new(600, 1200, 3500);

    /// <summary>While it is set nothing is answered before <see cref="AnswerOne"/>.</summary>
    public bool IsHeld { get; set; }

    /// <summary>The balance is not answered before <see cref="AnswerBalance"/>.</summary>
    public void HoldBalance() => _balance = new TaskCompletionSource();

    private TaskCompletionSource? _balance;

    public int BalanceAsked { get; private set; }

    public IReadOnlyList<(TrainingRun Run, BuzzKind Kind)> Asked
    {
        get { lock (_gate) return [.. _asked]; }
    }

    public IReadOnlyList<string> AskedFor => [.. Asked.Select(a => a.Run.Base.Id)];

    /// <summary>What waits for an answer.</summary>
    public IReadOnlyList<(TrainingRun Run, BuzzKind Kind, bool IsStopped)> Held
    {
        get { lock (_gate) return [.. _held.Select(h => (h.Run, h.Kind, h.Stop.IsCancellationRequested))]; }
    }

    public static PriceAnswer Priced(long buzz, bool? isTooLittle = null) => new(PriceState.Priced, buzz, isTooLittle, Status: 200);

    public static long PriceOf(TrainingRun run) => run.Steps * (run.Base.Id switch
    {
        "z-image-turbo" or "klein-9b" => 1000,
        "flux1-dev" => 1900,
        _ => 500,
    }) / 2000;

    public void Forget()
    {
        lock (_gate) _asked.Clear();
    }

    public void AnswerOne(string id)
    {
        (TrainingRun Run, BuzzKind Kind, TaskCompletionSource<PriceAnswer> Answer, CancellationToken Stop) one;
        lock (_gate)
        {
            one = _held.First(h => h.Run.Base.Id == id);
            _held.Remove(one);
        }

        AtOnce(() => one.Answer.SetResult(Price(one.Run, one.Kind)));
    }

    public void AnswerBalance()
    {
        var hold = _balance!;
        _balance = null;
        AtOnce(hold.SetResult);
    }

    // xUnit's context would send what waits for it to another thread: a test could look before anything has happened.
    private static void AtOnce(Action answer)
    {
        var context = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            answer();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    public Task<PriceAnswer> PriceAsync(TrainingRun run, BuzzKind kind, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _asked.Add((run, kind));
            if (!IsHeld) return Task.FromResult(Price(run, kind));

            var answer = new TaskCompletionSource<PriceAnswer>();
            _held.Add((run, kind, answer, ct));
            return answer.Task;
        }
    }

    public async Task<BuzzBalance> BalanceAsync(CancellationToken ct = default)
    {
        BalanceAsked++;
        if (_balance is { } hold) await hold.Task.ConfigureAwait(false);
        return Balance();
    }
}
