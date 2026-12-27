using System.Text.Json.Nodes;

namespace DiffusionNexus.Studio.Engine.Running;

/// <summary>Hands the engine a job and waits for its answer.</summary>
internal static class ComfyJobs
{
    /// <summary>Without an answer for this long it hangs: the first picture loads 9 GB, and that does not take a tenth of it from an SSD.</summary>
    public static readonly TimeSpan Most = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan BetweenLooks = TimeSpan.FromSeconds(0.25);

    /// <summary>Throws <see cref="TimeoutException"/> after <see cref="Most"/>. A cancel ends the waiting, not the job.</summary>
    public static async Task<ComfyAnswer> RunAsync(IComfyClient client, JsonObject workflow, TimeProvider clock, CancellationToken ct) =>
        await WaitAsync(client, await client.QueueAsync(workflow, ct).ConfigureAwait(false), clock, ct).ConfigureAwait(false);

    public static async Task<ComfyAnswer> WaitAsync(IComfyClient client, string id, TimeProvider clock, CancellationToken ct)
    {
        var since = clock.GetTimestamp();
        while (true)
        {
            if (await client.AnswerAsync(id, ct).ConfigureAwait(false) is { } answer) return answer;
            if (clock.GetElapsedTime(since) >= Most) throw new TimeoutException("The engine gave no answer for 5 minutes.");
            await Task.Delay(BetweenLooks, clock, ct).ConfigureAwait(false);
        }
    }
}
