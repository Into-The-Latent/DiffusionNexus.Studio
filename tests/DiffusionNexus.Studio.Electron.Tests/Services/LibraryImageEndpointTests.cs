using System.Net;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Electron.Services.Library;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services;

/// <summary>
/// The one endpoint that serves library pictures: which source answers for thumb and full, the headers, and that a
/// missing file or a failing library is a 404, never an exception page.
/// </summary>
public class LibraryImageEndpointTests
{
    private const string Thumbnail = @"X:\Fixture\thumbnails\0f8e.webp";
    private const string LocalFile = @"X:\Fixture\previews\lora.preview.png";
    private const string WebStill = "https://image.civitai.com/xG1nkqKTMzGDvpLrqFT7WA/0a1b2c3d/original=true/12345.jpeg";
    private const string WebStill450 = "https://image.civitai.com/xG1nkqKTMzGDvpLrqFT7WA/0a1b2c3d/width=450/12345.jpeg";
    private const string WebVideo = "https://image.civitai.com/xG1nkqKTMzGDvpLrqFT7WA/0a1b2c3d/original=true/12345.mp4";
    private const string WebVideoPoster = "https://image.civitai.com/xG1nkqKTMzGDvpLrqFT7WA/0a1b2c3d/width=450,anim=false,transcode=true/12345.jpeg";
    private const string OtherHostStill = "https://example.com/pictures/12345.png";
    private const string OtherHostVideo = "https://example.com/videos/12345.mp4";

    private static Func<string, bool> Existing(params string[] paths)
    {
        var set = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
        return set.Contains;
    }

    private static readonly Func<string, bool> NothingExists = _ => false;

    // --- thumb ---

    [Fact]
    public void Decide_Thumb_PrefersThumbnailFile_CachedForever()
    {
        var source = new PictureSource(Thumbnail, LocalFile, WebStill, IsVideo: false);

        var answer = LibraryImageEndpoint.Decide(source, "thumb", Existing(Thumbnail, LocalFile));

        answer.Should().Be(new FileAnswer(Thumbnail, "image/webp", CacheForever: true));
    }

    [Fact]
    public void Decide_ThumbnailFileMissing_FallsThrough()
    {
        // A thumbnail deleted by hand: the next source answers, never an exception.
        var toLocal = LibraryImageEndpoint.Decide(new PictureSource(Thumbnail, LocalFile, WebStill, false), "thumb", Existing(LocalFile));
        var toWeb = LibraryImageEndpoint.Decide(new PictureSource(Thumbnail, null, WebStill, false), "thumb", NothingExists);
        var toNothing = LibraryImageEndpoint.Decide(new PictureSource(Thumbnail, null, null, false), "thumb", NothingExists);

        toLocal.Should().Be(new FileAnswer(LocalFile, "image/png", CacheForever: false));
        toWeb.Should().Be(new RedirectAnswer(WebStill450));
        toNothing.Should().BeOfType<NotFoundAnswer>();
    }

    [Fact]
    public void Decide_Thumb_LocalPreviewFile()
    {
        var answer = LibraryImageEndpoint.Decide(new PictureSource(null, LocalFile, null, false), null, Existing(LocalFile));

        answer.Should().Be(new FileAnswer(LocalFile, "image/png", CacheForever: false));
    }

    [Fact]
    public void Decide_Thumb_WebStill_RedirectsTo450()
    {
        var answer = LibraryImageEndpoint.Decide(new PictureSource(null, null, WebStill, false), "thumb", NothingExists);

        answer.Should().Be(new RedirectAnswer(WebStill450));
    }

    [Fact]
    public void Decide_Thumb_WebVideo_RedirectsToPoster()
    {
        var answer = LibraryImageEndpoint.Decide(new PictureSource(null, null, WebVideo, IsVideo: true), "thumb", NothingExists);

        answer.Should().Be(new RedirectAnswer(WebVideoPoster));
    }

    [Fact]
    public void Decide_Thumb_WebStillOnOtherHost_RedirectsAsItIs()
    {
        var answer = LibraryImageEndpoint.Decide(new PictureSource(null, null, OtherHostStill, false), "thumb", NothingExists);

        answer.Should().Be(new RedirectAnswer(OtherHostStill));
    }

