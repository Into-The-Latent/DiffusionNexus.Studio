using System.Reflection;
using Bunit;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Downloads;
using DiffusionNexus.Studio.Downloads.Civitai;
using DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;
using DiffusionNexus.Studio.Electron.Services.Downloads;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.LoraViewer;

/// <summary>
/// The detail panel's block "On Civitai" (#45): every version of the card's Civitai page, the banner for a newer one, and
/// the ways to get them through the one download system. Fakes only; nothing here calls Civitai.
/// </summary>
public sealed class LoraCivitaiVersionsTests : BunitContext
{
    private const int PageId = 2833924;
    private const string Beside = @"X:\Fixture\Loras";
    private const long MB = 1024 * 1024;

    private readonly FakeCivitaiOffers _offers = new();
    private readonly FakeDownloads _downloads = new();
    private readonly FakeWaitlist _waitlist = new();
    private readonly FakeLoraLibrary _library = new();

    public LoraCivitaiVersionsTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<ICivitaiOffers>(_offers);
        Services.AddSingleton<IDownloads>(_downloads);
        Services.AddSingleton<DiffusionNexus.Studio.Downloads.Waitlist.IWaitlist>(_waitlist);
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<ILoraLibrary>(_library);
        Services.AddScoped<DownloadPrompt>();
        Services.AddScoped<DownloadsPanelState>();
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    // ---------- helpers ----------

    private DownloadPrompt Prompt => Services.GetRequiredService<DownloadPrompt>();

    private DownloadsPanelState Panel => Services.GetRequiredService<DownloadsPanelState>();

    /// <summary>A card of the page <paramref name="pageId"/> whose shown file lies in <see cref="Beside"/>.</summary>
    private static LoraCard Card(int? pageId = PageId, string filePath = Beside + @"\mihaila_v2.safetensors", string name = "Mihaila") => new()
    {
        Key = $"page:{pageId}|x:\\fixture\\loras",
        ModelIds = [1],
        Name = name,
        BaseModels = ["SDXL 1.0"],
        TriggerWords = [],
        FileName = "mihaila_v2",
        FilePath = filePath,
        FolderPath = Beside,
        CivitaiPageId = pageId,
        Verdict = new NsfwVerdict(NsfwHideReason.None),
    };

    private static VersionOffer V(int id, string name, OfferState state, string? baseModel = "SDXL 1.0", long? size = 100 * MB, DateTimeOffset? freeAt = null) =>
        new(id, name, baseModel, size, state, freeAt, $"{name}.safetensors");

    private static ModelOffer Offer(params VersionOffer[] newestFirst) =>
        new(PageId, "Mihaila", "kestinek", "LORA", "Character", false, null, null, newestFirst, newestFirst.FirstOrDefault()?.VersionId, true);

    /// <summary>v3 is free, v2 is installed, v1 is free and older: v3 is the newer version.</summary>
    private static ModelOffer WithANewerOne() =>
        Offer(V(103, "v3", OfferState.Free), V(102, "v2", OfferState.Installed), V(101, "v1", OfferState.Free, size: 50 * MB));

    private void Answer(ModelOffer offer, int pageId = PageId) => _offers.ById[pageId] = new OfferAnswer(offer, OfferProblem.None, null);

    private IRenderedComponent<LoraCivitaiVersions> Open(LoraCard? card = null) =>
        Render<LoraCivitaiVersions>(p => p.Add(c => c.Card, card ?? Card()));

    private static IReadOnlyList<AngleSharp.Dom.IElement> Rows(IRenderedComponent<LoraCivitaiVersions> cut) => cut.FindAll(".lv-ver");

    private static IReadOnlyList<string> RowNames(IRenderedComponent<LoraCivitaiVersions> cut) =>
        [.. Rows(cut).Select(r => r.QuerySelector(".vn")!.TextContent.Trim())];

    private static AngleSharp.Dom.IElement Row(IRenderedComponent<LoraCivitaiVersions> cut, string name) =>
        Rows(cut).Single(r => r.QuerySelector(".vn")!.TextContent.Trim() == name);

    private static string State(AngleSharp.Dom.IElement row) => row.QuerySelector(".lv-ver-state")!.TextContent.Trim();

    private static string Block(IRenderedComponent<LoraCivitaiVersions> cut) => cut.Find("section.lv-civitai").TextContent;

    // ---------- asking ----------

