using System.Net;
using System.Text.Json;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Downloads.HuggingFace;
using DiffusionNexus.Studio.Downloads.Tests.Support;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests.HuggingFace;

/// <summary>What a Hugging Face file link offers (#46), against a fake handler. Nothing here calls Hugging Face.</summary>
[Collection(Support.LocalListenersCollection.Name)]
public sealed class HuggingFaceOffersTests
{
    private const string Link = "https://huggingface.co/Comfy-Org/z_image/blob/main/split_files/text_encoders/qwen_3_4b.safetensors";
    private const string Resolve = "https://huggingface.co/Comfy-Org/z_image/resolve/main/split_files/text_encoders/qwen_3_4b.safetensors";
    private const string Sha = "3c6bd4b9f8a3b8ec0d0bbf03b53e0c5a6d1c2a8f6b0d8d4f9a1e2b3c4d5e6f70";
    private const string Models = @"X:\Fixture\Models";
    private const string Key = "hf_fixturekeyneverinarequestaddress";

    private readonly FakeKeys _keys = new();
    private readonly FakeHttp _http = new();
    private StudioSettings _settings = new(UpdateChannel.Stable,
        Imported: ImportedSettings.None with { BaseModelFolders = [new(Models, true, true)] });

    private HuggingFaceOffers Offers()
    {
        var settings = new Mock<IStudioSettingsStore>();
        settings.Setup(s => s.LoadAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => new SettingsLoad(_settings, false));
        return new HuggingFaceOffers(new HttpClient(_http), _keys, settings.Object);
    }

    private static HttpResponseMessage Redirect(string location = "https://cas-bridge.xethub.hf.co/xet-bridge-us/abc?X-Amz-Signature=x")
    {
        var response = new HttpResponseMessage(HttpStatusCode.Found) { Content = new ByteArrayContent(new byte[1234]) };
        response.Headers.Location = new Uri(location);
        response.Headers.TryAddWithoutValidation("X-Linked-Size", "8044982048");
        response.Headers.TryAddWithoutValidation("X-Linked-ETag", $"\"{Sha}\"");
        response.Headers.TryAddWithoutValidation("ETag", "\"0123456789abcdef0123456789abcdef01234567\"");
        return response;
    }

    [Fact]
    public async Task AFile_GivesSizeAndHash_FromTheLinkedHeaders()
    {
        _http.Answer = _ => Redirect();

        var answer = await Offers().FindAsync(Link);

        answer.Problem.Should().Be(HuggingFaceProblem.None);
        var offer = answer.Offer!;
        offer.File.FileName.Should().Be("qwen_3_4b.safetensors");
        offer.SizeBytes.Should().Be(8044982048);
        offer.Sha256.Should().Be(Sha);
        offer.ProposedKind.Should().Be(DownloadKind.TextEncoder);
        _http.Requests.Should().ContainSingle().Which.Should().Match<SentRequest>(r => r.Method == HttpMethod.Head && r.Url == Resolve);
    }

