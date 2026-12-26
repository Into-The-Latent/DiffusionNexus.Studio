using System.Net;
using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Core.Library;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace DiffusionNexus.Studio.Civitai.Tests;

/// <summary>
/// The paced door to Civitai's preview pictures (#51): which address is asked for, that every request waits its turn, and what each answer means.
/// A fake client answers; only the opt-in test at the end reaches the real server.
/// </summary>
public sealed class CivitaiPreviewPicturesTests
{
    private const string Still = "https://image.civitai.com/x/guid/original=true/1.jpeg";

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4];

    /// <summary>What happened, in order: "wait 1500", "ask https://…".</summary>
    private readonly List<string> _calls = [];

    private readonly FakeSite _site;
    private readonly CivitaiRateLimitCooldown _cooldown;
    private readonly CivitaiPreviewPictures _pictures;
    private long _now;

    public CivitaiPreviewPicturesTests()
    {
        _site = new FakeSite(_calls);
        _cooldown = new CivitaiRateLimitCooldown(
            clock: () => _now,
            delay: (d, _) => { _calls.Add($"cooldown {d.TotalMilliseconds:0}"); _now += (long)d.TotalMilliseconds; return Task.CompletedTask; });
        _pictures = new CivitaiPreviewPictures(_site, new RecordingPacer(_calls), _cooldown);
    }

    private sealed class RecordingPacer(List<string> calls) : ICivitaiRequestPacer
    {
        public Task WaitAsync(CancellationToken ct = default) => throw new NotSupportedException("a caller names its own interval");

        public Task WaitAsync(TimeSpan minInterval, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            calls.Add($"wait {minInterval.TotalMilliseconds:0}");
            return Task.CompletedTask;
        }
    }

    private sealed class FakeSite(List<string> calls) : ICivitaiSiteClient
    {
        /// <summary>What the picture's file holds.</summary>
        public byte[] Bytes { get; set; } = Jpeg;

        /// <summary>When set, every call throws it.</summary>
        public Exception? Throws { get; set; }

        /// <summary>The whole chunks that were taken.</summary>
        public int Taken { get; private set; }

        public Task<string?> GetGenerationDataJsonAsync(long imageId, string apiKey, CancellationToken ct = default) => throw new NotSupportedException();

        public async Task DownloadImageAsync(string url, Stream destination, CancellationToken ct = default)
        {
            calls.Add($"ask {url}");
            if (Throws is not null) throw Throws;

            foreach (var chunk in Bytes.Chunk(81920))
            {
                await destination.WriteAsync(chunk, ct);
                Taken += chunk.Length;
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

    [Fact]
    public async Task EveryRequest_WaitsForThePacer_WithTheBackgroundInterval()
    {
        await _pictures.FetchAsync(Still, isVideo: false);

        _calls.Should().Equal(
            $"wait {CivitaiApiGateway.BackgroundInterval.TotalMilliseconds:0}", "ask https://image.civitai.com/x/guid/width=450/1.jpeg");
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

    [Theory]
    [InlineData(404, PreviewFetchOutcome.Gone)]
    [InlineData(403, PreviewFetchOutcome.Gone)]
    [InlineData(410, PreviewFetchOutcome.Gone)]
    [InlineData(408, PreviewFetchOutcome.NotReachable)]
    [InlineData(500, PreviewFetchOutcome.NotReachable)]
    [InlineData(503, PreviewFetchOutcome.NotReachable)]
    [InlineData(null, PreviewFetchOutcome.NotReachable)]
    public async Task Statuses(int? status, PreviewFetchOutcome outcome)
    {
        _site.Throws = new HttpRequestException("as the server says it", null, (HttpStatusCode?)status);

        var fetch = await _pictures.FetchAsync(Still, isVideo: false);

        fetch.Outcome.Should().Be(outcome);
        fetch.Bytes.Should().BeNull();
        fetch.Reason.Should().Be("as the server says it");
        _cooldown.IntervalMultiplier.Should().Be(1);
    }

    [Fact]
    public async Task A429_TellsTheCooldown()
    {
        _site.Throws = new HttpRequestException("too many", null, HttpStatusCode.TooManyRequests);

        (await _pictures.FetchAsync(Still, isVideo: false)).Outcome.Should().Be(PreviewFetchOutcome.NotReachable);

        _cooldown.IntervalMultiplier.Should().BeGreaterThan(1);

        // The next one waits for the cooldown first, and then with the wider spacing.
        _site.Throws = null;
        _calls.Clear();
        (await _pictures.FetchAsync(Still, isVideo: false)).Outcome.Should().Be(PreviewFetchOutcome.Fetched);
        _calls.Take(2).Should().Equal(
            $"cooldown {CivitaiRateLimitCooldown.DefaultCooldown.TotalMilliseconds:0}", $"wait {CivitaiApiGateway.BackgroundInterval.TotalMilliseconds * 2:0}");
    }

    [Fact]
    public async Task MoreThan4Mb_IsTooLarge()
    {
        _site.Bytes = new byte[CivitaiPreviewPictures.MaxBytes + 1];

        var fetch = await _pictures.FetchAsync(Still, isVideo: false);

        fetch.Outcome.Should().Be(PreviewFetchOutcome.TooLarge);
        fetch.Bytes.Should().BeNull();
        _site.Taken.Should().BeLessThanOrEqualTo((int)CivitaiPreviewPictures.MaxBytes);
    }

    [Fact]
    public async Task Exactly4Mb_IsTaken()
    {
        _site.Bytes = new byte[CivitaiPreviewPictures.MaxBytes];

        (await _pictures.FetchAsync(Still, isVideo: false)).Bytes.Should().HaveCount((int)CivitaiPreviewPictures.MaxBytes);
    }

    [Fact]
    public async Task ATimeout_IsNotReachable()
    {
        _site.Throws = new TimeoutException("too slow");

        (await _pictures.FetchAsync(Still, isVideo: false)).Should().Be(new PreviewFetch(PreviewFetchOutcome.NotReachable, null, "too slow"));
    }

    [Fact]
    public async Task AConnectionThatBreaksOff_IsNotReachable()
    {
        _site.Throws = new IOException("reset");

        (await _pictures.FetchAsync(Still, isVideo: false)).Outcome.Should().Be(PreviewFetchOutcome.NotReachable);
    }

    // A client's own limit ends a request with a cancel nobody here asked for.
    [Fact]
    public async Task ACancelThatIsNotTheCallers_IsNotReachable()
    {
        _site.Throws = new TaskCanceledException();

        (await _pictures.FetchAsync(Still, isVideo: false)).Outcome.Should().Be(PreviewFetchOutcome.NotReachable);
    }

    [Fact]
    public async Task SentToAnotherSite_IsGone()
    {
        _site.Throws = new InvalidOperationException(CivitaiSiteClient.OtherSiteText);

        (await _pictures.FetchAsync(Still, isVideo: false)).Should().Be(new PreviewFetch(PreviewFetchOutcome.Gone, null, CivitaiSiteClient.OtherSiteText));
    }

    [Fact]
    public async Task AnEmptyAnswer_IsGone()
    {
        _site.Bytes = [];

        var fetch = await _pictures.FetchAsync(Still, isVideo: false);

        fetch.Outcome.Should().Be(PreviewFetchOutcome.Gone);
        fetch.Bytes.Should().BeNull();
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