    [Fact]
    public void Decide_Thumb_WebVideoOnOtherHost_NotFound()
    {
        // No poster can be derived, and a video is never sent to an <img> as it is.
        var answer = LibraryImageEndpoint.Decide(new PictureSource(null, null, OtherHostVideo, IsVideo: true), "thumb", NothingExists);

        answer.Should().BeOfType<NotFoundAnswer>();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("thumb")]
    [InlineData("large")]
    public void Decide_AnySizeButFull_IsThumb(string? size)
    {
        var answer = LibraryImageEndpoint.Decide(new PictureSource(Thumbnail, LocalFile, WebStill, false), size, Existing(Thumbnail, LocalFile));

        answer.Should().Be(new FileAnswer(Thumbnail, "image/webp", CacheForever: true));
    }

    // --- full ---

    [Theory]
    [InlineData("full")]
    [InlineData("FULL")]
    public void Decide_Full_PrefersLocalFile(string size)
    {
        var answer = LibraryImageEndpoint.Decide(new PictureSource(Thumbnail, LocalFile, WebStill, false), size, Existing(Thumbnail, LocalFile));

        answer.Should().Be(new FileAnswer(LocalFile, "image/png", CacheForever: false));
    }

    [Fact]
    public void Decide_Full_WebStill_RedirectsToOriginal()
    {
        var answer = LibraryImageEndpoint.Decide(new PictureSource(Thumbnail, null, WebStill, false), "full", Existing(Thumbnail));

        answer.Should().Be(new RedirectAnswer(WebStill));
    }

    [Fact]
    public void Decide_Full_WebVideo_RedirectsToPoster()
    {
        var answer = LibraryImageEndpoint.Decide(new PictureSource(Thumbnail, null, WebVideo, IsVideo: true), "full", Existing(Thumbnail));

        answer.Should().Be(new RedirectAnswer(WebVideoPoster));
    }

    [Fact]
    public void Decide_Full_OnlyThumbnail_ServesThumbnail()
    {
        // A picture that only has its imported thumbnail must not show "No preview" in the viewer.
        var answer = LibraryImageEndpoint.Decide(new PictureSource(Thumbnail, LocalFile, null, false), "full", Existing(Thumbnail));

        answer.Should().Be(new FileAnswer(Thumbnail, "image/webp", CacheForever: true));
    }

    [Fact]
    public void Decide_Full_VideoWithoutPoster_FallsBackToThumbnail()
    {
        var answer = LibraryImageEndpoint.Decide(new PictureSource(Thumbnail, null, OtherHostVideo, IsVideo: true), "full", Existing(Thumbnail));

        answer.Should().Be(new FileAnswer(Thumbnail, "image/webp", CacheForever: true));
    }

    // --- nothing ---

    [Fact]
    public void Decide_UnknownImage_NotFound()
    {
        LibraryImageEndpoint.Decide(null, "thumb", Existing(Thumbnail)).Should().BeOfType<NotFoundAnswer>();
        LibraryImageEndpoint.Decide(null, "full", Existing(Thumbnail)).Should().BeOfType<NotFoundAnswer>();
    }

    [Fact]
    public void Decide_NothingUsable_NotFound()
    {
        var source = new PictureSource(Thumbnail, LocalFile, null, false);

        LibraryImageEndpoint.Decide(source, "thumb", NothingExists).Should().BeOfType<NotFoundAnswer>();
        LibraryImageEndpoint.Decide(source, "full", NothingExists).Should().BeOfType<NotFoundAnswer>();
        LibraryImageEndpoint.Decide(new PictureSource(null, null, null, false), "thumb", NothingExists).Should().BeOfType<NotFoundAnswer>();
    }

