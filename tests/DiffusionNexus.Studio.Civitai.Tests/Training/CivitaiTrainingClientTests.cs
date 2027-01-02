using System.Net;
using System.Net.Http.Headers;
using System.Text;
using DiffusionNexus.Studio.Civitai.Training;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Moq;

namespace DiffusionNexus.Studio.Civitai.Tests.Training;

/// <summary>The price and the balance (#182), against a made-up Civitai.</summary>
public sealed class CivitaiTrainingClientTests
{
    private const string Key = "made-up-key-0123456789";

    private readonly Server _server = new();
    private readonly ManualClock _clock = new(new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero));

    private static TrainingRun Run => TrainingRun.Of(TrainingBases.Of("illustrious")!, 2000, 57, 2);

    private CivitaiTrainingClient Client(string? key = Key) => new(new HttpClient(_server), new Token(() => key), _clock);

    private Task<PriceAnswer> Price(string body, HttpStatusCode status = HttpStatusCode.OK)
    {
        _server.Answers = [_ => Server.Json(body, status)];
        return Client().PriceAsync(Run, BuzzKind.Blue);
    }

    // ---------- the request ----------

    [Fact]
    public async Task APrice_IsAskedForAndNothingIsStarted()
    {
        _server.Answers = [_ => Server.Json("""{"cost":{"total":500}}""")];

        var answer = await Client().PriceAsync(Run, BuzzKind.Yellow);

        answer.Should().Be(new PriceAnswer(PriceState.Priced, 500, Status: 200));
        var (method, address, token, body) = _server.Asked.Should().ContainSingle().Subject;
        method.Should().Be(HttpMethod.Post);
        address.Should().Be("https://orchestration.civitai.com/v2/consumer/workflows?whatif=true", "without whatif it would be paid");
        token.Should().Be($"Bearer {Key}");
        body.Should().Be(PriceRequest.Body(Run, BuzzKind.Yellow)).And.NotContain(Key);
    }

    [Theory]
    [InlineData(null, PriceState.NoKey)]
    [InlineData("", PriceState.NoKey)]
    [InlineData("key with a blank", PriceState.KeyRefused)]
    [InlineData("kéy", PriceState.KeyRefused)]
    public async Task WithoutAKeyThatCanBeSent_NothingIsAsked(string? key, PriceState state)
    {
        (await Client(key).PriceAsync(Run, BuzzKind.Blue)).State.Should().Be(state);
        (await Client(key).BalanceAsync()).Should().Be(BuzzBalance.Unknown);

        _server.Asked.Should().BeEmpty();
    }

    [Fact]
    public async Task AKeyThatCannotBeRead_IsAnAnswerAndNoError()
    {
        var client = new CivitaiTrainingClient(new HttpClient(_server), new Token(() => throw new IOException("in use")), _clock);

        (await client.PriceAsync(Run, BuzzKind.Blue)).State.Should().Be(PriceState.KeyUnread);
        (await client.BalanceAsync()).Should().Be(BuzzBalance.Unknown);
    }

    // The settings answer "nothing" both for no key and for a file that cannot be read right now.
    [Theory]
    [InlineData(ApiKeyState.None, PriceState.NoKey)]
    [InlineData(ApiKeyState.Unreadable, PriceState.NoKey)]
    [InlineData(ApiKeyState.Unread, PriceState.KeyUnread)]
    public async Task NoKeyInTheSettings_IsToldApart(ApiKeyState settings, PriceState state)
    {
        var keys = new Mock<IApiKeys>();
        keys.Setup(k => k.GetStateAsync(ApiKeyKind.Civitai, It.IsAny<CancellationToken>())).ReturnsAsync(settings);

        (await new CivitaiTrainingClient(new HttpClient(_server), new CivitaiKeyToken(keys.Object), _clock).PriceAsync(Run, BuzzKind.Blue)).State.Should().Be(state);

        _server.Asked.Should().BeEmpty();
    }

    [Fact]
    public async Task TheKey_IsNotCarriedToAnotherAddress()
    {
        ((SocketsHttpHandler)CivitaiTrainingClient.NewHandler()).AllowAutoRedirect.Should().BeFalse();
        _server.Answers = [_ => new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("https://elsewhere.example/") } }];

        (await Client().PriceAsync(Run, BuzzKind.Blue)).State.Should().Be(PriceState.Unreadable);

        _server.Asked.Should().ContainSingle();
    }

    // ---------- the answer ----------

    [Theory]
    [InlineData("""{"id":"x","status":"some new word","cost":{"total":1900,"base":12,"factors":{"a":1}},"steps":[{"$type":"new"}],"new":{"a":[]}}""", 1900L, null)]
    [InlineData("""{"cost":{"total":0}}""", 0L, null)]
    [InlineData("""{"cost":{"total":500.0}}""", 500L, null)]
    [InlineData("""{"cost":{"total":500.2}}""", 501L, null)]
    [InlineData("""{"cost":{"total":5},"transactions":{"list":[],"insufficientBuzz":true}}""", 5L, true)]
    [InlineData("""{"cost":{"total":5},"transactions":{"insufficientBuzz":false}}""", 5L, false)]
    [InlineData("""{"cost":{"total":5},"transactions":{"insufficientBuzz":null}}""", 5L, null)]
    [InlineData("""{"cost":{"total":5},"transactions":{"insufficientBuzz":"no"}}""", 5L, null)]
    [InlineData("""{"cost":{"total":5},"transactions":[]}""", 5L, null)]
    public async Task APrice_IsReadWhateverElseIsThere(string body, long buzz, bool? isTooLittle) =>
        (await Price(body)).Should().Be(new PriceAnswer(PriceState.Priced, buzz, isTooLittle, Status: 200));

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("")]
    [InlineData("""{"cost":null}""")]
    [InlineData("""{"cost":{"total":null}}""")]
    [InlineData("""{"cost":{"total":"500"}}""")]
    [InlineData("""{"cost":{"total":-1}}""")]
    [InlineData("""{"cost":{"total":1e30}}""")]
    [InlineData("<!DOCTYPE html><title>Just a moment...</title>")]
    public async Task AnAnswerWithoutAPrice_IsNoPrice(string body) =>
        (await Price(body)).Should().Be(new PriceAnswer(PriceState.Unreadable, Status: 200));

    [Fact]
    public async Task AnAlphabetNobodyKnows_IsReadAllTheSame()
    {
        _server.Answers = [_ =>
        {
            var odd = Server.Json("""{"cost":{"total":5},"result":{"data":{"json":{"blue":1}}}}""");
            odd.Content!.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json; charset=made-up");
            return odd;
        }];

        (await Client().PriceAsync(Run, BuzzKind.Blue)).Buzz.Should().Be(5);
        (await Client().BalanceAsync()).Blue.Should().Be(1);
    }

    // ---------- a refusal ----------

    [Fact]
    public async Task AnOldKey_IsToldApart() =>
        (await Price("""{"title":"Unauthorized"}""", HttpStatusCode.Unauthorized)).Should().Be(new PriceAnswer(PriceState.KeyRefused, Status: 401));

    [Theory]
    [InlineData("""{"title":"One or more errors.","errors":{"input.ecosystem":["This one is taken offline."],"b":["And more."]}}""", "This one is taken offline. And more.")]
    [InlineData("""{"title":"Bad Request","detail":"The model cannot be trained."}""", "The model cannot be trained.")]
    [InlineData("""{"title":"Bad Request","errors":{}}""", "Bad Request")]
    [InlineData("""{"title":"Bad Request","errors":[1],"detail":7}""", "Bad Request")]
    [InlineData("""{"detail":"Two\n  lines"}""", "Two lines")]
    public async Task ARefusal_IsInCivitaisOwnWords(string body, string said) =>
        (await Price(body, HttpStatusCode.BadRequest)).Should().Be(new PriceAnswer(PriceState.Refused, Said: said, Status: 400));

    // A page of whatever stands before Civitai says nothing of the training.
    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "<!DOCTYPE html><title>Just a moment...</title>")]
    [InlineData(HttpStatusCode.NotFound, "")]
    [InlineData(HttpStatusCode.BadRequest, "{}")]
    [InlineData(HttpStatusCode.BadRequest, """{"title":"  "}""")]
    public async Task ANoWithoutAWord_IsNoRefusal(HttpStatusCode status, string body) =>
        (await Price(body, status)).Should().Be(new PriceAnswer(PriceState.Unreadable, Status: (int)status));

    [Fact]
    public async Task TooLittleBuzz_IsSaidAlsoWithoutAWord() =>
        (await Price("", HttpStatusCode.PaymentRequired)).Should().Be(new PriceAnswer(PriceState.Refused, IsTooLittle: true, Status: 402));

    [Fact]
    public async Task ARefusal_NeverHoldsTheKey() =>
        (await Price($$"""{"detail":"The token {{Key}} may not do this."}""", HttpStatusCode.Forbidden)).Said.Should().Be("The token *** may not do this.");

    [Fact]
    public async Task ALongRefusal_IsCut()
    {
        var said = (await Price($$"""{"detail":"{{new string('x', 5000)}}"}""", HttpStatusCode.BadRequest)).Said;

        said.Should().HaveLength(300).And.EndWith("…");
    }

    [Fact]
    public async Task TooLittleBuzz_IsSaid() =>
        (await Price("""{"title":"Insufficient Buzz"}""", HttpStatusCode.PaymentRequired))
            .Should().Be(new PriceAnswer(PriceState.Refused, IsTooLittle: true, Said: "Insufficient Buzz", Status: 402));

    // ---------- it does not work right now ----------

    [Fact]
    public async Task AServerThatIsBusy_IsAskedThreeTimes()
    {
        _server.Answers = [_ => Server.Json("<html>", HttpStatusCode.ServiceUnavailable)];

        var (answer, waited) = await WaitingAsync(Client().PriceAsync(Run, BuzzKind.Blue));

        answer.Should().Be(new PriceAnswer(PriceState.NotReachable, Status: 503));
        _server.Asked.Should().HaveCount(3);
        waited.Should().Be(3, "1 s, then 2 s");
    }

    [Fact]
    public async Task AServerThatIsBackAgain_GivesThePrice()
    {
        _server.Answers = [_ => Server.Json("", HttpStatusCode.BadGateway), _ => Server.Json("""{"cost":{"total":7}}""")];

        (await WaitingAsync(Client().PriceAsync(Run, BuzzKind.Blue))).Answer.Buzz.Should().Be(7);
    }

    [Theory]
    [InlineData(12, 2, 12, PriceState.Priced)]
    [InlineData(0, 2, 1, PriceState.Priced)]
    [InlineData(31, 1, 0, PriceState.NotReachable)]
    public async Task TooManyRequests_AreWaitedOutAsCivitaiAsks(int seconds, int asked, int waited, PriceState state)
    {
        _server.Answers =
        [
            _ =>
            {
                var refused = Server.Json("", HttpStatusCode.TooManyRequests);
                refused.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));
                return refused;
            },
            _ => Server.Json("""{"cost":{"total":7}}"""),
        ];

        var (answer, was) = await WaitingAsync(Client().PriceAsync(Run, BuzzKind.Blue));

        answer.State.Should().Be(state);
        was.Should().Be(waited);
        _server.Asked.Should().HaveCount(asked, "nobody is kept waiting longer than half a minute");
    }

    // Each number that is typed asks anew: without this the wait was over with every key.
    [Theory]
    [InlineData(20, 2, PriceState.Priced)]
    [InlineData(50, 1, PriceState.NotReachable)]
    public async Task TooManyRequests_HoldBackTheNextPriceToo(int seconds, int asked, PriceState next)
    {
        _server.Answers =
        [
            _ =>
            {
                var refused = Server.Json("", HttpStatusCode.TooManyRequests);
                refused.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));
                return refused;
            },
            _ => Server.Json("""{"cost":{"total":7}}"""),
        ];
        var client = Client();
        using var typing = new CancellationTokenSource();
        var first = client.PriceAsync(Run, BuzzKind.Blue, typing.Token);
        await typing.CancelAsync();
        if (next == PriceState.Priced) await FluentActions.Awaiting(() => first).Should().ThrowAsync<OperationCanceledException>();
        else (await first).State.Should().Be(next, "nobody is kept waiting that long");

        var second = client.PriceAsync(Run, BuzzKind.Blue);
        _server.Asked.Should().ContainSingle("Civitai has asked for a pause");
        var (answer, waited) = await WaitingAsync(second);

        answer.State.Should().Be(next);
        waited.Should().Be(next == PriceState.Priced ? seconds : 0);
        _server.Asked.Should().HaveCount(asked);
    }

    [Fact]
    public async Task TooManyRequests_UntilATime()
    {
        _server.Answers =
        [
            _ =>
            {
                var refused = Server.Json("", HttpStatusCode.TooManyRequests);
                refused.Headers.RetryAfter = new RetryConditionHeaderValue(_clock.GetUtcNow().AddSeconds(4));
                return refused;
            },
            _ => Server.Json("""{"cost":{"total":7}}"""),
        ];

        (await WaitingAsync(Client().PriceAsync(Run, BuzzKind.Blue))).Waited.Should().Be(4);
    }

    [Fact]
    public async Task NoConnection_IsAnAnswer()
    {
        foreach (Exception why in new Exception[] { new HttpRequestException("no such host"), new IOException("cut"), new TaskCanceledException("", new TimeoutException()) })
        {
            _server.Answers = [_ => throw why];

            (await Client().PriceAsync(Run, BuzzKind.Blue)).Should().Be(new PriceAnswer(PriceState.NotReachable));
            (await Client().BalanceAsync()).Should().Be(BuzzBalance.Unknown);
        }
    }

    [Fact]
    public async Task AStop_IsAStop()
    {
        using var stop = new CancellationTokenSource();
        _server.Answers = [_ => { stop.Cancel(); throw new TaskCanceledException(); }];

        await FluentActions.Awaiting(() => Client().PriceAsync(Run, BuzzKind.Blue, stop.Token)).Should().ThrowAsync<OperationCanceledException>();
    }

    // ---------- the balance ----------

    [Fact]
    public async Task TheBalance_IsReadAsCivitaisWebsiteHasIt()
    {
        _server.Answers = [_ => Server.Json("""{"result":{"data":{"json":{"blue":4000,"green":0,"yellow":12,"new":1}}}}""")];

        var balance = await Client().BalanceAsync();

        balance.Should().Be(new BuzzBalance(4000, 0, 12));
        (balance.Of(BuzzKind.Blue), balance.Of(BuzzKind.Green), balance.Of(BuzzKind.Yellow)).Should().Be((4000, 0, 12));
        var (method, address, token, _) = _server.Asked.Should().ContainSingle().Subject;
        (method, address, token).Should().Be((HttpMethod.Get, "https://civitai.com/api/trpc/buzz.getBuzzAccount", $"Bearer {Key}"));
    }

    [Theory]
    [InlineData("""{"result":{"data":{"json":{"blue":4000,"green":null,"yellow":-5}}}}""", 4000L)]
    [InlineData("""{"result":{"data":{"json":{"blue":4000.9,"green":"7"}}}}""", 4000L)]
    [InlineData("""{"result":{"data":{"json":[]}}}""", null)]
    [InlineData("""{"result":[]}""", null)]
    [InlineData("""[{"result":{"data":{"json":{"blue":1}}}}]""", null)]
    [InlineData("""{"blue":1}""", null)]
    [InlineData("null", null)]
    [InlineData("<html>", null)]
    [InlineData("", null)]
    public async Task ABalanceThatIsNotTold_IsNotKnown(string body, long? blue)
    {
        // Nobody has promised this answer: whatever is not there is not known, and never 0.
        _server.Answers = [_ => Server.Json(body)];

        (await Client().BalanceAsync()).Should().Be(new BuzzBalance(blue, null, null));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task ARefusedBalance_IsNotKnown(HttpStatusCode status)
    {
        _server.Answers = [_ => Server.Json("""{"result":{"data":{"json":{"blue":1}}}}""", status)];

        (await Client().BalanceAsync()).Should().Be(BuzzBalance.Unknown);
        _server.Asked.Should().ContainSingle();
    }

    [Fact]
    public void ABalance_IsNeverWrittenByAccident() =>
        new BuzzBalance(4321, 4321, null).ToString().Should().NotContain("4321");

    // ---------- helpers ----------

    /// <summary>Lets the clock run, a second at a time, whenever something waits for it. How many seconds that took.</summary>
    private async Task<(PriceAnswer Answer, int Waited)> WaitingAsync(Task<PriceAnswer> asking)
    {
        var waited = 0;
        for (var guard = DateTime.UtcNow.AddMinutes(1); !asking.IsCompleted && DateTime.UtcNow < guard; await Task.Delay(1))
        {
            if (_clock.Timers == 0) continue;

            waited++;
            _clock.Advance(TimeSpan.FromSeconds(1));
        }

        return (await asking, waited);
    }

    private sealed class Token(Func<string?> key) : ICivitaiToken
    {
        public Task<string?> GetAsync(CancellationToken ct = default) => Task.FromResult(key());
    }

    private sealed class Server : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Address, string? Token, string Body)> Asked { get; } = [];

        /// <summary>One after the other; the last one again and again.</summary>
        public Func<HttpRequestMessage, HttpResponseMessage>[] Answers { get; set; } = [];

        public static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add((request.Method, request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.ToString(), request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct)));
            return Answers[Math.Min(Asked.Count, Answers.Length) - 1](request);
        }
    }
}
