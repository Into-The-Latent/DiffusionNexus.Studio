using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Engine.Captions;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>A caption writer that shows the run the test sets.</summary>
internal sealed class FakeCaptionWriter : ICaptionWriter
{
    private CaptionRun? _current;
    private IReadOnlyList<WrittenText> _written = [];

    public CaptionRun? Current
    {
        get => _current;
        set
        {
            _current = value;
            foreach (var entry in value?.Entries ?? [])
            {
                if (entry is not { Step: CaptionStep.Written, Text: { } text }) continue;

                var written = new WrittenText(entry.Target, text, value!.Order.IsFix);
                if (entry.IsTakenBack ? _written.Contains(written) : !_written.Contains(written)) _written = entry.IsTakenBack ? [.. _written.Where(w => w != written)] : [.. _written, written];
            }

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

    public TakenBack TakenBack { get; set; } = new(0, 0, 0);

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

    public Task<TakenBack> TakeBackAsync(CancellationToken ct = default)
    {
        Calls.Add("take back");
        if (_current is { } run && TakingBack is not null) Current = TakingBack(run);
        return Task.FromResult(TakenBack);
    }

    public IReadOnlyList<WrittenText> WrittenIn(string folder) => _written;

    /// <summary>File names of captions another program holds.</summary>
    public HashSet<string> Held { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>On the real files, as the writer does it.</summary>
    public Task<TakenBack> TakeFixesBackAsync(string folder, CancellationToken ct = default)
    {
        Calls.Add("take fixes back");
        var (back, kept, failed) = (new HashSet<WrittenText>(), 0, 0);
        foreach (var text in _written.Where(w => w.IsFix).Reverse())
        {
            var file = Path.ChangeExtension(text.Target.Media.Path, ".txt");
            if (Held.Contains(Path.GetFileName(file))) failed++;
            else if (!File.Exists(file) || File.ReadAllText(file) != text.Text) kept++;
            else
            {
                File.WriteAllText(file, text.Target.Text);
                back.Add(text);
            }
        }

        _written = [.. _written.Where(w => !back.Contains(w))];
        if (_current is { } run) Current = run with { Entries = [.. run.Entries.Select(e => e.Text is { } t && back.Any(b => b.Target == e.Target && b.Text == t) ? e with { IsTakenBack = true } : e)] };
        return Task.FromResult(new TakenBack(back.Count, kept, failed));
    }

    public List<string> LeftAlone { get; } = [];

    public void Leave(IEnumerable<string> mediaPaths) => LeftAlone.AddRange(mediaPaths.Select(p => Path.GetFileName(p)!));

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
