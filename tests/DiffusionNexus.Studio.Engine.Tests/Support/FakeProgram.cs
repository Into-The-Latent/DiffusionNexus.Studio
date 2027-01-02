using System.Diagnostics;
using DiffusionNexus.Studio.Engine.Running;

namespace DiffusionNexus.Studio.Engine.Tests.Support;

/// <summary>A program that is not there: the test says what it prints and when it ends.</summary>
internal sealed class FakeProgram(ProcessStartInfo info, Action<string> line, int id) : IRunningProgram
{
    private readonly TaskCompletionSource<int> _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ProcessStartInfo Info { get; } = info;

    public int Id { get; } = id;

    public Task<int> Exited => _exited.Task;

    /// <summary>Set: something still holds its output when it has ended, until this is completed.</summary>
    public TaskCompletionSource? Holds { get; set; }

    public Task AllSaid => Holds?.Task ?? _exited.Task;

    /// <summary>Whether Studio ended it.</summary>
    public bool WasEnded { get; private set; }

    /// <summary>It does not let go when it is ended.</summary>
    public bool Clings { get; set; }

    public void Print(string text) => line(text);

    public void Exit(int code) => _exited.TrySetResult(code);

    public void End()
    {
        WasEnded = true;
        if (!Clings) Exit(-1);
    }
}

/// <summary>ComfyUI's answers, as the test says them.</summary>
internal sealed class FakeComfy : IComfyClient
{
    private int _next;

    public volatile bool IsReady;

    public HashSet<string> Nodes { get; } = [.. CaptionJob.Nodes];

    public List<(string Id, System.Text.Json.Nodes.JsonObject Workflow)> Queued { get; } = [];

    public List<string> Interrupted { get; } = [];

    /// <summary>What a job answers; null: it is still at work.</summary>
    public Func<string, System.Text.Json.Nodes.JsonObject, ComfyAnswer?> Answer { get; set; } = (_, _) => new ComfyAnswer("A red house under a yellow sun.", null);

    public Task<bool> IsReadyAsync(CancellationToken ct) => Task.FromResult(IsReady);

    public Task<bool> KnowsNodeAsync(string node, CancellationToken ct) => Task.FromResult(Nodes.Contains(node));

    public Task<string> QueueAsync(System.Text.Json.Nodes.JsonObject workflow, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var id = $"job {Interlocked.Increment(ref _next)}";
        lock (Queued) Queued.Add((id, workflow));
        return Task.FromResult(id);
    }

    public Task<ComfyAnswer?> AnswerAsync(string id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        System.Text.Json.Nodes.JsonObject workflow;
        lock (Queued) workflow = Queued.Single(q => q.Id == id).Workflow;
        return Task.FromResult(Answer(id, workflow));
    }

    public Task InterruptAsync(string id, CancellationToken ct)
    {
        lock (Interrupted) Interrupted.Add(id);
        return Task.CompletedTask;
    }
}
