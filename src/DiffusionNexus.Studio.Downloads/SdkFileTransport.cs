using DiffusionNexus.Installer.SDK.Services;
using DiffusionNexus.Installer.SDK.Services.Installation.Utilities;

namespace DiffusionNexus.Studio.Downloads;

/// <summary>
/// The transport on the Installer SDK's <see cref="FileDownloader.DownloadResumableAsync"/> (2.8.0): far-apart parts over
/// several connections, stalled ones replaced, a stop that keeps the part, a continue after a restart, the key only to the
/// link's own host, and the final name only when every byte is in and the hash is right. Its contract is the SDK's
/// <c>docs/version-history.md</c>, section 2.8.0.
/// </summary>
internal sealed class SdkFileTransport : IFileTransport
{
    /// <summary>The SDK's answer when this process already works on the destination.</summary>
    internal const string AlreadyRunning = "This file is already being downloaded.";

    private readonly FileDownloader _downloader;
    private readonly Func<TimeSpan, CancellationToken, Task> _wait;

    public SdkFileTransport()
        : this(CreateClient(), (wait, ct) => Task.Delay(wait, ct))
    {
    }

    /// <param name="wait">The pause before a fetch is asked again; tests pass one that does not wait.</param>
    internal SdkFileTransport(HttpClient client, Func<TimeSpan, CancellationToken, Task> wait)
    {
        _downloader = new FileDownloader(client);
        _wait = wait;
    }

    /// <summary>How often a fetch is asked again while the job's own earlier transfer still unwinds, and how long apart.</summary>
    internal const int StartAttempts = 20;
    internal static readonly TimeSpan StartRetry = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// One client for every transfer, without an overall timeout: <see cref="HttpClient.Timeout"/> bounds the whole
    /// request including the body, and a 12 GB file takes longer than any sensible value. The SDK has its own stall
    /// handling, and the queue's cancellation stops a transfer (the comment on the singleton in the SDK's
    /// <c>AddInstallationServices</c> says the same).
    /// </summary>
    private static HttpClient CreateClient() =>
        new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) }) { Timeout = Timeout.InfiniteTimeSpan };

    public async Task<TransportResult> FetchAsync(TransportRequest request, IProgress<TransportProgress> progress, CancellationToken ct)
    {
        // The request is never logged: its ToString masks the key, but nothing here prints it either way.
        var sdkRequest = new ResumableDownloadRequest
        {
            Url = request.Url,
            DestinationPath = request.DestinationPath,
            DisplayName = request.DisplayName,
            BearerToken = request.BearerToken,
            // The SDK refuses anything but 64 hex digits; a source with another hash form is downloaded unchecked.
            ExpectedSha256 = IsSha256(request.ExpectedSha256) ? request.ExpectedSha256 : null,
        };
        var report = new ProgressBridge(progress);

        for (var attempt = 1; ; attempt++)
        {
            var result = await _downloader.DownloadResumableAsync(sdkRequest, report, null, ct).ConfigureAwait(false);

            // The job's own earlier transfer (a pause a moment ago) has not let go of the file yet: never a failure of its own.
            if (result.Outcome == ResumableDownloadOutcome.Failed && result.ErrorMessage == AlreadyRunning && attempt < StartAttempts)
            {
                await _wait(StartRetry, ct).ConfigureAwait(false);
                continue;
            }

            return Map(result);
        }
    }

    public void DeletePartial(string destinationPath) => FileDownloader.DeletePartial(destinationPath);

    public long PartialBytes(string destinationPath) => FileDownloader.PartialBytes(destinationPath);

    /// <summary>The SDK's result in the queue's words.</summary>
    internal static TransportResult Map(ResumableDownloadResult result) => new(
        result.Outcome switch
        {
            ResumableDownloadOutcome.Completed => TransportOutcome.Completed,
            ResumableDownloadOutcome.HashMismatch => TransportOutcome.HashMismatch,
            _ => TransportOutcome.Failed,
        },
        result.FilePath,
        result.Sha256,
        result.StatusCode is { } status ? (int)status : null,
        result.PartialKept,
        result.ErrorMessage);

    private static bool IsSha256(string? text) => text is { Length: 64 } && text.All(char.IsAsciiHexDigit);

    /// <summary>Passes the SDK's progress on, on the reporting thread (Progress&lt;T&gt; would post to a context).</summary>
    private sealed class ProgressBridge(IProgress<TransportProgress> target) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value) =>
            target.Report(new TransportProgress(value.BytesDownloaded, value.TotalBytes, value.BytesPerSecond));
    }
}
