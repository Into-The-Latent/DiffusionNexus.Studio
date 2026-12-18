using System.Text.Json;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;

namespace DiffusionNexus.Studio.Downloads.Civitai;

/// <summary>
/// A LoRA file has arrived: it goes into the library with the path it got (the payload is the <see cref="LoraToAdd"/> the
/// offers wrote). When the library refuses, the answer says so and the queue hands the job over again at its next start.
/// </summary>
public sealed class LoraDownloadHandler(ILoraLibrary library, IStudioDatabase database) : IDownloadKindHandler
{
    public DownloadKind Kind => DownloadKind.Lora;

    /// <summary>How long a file that arrives while the library opens waits for it, before it says so.</summary>
    public TimeSpan OpeningWait { get; init; } = TimeSpan.FromMinutes(2);

    public async Task<string?> ArrivedAsync(DownloadJob job, string finalPath, string? sha256, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(job);

        LoraToAdd? lora = null;
        try
        {
            if (job.Request.Payload is { } payload)
                lora = JsonSerializer.Deserialize<LoraToAdd>(payload);
        }
        catch (JsonException)
        {
        }

        if (lora is null)
            return NotAdded("the download carried no details");

        lora = lora with { File = lora.File with { LocalPath = finalPath, Sha256 = lora.File.Sha256 ?? sha256 } };

        try
        {
            // At start, a job handed over again meets a library that is still opening: it waits instead of failing.
            await WhileOpeningAsync(ct).ConfigureAwait(false);
            await library.AddDownloadedAsync(lora, ct).ConfigureAwait(false);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return NotAdded(ex.Message);
        }
    }

    private static string NotAdded(string reason) =>
        $"The file is saved, but Studio could not add it to the library: {reason.TrimEnd('.')}.";

    private async Task WhileOpeningAsync(CancellationToken ct)
    {
        if (!database.Status.IsOpening())
            return;

        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged()
        {
            if (!database.Status.IsOpening())
                opened.TrySetResult();
        }

        database.Changed += OnChanged;
        try
        {
            // It may have opened between the first look and the subscription.
            OnChanged();
            await opened.Task.WaitAsync(OpeningWait, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // Still opening: AddDownloadedAsync says so, and the job is handed over again at the next start.
        }
        finally
        {
            database.Changed -= OnChanged;
        }
    }
}
