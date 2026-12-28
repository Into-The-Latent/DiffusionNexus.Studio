using DiffusionNexus.Studio.Engine;
using DiffusionNexus.Studio.Engine.Running;

namespace DiffusionNexus.Studio.Engine.Tests.Support;

/// <summary>An engine that is what the test says. Linked into the app's tests as well.</summary>
internal sealed class FakeEngine : IEngine
{
    private EngineState _current = new(EngineStage.None, EnginePower.Off, null, null, null, null, null);

    public EngineState Current
    {
        get => _current;
        set
        {
            _current = value;
            Changed?.Invoke();
        }
    }

    public event Action? Changed;

    /// <summary>What was asked of it, in order.</summary>
    public List<string> Calls { get; } = [];

    public Func<string?, Task<EngineOffer>>? Offer { get; set; }

    public EngineOffer? Installed { get; private set; }

    public EngineContents Contents { get; set; } = new("", [], 0, 0);

    public Func<Task<string?>> Removing { get; set; } = () => Task.FromResult<string?>(null);

    public Task StartAsync(CancellationToken ct = default) => Called("start");

    /// <summary>What it finds when it looks once more.</summary>
    public Action? OnLook { get; set; }

    /// <summary>How long a look takes.</summary>
    public Func<CancellationToken, Task>? Looking { get; set; }

    public Task LookAgainAsync(CancellationToken ct = default)
    {
        var called = Called("look");
        OnLook?.Invoke();
        return Looking?.Invoke(ct) ?? called;
    }

    public Task<EngineOffer> OfferAsync(string? folder, CancellationToken ct = default)
    {
        _ = Called($"offer {folder}".Trim());
        return Offer?.Invoke(folder) ?? throw new InvalidOperationException("The test gives no offer.");
    }

    public void Install(EngineOffer offer)
    {
        Installed = offer;
        _ = Called("install");
    }

    public void TryAgain() => _ = Called("again");

    public void StopInstalling() => _ = Called("stop installing");

    public void FetchModel() => _ = Called("fetch model");

    public Task<EngineContents> LookAtContentsAsync(CancellationToken ct = default) => Task.FromResult(Contents);

    public async Task<string?> RemoveAsync(CancellationToken ct = default)
    {
        _ = Called("remove");
        Current = Current with { IsRemoving = true, RemovalProblem = null };
        var problem = await Removing();
        Current = Current with { IsRemoving = false, RemovalProblem = problem };
        return problem;
    }

    /// <summary>How long it takes to start.</summary>
    public Func<Task>? TurningOn { get; set; }

    public Task TurnOnAsync()
    {
        var called = Called("on");
        return TurningOn?.Invoke() ?? called;
    }

    public Task TurnOffAsync() => Called("off");

    public Task EndAsync() => Called("end");

    private Task Called(string what)
    {
        lock (Calls) Calls.Add(what);
        return Task.CompletedTask;
    }
}
