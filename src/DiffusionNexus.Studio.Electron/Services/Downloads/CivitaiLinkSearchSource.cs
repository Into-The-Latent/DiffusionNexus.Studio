using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Downloads.Civitai;
using DiffusionNexus.Studio.Electron.Services.Viewer;

namespace DiffusionNexus.Studio.Electron.Services.Downloads;

/// <summary>
/// A Civitai model link in the search box (#43): the list's first group shows the model it names, and a click on it opens
/// the download dialog. <see cref="Find"/> answers at once; the lookup runs behind it, 400 ms after the last different
/// link, one at a time, and the answer is kept for a while so typing never sends a call per key. A picture link (#48) is
/// one row in the same group, "Open its recipe", which opens the recipe page without a lookup.
/// </summary>
public sealed class CivitaiLinkSearchSource : ISearchSource
{
    public const string LookingUp = "Looking it up on Civitai";

    /// <summary>What the row of an NSFW model says after its name in SFW mode (#63): it is shown, and says what it is.</summary>
    public const string NsfwNote = "NSFW";

    /// <summary>The row of a picture link (#48).</summary>
    public const string OpenRecipeText = "Open its recipe";

    /// <summary>
    /// The picture a text links to (<c>/images/{id}</c> on a Civitai host, as <see cref="CivitaiLinkQuery"/> reads it); null
    /// for anything else: a bare number, a post, a model.
    /// </summary>
    public static long? PictureIdOf(string? text) =>
        CivitaiLinkQuery.TryParse(text, out var query) && query is { IsImageLink: true } ? query.ImageId : null;

    /// <summary>The recipe page of a picture (#48).</summary>
    public static string RecipeHref(long imageId) => $"recipe/{imageId.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(400);

    /// <summary>How long a model's answer (or "not found") is kept.</summary>
    private static readonly TimeSpan KeepAnswer = TimeSpan.FromMinutes(5);

    /// <summary>A passing problem (Civitai busy or out of reach, the library opening) is asked again sooner.</summary>
    private static readonly TimeSpan KeepProblem = TimeSpan.FromSeconds(15);

    /// <summary>When Civitai asks to wait without saying how long.</summary>
    private static readonly TimeSpan DefaultRetry = TimeSpan.FromSeconds(5);

    private readonly ICivitaiOffers _offers;
    private readonly TimeProvider _clock;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    private readonly object _gate = new();
    private readonly Dictionary<string, (OfferAnswer Answer, DateTimeOffset Until)> _answers = new(StringComparer.Ordinal);
    private string? _wanted;
    private CancellationTokenSource? _settling;
    private bool _running;
    private bool _settlePending;

    // Civitai asked to wait and the one retry waits: every link says so meanwhile, and the last one is looked up after it.
    private bool _waiting;

    public CivitaiLinkSearchSource(ICivitaiOffers offers)
        : this(offers, TimeProvider.System, (wait, ct) => Task.Delay(wait, ct))
    {
    }

    /// <param name="delay">Every wait (the 400 ms, Civitai's "wait a moment"); tests pass one that does not wait.</param>
    internal CivitaiLinkSearchSource(ICivitaiOffers offers, TimeProvider clock, Func<TimeSpan, CancellationToken, Task> delay)
    {
        _offers = offers;
        _clock = clock;
        _delay = delay;
    }

    public SearchKind Kind => SearchKind.CivitaiLink;

    public string? HomeHref => null;

    public bool HasPictures => true;

    public event Action? Changed;

    public SearchAnswer Find(string text, ContentMode mode)
    {
        // A picture link (#48): one row that opens its recipe page, which asks Civitai when it opens; nothing is asked here.
        if (PictureIdOf(text) is { } imageId)
            return new SearchAnswer([new SearchEntry(OpenRecipeText, RecipeHref(imageId), Detail: $"Picture {imageId} on Civitai")]);

        if (!_offers.IsModelLink(text))
            return new SearchAnswer([]);

        var link = text.Trim();
        lock (_gate)
        {
            // The cache first, always: a link whose answer is fresh shows it, also while Civitai asks to wait.
            if (Fresh(link) is { } answer)
                return Answer(link, answer, mode);

            if (_waiting)
            {
                _wanted = link;
                return new SearchAnswer([], CivitaiOffers.TryLaterText);
            }

            // Another link, or the same one whose answer ran out and nothing is on its way for it.
            if (_wanted != link || (!_running && !_settlePending))
            {
                _wanted = link;
                _settlePending = true;
                _settling?.Cancel();
                _settling = new CancellationTokenSource();
                _ = LookUpLaterAsync(_settling.Token);
            }
        }

        return new SearchAnswer([], LookingUp);
    }

