namespace DiffusionNexus.Studio.Downloads;

/// <summary>
/// The seam between the queue and the bytes. The real one wraps the Installer SDK's
/// <c>FileDownloader.DownloadResumableAsync</c> (2.8.0); its contract is the SDK's: the bytes go into
/// <c>&lt;destination&gt;.part</c>, the file takes its final name only when every byte is in and the hash is right, and
/// never over a file that is there. Until that package is published, <see cref="NoTransport"/> stands in.
/// </summary>
internal interface IFileTransport
{
    /// <summary>
    /// Fetches the file, or goes on with its part. A cancel keeps the part and throws <see cref="OperationCanceledException"/>.
    /// </summary>
    Task<TransportResult> FetchAsync(TransportRequest request, IProgress<TransportProgress> progress, CancellationToken ct);

    /// <summary>Deletes the part and what the transport knows about it.</summary>
    void DeletePartial(string destinationPath);

    /// <summary>How many bytes a later fetch would not fetch again; 0 when nothing could be continued.</summary>
    long PartialBytes(string destinationPath);
}

/// <param name="BearerToken">The key, read when the transfer starts; null for none. Never kept.</param>
/// <param name="ExpectedSha256">The hash the file must have; null when none is known.</param>
internal sealed record TransportRequest(string Url, string DestinationPath, string DisplayName, string? BearerToken, string? ExpectedSha256)
{
    // A record prints every member, and a request can end up in a message: the key never does.
    public override string ToString() => $"{nameof(TransportRequest)} {{ Url = {Url}, DestinationPath = {DestinationPath} }}";
}

internal enum TransportOutcome
{
    Completed,
    Failed,
    HashMismatch,
}

/// <param name="FilePath">The file under its final name; set when <see cref="TransportOutcome.Completed"/>.</param>
/// <param name="Sha256">The hash that was checked, upper-case hex; null when none was asked.</param>
/// <param name="StatusCode">The server's answer for a refused request (401, 403, 404, 410); null otherwise.</param>
/// <param name="PartialKept">Whether what arrived is kept for a later fetch.</param>
/// <param name="ErrorMessage">The transport's own sentence for a failure.</param>
internal sealed record TransportResult(
    TransportOutcome Outcome, string? FilePath, string? Sha256, int? StatusCode, bool PartialKept, string? ErrorMessage);

/// <param name="BytesDone">Every byte that is in, earlier fetches' included.</param>
internal readonly record struct TransportProgress(long BytesDone, long? BytesTotal, double BytesPerSecond);

/// <summary>
/// The stand-in until the SDK's downloader is published as a package: every fetch fails with a sentence, so the app starts,
/// the container resolves and nothing is written. Replaced by the SDK transport in #43's last step.
/// </summary>
internal sealed class NoTransport : IFileTransport
{
    public const string Message = "Downloads are not available in this build.";

    public Task<TransportResult> FetchAsync(TransportRequest request, IProgress<TransportProgress> progress, CancellationToken ct) =>
        Task.FromResult(new TransportResult(TransportOutcome.Failed, null, null, null, PartialKept: false, Message));

    public void DeletePartial(string destinationPath)
    {
    }

    public long PartialBytes(string destinationPath) => 0;
}