    [Fact]
    public void ACardWithoutAPage_SaysNotOnCivitai_AndAsksNothing()
    {
        var cut = Open(Card(pageId: null));

        cut.Find("section.lv-detail-section.lv-civitai h6").TextContent.Should().Be("On Civitai");
        cut.Find(".lv-civitai p").TextContent.Trim().Should().Be("This LoRA is not on Civitai.");
        _offers.IdLookups.Should().BeEmpty();
        cut.FindAll(".lv-update").Should().BeEmpty();
    }

    [Fact]
    public void WhileAsking_ShowsAskingCivitai()
    {
        Answer(WithANewerOne());
        _offers.Gate = new TaskCompletionSource();

        var cut = Open();

        cut.Find(".lv-civitai .lv-waiting").GetAttribute("aria-label").Should().Be("Asking Civitai…");
        Rows(cut).Should().BeEmpty();
        _offers.IdLookups.Should().Equal(PageId);

        cut.InvokeAsync(_offers.Gate.SetResult);
        cut.WaitForAssertion(() => RowNames(cut).Should().Equal("v3", "v2", "v1"));
        cut.FindAll(".lv-civitai .lv-waiting").Should().BeEmpty();
    }

    [Theory]
    [InlineData(OfferState.Installed, "Installed")]
    [InlineData(OfferState.InQueue, "Downloading")]
    [InlineData(OfferState.Free, "Download…")]
    [InlineData(OfferState.EarlyAccess, "Early access")]
    [InlineData(OfferState.Paid, "Paid")]
    [InlineData(OfferState.NoFile, "No file")]
    public void ListsEveryVersion_NewestFirst_WithBaseModelSizeAndState(OfferState state, string shown)
    {
        var freeAt = new DateTimeOffset(2126, 1, 1, 0, 0, 0, TimeSpan.Zero);
        Answer(Offer(
            V(9, "v9", state, baseModel: "Pony", size: 5 * MB, freeAt: state == OfferState.EarlyAccess ? freeAt : null),
            V(8, "v8", OfferState.Installed, baseModel: null, size: null),
            V(7, "v7", OfferState.Installed, baseModel: "Pony", size: null)));

        var cut = Open();

        cut.WaitForAssertion(() => RowNames(cut).Should().Equal("v9", "v8", "v7"));
        Row(cut, "v9").QuerySelector(".vm")!.TextContent.Should().Be("Pony · 5.0 MB");
        Row(cut, "v8").QuerySelector(".vm").Should().BeNull("neither the base model nor the size is known");
        Row(cut, "v7").QuerySelector(".vm")!.TextContent.Should().Be("Pony");
        // The first part of the state: the chip or the button (an early-access row has "Wait …" beside its chip).
        Row(cut, "v9").QuerySelector(".lv-ver-state > *")!.TextContent.Trim().Should().Be(shown);

        var control = Row(cut, "v9").QuerySelector(".lv-ver-state > *")!;
        if (state == OfferState.Free)
            control.ClassList.Should().Contain("text-button");
        else
            control.ClassList.Should().Contain("chip");

        if (state == OfferState.EarlyAccess)
            control.GetAttribute("title").Should().Be("Free on 1 Jan 2126");
    }

    [Fact]
    public void AnEarlyAccessRow_OffersToWait()
    {
        Answer(Offer(V(9, "v9", OfferState.EarlyAccess, freeAt: DateTimeOffset.UtcNow.AddDays(2).AddHours(-1)), V(8, "v8", OfferState.Installed)));

        var cut = Open();

        cut.WaitForAssertion(() => RowNames(cut).Should().Equal("v9", "v8"));
        var state = Row(cut, "v9").QuerySelector(".lv-ver-state")!;
        state.QuerySelector(".chip")!.TextContent.Should().Be("Early access");
        state.QuerySelector(".text-button")!.TextContent.Should().Be("Wait 2 days");
        Row(cut, "v8").QuerySelector(".text-button").Should().BeNull("only early access is waited for");

        state.QuerySelector(".text-button")!.Click();

        _waitlist.Adds.Should().ContainSingle().Which.VersionId.Should().Be(9);
        cut.WaitForAssertion(() => Row(cut, "v9").QuerySelector(".lv-ver-state .text-button")!.TextContent.Should().Be("On the waitlist"));
        Prompt.Current.Should().BeNull("waiting opens no dialog");
    }

    // ---------- the banner ----------

