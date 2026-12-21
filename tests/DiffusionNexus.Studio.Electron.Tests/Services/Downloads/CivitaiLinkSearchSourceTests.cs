using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Downloads.Civitai;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Downloads;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Downloads;

/// <summary>A Civitai link in the search box: the list says it is looking, then shows the model; never a call per key.</summary>
public sealed class CivitaiLinkSearchSourceTests
{
    private const string Link = "https://civitai.com/models/2833924/mihaila-krea";

    private readonly FakeCivitaiOffers _offers = new();
    private readonly ManualClock _clock = new();
    private readonly List<TimeSpan> _waits = [];

    public CivitaiLinkSearchSourceTests() =>
        _offers.Answers[Link] = new OfferAnswer(FakeCivitaiOffers.Sample(), OfferProblem.None, null);

    private CivitaiLinkSearchSource Source() => new(_offers, _clock, (wait, _) =>
    {
        lock (_waits) _waits.Add(wait);
        return Task.CompletedTask;
    });

    private static async Task<SearchAnswer> AnswerAsync(CivitaiLinkSearchSource source, string text, ContentMode mode = ContentMode.Nsfw)
    {
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.Changed += () => changed.TrySetResult();
        var first = source.Find(text, mode);
        if (first.Message != CivitaiLinkSearchSource.LookingUp)
            return first;

        await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        return source.Find(text, mode);
    }

    [Fact]
    public void NotALink_NoEntries()
    {
        var source = Source();

        source.Find("mihaila", ContentMode.Nsfw).Should().Be(new SearchAnswer([]));
        // A picture link is not a model link: its one row opens the recipe (#48), and nothing is looked up.
        source.Find("https://civitai.com/images/1", ContentMode.Nsfw).Entries.Should().ContainSingle()
            .Which.Should().Match<SearchEntry>(e => e.Href == "recipe/1" && e.Model == null);
        _offers.Lookups.Should().BeEmpty();
        source.Kind.Should().Be(SearchKind.CivitaiLink);
    }

    [Fact]
    public void ABareNumber_IsNoLink_SoNoRowIsAskedByLink()
    {
        // Review round 2 of #63 (G2): only an address is "a pasted link". A typed number gets no row of its own here (the
        // "Civitai" group searches for it), so no NSFW row can ever pass SFW mode because of it, and nothing is looked up.
        var source = Source();

        source.Find("2833924", ContentMode.Sfw).Should().Be(new SearchAnswer([]));
        source.Find("2833924", ContentMode.Nsfw).Should().Be(new SearchAnswer([]));
        _offers.Lookups.Should().BeEmpty();
    }

    [Fact]
    public async Task ALink_FirstSaysLookingUp_ThenTheModel()
    {
        var source = Source();

        source.Find(Link, ContentMode.Nsfw).Should().Be(new SearchAnswer([], "Looking it up on Civitai"));
        var answer = await AnswerAsync(source, Link);

        var entry = answer.Entries.Should().ContainSingle().Subject;
        entry.Title.Should().Be("Mihaila Krea · LORA by kestinek");
        entry.Model.Should().Be(new CivitaiModelRef(Link));
        entry.Picture!.Url.Should().Be("https://image.civitai.com/x/width=450/nsfw.jpeg");
        _waits.Should().Equal(TimeSpan.FromMilliseconds(400));
    }

    [Fact]
    public async Task ALink_InSfwMode_ShowsTheSafePicture()
    {
        var entry = (await AnswerAsync(Source(), Link, ContentMode.Sfw)).Entries.Single();

        entry.Picture!.Url.Should().Be("https://image.civitai.com/x/width=450/safe.jpeg");
    }

    [Fact]
    public async Task ALink_AnswersFromMemoryTheSecondTime()
    {
        var source = Source();
        await AnswerAsync(source, Link);

        source.Find(Link, ContentMode.Nsfw).Entries.Should().ContainSingle();
        _offers.Lookups.Should().ContainSingle();

        // Five minutes later it asks again.
        _clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        (await AnswerAsync(source, Link)).Entries.Should().ContainSingle();
        _offers.Lookups.Should().HaveCount(2);
    }

