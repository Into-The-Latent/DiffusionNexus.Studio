using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Core.Training;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>An AI-Toolkit that does what the real one's code does (35b1cde): starting a job only lets it wait, and a queue that is turned on starts what waits first.</summary>
internal sealed class FakeAiToolkit(ToolkitFolders folders) : IAiToolkit
{
    /// <summary>A job that can be a template.</summary>
    public static JsonObject Config(string name = "old", string trigger = "oldie", int steps = 2000) => JsonNode.Parse($$$$"""
        {"job":"extension","config":{"name":"{{{{name}}}}","process":[{"training_folder":"D:\\old","trigger_word":"{{{{trigger}}}}","datasets":[{"folder_path":"D:\\old\\a","caption_ext":"txt"}],
        "train":{"steps":{{{{steps}}}}},"network":{"type":"lora"},"model":{"arch":"flux"},"sample":{"samples":[{"prompt":"{{{{trigger}}}} in a cafe"}]}}]}}
        """)!.AsObject();

    public static ToolkitJob Job(string id, string name, ToolkitStatus status = ToolkitStatus.Completed, string card = "0", JsonObject? config = null, int step = 0, string info = "") =>
        new(id, name, card, status, step, info, "", new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero), config ?? Config(name));

    public ToolkitFolders Folders { get; set; } = folders;

    /// <summary>The newest first.</summary>
    public List<ToolkitJob> Jobs { get; } = [Job("t", "old")];

    public HashSet<string> CardsOn { get; } = [];

    /// <summary>What was asked of it, in order.</summary>
    public List<string> Calls { get; } = [];

    /// <summary>Before each call, with its name: may throw.</summary>
    public Action<string>? Before { get; set; }

    /// <summary>After each call has done its work: the answer is lost when it throws.</summary>
    public Action<string>? After { get; set; }

    /// <summary>It says what jobs it has when this is over.</summary>
    public Task Until { get; set; } = Task.CompletedTask;

    public async Task<IReadOnlyList<ToolkitJob>> JobsAsync(CancellationToken ct = default)
    {
        await Until;
        return await Called<IReadOnlyList<ToolkitJob>>("jobs", () => [.. Jobs], ct);
    }

    public Task<ToolkitJob?> JobAsync(string id, CancellationToken ct = default) => Called("job " + id, () => Jobs.Find(j => j.Id == id), ct);

    public Task<ToolkitFolders> FoldersAsync(CancellationToken ct = default) => Called("folders", () => Folders, ct);

    public Task<bool> IsQueueOnAsync(string card, CancellationToken ct = default) => Called("queue " + card, () => CardsOn.Contains(card), ct);

    public Task<string> CreateAsync(string name, string card, JsonObject config, CancellationToken ct = default) => Called("create " + name, () =>
    {
        if (Jobs.Exists(j => j.Name == name)) throw new ToolkitException(ToolkitProblem.NameTaken, "AI-Toolkit has a job with this name already.");
        Jobs.Insert(0, Job("new", name, ToolkitStatus.Stopped, card, config));
        return "new";
    }, ct);

    public Task EnqueueAsync(string id, CancellationToken ct = default) => Called("enqueue " + id, () => Set(id, ToolkitStatus.Queued), ct);

    public Task TurnQueueOnAsync(string card, CancellationToken ct = default) => Called("turn on " + card, () =>
    {
        CardsOn.Add(card);
        return Jobs.Exists(j => j.Card == card && j.IsOnCard) || Jobs.FindLast(j => j.Card == card && j.Status == ToolkitStatus.Queued) is not { } next ? "" : Set(next.Id, ToolkitStatus.Running);
    }, ct);

    public Task StopAsync(string id, CancellationToken ct = default) => Called("stop " + id, () => Set(id, ToolkitStatus.Stopping), ct);

    public Task TakeOutOfQueueAsync(string id, CancellationToken ct = default) => Called("take out " + id, () => Set(id, ToolkitStatus.Stopped), ct);

    private string Set(string id, ToolkitStatus status)
    {
        var at = Jobs.FindIndex(j => j.Id == id);
        Jobs[at] = Jobs[at] with { Status = status };
        return id;
    }

    private Task<T> Called<T>(string call, Func<T> answer, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Calls.Add(call);
        try
        {
            Before?.Invoke(call);
            var result = answer();
            After?.Invoke(call);
            return Task.FromResult(result);
        }
        catch (ToolkitException ex)
        {
            return Task.FromException<T>(ex);
        }
    }
}