    /// <summary>The kept answer, unless it is older than its kind is kept; under the lock.</summary>
    private OfferAnswer? Fresh(string link) =>
        _answers.TryGetValue(link, out var kept) && kept.Until > _clock.GetUtcNow() ? kept.Answer : null;

    private static SearchAnswer Answer(string link, OfferAnswer answer, ContentMode mode)
    {
        if (answer.Offer is not { } offer)
            return new SearchAnswer([], answer.Text);

        // In SFW mode the safe picture or none, never an NSFW one. The row itself always shows (#63): the user pasted this
        // model's link, so SFW mode does not hide it (AskedByLink) and the row says "NSFW" instead.
        var url = mode == ContentMode.Sfw ? offer.SafePictureUrl : offer.PictureUrl ?? offer.SafePictureUrl;
        var title = string.IsNullOrEmpty(offer.Creator) ? $"{offer.Name} · {offer.Type}" : $"{offer.Name} · {offer.Type} by {offer.Creator}";
        return new SearchAnswer(
        [
            new SearchEntry(
                title, "", offer.IsNsfw, url is null ? null : new ViewerPicture(CssSafe(url), null), ItemKey: link, Model: new CivitaiModelRef(link),
                Detail: offer.IsNsfw && mode == ContentMode.Sfw ? NsfwNote : null, AskedByLink: true),
        ]);
    }

    /// <summary>The list puts the address into <c>url('…')</c>: a quote or a bracket from Civitai must not end it.</summary>
    private static string CssSafe(string url) =>
        url.Replace("'", "%27", StringComparison.Ordinal).Replace("(", "%28", StringComparison.Ordinal).Replace(")", "%29", StringComparison.Ordinal);

    private async Task LookUpLaterAsync(CancellationToken settling)
    {
        try
        {
            await _delay(Settle, settling).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        lock (_gate)
            _settlePending = false;

        await RunAsync().ConfigureAwait(false);
    }

    /// <summary>Looks up the wanted link, then the one wanted meanwhile, if any; one lookup at a time.</summary>
    private async Task RunAsync()
    {
        string link;
        lock (_gate)
        {
            if (_running || _wanted is null || Fresh(_wanted) is not null)
                return;

            _running = true;
            link = _wanted;
        }

        while (true)
        {
            var answer = await LookUpAsync(link).ConfigureAwait(false);
            if (answer.Problem == OfferProblem.TryLater)
            {
                // Once: the gateway's wait, then one more try. Meanwhile the list says Civitai asks to wait.
                Keep(link, answer);
                lock (_gate)
                    _waiting = true;
                Changed?.Invoke();
                try { await _delay(answer.RetryAfter ?? DefaultRetry, CancellationToken.None).ConfigureAwait(false); }
                catch (OperationCanceledException) { }

                // The link wanted now, which may be another one typed during the wait.
                OfferAnswer? cached;
                lock (_gate)
                {
                    _waiting = false;
                    link = _wanted ?? link;
                    cached = Fresh(link) is { Problem: not OfferProblem.TryLater } kept ? kept : null;
                }

                // Its answer came meanwhile (or was there): nothing to ask Civitai.
                answer = cached ?? await LookUpAsync(link).ConfigureAwait(false);
            }

            Keep(link, answer);
            Changed?.Invoke();

            lock (_gate)
            {
                if (_wanted is null || _wanted == link || Fresh(_wanted) is not null)
                {
                    _running = false;
                    return;
                }

                link = _wanted;
            }
        }
    }

    private async Task<OfferAnswer> LookUpAsync(string link)
    {
        try
        {
            return await _offers.FindAsync(link).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The offers answer every Civitai failure themselves; anything else is "could not be reached" too.
            return new OfferAnswer(null, OfferProblem.Failed, CivitaiOffers.FailedText);
        }
    }

    private void Keep(string link, OfferAnswer answer)
    {
        var keep = answer.Problem is OfferProblem.None or OfferProblem.NotFound or OfferProblem.NotAModel ? KeepAnswer : KeepProblem;
        lock (_gate)
            _answers[link] = (answer, _clock.GetUtcNow() + keep);
    }
}
