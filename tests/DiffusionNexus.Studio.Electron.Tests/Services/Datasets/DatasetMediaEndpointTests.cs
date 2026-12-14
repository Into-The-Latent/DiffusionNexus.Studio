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
    private WebApplication _app = null!;
    private HttpClient _http = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(_keys);
        builder.Services.AddSingleton(new DatasetPreviews(_fixture.Previews));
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

    // The key names the file as it was listed. What is there now may not be kept under it.
    [Fact]
    public async Task AFileThatChangedSince_IsNotCachedForGood()
    {
        _fixture.Picture(@"set\V1\a.png");
        var url = _keys.Url(Media("a.png"), MediaSize.Full);
        _fixture.Picture(@"set\V1\a.png", 50, 50);

        using var answer = await _http.GetAsync(url);

        answer.StatusCode.Should().Be(HttpStatusCode.OK);
        answer.Headers.CacheControl!.NoCache.Should().BeTrue();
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