    [Fact]
    public void ANewerVersion_ShowsTheBanner_WithItsSize()
    {
        Answer(WithANewerOne());

        var cut = Open();

        cut.WaitForAssertion(() => cut.Find(".lv-update span").TextContent.Should().Be("A newer version is on Civitai: v3"));
        cut.Find(".lv-update button").TextContent.Should().Be("Download · 100.0 MB");

        // Without a size from Civitai, the button names none.
        Answer(Offer(V(103, "v3", OfferState.Free, size: null), V(102, "v2", OfferState.Installed)), PageId + 1);
        var other = Open(Card(PageId + 1));
        other.WaitForAssertion(() => other.Find(".lv-update button").TextContent.Should().Be("Download"));
    }

    [Fact]
    public void NoNewerVersion_NoBanner()
    {
        // An older free one and a newer one for another base model are no update.
        Answer(Offer(V(103, "v3", OfferState.Free, baseModel: "Pony"), V(102, "v2", OfferState.Installed), V(101, "v1", OfferState.Free)));

        var cut = Open();

        cut.WaitForAssertion(() => Rows(cut).Should().HaveCount(3));
        cut.FindAll(".lv-update").Should().BeEmpty();
    }

    [Fact]
    public void TheBannersButton_AddsThatVersion_BesideTheShownFile_Unsorted()
    {
        Answer(WithANewerOne());
        var cut = Open();
        cut.WaitForAssertion(() => cut.FindAll(".lv-update button").Should().ContainSingle());

        cut.Find(".lv-update button").Click();

        cut.WaitForAssertion(() => _downloads.Added.Should().ContainSingle());
        var call = _offers.RequestCalls.Single();
        call.Versions.Should().Equal(103);
        (call.Target, call.AskedBy).Should().Be((TargetChoice.Exactly(Beside), "LoRA Viewer"));
        _downloads.Added.Single().Should().ContainSingle().Which.TargetDirectory.Should().Be(Beside);
        Prompt.Current.Should().BeNull("one click, no dialog");
        Panel.IsOpen.Should().BeFalse("no toast and no panel: the footer shows the download");
    }

    [Fact]
    public void TheBanner_WhileItsVersionIsQueued_ReadsDownloading_AndOpensThePanel()
    {
        Answer(Offer(V(103, "v3", OfferState.InQueue), V(102, "v2", OfferState.Installed)));
        var cut = Open();
        cut.WaitForAssertion(() => cut.Find(".lv-update button").TextContent.Should().Be("Downloading…"));

        cut.Find(".lv-update button").Click();

        Panel.IsOpen.Should().BeTrue();
        _offers.RequestCalls.Should().BeEmpty();
        _downloads.Added.Should().BeEmpty();
    }

    [Fact]
    public void TheBanner_WithoutAFolder_OpensTheDialog()
    {
        Answer(WithANewerOne());
        var cut = Open(Card(filePath: ""));
        cut.WaitForAssertion(() => cut.FindAll(".lv-update button").Should().ContainSingle());

        cut.Find(".lv-update button").Click();

        Prompt.Current!.Offer!.LinkedVersionId.Should().Be(103);
        Prompt.Current.Folder.Should().BeNull("the settings' folder, as for any dialog");
        Prompt.Current.AskedBy.Should().Be("LoRA Viewer");
        _offers.RequestCalls.Should().BeEmpty();
    }

    [Fact]
    public void DownloadOnARow_OpensTheDialog_ForThatVersion_BesideTheShownFile()
    {
        Answer(WithANewerOne());
        var cut = Open();
        cut.WaitForAssertion(() => Rows(cut).Should().HaveCount(3));

        Row(cut, "v1").QuerySelector("button")!.Click();

        Prompt.Current!.Offer!.LinkedVersionId.Should().Be(101);
        Prompt.Current.Folder.Should().Be(Beside);
        Prompt.Current.AskedBy.Should().Be("LoRA Viewer");
        _offers.RequestCalls.Should().BeEmpty("the dialog makes the requests");
    }

    [Fact]
    public void ARefusal_ShowsItsSentence_AndJudgesAgain()
    {
        Answer(WithANewerOne());
        var cut = Open();
        cut.WaitForAssertion(() => cut.FindAll(".lv-update button").Should().ContainSingle());

        // Another download installed v3 a moment ago.
        _offers.InstalledNow.Add(103);
        cut.Find(".lv-update button").Click();

        cut.WaitForAssertion(() => cut.Find("p.dl-error").TextContent.Should().Be("Mihaila v3 is already in your library."));
        cut.Find("p.dl-error").GetAttribute("role").Should().Be("alert");
        _downloads.Added.Should().BeEmpty("no second download");
        _offers.RefreshCalls.Should().BeGreaterThan(0);
        cut.WaitForAssertion(() => State(Row(cut, "v3")).Should().Be("Installed"));
        cut.FindAll(".lv-update").Should().BeEmpty();
    }

