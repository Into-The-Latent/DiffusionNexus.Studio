using DiffusionNexus.Studio.Civitai.Training;
using DiffusionNexus.Studio.Core.Logging;

namespace DiffusionNexus.Studio.Electron.Services.Training;

/// <summary>Whether what the user has of a kind of Buzz is enough.</summary>
public enum BuzzEnough
{
    /// <summary>An answer is on its way.</summary>
    Asking,

    /// <summary>There is no price, so there is nothing to compare with.</summary>
    NoPrice,
    Enough,
    TooLittle,

    /// <summary>Civitai says neither what there is nor whether it is enough.</summary>
    NotTold
}

/// <param name="Amount">How much is left afterwards, or how much is missing; null: Civitai says only yes or no.</param>
public sealed record BuzzLook(BuzzEnough Enough, long? Amount);

/// <summary>
/// The prices of one open window (#182): what is asked at Civitai, in which order, and what of it may be shown. <b>A price is shown only for exactly the
/// numbers it was asked for.</b> Nothing waits for it, and <paramref name="changed"/> comes from any thread.
/// </summary>
public sealed class CivitaiPrices(ICivitaiTraining training, TimeProvider clock, ILogger logger, Action changed) : IDisposable
{
    // Nobody has written down how many Civitai answers at once.
    private const int AtOnce = 3;

    private static readonly TimeSpan AfterTheLastKey = TimeSpan.FromMilliseconds(500);

    private readonly Lock _gate = new();
    private readonly Dictionary<(TrainingRun Run, BuzzKind Kind), PriceAnswer> _known = [];
    private readonly Dictionary<(TrainingRun Run, BuzzKind Kind), CancellationTokenSource> _running = [];

    // Known, and asked once more: the user may have bought Buzz meanwhile.
    private readonly HashSet<(TrainingRun Run, BuzzKind Kind)> _again = [];
    private readonly CancellationTokenSource _closed = new();

    private TrainingRun? _chosen;
    private IReadOnlyList<TrainingRun> _others = [];
    private BuzzKind _kind;
    private ITimer? _typing;
    private BuzzBalance? _balance;
    private int _balanceAsked;
    private bool _isKeyRefused;
    private bool _isDisposed;
    private int _askedInARow;
    private string _saidOfFailures = "";

    /// <summary>Null: not answered yet. What Civitai does not tell is null in it.</summary>
    public BuzzBalance? Balance
    {
        get { lock (_gate) return _balance; }
    }

    /// <summary>Civitai does not take the key. Nothing more is asked until <see cref="Forget"/>.</summary>
    public bool IsKeyRefused
    {
        get { lock (_gate) return _isKeyRefused; }
    }

    /// <summary>What the window shows now. The same again asks for nothing.</summary>
    /// <param name="chosen">Null: nobody can train with these numbers.</param>
    /// <param name="others">The whole list, each with the numbers it would have; the chosen one may be among them.</param>
    /// <param name="typed">A key was pressed: another one may follow.</param>
    public void Ask(TrainingRun? chosen, IReadOnlyList<TrainingRun> others, BuzzKind kind, bool typed)
    {
        lock (_gate)
        {
            if (_isDisposed || chosen == _chosen && kind == _kind && others.SequenceEqual(_others)) return;

            (_chosen, _others, _kind) = (chosen, [.. others], kind);

            // What belongs to other numbers is gone for good: an hour later it would be an old price.
            foreach (var ask in _known.Keys.Where(k => !IsWanted(k.Run)).ToList()) _known.Remove(ask);
            foreach (var (ask, stop) in _running.Where(r => !IsWanted(r.Key.Run)).ToList())
            {
                _running.Remove(ask);
                stop.Cancel();
            }

            _again.RemoveWhere(a => !IsWanted(a.Run));
            _typing?.Dispose();
            _typing = typed ? clock.CreateTimer(_ => TypedEnough(), null, AfterTheLastKey, Timeout.InfiniteTimeSpan) : null;
        }

        Pump();
    }

