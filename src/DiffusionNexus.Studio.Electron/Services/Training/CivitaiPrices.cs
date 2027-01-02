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
    NotTold,

    /// <summary>Civitai has a price, but takes none of this kind for it.</summary>
    NotTaken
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

    // Civitai may change a price at any time, and a window may stay open for hours.
    private static readonly TimeSpan LongestKept = TimeSpan.FromMinutes(1);

    private readonly Lock _gate = new();
    private readonly Dictionary<(TrainingRun Run, BuzzKind Kind), Known> _known = [];
    private readonly Dictionary<(TrainingRun Run, BuzzKind Kind), CancellationTokenSource> _running = [];
    private readonly CancellationTokenSource _closed = new();

    /// <param name="Number">Which question it answers: the balance is one in the same row, so that it can be told which of them is newer.</param>
    /// <param name="IsOld">Shown, and asked for once more.</param>
    private sealed record Known(PriceAnswer Answer, DateTimeOffset At, int Number, bool IsOld = false);

    private TrainingRun? _chosen;
    private IReadOnlyList<TrainingRun> _others = [];
    private BuzzKind _kind;
    private BuzzKind? _notFor;
    private ITimer? _typing;
    private BuzzBalance? _balance;
    private int _questions, _balanceAsked, _balanceTold;
    private PriceState? _keyProblem;
    private bool _isDisposed;
    private int _askedInARow;

    // What the log has been told of each model without a price.
    private readonly Dictionary<string, string> _saidOfFailures = [];

    /// <summary>Null: not answered yet. What Civitai does not tell is null in it.</summary>
    public BuzzBalance? Balance
    {
        get { lock (_gate) return _balance; }
    }

    /// <summary><see cref="PriceState.KeyRefused"/> or <see cref="PriceState.NoKey"/>; null: nothing is wrong with it. Nothing more is asked until <see cref="Forget"/>.</summary>
    public PriceState? KeyProblem
    {
        get { lock (_gate) return _keyProblem; }
    }

    /// <summary>What the window shows now. The same again asks for nothing.</summary>
    /// <param name="chosen">Null: nobody can train with these numbers.</param>
    /// <param name="others">The whole list, each with the numbers it would have; the chosen one may be among them.</param>
    /// <param name="typed">A key was pressed: another one may follow.</param>
    /// <param name="notFor">A kind nobody can pay this with, so nothing is asked about it.</param>
    public void Ask(TrainingRun? chosen, IReadOnlyList<TrainingRun> others, BuzzKind kind, bool typed, BuzzKind? notFor = null)
    {
        lock (_gate)
        {
            _notFor = notFor;
            if (_isDisposed || chosen == _chosen && kind == _kind && others.SequenceEqual(_others)) return;

            var isAnother = chosen != _chosen;
            (_chosen, _others, _kind) = (chosen, [.. others], kind);

            // What belongs to other numbers is gone for good: an hour later it would be an old price.
            foreach (var ask in _known.Keys.Where(k => !IsWanted(k.Run)).ToList()) _known.Remove(ask);
            foreach (var (ask, stop) in _running.Where(r => !IsWanted(r.Key.Run)).ToList())
            {
                _running.Remove(ask);
                stop.Cancel();
            }

            // So would one that was asked for long ago. In the list it stays until the new one is there.
            foreach (var (ask, known) in _known.Where(k => IsKeptTooLong(k.Value)).ToList())
            {
                if (isAnother && ask.Run == chosen) _known.Remove(ask);
                else _known[ask] = known with { IsOld = true };
            }

            _typing?.Dispose();
            _typing = typed ? clock.CreateTimer(_ => TypedEnough(), null, AfterTheLastKey, Timeout.InfiniteTimeSpan) : null;
        }

        Pump();
    }

    /// <summary>What the user has of each kind.</summary>
    public void AskBalance() => _ = AskBalanceAsync();

    /// <summary>
    /// The user comes back to the window, perhaps from buying Buzz: the chosen model is asked for again, and so is every one without a price, with too little Buzz
    /// for it, or with a price that is a minute old. What is shown stays until the new answer is there.
    /// </summary>
    public void Renew()
    {
        lock (_gate)
        {
            if (_isDisposed || _keyProblem is not null) return;
            foreach (var (ask, known) in _known.Where(k => k.Key.Run == _chosen || k.Value.Answer is not { State: PriceState.Priced, IsTooLittle: not true } || IsKeptTooLong(k.Value)).ToList())
                _known[ask] = known with { IsOld = true };

            // One that is on its way may say "too little" of what there was before.
            foreach (var (ask, stop) in _running.Where(r => r.Key.Run == _chosen).ToList())
            {
                _running.Remove(ask);
                stop.Cancel();
            }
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
            foreach (var ask in _known.Where(k => k.Value.Answer.State != PriceState.Priced).Select(k => k.Key).ToList()) _known.Remove(ask);
            _saidOfFailures.Clear();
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
            (_chosen, _others, _balance, _keyProblem) = (null, [], null, null);

            // One that is on its way is the other account's.
            _balanceAsked = ++_questions;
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

            // The account may have the Buzz, and the key may not be allowed to spend it: a no of Civitai's wins. But not one from before the number was asked for.
            var own = _known.GetValueOrDefault((run, kind));
            var have = _balance?.Of(kind);
            if (own is not null && IsOvertaken(own, kind))
            {
                // Of the chosen kind a newer answer is on its way.
                if (kind == _kind) return new BuzzLook(BuzzEnough.Asking, null);
                own = null;
            }

            // The price is the same for all kinds: a no to the chosen one says nothing of what the others are good for.
            if (kind != _kind && best.State != PriceState.Priced && AnyPrice(run) is { } other) best = other;
            if (best.State != PriceState.Priced) return new BuzzLook(own?.Answer.IsTooLittle == true ? BuzzEnough.TooLittle : BuzzEnough.NoPrice, null);
            if (have < best.Buzz) return new BuzzLook(BuzzEnough.TooLittle, best.Buzz - have);
            if (own?.Answer.IsTooLittle == true) return new BuzzLook(BuzzEnough.TooLittle, null);
            if (own?.Answer.State == PriceState.Refused) return new BuzzLook(BuzzEnough.NotTaken, null);
            if (have is not null) return new BuzzLook(BuzzEnough.Enough, have - best.Buzz);
            if (own?.Answer.IsTooLittle == false) return new BuzzLook(BuzzEnough.Enough, null);
            return new BuzzLook(_balance is null || own is null ? BuzzEnough.Asking : BuzzEnough.NotTold, null);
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
        var stops = _running.Values.ToList();
        _running.Clear();
        foreach (var stop in stops) stop.Cancel();
    }

    private bool IsWanted(TrainingRun run) => run == _chosen || _others.Contains(run);

    // "Too little" of what there was before the balance was asked for.
    private bool IsOvertaken(Known known, BuzzKind kind) => known.Answer.IsTooLittle == true && known.Number < _balanceTold && _balance?.Of(kind) is not null;

    private bool IsKeptTooLong(Known known) => clock.GetUtcNow() - known.At > LongestKept;

    // The price is the same for all kinds, so another one's stands in while the chosen one is asked for. A no is not: it counts for its own kind alone.
    private PriceAnswer? Best(TrainingRun run) => _known.GetValueOrDefault((run, _kind))?.Answer ?? AnyPrice(run);

    private PriceAnswer? AnyPrice(TrainingRun run) =>
        _known.Where(k => k.Key.Run == run && k.Value.Answer.State == PriceState.Priced).OrderBy(k => k.Value.IsOld).Select(k => k.Value.Answer).FirstOrDefault();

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
        var starts = new List<((TrainingRun Run, BuzzKind Kind) Ask, int Number, CancellationTokenSource Stop)>();
        lock (_gate)
        {
            if (_isDisposed || _keyProblem is not null || _typing is not null) return;

            foreach (var ask in Missing())
            {
                if (_running.Count >= AtOnce) break;

                var stop = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
                _running.Add(ask, stop);
                starts.Add((ask, ++_questions, stop));
                _askedInARow++;
            }
        }

        foreach (var (ask, number, stop) in starts) _ = AskAsync(ask, number, stop);
    }

    // The first is what the user looks at.
    private List<(TrainingRun Run, BuzzKind Kind)> Missing()
    {
        if (_chosen is not { } chosen) return [];

        // Only a kind whose amount is not told has to be asked for itself.
        var kinds = Enum.GetValues<BuzzKind>().Where(k => k != _kind && k != _notFor && _balance is { } balance && balance.Of(k) is null).Prepend(_kind);
        var missing = kinds.Select(k => (chosen, k)).Where(a => (_known.GetValueOrDefault(a) is not { IsOld: false } known || IsOvertaken(known, a.Item2)) && !_running.ContainsKey(a)).ToList();
        missing.AddRange(_others.Where(o => o != chosen && _running.Keys.All(r => r.Run != o) && !_known.Any(k => k.Key.Run == o && IsGood(k.Key.Kind, k.Value))).Select(o => (o, _kind)));
        return missing;

        // A price is the same for all kinds, a no is not.
        bool IsGood(BuzzKind kind, Known known) => !known.IsOld && (kind == _kind || known.Answer.State == PriceState.Priced);
    }

    private async Task AskAsync((TrainingRun Run, BuzzKind Kind) ask, int number, CancellationTokenSource stop)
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
            _known[ask] = new Known(answer, clock.GetUtcNow(), number);

            // In the list one kind is asked for, and it stands for all.
            if (ask.Run != _chosen)
                foreach (var old in _known.Where(k => k.Key.Run == ask.Run && k.Value.IsOld).Select(k => k.Key).ToList()) _known.Remove(old);

            if (answer.State is PriceState.KeyRefused or PriceState.NoKey)
            {
                _keyProblem = answer.State;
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
            if (_isDisposed || _keyProblem is not null) return;
            number = _balanceAsked = ++_questions;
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
            (_balance, _balanceTold) = (balance, number);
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
        var isNews = false;
        lock (_gate)
        {
            if (_running.Count > 0 || _askedInARow == 0) return;

            (asked, _askedInARow) = (_askedInARow, 0);
            var models = _known.Keys.Select(k => k.Run).Distinct().Select(r => (r.Base.Name, Answer: Best(r))).ToList();
            failed = [.. models.Where(m => m.Answer is { State: not PriceState.Priced }).Select(m => $"{m.Name}: {TextOf(m.Answer!)}")];

            // Nobody asked for the models that are not known now, so what was said of them stays.
            foreach (var (name, answer) in models)
            {
                if (answer is null) continue;
                if (answer.State == PriceState.Priced) _saidOfFailures.Remove(name);
                else if (_saidOfFailures.GetValueOrDefault(name) != TextOf(answer)) (isNews, _saidOfFailures[name]) = (true, TextOf(answer));
            }
        }

        logger.Debug($"Civitai was asked for {asked} {(asked == 1 ? "price" : "prices")}");
        if (isNews)
            logger.Warning($"Civitai gave no price for {failed.Count} base {(failed.Count == 1 ? "model" : "models")}", string.Join('\n', failed));

        static string TextOf(PriceAnswer answer) => $"{answer.State.ToString().ToLowerInvariant()}{(answer.Status is { } status ? $" ({status})" : "")}";
    }
}
