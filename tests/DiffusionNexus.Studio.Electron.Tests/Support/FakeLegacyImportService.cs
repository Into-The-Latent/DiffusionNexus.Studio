using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Data.Legacy;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>
/// An import the test drives: it sets <see cref="Current"/> and raises the events itself, from its own thread as the
/// real service does from the import's. The handlers ever added are kept apart, so a test can call one that was
/// removed (an event already on its way when the page went).
/// </summary>
internal sealed class FakeLegacyImportService : ILegacyImportService
{
    private readonly List<Action> _changed = [];
    private readonly List<Action> _batchCommitted = [];

    public ImportProgress Current { get; set; } = new(ImportPhase.Idle, 0, 0, null);

    /// <summary>What the next probe answers.</summary>
    public LegacyProbe Probe { get; set; } = new(LegacyProbeOutcome.Found, @"X:\Fixture\Old\Diffusion_Nexus-core.db", 3190, 26557, null);

    /// <summary>When set, the probe throws it.</summary>
    public Exception? ProbeError { get; set; }

    public int ProbeCalls { get; private set; }

    public int StartCalls { get; private set; }

    public int CancelCalls { get; private set; }

    /// <summary>What <see cref="GetLastRunAsync"/> answers: the newest row of the import log; null for none.</summary>
    public ImportRunSummary? LastRun { get; set; }

    /// <summary>When set, <see cref="GetLastRunAsync"/> throws it.</summary>
    public Exception? LastRunError { get; set; }

    public int LastRunCalls { get; private set; }

    public List<Action> EverSubscribed { get; } = [];

    /// <summary>A log row with the given outcome ("Completed", "Failed", "Cancelled").</summary>
    public static ImportRunSummary Run(string outcome) => new(
        new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 12, 1, 10, 5, 0, TimeSpan.Zero),
        @"X:\Fixture\Old\Diffusion_Nexus-core.db",
        3190,
        0,
        26557,
        26557,
        outcome,
        outcome == "Failed" ? "disk full" : null,
        []);

    public int ChangedSubscribers => _changed.Count;

    public int BatchCommittedSubscribers => _batchCommitted.Count;

    public event Action? Changed
    {
        add
        {
            if (value is null) return;
            _changed.Add(value);
            EverSubscribed.Add(value);
        }
        remove
        {
            if (value is not null) _changed.Remove(value);
        }
    }

    public event Action? BatchCommitted
    {
        add
        {
            if (value is null) return;
            _batchCommitted.Add(value);
            EverSubscribed.Add(value);
        }
        remove
        {
            if (value is not null) _batchCommitted.Remove(value);
        }
    }

    public void RaiseChanged()
    {
        foreach (var handler in _changed.ToList()) handler();
    }

    public void RaiseBatchCommitted()
    {
        foreach (var handler in _batchCommitted.ToList()) handler();
    }

    /// <summary>Sets the state and raises <see cref="Changed"/>, as the import does at each step.</summary>
    public void Publish(ImportProgress progress)
    {
        Current = progress;
        RaiseChanged();
    }

    /// <summary>
    /// How <see cref="ResolveSourcePathAsync"/> answers; null: the probe's path. A Settings test points it at its
    /// settings store, as the real service reads the chosen path from there.
    /// </summary>
    public Func<CancellationToken, Task<string>>? Resolver { get; set; }

    /// <summary>When set, <see cref="ResolveSourcePathAsync"/> throws it.</summary>
    public Exception? ResolveError { get; set; }

    public int ResolveCalls { get; private set; }

    public Task<string> ResolveSourcePathAsync(CancellationToken ct = default)
    {
        ResolveCalls++;
        if (ResolveError is not null)
            return Task.FromException<string>(ResolveError);

        return Resolver is { } resolve ? resolve(ct) : Task.FromResult(Probe.Path);
    }

    /// <summary>When set, a probe waits for it before it answers.</summary>
    public Task? ProbeGate { get; set; }

    /// <summary>
    /// Answers what <see cref="Probe"/> and <see cref="ProbeError"/> were when it was called, as the real probe answers
    /// for the file at the time it looked: a test may change them while a held probe waits.
    /// </summary>
    public async Task<LegacyProbe> ProbeAsync(CancellationToken ct = default)
    {
        ProbeCalls++;
        var answer = Probe;
        var error = ProbeError;
        if (ProbeGate is { } gate)
            await gate;

        return error is null ? answer : throw error;
    }

    /// <summary>
    /// Runs right after <see cref="Start"/> set the first state, before the caller goes on: a test lets the run end
    /// there, as a short run on the thread pool can before the caller reads <see cref="Current"/>.
    /// </summary>
    public Action? OnStart { get; set; }

    /// <summary>As the real service: the run's first state is set at once.</summary>
    public void Start()
    {
        StartCalls++;
        Current = new ImportProgress(ImportPhase.CopyingDatabase, 0, 0, null);
        OnStart?.Invoke();
    }

    public void Cancel() => CancelCalls++;

    public Task<ImportRunSummary?> GetLastRunAsync(CancellationToken ct = default)
    {
        LastRunCalls++;
        return LastRunError is null ? Task.FromResult(LastRun) : Task.FromException<ImportRunSummary?>(LastRunError);
    }
}