    /// <summary>What the user has of each kind.</summary>
    public void AskBalance() => _ = AskBalanceAsync();

    /// <summary>The user comes back to the window, perhaps from buying Buzz. What is shown stays until the new answer is there.</summary>
    public void Renew()
    {
        lock (_gate)
        {
            if (_isDisposed || _isKeyRefused) return;
            foreach (var ask in _known.Keys.Where(k => k.Run == _chosen)) _again.Add(ask);
        }

        AskBalance();
        Pump();
    }

    /// <summary>Everything that got no price.</summary>
    public void AskAgain()
    {
        lock (_gate)
        {
            if (_isDisposed) return;
            foreach (var ask in _known.Where(k => k.Value.State != PriceState.Priced).Select(k => k.Key).ToList()) _known.Remove(ask);
            _saidOfFailures = "";
        }

        AskBalance();
        Pump();
    }

    /// <summary>For another key: nothing that was answered before counts.</summary>
    public void Forget()
    {
        lock (_gate)
        {
            StopAll();
            _known.Clear();
            (_chosen, _others, _balance, _isKeyRefused) = (null, [], null, false);

            // One that is on its way is the other account's.
            _balanceAsked++;
        }
    }

    /// <summary>The price of a base model with exactly these numbers; what went wrong when there is none; null: not answered yet.</summary>
    public PriceAnswer? Of(TrainingRun run)
    {
        lock (_gate) return Best(run);
    }

    public BuzzLook Look(BuzzKind kind)
    {
        lock (_gate)
        {
            if (_chosen is not { } run || Best(run) is not { } best) return new BuzzLook(BuzzEnough.Asking, null);
            if (best.State != PriceState.Priced) return new BuzzLook(BuzzEnough.NoPrice, null);

            // The account may have the Buzz, and the key may not be allowed to spend it: a no of Civitai's wins.
            var said = _known.GetValueOrDefault((run, kind))?.IsTooLittle;
            if (_balance?.Of(kind) is { } have)
            {
                return have < best.Buzz ? new BuzzLook(BuzzEnough.TooLittle, best.Buzz - have)
                    : said == true ? new BuzzLook(BuzzEnough.TooLittle, null)
                    : new BuzzLook(BuzzEnough.Enough, have - best.Buzz);
            }

            if (said is { } isTooLittle) return new BuzzLook(isTooLittle ? BuzzEnough.TooLittle : BuzzEnough.Enough, null);
            return new BuzzLook(_balance is null || !_known.ContainsKey((run, kind)) ? BuzzEnough.Asking : BuzzEnough.NotTold, null);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_isDisposed) return;
            _isDisposed = true;
            StopAll();
        }