    [Fact]
    public async Task AProblem_IsTheMessage()
    {
        _offers.Answers.Remove(Link);

        var answer = await AnswerAsync(Source(), Link);

        answer.Should().Be(new SearchAnswer([], "Civitai has no model under this link."));
    }

    [Fact]
    public async Task TryLater_TriesAgainOnce()
    {
        var source = Source();
        _offers.Answers[Link] = new OfferAnswer(null, OfferProblem.TryLater, CivitaiOffers.TryLaterText, TimeSpan.FromSeconds(3));

        (await AnswerAsync(source, Link)).Message.Should().Be("Civitai asks to wait a moment.");
        await Support.Wait.Until(() => _offers.Lookups.Count == 2, "the second lookup");
        await Task.Delay(100);

        _offers.Lookups.Should().HaveCount(2, "it tries again once, never more");
        _waits.Should().Contain(TimeSpan.FromSeconds(3), "it waits as long as Civitai asked");
    }

    private CivitaiLinkSearchSource HoldingTheRetry(TaskCompletionSource retry) => new(_offers, _clock, (wait, _) =>
        wait == TimeSpan.FromSeconds(30) ? retry.Task : Task.CompletedTask);

    [Fact]
    public async Task WhileTheRetryWaits_TheSentenceStays()
    {
        var retry = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _offers.Answers[Link] = new OfferAnswer(null, OfferProblem.TryLater, CivitaiOffers.TryLaterText, TimeSpan.FromSeconds(30));
        var source = HoldingTheRetry(retry);
        (await AnswerAsync(source, Link)).Message.Should().Be(CivitaiOffers.TryLaterText);

        _clock.Advance(TimeSpan.FromSeconds(20));

        source.Find(Link, ContentMode.Nsfw).Message.Should().Be(CivitaiOffers.TryLaterText, "the retry still waits");
        _offers.Lookups.Should().ContainSingle();
    }

    [Fact]
    public async Task AnotherLinkDuringTheWait_SaysToWaitToo_ThenIsLookedUp()
    {
        var retry = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        const string other = "https://civitai.com/models/1";
        _offers.Answers[Link] = new OfferAnswer(null, OfferProblem.TryLater, CivitaiOffers.TryLaterText, TimeSpan.FromSeconds(30));
        _offers.Answers[other] = new OfferAnswer(FakeCivitaiOffers.Sample(), OfferProblem.None, null);
        var source = HoldingTheRetry(retry);
        await AnswerAsync(source, Link);

        source.Find(other, ContentMode.Nsfw).Message.Should().Be(CivitaiOffers.TryLaterText);
        retry.SetResult();

        await Wait.Until(() => _offers.Lookups.Contains(other), "the other link to be looked up after the wait");
        await Wait.Until(() => source.Find(other, ContentMode.Nsfw).Entries.Count == 1, "its answer");
    }

    [Fact]
    public async Task ACachedLink_IsAnsweredAlsoDuringTheWait()
    {
        var retry = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        const string other = "https://civitai.com/models/1";
        _offers.Answers[other] = new OfferAnswer(FakeCivitaiOffers.Sample(), OfferProblem.None, null);
        var source = HoldingTheRetry(retry);
        await AnswerAsync(source, other);
        _offers.Answers[Link] = new OfferAnswer(null, OfferProblem.TryLater, CivitaiOffers.TryLaterText, TimeSpan.FromSeconds(30));
        await AnswerAsync(source, Link);

        source.Find(other, ContentMode.Nsfw).Entries.Should().ContainSingle("its answer is fresh");
    }

    [Fact]
    public async Task AfterTheWait_ACachedLinkIsNotLookedUpAgain()
    {
        var retry = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        const string other = "https://civitai.com/models/1";
        _offers.Answers[other] = new OfferAnswer(FakeCivitaiOffers.Sample(), OfferProblem.None, null);
        var source = HoldingTheRetry(retry);
        await AnswerAsync(source, other);
        _offers.Answers[Link] = new OfferAnswer(null, OfferProblem.TryLater, CivitaiOffers.TryLaterText, TimeSpan.FromSeconds(30));
        await AnswerAsync(source, Link);

        source.Find(other, ContentMode.Nsfw);
        retry.SetResult();
        await Wait.Until(() => _offers.Lookups.Count(l => l == Link) == 2, "the retry of the waiting link");
        await Task.Delay(100);

        _offers.Lookups.Count(l => l == other).Should().Be(1);
    }