    [Fact]
    public async Task AFileWithoutLinkedHeaders_GivesItsContentLength()
    {
        // A small file that is not in LFS: Hugging Face answers 200 itself.
        _http.Answer = _ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) };
            response.Content.Headers.ContentLength = 4096;
            return response;
        };

        var offer = (await Offers().FindAsync(Link)).Offer!;

        offer.SizeBytes.Should().Be(4096);
        offer.Sha256.Should().BeNull();
    }

    [Fact]
    public async Task ARedirect_IsNotFollowed_AndTheKeyGoesOnlyToHuggingFace()
    {
        _keys.HuggingFace = Key;
        _http.Answer = _ => Redirect();

        var answer = await Offers().FindAsync(Link);

        answer.Offer!.SizeBytes.Should().Be(8044982048, "the size is still read from the redirect");
        _http.Requests.Should().ContainSingle("the redirect is not followed");
        _http.Requests[0].Host.Should().Be("huggingface.co");
        _http.Requests[0].Authorization.Should().Be($"Bearer {Key}");
        _http.Requests[0].Url.Should().NotContain(Key);

        // The app's client is built on a handler that never follows a redirect.
        using var handler = HuggingFaceOffers.NewHandler();
        handler.AllowAutoRedirect.Should().BeFalse();
    }

    [Fact]
    public async Task NoKey_SendsNoAuthorization()
    {
        _http.Answer = _ => Redirect();

        await Offers().FindAsync(Link);

        _http.Requests.Single().Authorization.Should().BeNull();
    }

    [Fact]
    public async Task AnETagThatIsNoHash_GivesNone()
    {
        _http.Answer = _ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) };
            response.Headers.TryAddWithoutValidation("ETag", "\"0123456789abcdef0123456789abcdef01234567\"");
            return response;
        };

        (await Offers().FindAsync(Link)).Offer!.Sha256.Should().BeNull("a git blob's 40 characters are no SHA-256");
    }

    [Fact]
    public async Task AnETagThatIsAHash_IsTaken()
    {
        _http.Answer = _ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) };
            response.Headers.TryAddWithoutValidation("ETag", $"\"{Sha}\"");
            return response;
        };

        (await Offers().FindAsync(Link)).Offer!.Sha256.Should().Be(Sha);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Forbidden_IsNeedsAgreement_WithThePage(HttpStatusCode status)
    {
        _http.Answer = _ => new HttpResponseMessage(status);

        var answer = await Offers().FindAsync("https://huggingface.co/black-forest-labs/FLUX.1-dev/blob/main/ae.safetensors");

        answer.Should().Be(new HuggingFaceAnswer(null, HuggingFaceProblem.NeedsAgreement,
            "This model needs a Hugging Face account that has accepted its terms. Open its page, accept them, and add your Hugging Face key in Settings.",
            "https://huggingface.co/black-forest-labs/FLUX.1-dev"));
    }

    [Fact]
    public async Task NotFound_SaysSo()
    {
        _http.Answer = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

        (await Offers().FindAsync(Link)).Should().Be(new HuggingFaceAnswer(null, HuggingFaceProblem.NotFound, "Hugging Face has no file under this link."));
    }

    [Theory]
    [InlineData("connection")]
    [InlineData("timeout")]
    [InlineData("500")]
    public async Task ABrokenConnection_IsFailed(string how)
    {
        _http.Answer = _ => how switch
        {
            "connection" => throw new HttpRequestException("No such host is known."),
            "timeout" => throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout."),
            _ => new HttpResponseMessage(HttpStatusCode.InternalServerError),
        };

        (await Offers().FindAsync(Link)).Should().Be(new HuggingFaceAnswer(null, HuggingFaceProblem.Failed, "Hugging Face could not be reached."));
    }

    [Theory]
    [InlineData("https://huggingface.co/Comfy-Org/z_image")]
    [InlineData("https://huggingface.co/Comfy-Org/z_image/tree/main/split_files")]
    public async Task ARepositoryLink_IsNotAFile_AndAsksNothing(string link)
    {
        var offers = Offers();

        offers.IsLink(link).Should().BeTrue();
        (await offers.FindAsync(link)).Should().Be(new HuggingFaceAnswer(null, HuggingFaceProblem.NotAFile,
            "This link points to a whole repository. Paste the link of one file."));
        _http.Requests.Should().BeEmpty();
    }

    [Fact]
    public void IsLink_OnlyForHuggingFace()
    {
        Offers().IsLink("https://civitai.com/models/1").Should().BeFalse();
        Offers().IsLink(Link).Should().BeTrue();
    }

    [Fact]
    public async Task TheRequest_GoesToTheKindsSubfolder_WithItsKey()
    {
        _http.Answer = _ => Redirect();
        var offer = (await Offers().FindAsync(Link)).Offer!;

        var request = await Offers().RequestAsync(offer, DownloadKind.TextEncoder, TargetChoice.AsSet, "a link");

        request.Should().BeEquivalentTo(new DownloadRequest
        {
            Key = "hf:comfy-org/z_image@main:split_files/text_encoders/qwen_3_4b.safetensors",
            Title = "qwen_3_4b.safetensors",
            Detail = "Comfy-Org/z_image · Hugging Face",
            Kind = DownloadKind.TextEncoder,
            Url = Resolve + "?download=true",
            Auth = DownloadAuth.HuggingFace,
            FileName = "qwen_3_4b.safetensors",
            TargetDirectory = Path.Combine(Models, "text_encoders"),
            SizeBytes = 8044982048,
            Sha256 = Sha,
            AskedBy = "a link",
        });

        (await Offers().RequestAsync(offer, DownloadKind.Vae, TargetChoice.Exactly(@"Y:\Picked"), "a link")).TargetDirectory.Should().Be(@"Y:\Picked");
    }

    // #71: another of the user's model folders, chosen in the dialog.
    [Fact]
    public async Task Request_BelowAFolder_GoesToTheKindsSubfolder()
    {
        _http.Answer = _ => Redirect();
        var offer = (await Offers().FindAsync(Link)).Offer!;

        var request = await Offers().RequestAsync(offer, DownloadKind.TextEncoder, TargetChoice.Below(@"Y:\OtherModels", false, false), "a link");

        request.TargetDirectory.Should().Be(@"Y:\OtherModels\text_encoders");
    }

    [Fact]
    public async Task TheRequest_WithoutAModelFolder_Throws_AndALoraIsNoKind()
    {
        _http.Answer = _ => Redirect();
        var offer = (await Offers().FindAsync(Link)).Offer!;
        _settings = new StudioSettings(UpdateChannel.Stable);

        var noFolder = () => Offers().RequestAsync(offer, DownloadKind.TextEncoder, TargetChoice.AsSet, "a link");
        (await noFolder.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be("No model folder is set.");

        var lora = () => Offers().RequestAsync(offer, DownloadKind.Lora, TargetChoice.Exactly(@"Y:\Picked"), "a link");
        await lora.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task TheRequest_NeverCarriesTheKey()
    {
        _keys.HuggingFace = Key;
        _http.Answer = _ => Redirect();
        var offer = (await Offers().FindAsync(Link)).Offer!;

        var request = await Offers().RequestAsync(offer, DownloadKind.TextEncoder, TargetChoice.AsSet, "a link");

        JsonSerializer.Serialize(request).Should().NotContain(Key);
        request.ToString().Should().NotContain(Key);
        request.Url.Should().NotContain(Key);
        request.Key.Should().NotContain(Key);
        request.Detail.Should().NotContain(Key);
    }

    [Fact]
    public void ARefusalByHuggingFace_HasItsOwnSentence()
    {
        DownloadFailure.Text(DownloadFailureKind.Refused, DownloadAuth.HuggingFace)
            .Should().Be("Hugging Face refused this download. The model may need you to accept its terms on its page.");
        DownloadFailure.Text(DownloadFailureKind.Refused, DownloadAuth.Civitai)
            .Should().Be("Civitai refused this download. It may be in early access, paid, or need a membership.");
        DownloadFailure.Text(DownloadFailureKind.NeedsKey, DownloadAuth.HuggingFace)
            .Should().Be("Hugging Face wants a key for this download. Add one in Settings.");
    }

    // ---- Review round 1 of #46 ----

    [Fact]
    public void KeyOf_IgnoresTheCaseOfTheRepository_NotOfThePath()
    {
        // Review round 2 of #46 (SMALL 5): Hugging Face reads a repository's name in any case; the queue knows one key per file.
        var a = Offers().KeyOf(HuggingFaceLink.Parse("https://huggingface.co/Comfy-Org/z_image/resolve/main/X.safetensors")!);
        var b = Offers().KeyOf(HuggingFaceLink.Parse("https://huggingface.co/comfy-org/Z_IMAGE/resolve/main/X.safetensors")!);
        var c = Offers().KeyOf(HuggingFaceLink.Parse("https://huggingface.co/comfy-org/z_image/resolve/main/x.safetensors")!);

        a.Should().Be(b).And.Be("hf:comfy-org/z_image@main:X.safetensors");
        c.Should().NotBe(a, "a path's case is its own");
    }

    [Fact]
    public void KeyOf_IsTheRequestsKey()
    {
        var file = HuggingFaceLink.Parse(Link)!;

        Offers().KeyOf(file).Should().Be("hf:comfy-org/z_image@main:split_files/text_encoders/qwen_3_4b.safetensors");
    }

    [Fact]
    public async Task ADatasetOrSpaceLink_SaysSo_AndAsksNothing()
    {
        var answer = await Offers().FindAsync("https://huggingface.co/datasets/owner/repo/resolve/main/data.parquet");

        answer.Should().Be(new HuggingFaceAnswer(null, HuggingFaceProblem.NotAFile, "This link is to a dataset or a space. Studio downloads model files."));
        _http.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task AnHfCoLink_IsAskedOfHuggingFaceCo()
    {
        _http.Answer = _ => Redirect();

        await Offers().FindAsync("https://hf.co/Comfy-Org/z_image/blob/main/split_files/text_encoders/qwen_3_4b.safetensors");

        _http.Requests.Single().Url.Should().Be(Resolve);
    }

    [Fact]
    public async Task TheContainersClient_DoesNotFollowRedirects()
    {
        // Review Focus 4, on the registration the app uses: a 302 from the first host is the answer, the second host is
        // never asked.
        var services = new ServiceCollection();
        services.AddSingleton<IApiKeys>(_keys);
        services.AddSingleton(new Mock<IStudioSettingsStore>().Object);
        services.AddSingleton(new Mock<DiffusionNexus.Studio.Data.Library.ILoraLibrary>().Object);
        services.AddSingleton(new Mock<DiffusionNexus.Studio.Data.Store.IStudioDatabase>().Object);
        services.AddStudioDownloads();
        var offers = (HuggingFaceOffers)services.BuildServiceProvider().GetRequiredService<IHuggingFaceOffers>();

        int first = FreePort(), second = FreePort();
        while (second == first) second = FreePort();
        using var origin = new HttpListener();
        origin.Prefixes.Add($"http://localhost:{first}/");
        using var cdn = new HttpListener();
        cdn.Prefixes.Add($"http://localhost:{second}/");
        origin.Start();
        cdn.Start();
        var cdnAsked = 0;
        _ = Task.Run(async () =>
        {
            var context = await origin.GetContextAsync();
            context.Response.StatusCode = 302;
            context.Response.RedirectLocation = $"http://localhost:{second}/blob";
            context.Response.Close();
        });
        _ = Task.Run(async () =>
        {
            try
            {
                var context = await cdn.GetContextAsync();
                Interlocked.Increment(ref cdnAsked);
                context.Response.Close();
            }
            catch (HttpListenerException) { }
            catch (ObjectDisposedException) { }
        });

        using var request = new HttpRequestMessage(HttpMethod.Head, $"http://localhost:{first}/owner/repo/resolve/main/a.safetensors");
        using var response = await offers.Client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Found);
        Volatile.Read(ref cdnAsked).Should().Be(0);
        offers.Client.Timeout.Should().Be(TimeSpan.FromSeconds(15));
        origin.Stop();
        cdn.Stop();
    }

    private static int FreePort()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }


    internal sealed record SentRequest(HttpMethod Method, string Url, string Host, string? Authorization);

    /// <summary>A handler the test answers; it records what was sent and never opens a connection.</summary>
    private sealed class FakeHttp : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage> Answer { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.OK);

        public List<SentRequest> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(new SentRequest(request.Method, request.RequestUri!.AbsoluteUri, request.RequestUri.Host, request.Headers.Authorization?.ToString()));
            return Task.FromResult(Answer(request));
        }
    }
}