        _closed.Cancel();
    }

    private void StopAll()
    {
        _typing?.Dispose();
        _typing = null;
        _again.Clear();
        var stops = _running.Values.ToList();
        _running.Clear();
        foreach (var stop in stops) stop.Cancel();
    }

    private bool IsWanted(TrainingRun run) => run == _chosen || _others.Contains(run);

    // The chosen kind is the one that will be paid with. The price itself is the same for all.
    private PriceAnswer? Best(TrainingRun run)
    {
        var all = _known.Where(k => k.Key.Run == run).OrderByDescending(k => k.Value.State == PriceState.Priced).ThenByDescending(k => k.Key.Kind == _kind).ToList();
        return all.Count == 0 ? null : all[0].Value;
    }

    private void TypedEnough()
    {
        lock (_gate)
        {
            _typing?.Dispose();
            _typing = null;
        }

        Pump();
    }

    private void Pump()
    {
        var starts = new List<((TrainingRun Run, BuzzKind Kind) Ask, CancellationTokenSource Stop)>();
        lock (_gate)
        {
            if (_isDisposed || _isKeyRefused || _typing is not null) return;

            foreach (var ask in Missing())
            {
                if (_running.Count >= AtOnce) break;

                var stop = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
                _running.Add(ask, stop);
                starts.Add((ask, stop));
                _askedInARow++;
            }
        }

        foreach (var (ask, stop) in starts) _ = AskAsync(ask, stop);
    }

    // The first is what the user looks at.
    private List<(TrainingRun Run, BuzzKind Kind)> Missing()
    {
        if (_chosen is not { } chosen) return [];

        // Only a kind whose amount is not told has to be asked for itself.
        var kinds = Enum.GetValues<BuzzKind>().Where(k => k != _kind && _balance is { } balance && balance.Of(k) is null).Prepend(_kind);
        var missing = kinds.Select(k => (chosen, k)).Where(a => (!_known.ContainsKey(a) || _again.Contains(a)) && !_running.ContainsKey(a)).ToList();
        missing.AddRange(_others.Where(o => o != chosen && _known.Keys.Concat(_running.Keys).All(k => k.Run != o)).Select(o => (o, _kind)));
        return missing;
    }

    private async Task AskAsync((TrainingRun Run, BuzzKind Kind) ask, CancellationTokenSource stop)
    {
        PriceAnswer answer;
        try
        {
            answer = await training.PriceAsync(ask.Run, ask.Kind, stop.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (!stop.IsCancellationRequested) logger.Warning("A price at Civitai could not be asked for", ask.Run.Base.Name, ex);
            answer = new PriceAnswer(PriceState.Unreadable);
        }

        lock (_gate)
        {
            // Nobody waits for this one any more, or another one has taken its place.
            if (_running.GetValueOrDefault(ask) != stop)
            {
                stop.Dispose();
                return;
            }

            _running.Remove(ask);
            stop.Dispose();
            _again.Remove(ask);
            _known[ask] = answer;
            if (answer.State == PriceState.KeyRefused)
            {
                _isKeyRefused = true;
                StopAll();
            }
        }

        Pump();
        SayWhenDone();
        changed();
    }

    private async Task AskBalanceAsync()
    {
        int number;
        lock (_gate)
        {
            if (_isDisposed || _isKeyRefused) return;
            number = ++_balanceAsked;
        }

        BuzzBalance balance;
        try
        {
            balance = await training.BalanceAsync(_closed.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (_closed.IsCancellationRequested) return;
            logger.Warning("The Buzz balance could not be asked for", exception: ex);
            balance = BuzzBalance.Unknown;
        }

        lock (_gate)
        {
            if (_isDisposed || number != _balanceAsked) return;
            _balance = balance;
        }

        logger.Debug(balance == BuzzBalance.Unknown ? "Civitai does not tell the Buzz balance" : "Civitai has told the Buzz balance");
        Pump();
        changed();
    }

    // One line for a round of questions, and a warning only for news: every key that is pressed begins another round.
    private void SayWhenDone()
    {
        int asked;
        List<string> failed;
        string before;
        lock (_gate)
        {
            if (_running.Count > 0 || _askedInARow == 0) return;

            (asked, _askedInARow) = (_askedInARow, 0);
            failed = [.. _known.Where(k => k.Value.State != PriceState.Priced).Select(k => $"{k.Key.Run.Base.Name}: {k.Value.State.ToString().ToLowerInvariant()}{(k.Value.Status is { } status ? $" ({status})" : "")}").Distinct()];
            before = _saidOfFailures;
            _saidOfFailures = string.Join('\n', failed);
        }

        logger.Debug($"Civitai was asked for {asked} {(asked == 1 ? "price" : "prices")}");
        if (failed.Count > 0 && string.Join('\n', failed) != before)
            logger.Warning($"Civitai gave no price for {failed.Count} base {(failed.Count == 1 ? "model" : "models")}", string.Join('\n', failed));
    }
}