    [Fact]
    public async Task OneLookupAtATime_ForTheLastLink()
    {
        _offers.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var other = "https://civitai.com/models/1";
        var source = Source();

        source.Find(Link, ContentMode.Nsfw);
        await Support.Wait.Until(() => _offers.Lookups.Count == 1, "the first lookup");
        source.Find(other, ContentMode.Nsfw);
        source.Find(Link + "?modelVersionId=1", ContentMode.Nsfw);
        source.Find(other, ContentMode.Nsfw);
        await Task.Delay(50);
        _offers.Lookups.Should().ContainSingle("one lookup at a time");

        _offers.Gate.SetResult();

        await Support.Wait.Until(() => _offers.Lookups.Count == 2, "the last link's lookup");
        _offers.Lookups.Should().Equal(Link, other);
    }

    [Fact]
    public async Task NsfwModel_IsShownInSfw_SaysNsfw_AndNothingIsCountedHidden()
    {
        // #63 (owner, 2026-12-21): the user pasted this model's link, so "1 match hidden by SFW mode" is no answer. The row
        // shows, says "NSFW", and has the safe picture or the grey icon: never the NSFW picture.
        _offers.Answers[Link] = new OfferAnswer(FakeCivitaiOffers.Sample(nsfw: true), OfferProblem.None, null);
        var source = Source();
        await AnswerAsync(source, Link);
        var index = new SearchIndex([new PageSearchSource(), source]);

        var results = index.Find(Link, ContentMode.Sfw);

        var row = results.Groups.Should().ContainSingle(g => g.Kind == SearchKind.CivitaiLink).Which.Shown.Should().ContainSingle().Subject;
        row.Model.Should().Be(new CivitaiModelRef(Link));
        row.Detail.Should().Be("NSFW");
        row.Picture.Should().BeNull();
        results.HiddenCount.Should().Be(0);

        var inNsfw = index.Find(Link, ContentMode.Nsfw).Groups.Should().ContainSingle(g => g.Kind == SearchKind.CivitaiLink).Which.Shown.Should().ContainSingle().Subject;
        inNsfw.Detail.Should().BeNull();
        inNsfw.Picture!.Url.Should().Be("https://image.civitai.com/x/width=450/nsfw.jpeg");
    }

    [Fact]
    public void AnNsfwMatchNobodyPastedTheLinkOf_StaysHiddenInSfw()
    {
        // The exception is the pasted link's alone (#63): any other source's NSFW match is hidden and counted as before.
        var index = new SearchIndex([new OneEntrySource(new SearchEntry("Night set", "datasets", IsNsfw: true))]);

        var results = index.Find("night", ContentMode.Sfw);

        results.Groups.Should().BeEmpty();
        results.HiddenCount.Should().Be(1);
    }

    private sealed class OneEntrySource(SearchEntry entry) : ISearchSource
    {
        public SearchKind Kind => SearchKind.Datasets;

        public string? HomeHref => null;

        public bool HasPictures => false;

        public SearchAnswer Find(string text, ContentMode mode) => new([entry]);
    }

    [Fact]
    public async Task ASafeModel_InSfwMode_HasNoNsfwNote()
    {
        var entry = (await AnswerAsync(Source(), Link, ContentMode.Sfw)).Entries.Single();

        entry.Detail.Should().BeNull();
        entry.AskedByLink.Should().BeTrue();
    }

    [Fact]
    public void TheLinkGroup_IsTheFirst()
    {
        Enum.GetValues<SearchKind>().First().Should().Be(SearchKind.CivitaiLink);
        SearchKinds.Heading(SearchKind.CivitaiLink).Should().Be("Civitai link");
        SearchKinds.Noun(SearchKind.CivitaiLink).Should().Be("links");
    }

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