    // ---------- another card, the same card ----------

    [Fact]
    public void AnotherCard_TheFirstAnswerArrivingLast_IsDropped()
    {
        // Review round 1: with one gate for both lookups the first answer always landed first, so the test could not fail.
        // Here the first card's lookup is held until the second card's rows show.
        Answer(Offer(V(13, "first-v3", OfferState.Free), V(12, "first-v2", OfferState.Installed)), 1);
        Answer(Offer(V(23, "second-v1", OfferState.Installed)), 2);
        var first = _offers.IdGates[0] = new TaskCompletionSource();
        var cut = Open(Card(1, name: "First"));
        cut.Find(".lv-civitai .lv-waiting").GetAttribute("aria-label").Should().Be("Asking Civitai…");

        cut.Render(p => p.Add(c => c.Card, Card(2, name: "Second")));

        _offers.IdLookups.Should().Equal(1, 2);
        _offers.IdTokens[0].IsCancellationRequested.Should().BeTrue("the first question is given up on");
        cut.WaitForAssertion(() => RowNames(cut).Should().Equal("second-v1"));

        // The first card's answer arrives now, after the second's: it never shows.
        cut.InvokeAsync(first.SetResult);

        RowNames(cut).Should().Equal("second-v1");
        cut.Markup.Should().NotContain("first-v");
        cut.FindAll(".lv-update").Should().BeEmpty();
    }

    [Fact]
    public void TheSameCardAgain_AsksNothing()
    {
        Answer(WithANewerOne());
        var cut = Open();
        cut.WaitForAssertion(() => Rows(cut).Should().HaveCount(3));

        // A reload of the cards hands over a new instance with the same key.
        cut.Render(p => p.Add(c => c.Card, Card()));

        _offers.IdLookups.Should().ContainSingle();
        RowNames(cut).Should().Equal("v3", "v2", "v1");
    }

    // ---------- problems ----------

    [Fact]
    public void TooManyRequests_ShowsTheSentence_AndTryAgainAsksOnce()
    {
        _offers.ById[PageId] = new OfferAnswer(null, OfferProblem.TryLater, CivitaiOffers.TryLaterText, TimeSpan.FromSeconds(30));
        var cut = Open();

        cut.WaitForAssertion(() => Block(cut).Should().Contain("Civitai asks to wait a moment."));
        var again = cut.Find(".lv-civitai button.text-button");
        again.TextContent.Should().Be("Try again");
        _offers.IdLookups.Should().ContainSingle("no retry loop");

        Answer(WithANewerOne());
        again.Click();

        cut.WaitForAssertion(() => RowNames(cut).Should().Equal("v3", "v2", "v1"));
        _offers.IdLookups.Should().HaveCount(2);
    }

