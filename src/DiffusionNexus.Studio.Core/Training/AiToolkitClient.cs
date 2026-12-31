using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DiffusionNexus.Studio.Core.Training;

public enum ToolkitProblem
{
    /// <summary>Nobody answers, or not in time.</summary>
    NotThere,

    /// <summary>It wants a password.</summary>
    Locked,

    /// <summary>A job of that name is there already.</summary>
    NameTaken,

    /// <summary>It refused, or something else answers there.</summary>
    Refused,

    /// <summary>What was to be sent cannot be written. Nothing was.</summary>
    Unsendable
}

/// <summary>What went wrong with a call, as a sentence for the page. It never holds anything of the answer.</summary>
public sealed class ToolkitException(ToolkitProblem problem, string message, Exception? inner = null) : Exception(message, inner)
{
    public ToolkitProblem Problem { get; } = problem;
}

/// <summary>The user's AI-Toolkit on this PC (#147). Every call throws <see cref="ToolkitException"/>, and nothing else but the caller's cancel.</summary>
public interface IAiToolkit
{
    /// <summary>The newest first.</summary>
    Task<IReadOnlyList<ToolkitJob>> JobsAsync(CancellationToken ct = default);

    /// <returns>Null: there is no such job any more.</returns>
    Task<ToolkitJob?> JobAsync(string id, CancellationToken ct = default);

    Task<ToolkitFolders> FoldersAsync(CancellationToken ct = default);

    /// <summary>Whether what waits for this card is started one after the other.</summary>
    Task<bool> IsQueueOnAsync(string card, CancellationToken ct = default);

    /// <summary>Makes the job and starts nothing.</summary>
    /// <returns>Its id.</returns>
    Task<string> CreateAsync(string name, string card, JsonObject config, CancellationToken ct = default);

    /// <summary>Lets it wait for its card. It begins only when the queue of that card is on.</summary>
    Task EnqueueAsync(string id, CancellationToken ct = default);

    Task TurnQueueOnAsync(string card, CancellationToken ct = default);

    /// <summary>Asks a running one to stop. It does that after its step, and can be continued.</summary>
    Task StopAsync(string id, CancellationToken ct = default);

    /// <summary>For one that waits: "stop" alone would not keep it from beginning.</summary>
    Task TakeOutOfQueueAsync(string id, CancellationToken ct = default);
}

/// <inheritdoc cref="IAiToolkit"/>
/// <remarks>
/// The calls are those of AI-Toolkit's own page; it has no others. Its settings hold the user's Hugging Face token: of that answer two folders become text and nothing else, it is overwritten
/// after it was read, and no answer is ever part of an error.
/// </remarks>
public sealed class AiToolkitClient(HttpClient http) : IAiToolkit
{
    /// <summary>AI-Toolkit's start command has the port in it. Never another PC: it would not see the pictures.</summary>
    public const string Address = "http://127.0.0.1:8675";

    // All jobs with all their settings are one answer. The folders are a few hundred bytes.
    private const int MostBytes = 32 * 1024 * 1024;

    private const string Strange = "What answers at AI-Toolkit's address is not what Studio knows of AI-Toolkit.";

