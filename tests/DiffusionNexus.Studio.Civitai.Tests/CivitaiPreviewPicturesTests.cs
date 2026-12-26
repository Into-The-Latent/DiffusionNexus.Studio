using System.Collections.Concurrent;
using System.Net;
using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Core.Library;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace DiffusionNexus.Studio.Civitai.Tests;

/// <summary>
/// The paced door to Civitai's preview pictures (#51): which address is asked for, that every request waits its turn, and what each answer means.
/// A fake client or a fake server answers; only the opt-in test at the end reaches the real one.
/// </summary>
public sealed class CivitaiPreviewPicturesTests
{
    private const string Still = "https://image.civitai.com/x/guid/original=true/1.jpeg";

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4];

    /// <summary>What happened, in order: "own 1500" (the door's own interval), "wait 0" (the pacer), "ask https://…". Two calls at once record from two threads.</summary>
    private readonly ConcurrentQueue<string> _calls = new();

    private readonly FakeSite _site;
    private readonly CivitaiRateLimitCooldown _cooldown;
    private readonly CivitaiPreviewPictures _pictures;
    private long _now;

    public CivitaiPreviewPicturesTests()
    {
        _site = new FakeSite(_calls);
        _cooldown = new CivitaiRateLimitCooldown(
            clock: () => _now,
            delay: (d, _) => { _calls.Enqueue($"cooldown {d.TotalMilliseconds:0}"); _now += (long)d.TotalMilliseconds; return Task.CompletedTask; });
        _pictures = Door(new RecordingPacer(_calls));
    }

    /// <summary>The door on the test's clock. Its own interval takes no time but on that clock.</summary>
    /// <param name="holds">When given, the door's own interval ends only with it.</param>
    private CivitaiPreviewPictures Door(ICivitaiRequestPacer pacer, ICivitaiSiteClient? site = null, Task? holds = null) => new(
        site ?? _site, pacer, _cooldown, clock: () => _now,
        delay: async (d, ct) =>
        {
            _calls.Enqueue($"own {d.TotalMilliseconds:0}");
            if (holds is not null) await holds.WaitAsync(ct);
            _now += (long)d.TotalMilliseconds;
        });

    private sealed class RecordingPacer(ConcurrentQueue<string> calls) : ICivitaiRequestPacer
    {
        public Task WaitAsync(CancellationToken ct = default) => throw new NotSupportedException("a caller names its own interval");

        public Task WaitAsync(TimeSpan minInterval, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            calls.Enqueue($"wait {minInterval.TotalMilliseconds:0}");
            return Task.CompletedTask;
        }
    }

    private sealed class FakeSite(ConcurrentQueue<string> calls) : ICivitaiSiteClient
    {
        private long _taken;

        /// <summary>What the picture's file holds.</summary>
        public byte[] Bytes { get; set; } = Jpeg;

        /// <summary>When set, every call throws it.</summary>
        public Exception? Throws { get; set; }

        /// <summary>The bytes of the whole chunks that were taken.</summary>
        public long Taken => Interlocked.Read(ref _taken);

        public Task<string?> GetGenerationDataJsonAsync(long imageId, string apiKey, CancellationToken ct = default) => throw new NotSupportedException();

        public async Task DownloadImageAsync(string url, Stream destination, CancellationToken ct = default)
        {
            calls.Enqueue($"ask {url}");
            if (Throws is not null) throw Throws;

            foreach (var chunk in Bytes.Chunk(81920))
            {
                await destination.WriteAsync(chunk, ct);
                Interlocked.Add(ref _taken, chunk.Length);
            }
        }
    }

    [Fact]
    public async Task AStill_IsAskedForAt450Px()
    {
        var fetch = await _pictures.FetchAsync(Still, isVideo: false);

        fetch.Outcome.Should().Be(PreviewFetchOutcome.Fetched);
        fetch.Bytes.Should().Equal(Jpeg);
        fetch.Reason.Should().BeNull();
        _calls.Should().Contain("ask https://image.civitai.com/x/guid/width=450/1.jpeg");
    }

    [Fact]
    public async Task AVideo_IsAskedForItsPoster()
    {
        var fetch = await _pictures.FetchAsync("https://image.civitai.com/x/guid/original=true/clip.mp4", isVideo: true);

        fetch.Outcome.Should().Be(PreviewFetchOutcome.Fetched);
        _calls.Should().Contain("ask https://image.civitai.com/x/guid/width=450,anim=false,transcode=true/clip.jpeg");
    }

    // What is waited inside the pacer's one slot holds back whoever comes next (review round 1).
    [Fact]
    public async Task ItsOwnInterval_IsWaitedOutsideThePacer()
    {
        await _pictures.FetchAsync(Still, isVideo: false);
        _now += 400;
        await _pictures.FetchAsync(Still, isVideo: false);
        _now += 5000;
        await _pictures.FetchAsync(Still, isVideo: false);

        const string ask = "ask https://image.civitai.com/x/guid/width=450/1.jpeg";
        _calls.Should().Equal("wait 0", ask, "own 1100", "wait 0", ask, "wait 0", ask);
    }

    // A search in Browse Civitai while a pass runs: the next picture waits already.
    [Fact]
    public async Task ACallTheUserWaitsFor_IsHeldBackByItsOwnIntervalAtMost()
    {
        var delays = new List<TimeSpan>();
        var pacer = new CivitaiRequestPacer(
            clock: () => _now, delay: (d, _) => { delays.Add(d); _now += (long)d.TotalMilliseconds; return Task.CompletedTask; });
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var door = Door(pacer, holds: gate.Task);
        await door.FetchAsync(Still, isVideo: false);
        var next = door.FetchAsync(Still, isVideo: false);
        _calls.Should().EndWith("own 1500");

        var search = pacer.WaitAsync(CivitaiApiGateway.InteractiveInterval);

        search.IsCompletedSuccessfully.Should().BeTrue("the picture that waits is not in the slot");
        delays.Should().Equal(CivitaiApiGateway.InteractiveInterval);
        gate.SetResult();
        await next;
    }

    [Fact]
    public async Task TwoCallsAtOnce_GoOutOneAfterTheOther()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var door = Door(new RecordingPacer(_calls), holds: gate.Task);
        await door.FetchAsync(Still, isVideo: false);
        _calls.Clear();

        var first = door.FetchAsync(Still, isVideo: false);
        var second = door.FetchAsync(Still, isVideo: false);
        _calls.Should().Equal("own 1500");
        gate.SetResult();
        await Task.WhenAll(first, second);

        // The download is not in the slot: the first one's may end after the second one's wait has begun.
        _calls.Where(c => !c.StartsWith("ask")).Should().Equal("own 1500", "wait 0", "own 1500", "wait 0");
        _calls.Where(c => c.StartsWith("ask")).Should().HaveCount(2);
    }

    [Fact]
    public async Task ACooldownOfTheApi_WidensTheInterval_AndWhatIsLeftOfItIsWaitedFor()
    {
        await _pictures.FetchAsync(Still, isVideo: false);
        _cooldown.OnRateLimited(TimeSpan.FromSeconds(5));
        _calls.Clear();

        await _pictures.FetchAsync(Still, isVideo: false);

        _calls.Take(3).Should().Equal("own 3000", "cooldown 2000", "wait 0");
    }

    // A search draws a 429 while the next picture waits out its 1.5 s: the picture must not go out into it (review round 2).
    [Fact]
    public async Task ACooldownTheApiDrewDuringItsOwnInterval_IsWaitedOutToo()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var door = Door(new RecordingPacer(_calls), holds: gate.Task);
        await door.FetchAsync(Still, isVideo: false);
        _calls.Clear();
        var next = door.FetchAsync(Still, isVideo: false);

        _cooldown.OnRateLimited(TimeSpan.FromSeconds(10));
        gate.SetResult();
        await next;

        _calls.Should().Equal("own 1500", "cooldown 8500", "wait 0", "ask https://image.civitai.com/x/guid/width=450/1.jpeg");
    }

    [Fact]
    public async Task ACallCancelledWhileItWaits_LeavesTheSlotFree()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var door = Door(new RecordingPacer(_calls), holds: gate.Task);
        await door.FetchAsync(Still, isVideo: false);
        using var stop = new CancellationTokenSource();
        var waiting = door.FetchAsync(Still, isVideo: false, stop.Token);
        _calls.Should().EndWith("own 1500");

        await stop.CancelAsync();
        await waiting.Invoking(w => w).Should().ThrowAsync<OperationCanceledException>();
        gate.SetResult();

        (await door.FetchAsync(Still, isVideo: false)).Outcome.Should().Be(PreviewFetchOutcome.Fetched);
    }

    [Theory]
    [InlineData("https://example.com/a.jpg", false)]
    [InlineData("http://image.civitai.com/a/b/c.jpeg", false)]
    [InlineData("https://example.com/a.mp4", true)]
    [InlineData("", false)]
    public async Task AnAddressOfAnotherHost_IsNotCivitai_WithoutARequest(string url, bool isVideo)
    {
        var fetch = await _pictures.FetchAsync(url, isVideo);

        fetch.Outcome.Should().Be(PreviewFetchOutcome.NotCivitai);
        fetch.Bytes.Should().BeNull();
        _calls.Should().BeEmpty();
    }

    // One of Civitai's own, but not where its pictures are: the small one can only be asked for there.
    [Fact]
    public async Task AnAddressOnCivitaisDomainsThatIsNotThePictureServer_IsNotCivitai()
    {
        (await _pictures.FetchAsync("https://civitai.com/a/b/c.jpeg", isVideo: false)).Outcome.Should().Be(PreviewFetchOutcome.NotCivitai);
        (await _pictures.FetchAsync("https://image.civitai.com.example.com/a/b/c.jpeg", isVideo: false)).Outcome.Should().Be(PreviewFetchOutcome.NotCivitai);
        (await _pictures.FetchAsync("https://civitai.com/image.civitai.com/b/c.mp4", isVideo: true)).Outcome.Should().Be(PreviewFetchOutcome.NotCivitai);

        _calls.Should().BeEmpty();
    }

    // Review round 3: .NET throws for a host name it cannot read as an international one. Thrown on, it ended every pass at that row.
    [Theory]
    [InlineData("https://xn--\u00e4.civitai.com/a.jpeg")]
    [InlineData("https://image.civitai.com:99999/a.jpeg")]
    [InlineData("not an address")]
    [InlineData("")]
    public async Task AnAddressThatCannotBeRead_IsNotCivitai_AndThrowsNothing(string address)
    {
        (await _pictures.FetchAsync(address, isVideo: false)).Outcome.Should().Be(PreviewFetchOutcome.NotCivitai);
        (await _pictures.FetchAsync(address, isVideo: true)).Outcome.Should().Be(PreviewFetchOutcome.NotCivitai);

        _calls.Should().BeEmpty();
    }

    [Theory]
    [InlineData(404, PreviewFetchOutcome.Gone)]
    [InlineData(410, PreviewFetchOutcome.Gone)]
    [InlineData(401, PreviewFetchOutcome.Refused)]
    [InlineData(403, PreviewFetchOutcome.Refused)]
    [InlineData(407, PreviewFetchOutcome.Refused)]
    [InlineData(408, PreviewFetchOutcome.Failed)]
    [InlineData(500, PreviewFetchOutcome.Failed)]
    [InlineData(503, PreviewFetchOutcome.Failed)]
    [InlineData(429, PreviewFetchOutcome.RateLimited)]
    [InlineData(null, PreviewFetchOutcome.NoConnection)]
    public async Task Statuses(int? status, PreviewFetchOutcome outcome)
    {
        _site.Throws = new HttpRequestException("as the server says it", null, (HttpStatusCode?)status);

        var fetch = await _pictures.FetchAsync(Still, isVideo: false);

        fetch.Should().Be(new PreviewFetch(outcome, null, "as the server says it"));
    }

    // The picture server is not the API: its "wait" must not stop a search.
    [Fact]
    public async Task A429_DoesNotTellTheSharedCooldown()
    {
        _site.Throws = new HttpRequestException("too many", null, HttpStatusCode.TooManyRequests);

        await _pictures.FetchAsync(Still, isVideo: false);

        _cooldown.IntervalMultiplier.Should().Be(1);
        await _cooldown.WaitAsync();
        _calls.Should().NotContain(c => c.StartsWith("cooldown"));
    }

    [Fact]
    public async Task MoreThan4Mb_IsTooLarge()
    {
        _site.Bytes = new byte[CivitaiPreviewPictures.MaxBytes + 1];

        var fetch = await _pictures.FetchAsync(Still, isVideo: false);

        fetch.Outcome.Should().Be(PreviewFetchOutcome.TooLarge);
        fetch.Bytes.Should().BeNull();
        _site.Taken.Should().BeLessThanOrEqualTo(CivitaiPreviewPictures.MaxBytes);
    }

    [Fact]
    public async Task Exactly4Mb_IsTaken()
    {
        _site.Bytes = new byte[CivitaiPreviewPictures.MaxBytes];

        (await _pictures.FetchAsync(Still, isVideo: false)).Bytes.Should().HaveCount((int)CivitaiPreviewPictures.MaxBytes);
    }

    [Fact]
    public async Task ATimeout_IsFailed()
    {
        _site.Throws = new TimeoutException("too slow");

        (await _pictures.FetchAsync(Still, isVideo: false)).Should().Be(new PreviewFetch(PreviewFetchOutcome.Failed, null, "too slow"));
    }

    [Fact]
    public async Task AnAnswerThatBreaksOff_IsFailed_NotNoConnection()
    {
        // Noted for a day and tried last: as "no connection" one such picture would end every pass at its place.
        _site.Throws = new IOException("reset");

        (await _pictures.FetchAsync(Still, isVideo: false)).Should().Be(new PreviewFetch(PreviewFetchOutcome.Failed, null, "reset"));
    }

    [Fact]
    public async Task AnExceptionNobodyThoughtOf_IsFailed()
    {
        _site.Throws = new NotSupportedException("what is this");
        (await _pictures.FetchAsync(Still, isVideo: false)).Should().Be(new PreviewFetch(PreviewFetchOutcome.Failed, null, "what is this"));

        // A client's own limit ends a request with a cancel nobody here asked for.
        _site.Throws = new TaskCanceledException();
        (await _pictures.FetchAsync(Still, isVideo: false)).Outcome.Should().Be(PreviewFetchOutcome.Failed);
    }

    [Fact]
    public async Task SentToAnotherSite_IsRefused()
    {
        _site.Throws = new InvalidOperationException(CivitaiSiteClient.OtherSiteText);

        (await _pictures.FetchAsync(Still, isVideo: false)).Should().Be(new PreviewFetch(PreviewFetchOutcome.Refused, null, CivitaiSiteClient.OtherSiteText));
    }

    [Fact]
    public async Task AnEmptyAnswer_IsRefused()
    {
        _site.Bytes = [];

        var fetch = await _pictures.FetchAsync(Still, isVideo: false);

        fetch.Outcome.Should().Be(PreviewFetchOutcome.Refused);
        fetch.Bytes.Should().BeNull();
    }

    // ---------- over the real site client, on a fake server ----------

    private sealed class Server(Func<Uri, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add(request.RequestUri!.AbsoluteUri);
            return Task.FromResult(answer(request.RequestUri));
        }
    }

    private async Task<PreviewFetch> FetchFromAsync(Server server)
    {
        using var http = new HttpClient(server);
        return await Door(new RecordingPacer(_calls), new CivitaiSiteClient(http)).FetchAsync(Still, isVideo: false);
    }

    private static HttpResponseMessage SentOnTo(string address) =>
        new(HttpStatusCode.MovedPermanently) { Headers = { Location = new Uri(address) } };

    [Fact]
    public async Task OverTheRealSiteClient_APictureInTheFileStore_IsFetched()
    {
        const string stored = "https://blobs-b2.civitai.com/file/1.jpeg";
        var server = new Server(uri => uri.AbsoluteUri == stored
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Jpeg) }
            : SentOnTo(stored));

        var fetch = await FetchFromAsync(server);

        fetch.Outcome.Should().Be(PreviewFetchOutcome.Fetched);
        fetch.Bytes.Should().Equal(Jpeg);
        server.Asked.Should().Equal("https://image.civitai.com/x/guid/width=450/1.jpeg", stored);
    }

    [Fact]
    public async Task OverTheRealSiteClient_A403_IsRefused() =>
        (await FetchFromAsync(new Server(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)))).Outcome.Should().Be(PreviewFetchOutcome.Refused);

    [Fact]
    public async Task OverTheRealSiteClient_SentToAnotherSite_IsRefused_WithoutAskingIt()
    {
        var server = new Server(_ => SentOnTo("https://example.com/1.jpeg"));

        (await FetchFromAsync(server)).Outcome.Should().Be(PreviewFetchOutcome.Refused);

        server.Asked.Should().ContainSingle();
    }

    [Fact]
    public async Task TheCallersCancel_GoesOn()
    {
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();

        await _pictures.Invoking(p => p.FetchAsync(Still, isVideo: false, stop.Token)).Should().ThrowAsync<OperationCanceledException>();
        _calls.Should().BeEmpty();
    }

    /// <summary>
    /// The one test that asks the real server, once, when the variable <c>STUDIO_TESTS_ONLINE</c> is <c>1</c>: that the address of the small still
    /// answers with a small JPEG.
    /// </summary>
    [OnlineFact]
    public async Task TheRealServer_SendsASmallJpeg()
    {
        await using var provider = new ServiceCollection().AddStudioCivitai().BuildServiceProvider();

        var fetch = await provider.GetRequiredService<ICivitaiPreviewPictures>().FetchAsync(
            "https://image.civitai.com/xG1nkqKTMzGDvpLrqFT7WA/217179cb-87a0-4e96-8d77-e410f757aba0/original=true/1917130.jpeg", isVideo: false);

        fetch.Outcome.Should().Be(PreviewFetchOutcome.Fetched, fetch.Reason);
        fetch.Bytes!.Length.Should().BeLessThan(1_000_000);
        PreviewPictureType.Of(fetch.Bytes)!.MimeType.Should().Be("image/jpeg");
    }

    private sealed class OnlineFactAttribute : FactAttribute
    {
        public const string Variable = "STUDIO_TESTS_ONLINE";

        public OnlineFactAttribute()
        {
            if (Environment.GetEnvironmentVariable(Variable) != "1")
                Skip = $"Asks Civitai's real picture server: set {Variable} to 1.";
        }
    }
}