    [Theory]
    [InlineData("file:///X:/Fixture/x.png")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ftp://example.com/x.png")]
    [InlineData("/library/images/2")]
    [InlineData("//example.com/x.png")]
    public void Decide_NeverRedirectsToAnotherScheme(string url)
    {
        LibraryImageEndpoint.Decide(new PictureSource(null, null, url, false), "thumb", NothingExists).Should().BeOfType<NotFoundAnswer>();
        LibraryImageEndpoint.Decide(new PictureSource(null, null, url, false), "full", NothingExists).Should().BeOfType<NotFoundAnswer>();
    }

    [Fact]
    public void Decide_RelativeFilePath_IsNeverServed()
    {
        // A file answer always names a full path: a relative one would resolve against the working folder.
        var answer = LibraryImageEndpoint.Decide(new PictureSource(@"thumbnails\a.webp", "a.png", null, false), "thumb", _ => true);

        answer.Should().BeOfType<NotFoundAnswer>();
    }

    [Theory]
    [InlineData(@"X:\Fixture\a.jpg", "image/jpeg")]
    [InlineData(@"X:\Fixture\a.JPEG", "image/jpeg")]
    [InlineData(@"X:\Fixture\a.webp", "image/webp")]
    [InlineData(@"X:\Fixture\a.png", "image/png")]
    [InlineData(@"X:\Fixture\a.gif", "image/gif")]
    [InlineData(@"X:\Fixture\a.avif", "image/avif")]
    [InlineData(@"X:\Fixture\a.mp4", "video/mp4")]
    [InlineData(@"X:\Fixture\a.WebM", "video/webm")]
    [InlineData(@"X:\Fixture\a.bin", "application/octet-stream")]
    [InlineData(@"X:\Fixture\noextension", "application/octet-stream")]
    public void ContentType_FromExtension(string path, string expected)
    {
        LibraryImageEndpoint.ContentTypeFor(path).Should().Be(expected);
    }

    // --- the mapped route, end to end on a loopback port ---

    [Fact]
    public async Task Endpoint_ServesThumbnailFile_WithCacheAndNosniff()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"dn-studio-endpoint-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            var thumbnail = Path.Combine(folder, "0f8e.webp");
            byte[] bytes = [1, 2, 3, 4, 5];
            await File.WriteAllBytesAsync(thumbnail, bytes);
            var library = LibraryAnswering(7, new PictureSource(thumbnail, null, WebStill, false));

            await using var server = await LoopbackServer.StartAsync(library.Object);
            using var response = await server.Client.GetAsync("/library/images/7?size=thumb");

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            response.Content.Headers.ContentType!.MediaType.Should().Be("image/webp");
            response.Headers.CacheControl!.Public.Should().BeTrue();
            response.Headers.CacheControl.MaxAge.Should().Be(TimeSpan.FromSeconds(31536000));
            response.Headers.CacheControl.Extensions.Should().Contain(e => e.Name == "immutable");
            response.Headers.GetValues("X-Content-Type-Options").Should().Equal("nosniff");
            (await response.Content.ReadAsByteArrayAsync()).Should().Equal(bytes);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Endpoint_ServesLocalFile_WithoutLongCache()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"dn-studio-endpoint-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            var local = Path.Combine(folder, "lora.preview.png");
            await File.WriteAllBytesAsync(local, [9, 9]);
            var library = LibraryAnswering(8, new PictureSource(null, local, null, false));

            await using var server = await LoopbackServer.StartAsync(library.Object);
            using var response = await server.Client.GetAsync("/library/images/8?size=full");

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            response.Content.Headers.ContentType!.MediaType.Should().Be("image/png");
            response.Headers.CacheControl!.NoCache.Should().BeTrue();
            response.Headers.GetValues("X-Content-Type-Options").Should().Equal("nosniff");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Endpoint_WebStill_Redirects302()
    {
        var library = LibraryAnswering(9, new PictureSource(null, null, WebStill, false));

        await using var server = await LoopbackServer.StartAsync(library.Object);
        using var response = await server.Client.GetAsync("/library/images/9");

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location.Should().Be(new Uri(WebStill450));
    }

    [Fact]
    public async Task Endpoint_UnknownId_FailingLibrary_OrNonNumericId_Is404()
    {
        var library = new Mock<ILoraLibrary>();
        library.Setup(l => l.GetPictureSourceAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync((PictureSource?)null);
        library.Setup(l => l.GetPictureSourceAsync(2, It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("The library is unavailable."));

        await using var server = await LoopbackServer.StartAsync(library.Object);

        foreach (var path in new[] { "/library/images/1", "/library/images/2?size=full", "/library/images/abc" })
        {
            using var response = await server.Client.GetAsync(path);
            response.StatusCode.Should().Be(HttpStatusCode.NotFound, path);
        }
    }

    private static Mock<ILoraLibrary> LibraryAnswering(int imageId, PictureSource source)
    {
        var library = new Mock<ILoraLibrary>(MockBehavior.Strict);
        library.Setup(l => l.GetPictureSourceAsync(imageId, It.IsAny<CancellationToken>())).ReturnsAsync(source);
        return library;
    }

    /// <summary>
    /// A minimal app with only the picture endpoint, on Kestrel at a free loopback port: the test host package is not
    /// referenced, and Kestrel comes with the shared framework.
    /// </summary>
    private sealed class LoopbackServer : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private LoopbackServer(WebApplication app, HttpClient client)
        {
            _app = app;
            Client = client;
        }

        public HttpClient Client { get; }

        public static async Task<LoopbackServer> StartAsync(ILoraLibrary library)
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddSingleton(library);

            var app = builder.Build();
            LibraryImageEndpoint.Map(app);
            await app.StartAsync();

            var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            {
                BaseAddress = new Uri(app.Urls.First()),
            };
            return new LoopbackServer(app, client);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
