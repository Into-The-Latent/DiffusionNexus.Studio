using System.Net;
using System.Text;
using DiffusionNexus.Studio.Civitai;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Civitai.Tests;

/// <summary>
/// The two calls of a picture's recipe (#48): Civitai's page data with the key as Bearer, to civitai.com only, and the
/// picture file without a key, from Civitai's hosts only. A fake handler answers; nothing reaches a real site.
/// </summary>
public sealed class CivitaiSiteClientTests
{
    private const string Key = "test-key-0123456789";

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Requests.Add(request);
            return Task.FromResult(respond(request));
        }
    }

    private static HttpResponseMessage Text(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task GenerationData_AsksCivitaiWithTheKeyAsBearer()
    {
        var handler = new Handler(_ => Text(HttpStatusCode.OK, "{\"result\":{}}"));
        var client = new CivitaiSiteClient(new HttpClient(handler));

        var json = await client.GetGenerationDataJsonAsync(143992601, Key);

        json.Should().Be("{\"result\":{}}");
        var request = handler.Requests.Should().ContainSingle().Subject;
        request.Method.Should().Be(HttpMethod.Get);
        request.RequestUri!.Scheme.Should().Be("https");
        request.RequestUri.Host.Should().Be("civitai.com");
        request.RequestUri.AbsolutePath.Should().Be("/api/trpc/image.getGenerationData");
        Uri.UnescapeDataString(request.RequestUri.Query).Should().Be("?input={\"json\":{\"id\":143992601}}");
        request.Headers.Authorization!.Scheme.Should().Be("Bearer");
        request.Headers.Authorization.Parameter.Should().Be(Key);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.Found)]
    public async Task GenerationData_AFailure_IsNull(HttpStatusCode status)
    {
        var client = new CivitaiSiteClient(new HttpClient(new Handler(_ => Text(status, "{}"))));

        (await client.GetGenerationDataJsonAsync(1, Key)).Should().BeNull();
    }

    [Fact]
    public async Task GenerationData_NoAnswer_IsNull()
    {
        var client = new CivitaiSiteClient(new HttpClient(new Handler(_ => throw new HttpRequestException("no route"))));

        (await client.GetGenerationDataJsonAsync(1, Key)).Should().BeNull();
    }

    [Fact]
    public async Task GenerationData_TheCallersCancel_IsThrown()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var client = new CivitaiSiteClient(new HttpClient(new Handler(_ => Text(HttpStatusCode.OK, "{}"))));

        var act = () => client.GetGenerationDataJsonAsync(1, Key, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public void SiteHandler_FollowsNoRedirect()
    {
        // A redirect would carry the key to whatever host Civitai's answer names.
        using var handler = (SocketsHttpHandler)CivitaiSiteClient.NewSiteHandler();

        handler.AllowAutoRedirect.Should().BeFalse();
    }

    [Fact]
    public async Task DownloadImage_SendsNoKey()
    {
        var bytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 };
        var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        var client = new CivitaiSiteClient(new HttpClient(handler));
        using var file = new MemoryStream();

        await client.DownloadImageAsync("https://image.civitai.com/xG1nkqKTMzGDvpLrqFT7WA/abc/original=true/143992601.jpeg", file);

        file.ToArray().Should().Equal(bytes);
        var request = handler.Requests.Should().ContainSingle().Subject;
        request.Headers.Authorization.Should().BeNull();
        request.Headers.Should().NotContain(h => h.Value.Any(v => v.Contains(Key)));
    }

    [Theory]
    [InlineData("https://example.com/143992601.jpeg")]
    [InlineData("https://civitai.example.com/143992601.jpeg")]
    [InlineData("https://notcivitai.com/143992601.jpeg")]
    [InlineData("http://image.civitai.com/143992601.jpeg")]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("image.civitai.com/143992601.jpeg")]
    [InlineData("")]
    public async Task DownloadImage_RefusesAnotherHost(string url)
    {
        var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var client = new CivitaiSiteClient(new HttpClient(handler));

        var act = () => client.DownloadImageAsync(url, new MemoryStream());

        await act.Should().ThrowAsync<InvalidOperationException>();
        handler.Requests.Should().BeEmpty();
    }

    [Theory]
    [InlineData("https://image.civitai.com/x/1.jpeg")]
    [InlineData("https://civitai.com/x/1.jpeg")]
    [InlineData("https://image.civitai.red/x/1.jpeg")]
    public void APictureAddress_OnCivitaisHosts_IsTaken(string url) =>
        CivitaiSiteClient.IsPictureAddress(url).Should().BeTrue();

    [Fact]
    public async Task DownloadImage_AFailedAnswer_Throws()
    {
        var client = new CivitaiSiteClient(new HttpClient(new Handler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden))));

        var act = () => client.DownloadImageAsync("https://image.civitai.com/x/1.jpeg", new MemoryStream());

        await act.Should().ThrowAsync<HttpRequestException>();
    }

    // ---------- review round 1 of #48 ----------

    /// <summary>
    /// Point 3: only Civitai's own domains, civitai.com and civitai.red and their subdomains; never another domain named
    /// "civitai", an IP address, a trailing dot, a user part or another port.
    /// </summary>
    [Theory]
    [InlineData("https://civitai.com.evil.com/x.jpeg", false)]
    [InlineData("https://evil.com/civitai.com/x.jpeg", false)]
    [InlineData("https://civitai.com@evil.com/x.jpeg", false)]
    [InlineData("https://user:pw@image.civitai.com/x.jpeg", false)]
    [InlineData("https://1.2.3.4/x.jpeg", false)]
    [InlineData("https://[::1]/x.jpeg", false)]
    [InlineData("http://image.civitai.com/x.jpeg", false)]
    [InlineData("file://civitai.com/x.jpeg", false)]
    [InlineData("https://image.civitai.com./x.jpeg", false)]
    [InlineData("https://civitai.evil/x.jpeg", false)]
    [InlineData("https://image.civitai.xyz/x.jpeg", false)]
    [InlineData("https://civitai.co/x.jpeg", false)]
    [InlineData("https://localhost.civitai.localhost/x.jpeg", false)]
    [InlineData("https://image.civitai.com:8443/x.jpeg", false)]
    [InlineData("https://notcivitai.com/x.jpeg", false)]
    [InlineData("https://image.civitai.com/x.jpeg", true)]
    [InlineData("https://imagecache.civitai.com/x.jpeg", true)]
    [InlineData("https://blobs-b2.civitai.com/file/blobs-managed-public/5XFPRNVJ0RX723AS0JCQ7BKHY0", true)]
    [InlineData("https://civitai.com/x.jpeg", true)]
    [InlineData("https://civitai.red/x.jpeg", true)]
    [InlineData("https://image.civitai.red/x.jpeg", true)]
    [InlineData("https://IMAGE.Civitai.COM/x.jpeg", true)]
    [InlineData("https://image.civitai.com:443/x.jpeg", true)]
    public void IsPictureAddress_OnlyCivitaisOwnDomains(string url, bool expected) =>
        CivitaiSiteClient.IsPictureAddress(url).Should().Be(expected, url);

    private static HttpResponseMessage Redirect(string location, HttpStatusCode status = HttpStatusCode.MovedPermanently)
    {
        var answer = new HttpResponseMessage(status);
        answer.Headers.Location = new Uri(location, UriKind.RelativeOrAbsolute);
        return answer;
    }

    private static HttpResponseMessage Picture(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

    [Fact]
    public void PictureHandler_FollowsNoRedirectByItself()
    {
        // Every hop is checked by the client: a redirect the handler followed would reach any host.
        using var handler = (SocketsHttpHandler)CivitaiSiteClient.NewPictureHandler();

        handler.AllowAutoRedirect.Should().BeFalse();
    }

    /// <summary>Point 4: Civitai answers its picture addresses with a 301 to blobs-b2.civitai.com (measured 2026-12-18).</summary>
    [Theory]
    [InlineData(HttpStatusCode.MovedPermanently)]
    [InlineData(HttpStatusCode.Found)]
    [InlineData(HttpStatusCode.SeeOther)]
    [InlineData(HttpStatusCode.TemporaryRedirect)]
    [InlineData(HttpStatusCode.PermanentRedirect)]
    public async Task DownloadImage_ARedirectWithinCivitai_IsFollowed_WithoutAKey(HttpStatusCode status)
    {
        var bytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 7 };
        var handler = new Handler(r => r.RequestUri!.Host == "image.civitai.com"
            ? Redirect("https://blobs-b2.civitai.com/file/blobs-managed-public/ABC", status)
            : Picture(bytes));
        using var file = new MemoryStream();

        await new CivitaiSiteClient(new HttpClient(handler)).DownloadImageAsync("https://image.civitai.com/x/original=true/1.jpeg", file);

        file.ToArray().Should().Equal(bytes);
        handler.Requests.Select(r => r.RequestUri!.Host).Should().Equal("image.civitai.com", "blobs-b2.civitai.com");
        handler.Requests.Should().OnlyContain(r => r.Headers.Authorization == null && r.Method == HttpMethod.Get);
    }

    [Fact]
    public async Task DownloadImage_ARelativeRedirect_StaysOnItsHost()
    {
        var handler = new Handler(r => r.RequestUri!.AbsolutePath == "/a" ? Redirect("/b") : Picture([1, 2]));
        using var file = new MemoryStream();

        await new CivitaiSiteClient(new HttpClient(handler)).DownloadImageAsync("https://image.civitai.com/a", file);

        handler.Requests.Select(r => r.RequestUri!.AbsoluteUri).Should().Equal("https://image.civitai.com/a", "https://image.civitai.com/b");
        file.ToArray().Should().Equal(1, 2);
    }

    [Theory]
    [InlineData("https://evil.example.com/x.png")]
    [InlineData("http://blobs-b2.civitai.com/x.png")]
    [InlineData("https://civitai.evil/x.png")]
    public async Task DownloadImage_ARedirectToAnotherSite_IsRefused(string target)
    {
        var handler = new Handler(r => r.RequestUri!.Host == "image.civitai.com" ? Redirect(target) : Picture([1]));
        using var file = new MemoryStream();

        var act = () => new CivitaiSiteClient(new HttpClient(handler)).DownloadImageAsync("https://image.civitai.com/x.jpeg", file);

        (await act.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be("Civitai sent the picture's address on to another site.");
        handler.Requests.Should().ContainSingle("the other site is never asked");
        file.Length.Should().Be(0);
    }

    [Fact]
    public async Task DownloadImage_FiveRedirects_AreFollowed_TheSixthIsRefused()
    {
        static Handler Chain(int redirects) => new(r =>
        {
            var hop = int.Parse(r.RequestUri!.AbsolutePath.Trim('/'), System.Globalization.CultureInfo.InvariantCulture);
            return hop < redirects ? Redirect($"https://image.civitai.com/{hop + 1}") : Picture([9]);
        });

        var five = Chain(5);
        using (var file = new MemoryStream())
        {
            await new CivitaiSiteClient(new HttpClient(five)).DownloadImageAsync("https://image.civitai.com/0", file);
            file.ToArray().Should().Equal(9);
        }

        five.Requests.Should().HaveCount(6);

        var six = Chain(6);
        var act = () => new CivitaiSiteClient(new HttpClient(six)).DownloadImageAsync("https://image.civitai.com/0", new MemoryStream());

        (await act.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be("Civitai sent the picture's address on too many times.");
        six.Requests.Should().HaveCount(6, "the sixth redirect is not followed");
        six.Requests.Should().OnlyContain(r => r.Headers.Authorization == null);
    }

    private sealed class Endless : Stream
    {
        public long Served;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => Served; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) { Served += count; return count; }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class Sink : Stream
    {
        public long Written;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => Written;
        public override long Position { get => Written; set { } }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => 0;
        public override void SetLength(long value) { }
        public override void Write(byte[] buffer, int offset, int count) => Written += count;
    }

    /// <summary>Point 5: an endless answer stops at 200 MB, and nothing beyond it is written.</summary>
    [Fact]
    public async Task DownloadImage_AnEndlessPicture_StopsAtTheLimit()
    {
        var body = new Endless();
        var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) });
        var sink = new Sink();

        var act = () => new CivitaiSiteClient(new HttpClient(handler)).DownloadImageAsync("https://image.civitai.com/x/1.jpeg", sink);

        (await act.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be("the picture is larger than 200 MB");
        CivitaiSiteClient.PictureLimit.Should().Be(200L * 1024 * 1024);
        sink.Written.Should().BeLessThanOrEqualTo(CivitaiSiteClient.PictureLimit);
        body.Served.Should().BeLessThan(CivitaiSiteClient.PictureLimit + 1024 * 1024, "the reading stops at the limit");
    }

    [Fact]
    public async Task DownloadImage_AnAnnouncedOversize_IsRefused_BeforeAnythingIsWritten()
    {
        var body = new Endless();
        var handler = new Handler(_ =>
        {
            var content = new StreamContent(body);
            content.Headers.ContentLength = CivitaiSiteClient.PictureLimit + 1;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });
        var sink = new Sink();

        var act = () => new CivitaiSiteClient(new HttpClient(handler)).DownloadImageAsync("https://image.civitai.com/x/1.jpeg", sink);

        (await act.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be("the picture is larger than 200 MB");
        sink.Written.Should().Be(0);
        body.Served.Should().Be(0);
    }

    [Fact]
    public async Task DownloadImage_AFiveMegabytePicture_Passes()
    {
        var bytes = new byte[5 * 1024 * 1024];
        bytes[^1] = 42;
        var handler = new Handler(_ => Picture(bytes));
        using var file = new MemoryStream();

        await new CivitaiSiteClient(new HttpClient(handler)).DownloadImageAsync("https://image.civitai.com/x/1.jpeg", file);

        file.Length.Should().Be(bytes.Length);
        file.ToArray()[^1].Should().Be(42);
    }

    [Fact]
    public void AddStudioCivitai_RegistersTheSiteClient()
    {
        using var provider = new ServiceCollection().AddStudioCivitai().BuildServiceProvider();

        provider.GetRequiredService<ICivitaiSiteClient>().Should().BeOfType<CivitaiSiteClient>();
    }
}