    // Review round 1: Blazor Server keeps a removed button's handler until the browser acknowledges the render that removed
    // it, so "Try again" can be reached twice; the tests call the handler as such a late click would (and render after it,
    // as the event's own render would).
    private static Task AskAgain(IRenderedComponent<LoraCivitaiVersions> cut) =>
        (Task)typeof(LoraCivitaiVersions).GetMethod("AskAgainAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(cut.Instance, null)!;

    [Fact]
    public void TryAgain_ReachedTwice_AsksCivitaiOnce()
    {
        _offers.ById[PageId] = new OfferAnswer(null, OfferProblem.TryLater, CivitaiOffers.TryLaterText);
        var cut = Open();
        cut.WaitForAssertion(() => cut.Find(".lv-civitai button.text-button").TextContent.Should().Be("Try again"));
        var held = _offers.IdGates[1] = new TaskCompletionSource();
        Answer(WithANewerOne());

        cut.InvokeAsync(() =>
        {
            _ = AskAgain(cut);
            _ = AskAgain(cut);
        });

        _offers.IdLookups.Should().HaveCount(2, "the first question and one Try again: the second click comes while it runs");
        cut.InvokeAsync(held.SetResult);
        cut.Render();
        cut.WaitForAssertion(() => RowNames(cut).Should().Equal("v3", "v2", "v1"));
        _offers.IdLookups.Should().HaveCount(2);
    }

    [Fact]
    public void TryAgain_AnOlderAnswerArrivingAfterANewerOne_IsDropped()
    {
        _offers.ById[PageId] = new OfferAnswer(null, OfferProblem.TryLater, CivitaiOffers.TryLaterText);
        var cut = Open();
        cut.WaitForAssertion(() => cut.Find(".lv-civitai button.text-button").TextContent.Should().Be("Try again"));

        // An older Try again is held; the guard against a second one while it runs is lifted here, to show the second line
        // of defence: every Try again is a question of its own, and an older one's answer is dropped.
        var older = _offers.IdGates[1] = new TaskCompletionSource();
        cut.InvokeAsync(() => _ = AskAgain(cut));
        typeof(LoraCivitaiVersions).GetField("_asking", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(cut.Instance, false);
        Answer(WithANewerOne());
        cut.InvokeAsync(() => AskAgain(cut));
        cut.Render();
        cut.WaitForAssertion(() => RowNames(cut).Should().Equal("v3", "v2", "v1"));
        _offers.IdTokens[1].IsCancellationRequested.Should().BeTrue("the newer Try again gives the older up");

        // The older one answers last, with a problem: the good rows stay.
        _offers.ById[PageId] = new OfferAnswer(null, OfferProblem.TryLater, CivitaiOffers.TryLaterText);
        cut.InvokeAsync(older.SetResult);
        cut.Render();

        RowNames(cut).Should().Equal("v3", "v2", "v1");
        Block(cut).Should().NotContain("Civitai asks to wait a moment.");
    }

    [Fact]
    public void NotFound_HasNoTryAgain()
    {
        var cut = Open();

        cut.WaitForAssertion(() => cut.Find(".lv-civitai p").TextContent.Trim().Should().Be("This LoRA is no longer on Civitai."));
        cut.FindAll(".lv-civitai button").Should().BeEmpty();
    }

    [Theory]
    [InlineData(OfferProblem.Failed, "Civitai could not be reached.", "Civitai could not be reached.")]
    [InlineData(OfferProblem.LibraryNotReady, "Studio's library is still opening.", "Studio's library is still opening.")]
    public void OtherProblems_SayTheirSentence_WithTryAgain(OfferProblem problem, string text, string shown)
    {
        _offers.ById[PageId] = new OfferAnswer(null, problem, text);

        var cut = Open();

        cut.WaitForAssertion(() => cut.Find(".lv-civitai p").TextContent.Should().Contain(shown));
        cut.Find(".lv-civitai button.text-button").TextContent.Should().Be("Try again");
    }

    // ---------- judged again ----------

    [Fact]
    public void ADownloadsChange_JudgesAgain_WithoutAskingCivitai()
    {
        Answer(WithANewerOne());
        var cut = Open();
        cut.WaitForAssertion(() => cut.FindAll(".lv-update").Should().ContainSingle());

        _offers.InstalledNow.Add(103);
        _downloads.RaiseChanged();

        cut.WaitForAssertion(() => State(Row(cut, "v3")).Should().Be("Installed"));
        cut.FindAll(".lv-update").Should().BeEmpty();
        _offers.IdLookups.Should().ContainSingle();

        // The library's change too.
        _offers.InstalledNow.Add(101);
        _library.RaiseCardsChanged();
        cut.WaitForAssertion(() => State(Row(cut, "v1")).Should().Be("Installed"));
        _offers.IdLookups.Should().ContainSingle();
    }

    [Fact]
    public void ManyQueueEvents_AreReadAtMostTwice_AndTheLastStateShows()
    {
        // Review round 1: each event was a full read of the library, side by side. Now one read runs, and at most one more
        // after it for whatever came in meanwhile (BrowseSession.RefreshInstalledAsync's rule).
        Answer(WithANewerOne());
        var cut = Open();
        cut.WaitForAssertion(() => Rows(cut).Should().HaveCount(3));

        _offers.RefreshGate = new TaskCompletionSource();
        _downloads.RaiseChanged();
        cut.WaitForAssertion(() => _offers.RefreshCalls.Should().Be(1));
        for (var i = 0; i < 29; i++)
        {
            _downloads.RaiseChanged();
            _library.RaiseCardsChanged();
        }

        // The last events' state: v3 arrived.
        _offers.InstalledNow.Add(103);
        cut.InvokeAsync(_offers.RefreshGate.SetResult);

        cut.WaitForAssertion(() => State(Row(cut, "v3")).Should().Be("Installed"));
        cut.WaitForAssertion(() => _offers.RefreshCalls.Should().Be(2));
        cut.FindAll(".lv-update").Should().BeEmpty();
    }

    [Fact]
    public void ARefreshOfTheOldCard_IsDropped_ByANewCard()
    {
        Answer(WithANewerOne());
        Answer(Offer(V(23, "second-v1", OfferState.Installed)), 2);
        var cut = Open();
        cut.WaitForAssertion(() => Rows(cut).Should().HaveCount(3));

        _offers.RefreshGate = new TaskCompletionSource();
        _downloads.RaiseChanged();
        cut.WaitForAssertion(() => _offers.RefreshCalls.Should().Be(1));
        cut.Render(p => p.Add(c => c.Card, Card(2)));
        cut.WaitForAssertion(() => RowNames(cut).Should().Equal("second-v1"));

        cut.InvokeAsync(_offers.RefreshGate.SetResult);

        cut.WaitForAssertion(() => RowNames(cut).Should().Equal("second-v1"));
        cut.Markup.Should().NotContain("v3");
    }

    [Fact]
    public void ARefreshThatFails_KeepsTheRows()
    {
        Answer(WithANewerOne());
        var cut = Open();
        cut.WaitForAssertion(() => Rows(cut).Should().HaveCount(3));

        _offers.RefreshAnswer = new OfferAnswer(null, OfferProblem.LibraryNotReady, "Studio's library is still opening.");
        _downloads.RaiseChanged();

        cut.WaitForAssertion(() => _offers.RefreshCalls.Should().Be(1));
        RowNames(cut).Should().Equal("v3", "v2", "v1");
        cut.FindAll(".lv-update").Should().ContainSingle();
        cut.Markup.Should().NotContain("still opening");
    }

    // ---------- long lists, not a LoRA ----------

    [Fact]
    public void MoreThanFive_ShowsFive_AndShowAll()
    {
        Answer(FakeCivitaiOffers.Sample());
        var cut = Open();
        cut.WaitForAssertion(() => RowNames(cut).Should().Equal("V6", "V5", "V4", "V3", "V2"));

        var all = cut.FindAll(".lv-civitai button.text-button").Single(b => b.TextContent.StartsWith("Show all", StringComparison.Ordinal));
        all.TextContent.Should().Be("Show all 7");
        all.Click();

        RowNames(cut).Should().Equal("V6", "V5", "V4", "V3", "V2", "V1", "V0");
        cut.FindAll(".lv-civitai button.text-button").Should().NotContain(b => b.TextContent.StartsWith("Show all", StringComparison.Ordinal));

        // A new card starts with five again.
        Answer(FakeCivitaiOffers.Sample(), PageId + 1);
        cut.Render(p => p.Add(c => c.Card, Card(PageId + 1)));
        cut.WaitForAssertion(() => Rows(cut).Should().HaveCount(5));
    }

    [Fact]
    public void NotALora_ListsWithoutButtons_AndSaysWhy()
    {
        Answer(FakeCivitaiOffers.Sample(type: "TextualInversion"));

        var cut = Open();

        cut.WaitForAssertion(() => Rows(cut).Should().HaveCount(5));
        cut.FindAll(".lv-ver button").Should().BeEmpty();
        Block(cut).Should().Contain("This is a textual inversion. Studio does not download these yet.");
        cut.FindAll(".lv-update").Should().BeEmpty();
    }

    [Fact]
    public void AModel_OpensTheDialog_ForTheModelFolder_NeverBesideTheLora()
    {
        // #46: a checkpoint page goes to the model folder, never into the LoRA folder beside the card's file.
        Answer(FakeCivitaiOffers.ModelSample());

        var cut = Open();
        cut.WaitForAssertion(() => cut.FindAll(".lv-ver button").Should().NotBeEmpty());
        Block(cut).Should().NotContain("does not download");
        cut.FindAll(".lv-update").Should().BeEmpty("no banner for a model");

        cut.FindAll(".lv-ver button").First(b => b.TextContent == "Download…").Click();

        Prompt.Current!.Offer!.IsModel.Should().BeTrue();
        Prompt.Current.Folder.Should().BeNull();
        _offers.RequestCalls.Should().BeEmpty();
    }
}
