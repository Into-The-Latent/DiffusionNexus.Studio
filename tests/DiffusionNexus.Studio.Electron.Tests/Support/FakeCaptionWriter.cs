using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Engine.Captions;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>A caption writer that shows the run the test sets.</summary>
internal sealed class FakeCaptionWriter : ICaptionWriter
{
    private CaptionRun? _current;

    public CaptionRun? Current
    {
        get => _current;
        set
        {
            _current = value;
            Changed?.Invoke();
        }
    }

    public event Action? Changed;

    public bool IsRunning => _current is { End: CaptionRunEnd.None };

    /// <summary>What was asked of it, in order.</summary>
    public List<string> Calls { get; } = [];

    public Func<Task<CardIsFull?>> TooFull { get; set; } = () => Task.FromResult<CardIsFull?>(null);

    public List<CaptionOrder> Orders { get; } = [];

    public Func<DatasetMedia, CaptionWish, CancellationToken, Task<string>> Try { get; set; } = (_, _, _) => Task.FromResult("a sample text");

    public (int Back, int Kept) TakenBack { get; set; }

    /// <summary>What the run is after "take them back".</summary>
    public Func<CaptionRun, CaptionRun>? TakingBack { get; set; }

    /// <summary>The pictures whose caption has the cursor right now.</summary>
    public List<string> TypingIn { get; } = [];

    public Task<CardIsFull?> TooFullAsync(CancellationToken ct = default)
    {
        Calls.Add("too full");
        return TooFull();
    }

    public void WriteAnyway() => Calls.Add("anyway");

    public bool Start(CaptionOrder order)
    {
        Calls.Add("start");
        if (IsRunning || order.Targets.Count == 0) return false;
        Orders.Add(order);
        Current = EngineStates.Run(order, CaptionRunEnd.None) with { Id = Orders.Count };
        return true;
    }

    public void Stop() => Calls.Add("stop");

    public Task<string> TryAsync(DatasetMedia media, CaptionWish wish, CancellationToken ct)
    {
        Calls.Add("try");
        return Try(media, wish, ct);
    }

    public void DoneTrying() => Calls.Add("done trying");

    public Task<(int Back, int Kept)> TakeBackAsync(CancellationToken ct = default)
    {
        Calls.Add("take back");
        if (_current is { } run && TakingBack is not null) Current = TakingBack(run);
        return Task.FromResult(TakenBack);
    }

    public void Dismiss()
    {
        Calls.Add("dismiss");
        Current = null;
    }

    public IDisposable Typing(string mediaPath)
    {
        TypingIn.Add(mediaPath);
        return new Token(() => TypingIn.Remove(mediaPath));
    }

    private sealed class Token(Action end) : IDisposable
    {
        private Action? _end = end;

        public void Dispose() => Interlocked.Exchange(ref _end, null)?.Invoke();
    }
}