    /// <summary>One for the app's life. Never through a proxy: it is on this PC. The time limit is per call, below.</summary>
    public static HttpClient NewHttp() => new(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>For one answer, to its last byte.</summary>
    internal TimeSpan Most { get; init; } = TimeSpan.FromSeconds(10);

    public Task<IReadOnlyList<ToolkitJob>> JobsAsync(CancellationToken ct = default) => AskAsync(HttpMethod.Get, "/api/jobs", null, IReadOnlyList<ToolkitJob>? (answer) =>
    {
        using var json = JsonDocument.Parse(answer);
        return json.RootElement.TryGetProperty("jobs", out var jobs) && jobs.ValueKind == JsonValueKind.Array ? [.. jobs.EnumerateArray().Select(JobOf).OfType<ToolkitJob>()] : null;
    }, ct);

    public async Task<ToolkitJob?> JobAsync(string id, CancellationToken ct = default) => (await AskAsync(HttpMethod.Get, $"/api/jobs?id={Uri.EscapeDataString(id)}", null, answer =>
    {
        using var json = JsonDocument.Parse(answer);
        return json.RootElement.ValueKind == JsonValueKind.Null ? new Found(null) : JobOf(json.RootElement) is { } job ? new Found(job) : null;
    }, ct).ConfigureAwait(false)).Job;

    public Task<ToolkitFolders> FoldersAsync(CancellationToken ct = default) => AskAsync(HttpMethod.Get, "/api/settings", null, answer => FoldersOf(answer.Span), ct);

    public async Task<bool> IsQueueOnAsync(string card, CancellationToken ct = default) => await AskAsync(HttpMethod.Get, "/api/queue", null, answer =>
    {
        using var json = JsonDocument.Parse(answer);
        return json.RootElement.TryGetProperty("queues", out var queues) && queues.ValueKind == JsonValueKind.Array
            ? queues.EnumerateArray().Any(q => TextOf(q, "gpu_ids") == card && IsTrue(q, "is_running")) ? "on" : "off"
            : null;
    }, ct).ConfigureAwait(false) == "on";

    public Task<string> CreateAsync(string name, string card, JsonObject config, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);

        string body;
        try
        {
            body = new JsonObject { ["name"] = name, ["gpu_ids"] = card, ["job_config"] = config.DeepClone() }.ToJsonString();
        }
        catch (InvalidOperationException ex)
        {
            // Half a character, as a text has that was cut in the middle of an emoji.
            return Task.FromException<string>(new ToolkitException(ToolkitProblem.Unsendable, "The job to train like has a damaged text in its settings, and AI-Toolkit cannot be given a copy of it. Choose another one.", ex));
        }

        return AskAsync(HttpMethod.Post, "/api/jobs", body, answer =>
        {
            using var json = JsonDocument.Parse(answer);
            return TextOf(json.RootElement, "id") is { Length: > 0 } id ? id : null;
        }, ct);
    }

    // AI-Toolkit changes things with GET too.
    public Task EnqueueAsync(string id, CancellationToken ct = default) => DoAsync($"/api/jobs/{Uri.EscapeDataString(id)}/start", ct);

    public Task TurnQueueOnAsync(string card, CancellationToken ct = default) => DoAsync($"/api/queue/{Uri.EscapeDataString(card)}/start", ct);

    public Task StopAsync(string id, CancellationToken ct = default) => DoAsync($"/api/jobs/{Uri.EscapeDataString(id)}/stop", ct);

    public Task TakeOutOfQueueAsync(string id, CancellationToken ct = default) => DoAsync($"/api/jobs/{Uri.EscapeDataString(id)}/mark_stopped", ct);

    private Task DoAsync(string path, CancellationToken ct) => AskAsync(HttpMethod.Get, path, null, _ => "done", ct);

