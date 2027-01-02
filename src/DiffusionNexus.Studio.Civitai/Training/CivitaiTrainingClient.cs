using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DiffusionNexus.Studio.Core.Settings;

namespace DiffusionNexus.Studio.Civitai.Training;

/// <summary>
/// <see cref="ICivitaiTraining"/> over HTTP, on a client of its own: the pacer of the search would make the user wait for every one of nine prices.
/// The answers are read by hand and forgivingly, because Civitai changes them without a word.
/// </summary>
/// <param name="http">Must not follow redirects (<see cref="NewHandler"/>): the key goes along.</param>
/// <param name="orchestration">Where a training is priced. Another one only for a look at the pages with a made-up server.</param>
/// <param name="site">Where the balance is.</param>
public sealed class CivitaiTrainingClient(
    HttpClient http, ICivitaiToken token, TimeProvider? clock = null, string orchestration = "https://orchestration.civitai.com", string site = "https://civitai.com") : ICivitaiTraining
{
    private const int Tries = 3;

    private const int LongestSaid = 300;

    // Nobody is kept waiting longer for a price.
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(30);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Lock _gate = new();

    // Civitai has asked for a pause, which holds for every price: each number that is typed asks anew.
    private DateTimeOffset _notBefore = DateTimeOffset.MinValue;

    public static HttpMessageHandler NewHandler() => new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(2) };

    public async Task<PriceAnswer> PriceAsync(TrainingRun run, BuzzKind kind, CancellationToken ct = default)
    {
        var body = PriceRequest.Body(run, kind);
        var (key, problem) = await KeyAsync(ct).ConfigureAwait(false);
        if (key is null) return new PriceAnswer(problem);

        try
        {
            for (var attempt = 1; ; attempt++)
            {
                while (Pause() is var pause && pause > TimeSpan.Zero)
                {
                    if (pause > LongestWait) return new PriceAnswer(PriceState.NotReachable, Status: (int)HttpStatusCode.TooManyRequests);
                    await Task.Delay(pause, _clock, ct).ConfigureAwait(false);
                }

                using var request = new HttpRequestMessage(HttpMethod.Post, $"{orchestration}/v2/consumer/workflows?whatif=true");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                request.Content = new StringContent(body, Encoding.UTF8, "application/json");
                using var response = await http.SendAsync(request, ct).ConfigureAwait(false);

                // Asking again costs nothing: nothing is bought here.
                if (!IsForLater(response.StatusCode)) return Read(await TextAsync(response, ct).ConfigureAwait(false), response.StatusCode, key);

                var wait = WaitOf(response, attempt);
                if (response.StatusCode == HttpStatusCode.TooManyRequests) PauseFor(wait);
                if (attempt == Tries || wait > LongestWait) return new PriceAnswer(PriceState.NotReachable, Status: (int)response.StatusCode);

                await Task.Delay(wait, _clock, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (IsNoConnection(ex, ct))
        {
            return new PriceAnswer(PriceState.NotReachable);
        }
    }

    public async Task<BuzzBalance> BalanceAsync(CancellationToken ct = default)
    {
        var (key, _) = await KeyAsync(ct).ConfigureAwait(false);
        if (key is null) return BuzzBalance.Unknown;

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{site}/api/trpc/buzz.getBuzzAccount");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return BuzzBalance.Unknown;

            using var answer = Parse(await TextAsync(response, ct).ConfigureAwait(false));
            var account = Member(Member(Member(answer?.RootElement, "result"), "data"), "json");
            return new BuzzBalance(Whole(account, "blue"), Whole(account, "green"), Whole(account, "yellow"));
        }
        catch (Exception ex) when (IsNoConnection(ex, ct))
        {
            return BuzzBalance.Unknown;
        }

        // Rounded down: nobody has more than that.
        static long? Whole(JsonElement? account, string kind) => Number(account, kind) is { } number ? (long)Math.Floor(number) : null;
    }

    private async Task<(string? Key, PriceState Problem)> KeyAsync(CancellationToken ct)
    {
        try
        {
            var key = ApiKeys.Clean(await token.GetAsync(ct).ConfigureAwait(false));
            return key is not null && ApiKeys.IsPlausible(key) ? (key, default) : (null, key is null ? PriceState.NoKey : PriceState.KeyRefused);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return (null, PriceState.KeyUnread);
        }
    }

    // JSON is UTF-8. The ready-made way asks the header for the alphabet, and throws for a name it does not know.
    private static async Task<string> TextAsync(HttpResponseMessage response, CancellationToken ct) =>
        Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false));

    private static bool IsForLater(HttpStatusCode status) => status is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout or >= HttpStatusCode.InternalServerError;

    private static bool IsNoConnection(Exception ex, CancellationToken ct) =>
        ex is HttpRequestException or IOException or OperationCanceledException && !ct.IsCancellationRequested;

    private TimeSpan WaitOf(HttpResponseMessage response, int attempt)
    {
        var usual = TimeSpan.FromSeconds(attempt);
        var asked = response.Headers.RetryAfter switch
        {
            { Delta: { } delta } => delta,
            { Date: { } date } => date - _clock.GetUtcNow(),
            _ => usual,
        };
        return asked < usual ? usual : asked;
    }

    private TimeSpan Pause()
    {
        lock (_gate) return _notBefore - _clock.GetUtcNow();
    }

    private void PauseFor(TimeSpan wait)
    {
        var until = _clock.GetUtcNow() + wait;
        lock (_gate)
        {
            if (until > _notBefore) _notBefore = until;
        }
    }

    private static PriceAnswer Read(string body, HttpStatusCode status, string key)
    {
        if (status == HttpStatusCode.Unauthorized) return new PriceAnswer(PriceState.KeyRefused, Status: (int)status);

        using var answer = Parse(body);
        var root = answer?.RootElement;
        if ((int)status >= 400)
        {
            // A no without a word is none to this training: it may be a page of whatever stands before Civitai.
            var (said, isPayment) = (Shown(SaidIn(root), key), status == HttpStatusCode.PaymentRequired);
            return said is null && !isPayment
                ? new PriceAnswer(PriceState.Unreadable, Status: (int)status)
                : new PriceAnswer(PriceState.Refused, IsTooLittle: isPayment ? true : null, Said: said, Status: (int)status);
        }

        if ((int)status >= 300 || Number(Member(root, "cost"), "total") is not { } total) return new PriceAnswer(PriceState.Unreadable, Status: (int)status);

        bool? isTooLittle = Member(Member(root, "transactions"), "insufficientBuzz")?.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };
        return new PriceAnswer(PriceState.Priced, (long)Math.Ceiling(total), isTooLittle, Status: (int)status);
    }

    // Most exact first: what is wrong with a field, then the sentence, then the name of the error.
    private static string? SaidIn(JsonElement? problem)
    {
        if (Member(problem, "errors") is { ValueKind: JsonValueKind.Object } fields)
        {
            var said = fields.EnumerateObject().Where(f => f.Value.ValueKind == JsonValueKind.Array)
                .SelectMany(f => f.Value.EnumerateArray()).Where(m => m.ValueKind == JsonValueKind.String).Select(m => m.GetString());
            if (string.Join(" ", said) is { Length: > 0 } all) return all;
        }

        return Text("detail") ?? Text("title");

        string? Text(string name) => Member(problem, name) is { ValueKind: JsonValueKind.String } text ? text.GetString() : null;
    }

    private static string? Shown(string? said, string key)
    {
        if (string.IsNullOrWhiteSpace(said)) return null;

        said = string.Join(' ', said.Replace(key, "***", StringComparison.Ordinal).Split(default(char[]), StringSplitOptions.RemoveEmptyEntries));
        return said.Length <= LongestSaid ? said : said[..(LongestSaid - 1)] + "…";
    }

    private static JsonDocument? Parse(string body)
    {
        try
        {
            return JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonElement? Member(JsonElement? of, string name) =>
        of is { ValueKind: JsonValueKind.Object } parent && parent.TryGetProperty(name, out var member) ? member : null;

    // What is no number, or none an amount of Buzz can have, is not there.
    private static decimal? Number(JsonElement? of, string name) =>
        Member(of, name) is { ValueKind: JsonValueKind.Number } number && number.TryGetDecimal(out var value) && value is >= 0 and <= 1_000_000_000_000 ? value : null;
}
