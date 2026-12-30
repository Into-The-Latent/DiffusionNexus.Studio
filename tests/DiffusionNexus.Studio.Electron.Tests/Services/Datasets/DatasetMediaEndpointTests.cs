using System.Net;
using System.Net.Http.Headers;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Datasets;

/// <summary>Dataset pictures over HTTP: only files Studio listed, by a key, never by a path.</summary>
public sealed class DatasetMediaEndpointTests : IAsyncLifetime
{
    private readonly DatasetFixture _fixture = new();
    private readonly DatasetMediaKeys _keys = new();
    private readonly FakeVideoPictures _windows = new();
    private DatasetPreviews _previews = null!;
    private WebApplication _app = null!;
    private HttpClient _http = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(_keys);
        builder.Services.AddSingleton(_previews = new DatasetPreviews(_fixture.Previews, videos: _windows));
        _app = builder.Build();
        DatasetMediaEndpoint.Map(_app);
        await _app.StartAsync();
        _http = new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.DisposeAsync();
        _fixture.Dispose();
    }

    private DatasetMedia Media(string name, string dataset = "set") =>
        _fixture.Content(dataset, 1).Items.Select(i => i.Media).Single(m => m.Name == name);

    [Fact]
    public async Task Thumb_IsTheSmallPreview_AndFullTheFile_BothCachedForGood()
    {
        var path = _fixture.Picture(@"100% #1 & more\V1\a #1.png", 900, 900);
        var media = Media("a #1.png", "100% #1 & more");

        using var thumb = await _http.GetAsync(_keys.Url(media, MediaSize.Thumb));
        using var full = await _http.GetAsync(_keys.Url(media, MediaSize.Full));

        thumb.Content.Headers.ContentType!.MediaType.Should().Be("image/webp");
        full.Content.Headers.ContentType!.MediaType.Should().Be("image/png");
        (await full.Content.ReadAsByteArrayAsync()).Should().Equal(File.ReadAllBytes(path));
        foreach (var answer in new[] { thumb, full })
        {
            answer.Headers.CacheControl!.ToString().Should().Contain("immutable");
            answer.Headers.GetValues("X-Content-Type-Options").Should().Equal("nosniff");
        }
    }

    [Fact]
    public async Task AKeyNobodyGaveOut_IsNotFound()
    {
        var path = _fixture.Picture(@"set\V1\a.png");
        foreach (var url in new[] { new string('0', 32), Uri.EscapeDataString(path), "..%2F..%2Fa.png", "x" })
            (await _http.GetAsync($"datasets-media/{url}?size=full")).StatusCode.Should().Be(HttpStatusCode.NotFound, url);
    }

    [Fact]
    public async Task AFileThatIsGone_IsNotFound()
    {
        _fixture.Picture(@"set\V1\a.png");
        var media = Media("a.png");
        var url = _keys.Url(media, MediaSize.Full);
        File.Delete(media.Path);

        (await _http.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // The key names the file as it was listed: what is known of it (that it is safe, #89) is not true of what is there now. The
    // reviewer of #89 saw an unchecked picture sharp under the old one's rating.
    [Theory]
    [InlineData(MediaSize.Full, false)]
    [InlineData(MediaSize.Thumb, false)]
    [InlineData(MediaSize.Thumb, true)]
    public async Task AFileThatChangedSince_IsNotFound_UnderItsOldAddress(MediaSize size, bool hasPreview)
    {
        _fixture.Picture(@"set\V1\a.png");
        var url = _keys.Url(Media("a.png"), size);
        if (hasPreview) (await _http.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.OK);
        _fixture.Picture(@"set\V1\a.png", 50, 50);

        (await _http.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        using var answer = await _http.GetAsync(_keys.Url(Media("a.png"), size));
        answer.StatusCode.Should().Be(HttpStatusCode.OK);
        answer.Headers.CacheControl!.ToString().Should().Contain("immutable");
    }

    // The size is the same: the time alone says it is another one.
    [Fact]
    public async Task AFileThatIsAsBigAsTheOneBefore_IsAnotherFile()
    {
        var path = _fixture.Picture(@"set\V1\a.png");
        var media = Media("a.png");
        File.SetLastWriteTimeUtc(path, media.LastWriteUtc.AddSeconds(2));

        (await _http.GetAsync(_keys.Url(media, MediaSize.Full))).StatusCode.Should().Be(HttpStatusCode.NotFound);

        File.SetLastWriteTimeUtc(path, media.LastWriteUtc);
        (await _http.GetAsync(_keys.Url(media, MediaSize.Full))).StatusCode.Should().Be(HttpStatusCode.OK, "it is the file the address was made for");
    }

    // A copy keeps the time of its original.
    [Fact]
    public async Task AFileOfTheSameTime_ButAnotherSize_IsAnotherFile()
    {
        var path = _fixture.Picture(@"set\V1\a.png");
        var media = Media("a.png");
        _fixture.Picture(@"set\V1\a.png", 50, 50);
        File.SetLastWriteTimeUtc(path, media.LastWriteUtc);

        (await _http.GetAsync(_keys.Url(media, MediaSize.Full))).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AVideoThatChangedSince_IsNotFound_AndNeitherIsItsPreview()
    {
        _fixture.Write(@"set\V1\clip.mp4", "0123456789");
        _fixture.Picture(@"set\V1\.thumbnails\clip_thumb.webp", 8, 6);
        var media = Media("clip.mp4");
        (await _http.GetAsync(_keys.Url(media, MediaSize.Thumb))).StatusCode.Should().Be(HttpStatusCode.OK);

        _fixture.Write(@"set\V1\clip.mp4", "another video");

        foreach (var size in Enum.GetValues<MediaSize>())
            (await _http.GetAsync(_keys.Url(media, size))).StatusCode.Should().Be(HttpStatusCode.NotFound, size.ToString());
    }

    // Another program holds it: that is no other file.
    [Fact]
    public async Task AFileInUse_StillHasItsPreview()
    {
        var path = _fixture.Picture(@"set\V1\a.png");
        var url = _keys.Url(Media("a.png"), MediaSize.Thumb);
        (await _http.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.OK);

        using var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);

        (await _http.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // Review Focus 4: the browser gets the broken file, fails to show it, and the tile says "No preview".
    [Fact]
    public async Task ABrokenPicture_AnswersWithTheFileItself()
    {
        _fixture.Write(@"set\V1\a.png", "no picture");

        using var answer = await _http.GetAsync(_keys.Url(Media("a.png"), MediaSize.Thumb));

        (await answer.Content.ReadAsStringAsync()).Should().Be("no picture");
    }

    [Fact]
    public async Task AVideo_CanBeReadInParts_AndHasNoThumbOfItsOwn()
    {
        _fixture.Write(@"set\V1\clip.mp4", "0123456789");
        using var request = new HttpRequestMessage(HttpMethod.Get, _keys.Url(Media("clip.mp4"), MediaSize.Full));
        request.Headers.Range = new RangeHeaderValue(2, 4);

        using var part = await _http.SendAsync(request);

        part.StatusCode.Should().Be(HttpStatusCode.PartialContent);
        part.Content.Headers.ContentType!.MediaType.Should().Be("video/mp4");
        (await part.Content.ReadAsStringAsync()).Should().Be("234");
        (await _http.GetAsync(_keys.Url(Media("clip.mp4"), MediaSize.Thumb))).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // The window has six requests at a time: a video that is being made must not hold one (review round 1 of #93).
    [Fact]
    public async Task AVideosPreview_IsServedOnceItIsMade_AndNoRequestWaitsForIt()
    {
        using var hold = _windows.Hold = new ManualResetEventSlim();
        _fixture.Write(@"set\V1\clip.mp4");
        var url = _keys.Url(Media("clip.mp4"), MediaSize.Thumb);
        var making = _previews.GetAsync(Media("clip.mp4"));
        await Wait.Until(() => _windows.Running == 1, "the call to Windows");

        (await _http.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        hold.Set();
        await making;
        using var answer = await _http.GetAsync(url + "&made");
        answer.Content.Headers.ContentType!.MediaType.Should().Be("image/webp");
        answer.Headers.CacheControl!.ToString().Should().Contain("immutable");
    }

    [Theory]
    [InlineData("a.png", "image/png")]
    [InlineData("a.JPG", "image/jpeg")]
    [InlineData("a.jpeg", "image/jpeg")]
    [InlineData("a.webp", "image/webp")]
    [InlineData("a.bmp", "image/bmp")]
    [InlineData("a.gif", "image/gif")]
    [InlineData("a.mp4", "video/mp4")]
    [InlineData("a.m4v", "video/mp4")]
    [InlineData("a.mov", "video/mp4")]
    [InlineData("a.webm", "video/webm")]
    [InlineData("a.avi", "application/octet-stream")]
    public void ContentTypes(string name, string expected) => DatasetMediaEndpoint.ContentTypeFor(name).Should().Be(expected);

    [Fact]
    public void Url_IsTheSameForTheSameFile_AndAnotherAfterAChange()
    {
        _fixture.Picture(@"set\V1\a.png");
        var media = Media("a.png");

        _keys.Url(media, MediaSize.Thumb).Should().Be(_keys.Url(media with { }, MediaSize.Thumb))
            .And.NotBe(_keys.Url(media with { Length = media.Length + 1 }, MediaSize.Thumb))
            .And.NotBe(_keys.Url(media with { LastWriteUtc = media.LastWriteUtc.AddTicks(1) }, MediaSize.Thumb));
    }
}
