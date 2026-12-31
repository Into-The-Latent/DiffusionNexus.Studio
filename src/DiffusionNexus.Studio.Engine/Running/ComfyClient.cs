using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace DiffusionNexus.Studio.Engine.Running;

/// <summary>What a job ended with: the text it shows, or why there is none.</summary>
internal sealed record ComfyAnswer(string? Text, string? Error)
{
    /// <summary>
    /// There is an end of thoughts and nothing that says where they began (<see cref="CaptionJob.Judge"/>): that stood in the question, as it does for every picture. So
    /// each answer of this model has such an end, or it was cut off.
    /// </summary>
    public bool HidesThoughts { get; init; }
}

/// <summary>ComfyUI refused a job; the message says why, in its own words. For the log.</summary>
internal sealed class ComfyException(string message) : Exception(message);

/// <summary>The little of ComfyUI's HTTP interface that Studio needs. An interface so the tests need no ComfyUI.</summary>
internal interface IComfyClient
{
    /// <summary>Whether it answers at all. Never throws but the caller's cancel.</summary>
    Task<bool> IsReadyAsync(CancellationToken ct);

    Task<bool> KnowsNodeAsync(string node, CancellationToken ct);

    /// <returns>The job's number. Throws <see cref="ComfyException"/> when it is refused.</returns>
    Task<string> QueueAsync(JsonObject workflow, CancellationToken ct);

    /// <returns>Null: it is not done.</returns>
    Task<ComfyAnswer?> AnswerAsync(string id, CancellationToken ct);

    /// <summary>Ends a job that is running. Another one's number does nothing.</summary>
    Task InterruptAsync(string id, CancellationToken ct);
}

/// <inheritdoc />
internal sealed class ComfyClient(HttpClient http, int port) : IComfyClient
{
    // For one answer, never for a job: jobs are asked about again and again.
    private static readonly TimeSpan Most = TimeSpan.FromSeconds(30);

    private readonly string _root = Address(port);

    public static string Address(int port) => $"http://127.0.0.1:{port}";

    /// <summary>One for all engines of the app's life. Never through a proxy: the engine is on this PC.</summary>
    public static HttpClient NewHttp() => new(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = Most };

    public async Task<bool> IsReadyAsync(CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync($"{_root}/system_stats", ct).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return false;
        }
    }

    public async Task<bool> KnowsNodeAsync(string node, CancellationToken ct) =>
        (await http.GetFromJsonAsync<JsonObject>($"{_root}/object_info/{Uri.EscapeDataString(node)}", ct).ConfigureAwait(false))?.ContainsKey(node) == true;

    public async Task<string> QueueAsync(JsonObject workflow, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync($"{_root}/prompt", new JsonObject { ["prompt"] = workflow, ["client_id"] = "diffusion-nexus-studio" }, ct)
            .ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (response.IsSuccessStatusCode && Parse(text)?["prompt_id"]?.GetValue<string>() is { } id) return id;
        throw new ComfyException(Refusal(text) ?? $"ComfyUI answered {(int)response.StatusCode}.");
    }

    public async Task<ComfyAnswer?> AnswerAsync(string id, CancellationToken ct)
    {
        var history = await http.GetFromJsonAsync<JsonObject>($"{_root}/history/{Uri.EscapeDataString(id)}", ct).ConfigureAwait(false);
        if (history?[id] is not JsonObject job) return null;

        var status = job["status"];
        if ((string?)status?["status_str"] == "error") return new ComfyAnswer(null, Failure(status["messages"] as JsonArray));

        var text = (job["outputs"] as JsonObject)?.Select(o => o.Value?["text"]).OfType<JsonArray>().FirstOrDefault(t => t.Count > 0)?[0];
        return new ComfyAnswer(text?.GetValueKind() == System.Text.Json.JsonValueKind.String ? text.GetValue<string>() : text?.ToJsonString(), null);
    }

    public async Task InterruptAsync(string id, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync($"{_root}/interrupt", new JsonObject { ["prompt_id"] = id }, ct).ConfigureAwait(false);
    }

    // [["execution_error", { "node_type": …, "exception_message": … }], …]
    private static string Failure(JsonArray? messages)
    {
        foreach (var message in (messages ?? []).OfType<JsonArray>().Where(m => m.Count > 1).Reverse())
        {
            if ((string?)message[0] == "execution_interrupted") return "It was interrupted.";
            if ((string?)message[0] == "execution_error") return $"{(string?)message[1]?["node_type"]}: {((string?)message[1]?["exception_message"])?.Trim()}";
        }

        return "ComfyUI does not say why.";
    }

    private static string? Refusal(string text)
    {
        if (Parse(text) is not { } answer || (string?)answer["error"]?["message"] is not { } message) return null;

        var reasons = (answer["node_errors"] as JsonObject ?? []).SelectMany(n => (n.Value?["errors"] as JsonArray ?? [])
            .Select(e => $"{(string?)n.Value!["class_type"]}: {(string?)e?["message"]}: {(string?)e?["details"]}"));
        return string.Join('\n', reasons.Prepend(message));
    }

    private static JsonObject? Parse(string text)
    {
        try
        {
            return JsonNode.Parse(text) as JsonObject;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
