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

    [Fact]
    public void AddStudioCivitai_RegistersTheSiteClient()
    {
        using var provider = new ServiceCollection().AddStudioCivitai().BuildServiceProvider();

        provider.GetRequiredService<ICivitaiSiteClient>().Should().BeOfType<CivitaiSiteClient>();
    }
}