    /// <param name="read">Null: that is no answer of AI-Toolkit's.</param>
    private async Task<T> AskAsync<T>(HttpMethod method, string path, string? body, Func<ReadOnlyMemory<byte>, T?> read, CancellationToken ct) where T : class
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Most);
        try
        {
            using var request = new HttpRequestMessage(method, Address + path);
            if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            switch (response.StatusCode)
            {
                case HttpStatusCode.Unauthorized: throw new ToolkitException(ToolkitProblem.Locked, "AI-Toolkit asks for a password, and Studio cannot give it one yet.");
                case HttpStatusCode.Conflict: throw new ToolkitException(ToolkitProblem.NameTaken, "AI-Toolkit has a job with this name already.");
                case var status when !response.IsSuccessStatusCode: throw new ToolkitException(ToolkitProblem.Refused, $"AI-Toolkit refused: it answered with the error {(int)status}.");
            }

            return await ReadAsync(response, read, limit.Token).ConfigureAwait(false) ?? throw new ToolkitException(ToolkitProblem.Refused, Strange);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            throw new ToolkitException(ToolkitProblem.NotThere, "AI-Toolkit is not running.", ex);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ToolkitException(ToolkitProblem.NotThere, "AI-Toolkit does not answer right now.");
        }
    }

    private static async Task<T?> ReadAsync<T>(HttpResponseMessage response, Func<ReadOnlyMemory<byte>, T?> read, CancellationToken ct) where T : class
    {
        var bytes = new byte[64 * 1024];
        try
        {
            using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            var length = 0;
            while (await stream.ReadAsync(bytes.AsMemory(length), ct).ConfigureAwait(false) is > 0 and var more)
            {
                length += more;
                if (length < bytes.Length) continue;
                if (length >= MostBytes) return null;

                var larger = new byte[bytes.Length * 2];
                bytes.CopyTo(larger, 0);
                CryptographicOperations.ZeroMemory(bytes);
                bytes = larger;
            }

            try
            {
                return read(bytes.AsMemory(0, length));
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                // Not handed on: its text may quote the answer.
                return null;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private static ToolkitFolders? FoldersOf(ReadOnlySpan<byte> answer)
    {
        string? output = null, datasets = null;
        var json = new Utf8JsonReader(answer);
        if (!json.Read() || json.TokenType != JsonTokenType.StartObject) return null;

        while (json.Read() && json.TokenType == JsonTokenType.PropertyName)
        {
            var (isOutput, isDatasets) = (json.ValueTextEquals("TRAINING_FOLDER"), json.ValueTextEquals("DATASETS_FOLDER"));
            json.Read();
            if (isOutput || isDatasets)
            {
                if (json.TokenType != JsonTokenType.String) return null;
                if (isOutput) output = json.GetString();
                else datasets = json.GetString();
            }

            json.Skip();
        }

        // Without the whole answer it is not known whether another one of the same name follows.
        return json.TokenType == JsonTokenType.EndObject && Path.IsPathFullyQualified(output ?? "") && Path.IsPathFullyQualified(datasets ?? "") ? new ToolkitFolders(output!, datasets!) : null;
    }

    private sealed record Found(ToolkitJob? Job);

    private static ToolkitJob? JobOf(JsonElement job)
    {
        if (TextOf(job, "id") is not { Length: > 0 } id || TextOf(job, "name") is not { Length: > 0 } name) return null;

        // The mark comes first, the word when the training has noticed it.
        var status = StatusOf(TextOf(job, "status"));
        if (status == ToolkitStatus.Running && (IsTrue(job, "stop") || IsTrue(job, "return_to_queue"))) status = ToolkitStatus.Stopping;

        return new ToolkitJob(
            id, name, TextOf(job, "gpu_ids") ?? "", status, job.TryGetProperty("step", out var step) && step.ValueKind == JsonValueKind.Number && step.TryGetInt32(out var at) ? at : 0,
            TextOf(job, "info") ?? "", TextOf(job, "speed_string") ?? "",
            job.TryGetProperty("created_at", out var made) && made.ValueKind == JsonValueKind.String && made.TryGetDateTimeOffset(out var created) ? created : null, ConfigOf(TextOf(job, "job_config")))
        {
            IsPutBack = status == ToolkitStatus.Queued && IsTrue(job, "return_to_queue")
        };
    }

    private static ToolkitStatus StatusOf(string? word) => word switch
    {
        "stopped" => ToolkitStatus.Stopped,
        "queued" => ToolkitStatus.Queued,
        "running" => ToolkitStatus.Running,
        "stopping" => ToolkitStatus.Stopping,
        "completed" => ToolkitStatus.Completed,
        "error" => ToolkitStatus.Error,
        _ => ToolkitStatus.Unknown
    };

    private static JsonObject? ConfigOf(string? text)
    {
        try
        {
            // One name twice would only throw when somebody looks at it.
            return string.IsNullOrEmpty(text) ? null : JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false }) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? TextOf(JsonElement from, string name) =>
        from.ValueKind == JsonValueKind.Object && from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool IsTrue(JsonElement from, string name) => from.ValueKind == JsonValueKind.Object && from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}
