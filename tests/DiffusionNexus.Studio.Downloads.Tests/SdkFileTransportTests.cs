using System.Net;
using System.Security.Cryptography;
using System.Text;
using DiffusionNexus.Installer.SDK.Services.Installation.Utilities;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Downloads.Tests.Support;
using FluentAssertions;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests;

/// <summary>
/// The transport on the Installer SDK: what each of the SDK's results becomes in the queue (with real
/// <see cref="ResumableDownloadResult"/> values), and the real transfer against a server answered in memory.
/// </summary>
public sealed class SdkFileTransportTests : IDisposable
{
    private const long MB = 1024 * 1024;

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"dn-studio-sdk-{Guid.NewGuid():N}");
    private readonly List<DownloadQueue> _queues = [];

    public SdkFileTransportTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        foreach (var queue in _queues)
            queue.Dispose();

        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // ---------- the mapping ----------

    public static TheoryData<string, ResumableDownloadResult, bool, long, DownloadState, DownloadFailureKind> Results => new()
    {
        { "completed", new() { Outcome = ResumableDownloadOutcome.Completed, FilePath = "set by the test", Sha256 = "AB" }, false, 1_000_000 * MB, DownloadState.Done, DownloadFailureKind.None },
        { "hash wrong", new() { Outcome = ResumableDownloadOutcome.HashMismatch, BytesDownloaded = 0 }, false, 1_000_000 * MB, DownloadState.Failed, DownloadFailureKind.Damaged },
        { "401, no key", new() { Outcome = ResumableDownloadOutcome.Failed, StatusCode = HttpStatusCode.Unauthorized, ErrorMessage = "401" }, false, 1_000_000 * MB, DownloadState.Failed, DownloadFailureKind.NeedsKey },
        { "401, a key", new() { Outcome = ResumableDownloadOutcome.Failed, StatusCode = HttpStatusCode.Unauthorized, ErrorMessage = "401" }, true, 1_000_000 * MB, DownloadState.Failed, DownloadFailureKind.Refused },
        { "403, a key", new() { Outcome = ResumableDownloadOutcome.Failed, StatusCode = HttpStatusCode.Forbidden, ErrorMessage = "403" }, true, 1_000_000 * MB, DownloadState.Failed, DownloadFailureKind.Refused },
        { "403, no key", new() { Outcome = ResumableDownloadOutcome.Failed, StatusCode = HttpStatusCode.Forbidden, ErrorMessage = "403" }, false, 1_000_000 * MB, DownloadState.Failed, DownloadFailureKind.NeedsKey },
        { "404", new() { Outcome = ResumableDownloadOutcome.Failed, StatusCode = HttpStatusCode.NotFound, PartialKept = true, BytesDownloaded = 10 }, false, 1_000_000 * MB, DownloadState.Failed, DownloadFailureKind.Gone },
        { "410", new() { Outcome = ResumableDownloadOutcome.Failed, StatusCode = HttpStatusCode.Gone }, false, 1_000_000 * MB, DownloadState.Failed, DownloadFailureKind.Gone },
        { "503 after the retries", new() { Outcome = ResumableDownloadOutcome.Failed, StatusCode = HttpStatusCode.ServiceUnavailable, PartialKept = true, BytesDownloaded = 5 * MB, ErrorMessage = "Service Unavailable" }, false, 1_000_000 * MB, DownloadState.Failed, DownloadFailureKind.Connection },
        { "429 after the retries", new() { Outcome = ResumableDownloadOutcome.Failed, StatusCode = HttpStatusCode.TooManyRequests, PartialKept = true, BytesDownloaded = 5 * MB }, false, 1_000_000 * MB, DownloadState.Failed, DownloadFailureKind.Connection },
        { "connection lost", new() { Outcome = ResumableDownloadOutcome.Failed, PartialKept = true, BytesDownloaded = 5 * MB, ErrorMessage = "The connection was reset." }, false, 1_000_000 * MB, DownloadState.Failed, DownloadFailureKind.Connection },
        { "a web page", new() { Outcome = ResumableDownloadOutcome.Failed, PartialKept = false, ErrorMessage = "The server sent a web page instead of the file." }, false, 1_000_000 * MB, DownloadState.Failed, DownloadFailureKind.Other },
        { "disk full", new() { Outcome = ResumableDownloadOutcome.Failed, PartialKept = true, BytesDownloaded = 5 * MB, ErrorMessage = "There is not enough space on the disk." }, false, 50 * MB, DownloadState.Failed, DownloadFailureKind.NoSpace },
        { "a file under the name", new() { Outcome = ResumableDownloadOutcome.Failed, ErrorMessage = "A file with this name is already there." }, false, 1_000_000 * MB, DownloadState.Failed, DownloadFailureKind.Other },
    };

    [Theory]
    [MemberData(nameof(Results))]
    public async Task Mapping_RealSdkResults_GiveTheJobState(
        string situation, ResumableDownloadResult sdk, bool withKey, long freeAfterwards, DownloadState state, DownloadFailureKind failure)
    {
        var transport = new FakeTransport();
        var keys = new FakeKeys { Civitai = withKey ? "fixture-key" : null };
        var free = 1_000_000 * MB;
        var queue = Queue(transport, keys, () => free);
        await queue.StartAsync();
        await queue.AddAsync([Request()]);
        var fetch = await transport.FetchNumberAsync(1);

        free = freeAfterwards;
        var mapped = SdkFileTransport.Map(sdk.FilePath is null ? sdk : sdk with { FilePath = fetch.Request.DestinationPath });
        fetch.Finish(mapped);

        await Wait.Until(() => queue.Current.Jobs.Single().State is DownloadState.Done or DownloadState.Failed, situation);
        var job = queue.Current.Jobs.Single();
        (job.State, job.Failure).Should().Be((state, failure), situation);
        if (failure == DownloadFailureKind.Other)
            job.Message.Should().Be($"The download failed: {sdk.ErrorMessage}");
    }

    [Fact]
    public void Mapping_KeepsTheSdksValues()
    {
        var mapped = SdkFileTransport.Map(new ResumableDownloadResult
        {
            Outcome = ResumableDownloadOutcome.Failed, StatusCode = HttpStatusCode.NotFound, PartialKept = true, ErrorMessage = "Not Found",
        });

        mapped.Should().Be(new TransportResult(TransportOutcome.Failed, null, null, 404, true, "Not Found"));
    }

    // ---------- the real transfer, against a server in memory ----------

    [Fact]
    public async Task Fetch_TheFileArrives_UnderItsName_WithTheHash()
    {
        var bytes = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("plastic toy world ", 5000)));
        var sha = Convert.ToHexString(SHA256.HashData(bytes));
        var server = new Server(bytes);
        var transport = new SdkFileTransport(new HttpClient(server), (_, _) => Task.CompletedTask);
        var destination = Path.Combine(_root, "toy.safetensors");
        var seen = new List<TransportProgress>();

        var result = await transport.FetchAsync(
            new TransportRequest("https://civitai.com/api/download/models/1", destination, "Toy", "fixture-key", sha.ToLowerInvariant()),
            new Collect(seen), CancellationToken.None);

        result.Should().Be(new TransportResult(TransportOutcome.Completed, destination, sha, null, false, null));
        File.ReadAllBytes(destination).Should().Equal(bytes);
        File.Exists(destination + ".part").Should().BeFalse();
        seen.Should().NotBeEmpty();
        seen[^1].BytesDone.Should().Be(bytes.Length);
        server.Authorizations.Should().Contain("Bearer fixture-key", "the key goes to the link's own host");
    }

    [Fact]
    public async Task Fetch_404_ComesBackWithItsStatus()
    {
        var transport = new SdkFileTransport(new HttpClient(new Server(null)), (_, _) => Task.CompletedTask);

        var result = await transport.FetchAsync(
            new TransportRequest("https://civitai.com/api/download/models/1", Path.Combine(_root, "gone.safetensors"), "Gone", null, null),
            new Collect([]), CancellationToken.None);

        (result.Outcome, result.StatusCode).Should().Be((TransportOutcome.Failed, 404));
    }

    [Fact]
    public async Task Fetch_WhileTheJobsEarlierTransferStillRuns_WaitsForIt_InsteadOfFailing()
    {
        var bytes = Encoding.UTF8.GetBytes("bytes");
        var gate = new TaskCompletionSource();
        var server = new Server(bytes) { Gate = gate.Task };
        var waits = 0;
        Task<TransportResult>? first = null;

        // Until the first transfer has let go of the file, however long a busy PC takes for it: the second one's next look finds the place free.
        var transport = new SdkFileTransport(new HttpClient(server), async (_, _) =>
        {
            Interlocked.Increment(ref waits);
            gate.TrySetResult();
            await first!;
        });
        var request = new TransportRequest("https://civitai.com/api/download/models/1", Path.Combine(_root, "same.safetensors"), "Same", null, null);

        first = transport.FetchAsync(request, new Collect([]), CancellationToken.None);
        await Wait.Until(() => server.Requests > 0, "the first transfer to ask the server");
        var second = await transport.FetchAsync(request, new Collect([]), CancellationToken.None);

        // Whoever did not wait has not opened it.
        gate.TrySetResult();
        (await first).Outcome.Should().Be(TransportOutcome.Completed);
        waits.Should().BeGreaterThan(0, "the second fetch waited for the first instead of failing with \"already being downloaded\"");
        second.ErrorMessage.Should().NotBe(SdkFileTransport.AlreadyRunning);
    }

    // ---------- helpers ----------

    private DownloadQueue Queue(FakeTransport transport, FakeKeys keys, Func<long?> free)
    {
        var settings = new Mock<IStudioSettingsStore>();
        settings.Setup(s => s.LoadAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SettingsLoad(new StudioSettings(UpdateChannel.Stable), false));
        var queue = new DownloadQueue(transport, settings.Object, keys, [new FakeHandler()], new DownloadsOptions(Path.Combine(_root, "downloads.json"))
        {
            FreeSpace = _ => free(),
        });
        _queues.Add(queue);
        return queue;
    }

    private DownloadRequest Request() => new()
    {
        Key = "civitai:file:1",
        Title = "Toy",
        Detail = "v1",
        Kind = DownloadKind.Lora,
        Url = "https://civitai.com/api/download/models/1",
        Auth = DownloadAuth.Civitai,
        FileName = "toy.safetensors",
        TargetDirectory = Path.Combine(_root, "loras"),
        SizeBytes = 10 * MB,
        AskedBy = "a link",
    };

    private sealed class Collect(List<TransportProgress> seen) : IProgress<TransportProgress>
    {
        public void Report(TransportProgress value)
        {
            lock (seen) seen.Add(value);
        }
    }

    /// <summary>Answers every request with the file (with its length and a version), or 404 without one.</summary>
    private sealed class Server(byte[]? file) : HttpMessageHandler
    {
        private int _requests;

        public List<string> Authorizations { get; } = [];

        public Task? Gate { get; init; }

        public int Requests => Volatile.Read(ref _requests);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref _requests);
            lock (Authorizations)
                Authorizations.Add(request.Headers.Authorization?.ToString() ?? "");

            if (Gate is { } gate)
                await gate.WaitAsync(ct);

            if (file is null)
                return new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request };

            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(file), RequestMessage = request };
            response.Content.Headers.ContentLength = file.Length;
            response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
            response.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"v1\"");
            response.Headers.AcceptRanges.Add("bytes");
            return response;
        }
    }
}
