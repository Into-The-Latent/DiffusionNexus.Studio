using DiffusionNexus.Studio.Data.Store;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>A library database whose state the test sets and whose <see cref="Changed"/> it raises; nothing is opened.</summary>
internal sealed class FakeStudioDatabase : IStudioDatabase
{
    private readonly List<Action> _everSubscribed = [];
    private Action? _changed;

    public DatabaseStatus Status { get; set; } = DatabaseStatus.Ready;

    public string? Error { get; set; }

    public event Action? Changed
    {
        add
        {
            _changed += value;
            if (value is not null)
                _everSubscribed.Add(value);
        }
        remove => _changed -= value;
    }

    /// <summary>The handlers subscribed now.</summary>
    public int ChangedSubscribers => _changed?.GetInvocationList().Length ?? 0;

    /// <summary>Every handler ever subscribed, also the ones removed since: a late event can still reach them.</summary>
    public IReadOnlyList<Action> EverSubscribed => _everSubscribed;

    /// <summary>How often <see cref="InitializeAsync"/> was called.</summary>
    public int InitializeCalls { get; private set; }

    /// <summary>Completed when <see cref="InitializeAsync"/> is first called (it may be called on another thread).</summary>
    public TaskCompletionSource InitializeCalled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>When set, <see cref="InitializeAsync"/> waits for it; when <see cref="InitializeError"/> is set, it throws that.</summary>
    public Task? InitializeGate { get; set; }

    public Exception? InitializeError { get; set; }

    /// <summary>Sets the status and raises <see cref="Changed"/>, as the real opening does after every change.</summary>
    public void SetStatus(DatabaseStatus status, string? error = null)
    {
        Error = error;
        Status = status;
        RaiseChanged();
    }

    public void RaiseChanged() => _changed?.Invoke();

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        InitializeCalls++;
        InitializeCalled.TrySetResult();

        if (InitializeGate is { } gate)
            await gate;

        if (InitializeError is { } error)
            throw error;
    }
}
