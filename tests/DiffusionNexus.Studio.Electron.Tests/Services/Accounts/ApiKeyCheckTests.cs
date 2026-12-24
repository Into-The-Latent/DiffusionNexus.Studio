using System.Net;
using System.Net.Http.Headers;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Electron.Services.Accounts;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Accounts;

/// <summary>Whether a key works (#42): Civitai and Hugging Face are asked through a fake handler, never the real sites.</summary>
public class ApiKeyCheckTests
{
    private const string Key = "fixture-secret-key-1234";

    /// <summary>Answers every request with what the test gives, and keeps the requests.</summary>
    private sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return answer(request, cancellationToken);
        }
    }

    private static (ApiKeyCheck Check, FakeHandler Handler) With(HttpStatusCode status, TimeSpan? timeout = null) =>
        With((_, _) => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent("{}") }), timeout);

    private static (ApiKeyCheck Check, FakeHandler Handler) With(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer, TimeSpan? timeout = null)
    {
        var handler = new FakeHandler(answer);
        var client = new HttpClient(handler) { Timeout = timeout ?? TimeSpan.FromSeconds(15) };
        return (new ApiKeyCheck(client, Secrets), handler);
    }

    private static readonly DiffusionNexus.Studio.Core.Logging.LogSecrets Secrets = new();

    // #99: known to the log's redactor before the request goes out, whatever becomes of it.
    [Fact]
    public async Task ATypedKey_IsHiddenInTheLog_BeforeItIsSent()
    {
        string? whileSent = null;
        var secrets = new DiffusionNexus.Studio.Core.Logging.LogSecrets();
        var check = new ApiKeyCheck(new HttpClient(new FakeHandler((_, _) =>
        {
            whileSent = secrets.Redact("sent made-up-typed-key");
            throw new HttpRequestException();
        })), secrets);

        await check.CheckAsync(ApiKeyKind.Civitai, "made-up-typed-key");

        whileSent.Should().Be("sent ***");
    }

    [Fact]
    public async Task Civitai_200_Works()
    {
        var (check, handler) = With(HttpStatusCode.OK);

        (await check.CheckAsync(ApiKeyKind.Civitai, Key)).Should().Be(new KeyCheck(KeyVerdict.Works, "Works"));
        handler.Requests.Single().RequestUri.Should().Be(new Uri("https://civitai.com/api/v1/me"));
    }

    [Fact]
    public async Task HuggingFace_200_Works()
    {
        var (check, handler) = With(HttpStatusCode.OK);

        (await check.CheckAsync(ApiKeyKind.HuggingFace, Key)).Verdict.Should().Be(KeyVerdict.Works);
        handler.Requests.Single().RequestUri.Should().Be(new Uri("https://huggingface.co/api/whoami-v2"));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Civitai_401_Rejected(HttpStatusCode status)
    {
        var (check, _) = With(status);

        (await check.CheckAsync(ApiKeyKind.Civitai, Key)).Should().Be(new KeyCheck(KeyVerdict.Rejected, "Civitai did not accept this key."));
    }

    [Fact]
    public async Task HuggingFace_401_Rejected()
    {
        var (check, _) = With(HttpStatusCode.Unauthorized);

        (await check.CheckAsync(ApiKeyKind.HuggingFace, Key))
            .Should().Be(new KeyCheck(KeyVerdict.Rejected, "Hugging Face did not accept this key."));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task ServerError_NotChecked(HttpStatusCode status)
    {
        var (check, _) = With(status);

        var result = await check.CheckAsync(ApiKeyKind.Civitai, Key);

        result.Verdict.Should().Be(KeyVerdict.NotChecked);
        result.Text.Should().StartWith("It could not be tried: ");
    }

    [Fact]
    public async Task NoConnection_NotChecked()
    {
        var (check, _) = With((_, _) => throw new HttpRequestException("No such host is known. (" + Key + ")"));

        var result = await check.CheckAsync(ApiKeyKind.HuggingFace, Key);

        result.Verdict.Should().Be(KeyVerdict.NotChecked);
        result.Text.Should().Be("It could not be tried: no connection to Hugging Face.");
    }

    [Fact]
    public async Task Timeout_NotChecked()
    {
        var (check, _) = With(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }, timeout: TimeSpan.FromMilliseconds(50));

        var result = await check.CheckAsync(ApiKeyKind.Civitai, Key);

        result.Verdict.Should().Be(KeyVerdict.NotChecked);
        result.Text.Should().Be("It could not be tried: Civitai did not answer in time.");
    }

    // The caller's own cancel is no verdict: it goes on as a cancel.
    [Fact]
    public async Task Cancelled_Throws()
    {
        var (check, _) = With(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        var act = () => check.CheckAsync(ApiKeyKind.Civitai, Key, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Theory]
    [InlineData(ApiKeyKind.Civitai)]
    [InlineData(ApiKeyKind.HuggingFace)]
    public async Task TheKey_IsInTheHeader_NeverInTheUrl(ApiKeyKind kind)
    {
        var (check, handler) = With(HttpStatusCode.OK);

        await check.CheckAsync(kind, Key);

        var request = handler.Requests.Single();
        request.Headers.Authorization.Should().Be(new AuthenticationHeaderValue("Bearer", Key));
        request.RequestUri!.ToString().Should().NotContain(Key);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task NoText_HoldsTheKey(HttpStatusCode status)
    {
        foreach (var kind in new[] { ApiKeyKind.Civitai, ApiKeyKind.HuggingFace })
        {
            var (check, _) = With(status);

            var result = await check.CheckAsync(kind, Key);

            result.Text.Should().NotContain(Key);
            result.ToString().Should().NotContain(Key);
        }
    }

    [Fact]
    public async Task NoText_HoldsTheKey_WhenTheErrorNamesIt()
    {
        var (check, _) = With((_, _) => throw new HttpRequestException("Failed for " + Key));

        var result = await check.CheckAsync(ApiKeyKind.Civitai, Key);

        result.Text.Should().NotContain(Key);
        result.ToString().Should().NotContain(Key);
    }

    // ---------- review round 2: what a key may hold ----------

    [Theory]
    [InlineData("abcä123")]
    [InlineData("abc\u200B123")]
    [InlineData("abc 123")]
    [InlineData("abc\t123")]
    public async Task ANonAsciiKey_IsNotAKey_AndNoRequestIsMade(string key)
    {
        var (check, handler) = With(HttpStatusCode.OK);

        var result = await check.CheckAsync(ApiKeyKind.Civitai, key);

        result.Should().Be(new KeyCheck(KeyVerdict.NotAKey, "This does not look like a key: it holds a character a key cannot have."));
        handler.Requests.Should().BeEmpty();
    }

    [Theory]
    [InlineData("abc\n123")]
    [InlineData("abc\r\n123")]
    public async Task AKeyWithALineBreakInside_DoesNotThrow(string key)
    {
        var (check, handler) = With(HttpStatusCode.OK);

        var result = await check.CheckAsync(ApiKeyKind.HuggingFace, key);

        result.Verdict.Should().Be(KeyVerdict.NotAKey);
        handler.Requests.Should().BeEmpty();
    }

    // Whatever else building or sending the request throws is no verdict about the key, and never escapes.
    [Fact]
    public async Task AnyOtherFailure_NotChecked()
    {
        var (check, _) = With((_, _) => throw new InvalidOperationException("odd " + Key));

        var result = await check.CheckAsync(ApiKeyKind.Civitai, Key);

        result.Should().Be(new KeyCheck(KeyVerdict.NotChecked, "It could not be tried: the request could not be made."));
    }
}
