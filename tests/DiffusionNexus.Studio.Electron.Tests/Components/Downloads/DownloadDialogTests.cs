using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Downloads;
using DiffusionNexus.Studio.Downloads.Civitai;
using DiffusionNexus.Studio.Electron.Components.Downloads;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Downloads;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Downloads;

/// <summary>The one download dialog: the page's versions, where they go, and the room for them.</summary>
public sealed class DownloadDialogTests : BunitContext
{
    private const string Link = "https://civitai.com/models/2833924";
    private const string Root = @"X:\Fixture\Loras";
    private const long MB = 1024 * 1024;

    private readonly FakeCivitaiOffers _offers = new();
    private readonly FakeDownloads _downloads = new();
    private readonly FakeContentModeService _mode = new() { Mode = ContentMode.Nsfw };
    private readonly FakeDesktopShell _shell = new();
    private readonly FakeStudioSettingsStore _settings = new();
    private readonly FakeFreeSpace _space = new();
    private int _closed;
    private int? _added;

    // The real offers, for a test that counts the library's reads; the fake answers when it is null.
    private ICivitaiOffers? _realOffers;

    public DownloadDialogTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _offers.Answers[Link] = new OfferAnswer(FakeCivitaiOffers.Sample(), OfferProblem.None, null);
        _settings.Settings = new StudioSettings(UpdateChannel.Stable,
            Imported: ImportedSettings.None with { LoraFolders = [new(Root, true), new(@"Y:\Second", true), new(@"Z:\Off", false)] });

        Services.AddSingleton<ICivitaiOffers>(_ => _realOffers ?? _offers);
        Services.AddSingleton<IDownloads>(_downloads);
        Services.AddSingleton<IContentModeService>(_mode);
        Services.AddSingleton<IDesktopShell>(_shell);
        Services.AddSingleton<IStudioSettingsStore>(_settings);
        Services.AddSingleton<IFreeSpace>(_space);
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    private IRenderedComponent<DownloadDialog> Open(DownloadAsk? ask = null)
    {
        var cut = Render<DownloadDialog>(p => p
            .Add(d => d.Ask, ask ?? new DownloadAsk(Link, null, "a link"))
            .Add(d => d.OnClose, () => { _closed++; })
            .Add(d => d.OnAdded, n => { _added = n; }));
        cut.WaitForAssertion(() => cut.FindAll(".dl-ver").Should().NotBeEmpty());
        return cut;
    }

    private static AngleSharp.Dom.IElement Row(IRenderedComponent<DownloadDialog> cut, string version) =>
        cut.FindAll(".dl-ver").Single(r => r.QuerySelector(".vn")!.TextContent.Trim() == version);

    private static AngleSharp.Dom.IElement Box(IRenderedComponent<DownloadDialog> cut, string version) =>
        Row(cut, version).QuerySelector("input[type=checkbox]")!;

    private static string Foot(IRenderedComponent<DownloadDialog> cut) => cut.Find(".dlg-sum").TextContent.Trim();

    private static AngleSharp.Dom.IElement Go(IRenderedComponent<DownloadDialog> cut) => cut.Find(".dlg-go");

    [Fact]
    public void ShowsVersions_WithTheirStates()
    {
        var cut = Open();

        cut.Find("h3").TextContent.Should().Be("Download");
        cut.Find(".dl-model .t").TextContent.Should().Be("Mihaila Krea");
        cut.Find(".dl-model .m").TextContent.Should().Be("LORA · by kestinek");
        cut.Find("h4").TextContent.Should().Be("Versions");
        cut.FindAll(".dl-ver .vn").Select(e => e.TextContent.Trim()).Should().Equal("V6", "V5", "V4", "V3", "V2", "V1", "V0");
        Row(cut, "V2").QuerySelector(".chip")!.TextContent.Should().Be("Installed");
        Row(cut, "V3").QuerySelector(".chip")!.TextContent.Should().Be("Downloading");
        Row(cut, "V5").QuerySelector(".chip")!.TextContent.Should().Be("Paid");
        Row(cut, "V4").QuerySelector(".chip")!.TextContent.Should().Be("Early access until 2126-01-01");
        Row(cut, "V6").QuerySelector(".chip")!.TextContent.Should().Be("No file");
        Row(cut, "V1").TextContent.Should().Contain("Flux.1 D").And.Contain("218.0 MB");
    }

    [Fact]
    public void TheLinkedVersion_IsTicked()
    {
        var cut = Open();

        Box(cut, "V1").HasAttribute("checked").Should().BeTrue();
        Box(cut, "V0").HasAttribute("checked").Should().BeFalse();
        Go(cut).TextContent.Should().Be("Download");
    }

    [Fact]
    public void Installed_Paid_EarlyAccess_CannotBeTicked()
    {
        var cut = Open();

        foreach (var version in new[] { "V2", "V3", "V4", "V5", "V6" })
            Box(cut, version).HasAttribute("disabled").Should().BeTrue(version);
        Box(cut, "V0").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void PaidAndEarlyAccess_OpenOnCivitai()
    {
        var cut = Open();

        Row(cut, "V5").QuerySelector(".text-button")!.TextContent.Should().Be("Open on Civitai");
        Row(cut, "V5").QuerySelector(".text-button")!.Click();

        _shell.OpenedUrls.Should().Equal("https://civitai.com/models/2833924?modelVersionId=105");
    }

    [Fact]
    public void AnNsfwModel_OpensOnCivitaiRed()
    {
        _offers.Answers[Link] = new OfferAnswer(FakeCivitaiOffers.Sample(nsfw: true), OfferProblem.None, null);
        var cut = Open();

        Row(cut, "V4").QuerySelector(".text-button")!.Click();

        _shell.OpenedUrls.Should().Equal("https://civitai.red/models/2833924?modelVersionId=104");
    }

    [Fact]
    public void GoesTo_FollowsTheTicksAndTheButtons()
    {
        var cut = Open();

        cut.Find(".dest .path").TextContent.Should().Be(Root + @"\Flux.1 D\Character");
        cut.Find(".dest .path em").TextContent.Should().Be(@"Flux.1 D\Character");
        cut.Find(".dest .why").TextContent.Should().Contain("Your LoRA folder for downloads, sorted as set in Settings.");

        // The first ticked version decides the base model.
        Box(cut, "V1").Change(false);
        Box(cut, "V0").Change(true);
        cut.WaitForAssertion(() => cut.Find(".dest .path").TextContent.Should().Be(Root + @"\Krea 2\Character"));

        cut.FindAll(".dest .text-button").Single(b => b.TextContent == "Do not sort").Click();
        cut.WaitForAssertion(() => cut.Find(".dest .path").TextContent.Should().Be(Root));
        cut.FindAll(".dest .text-button").Single(b => b.TextContent == "Sort into subfolders").Click();
        cut.WaitForAssertion(() => cut.Find(".dest .path").TextContent.Should().Be(Root + @"\Krea 2\Character"));
    }

    [Fact]
    public void ChangeFolder_ToAnotherLoraFolder()
    {
        var cut = Open();

        cut.FindAll(".dest .text-button").Single(b => b.TextContent == "Change folder…").Click();
        cut.FindAll(".dl-folders button").Select(b => b.TextContent.Trim()).Should().Equal(Root, @"Y:\Second", "Another folder…");
        cut.FindAll(".dl-folders button").Single(b => b.TextContent.Trim() == @"Y:\Second").Click();

        cut.WaitForAssertion(() => cut.Find(".dest .path").TextContent.Should().Be(@"Y:\Second\Flux.1 D\Character"));
        Go(cut).Click();
        cut.WaitForAssertion(() => _offers.RequestCalls.Should().ContainSingle().Which.Folder.Should().Be(@"Y:\Second"));
    }

    [Fact]
    public void AFolderOutsideTheLoraFolders_IsSaidInTheDialog()
    {
        _shell.PickedFolder = @"W:\Picked";
        var cut = Open();
        cut.FindAll(".dl-outside").Should().BeEmpty();

        cut.FindAll(".dest .text-button").Single(b => b.TextContent == "Change folder…").Click();
        cut.FindAll(".dl-folders button").Single(b => b.TextContent.Trim() == "Another folder…").Click();

        cut.WaitForAssertion(() => cut.Find(".dl-outside").TextContent.Should().Be(
            "This folder is not one of your LoRA folders, so the LoRA will not show in the LoRA Viewer."));
    }

    [Fact]
    public void ChangeFolder_ToAnyFolder()
    {
        _shell.PickedFolder = @"W:\Picked";
        var cut = Open();

        cut.FindAll(".dest .text-button").Single(b => b.TextContent == "Change folder…").Click();
        cut.FindAll(".dl-folders button").Single(b => b.TextContent.Trim() == "Another folder…").Click();

        cut.WaitForAssertion(() => cut.Find(".dest .path").TextContent.Should().StartWith(@"W:\Picked"));
    }

    [Fact]
    public void NoLoraFolder_OffersSettings_AndDownloadIsOff()
    {
        _offers.Root = null;
        _settings.Settings = new StudioSettings(UpdateChannel.Stable);
        var cut = Open();

        cut.Find(".dest").TextContent.Should().Contain("No LoRA folder is set.");
        Go(cut).HasAttribute("disabled").Should().BeTrue();
        cut.FindAll(".dest .text-button").Select(b => b.TextContent).Should().Equal("Open Settings", "Choose a folder…");

        cut.FindAll(".dest .text-button").Single(b => b.TextContent == "Open Settings").Click();
        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("/settings");
        _closed.Should().Be(1);
    }

    [Fact]
    public void NotEnoughRoom_SaysSo_AndDownloadIsOff()
    {
        _space.Free = 300 * MB;
        var cut = Open();

        // 218 MB ticked + the 200 MB the drive keeps free.
        Foot(cut).Should().Be("Not enough room on X: 418.0 MB needed, 300.0 MB free.");
        Go(cut).HasAttribute("disabled").Should().BeTrue();

        Box(cut, "V1").Change(false);
        Box(cut, "V0").Change(true);
        cut.WaitForAssertion(() => Foot(cut).Should().Be("1 file · 50.0 MB · 300.0 MB free on X:"));
        Go(cut).HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public async Task Download_AddsTheRequests_Closes_AndToasts()
    {
        var cut = Open();
        Box(cut, "V0").Change(true);
        cut.WaitForAssertion(() => Go(cut).TextContent.Should().Be("Download 2"));
        Foot(cut).Should().Be("2 files · 268.0 MB · 1000.0 GB free on X:");

        await cut.InvokeAsync(() => Go(cut).Click());

        cut.WaitForAssertion(() => _added.Should().Be(2));
        var call = _offers.RequestCalls.Single();
        call.Versions.Should().BeEquivalentTo([101, 100]);
        (call.Folder, call.Sort, call.AskedBy).Should().Be((null, true, "a link"));
        _downloads.Added.Single().Should().HaveCount(2);
    }

    [Fact]
    public void NothingTicked_DownloadIsOff()
    {
        var cut = Open();

        Box(cut, "V1").Change(false);

        cut.WaitForAssertion(() => Foot(cut).Should().Be("Nothing ticked"));
        Go(cut).HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void Esc_Closes()
    {
        var cut = Open();

        cut.Find("[role=dialog]").KeyDown(new KeyboardEventArgs { Key = "Escape" });

        _closed.Should().Be(1);
    }

    [Fact]
    public void SfwMode_ShowsNoNsfwPicture()
    {
        _mode.Mode = ContentMode.Sfw;
        _offers.Answers[Link] = new OfferAnswer(FakeCivitaiOffers.Sample(nsfw: true), OfferProblem.None, null);
        var cut = Open();

        cut.Markup.Should().NotContain("nsfw.jpeg");
        cut.Find(".dl-model .th").GetAttribute("style").Should().BeNullOrEmpty();

        _mode.SetModeAsync(ContentMode.Nsfw);
        cut.WaitForAssertion(() => cut.Find(".dl-model .th").GetAttribute("style").Should().Contain("nsfw.jpeg"));
    }

    [Fact]
    public void SfwMode_ShowsTheSafePicture_OfASafeModel()
    {
        _mode.Mode = ContentMode.Sfw;
        var cut = Open();

        cut.Find(".dl-model .th").GetAttribute("style").Should().Contain("safe.jpeg");
    }

    [Fact]
    public void NotALora_SaysSo()
    {
        _offers.Answers[Link] = new OfferAnswer(FakeCivitaiOffers.Sample(type: "Checkpoint"), OfferProblem.None, null);
        var cut = Render<DownloadDialog>(p => p.Add(d => d.Ask, new DownloadAsk(Link, null, "a link")).Add(d => d.OnClose, () => { _closed++; }));

        cut.WaitForAssertion(() => cut.Find(".dl-note").TextContent.Should().Be("This is a checkpoint. Studio downloads LoRAs for now."));
        cut.FindAll(".dl-ver").Should().BeEmpty();
        cut.FindAll(".dlg-go").Should().BeEmpty();
        cut.Find(".dlg-cancel").TextContent.Should().Be("Close");
    }

    [Fact]
    public void AProblem_ShowsItsText_AndOnlyClose()
    {
        _offers.Answers[Link] = new OfferAnswer(null, OfferProblem.LibraryNotReady, "Studio's library is still opening.");
        var cut = Render<DownloadDialog>(p => p.Add(d => d.Ask, new DownloadAsk(Link, null, "a link")).Add(d => d.OnClose, () => { _closed++; }));

        cut.WaitForAssertion(() => cut.Find(".dl-note").TextContent.Should().Be("Studio's library is still opening."));
        cut.FindAll(".dlg-go").Should().BeEmpty();
        cut.Find(".dlg-cancel").Click();
        _closed.Should().Be(1);
    }

    [Fact]
    public void WhileItAsks_ItSaysAskingCivitai()
    {
        _offers.Gate = new TaskCompletionSource();
        var cut = Render<DownloadDialog>(p => p.Add(d => d.Ask, new DownloadAsk(Link, null, "a link")).Add(d => d.OnClose, () => { }));

        cut.Find(".lv-waiting").GetAttribute("aria-label").Should().Be("Asking Civitai…");
        _offers.Gate.SetResult();
        cut.WaitForAssertion(() => cut.FindAll(".dl-ver").Should().NotBeEmpty());
    }

    [Fact]
    public void AnOfferHandedOver_IsShownWithoutALookup()
    {
        var cut = Open(new DownloadAsk(null, FakeCivitaiOffers.Sample(), "Browse"));

        _offers.Lookups.Should().BeEmpty();
        Box(cut, "V1").HasAttribute("checked").Should().BeTrue();
    }

    // ---------- several models at once: Browse Civitai's selection (#44) ----------

    private static ModelOffer Lora(int id, string name, OfferState state = OfferState.Free, string version = "v1", string baseModel = "Pony", long size = 100 * MB, bool nsfw = false) =>
        new(id, name, "maker", "LORA", "Style", nsfw, null, null,
            [new VersionOffer(id * 10, version, baseModel, size, state, null, $"{name}.safetensors"), new VersionOffer(id * 10 - 1, "v0", baseModel, size, OfferState.Free, null, "old.safetensors")],
            null, true);

    private IRenderedComponent<DownloadDialog> OpenSeveral(params ModelOffer[] offers)
    {
        var cut = Render<DownloadDialog>(p => p
            .Add(d => d.Ask, new DownloadAsk(null, null, "Browse", offers))
            .Add(d => d.OnClose, () => { _closed++; })
            .Add(d => d.OnAdded, n => { _added = n; }));
        cut.WaitForAssertion(() => cut.FindAll(".dl-ver").Should().NotBeEmpty());
        return cut;
    }

    [Fact]
    public void Several_ListsEachModelsNewestVersion()
    {
        var cut = OpenSeveral(Lora(1, "Pixel Hero", version: "v3"), Lora(2, "Toy World", version: "v2.0", baseModel: "Krea 2", size: 228 * MB));

        cut.Find("h3").TextContent.Should().Be("Download selected");
        cut.FindAll("h4").Select(h => h.TextContent).Should().Equal("2 LoRAs", "Goes to");
        cut.FindAll(".dl-ver .vn").Select(e => e.TextContent.Trim()).Should().Equal("Pixel Hero", "Toy World");
        cut.FindAll(".dl-ver .dl-ver-name .vm").Select(e => e.TextContent.Trim()).Should().Equal("v3 · Pony", "v2.0 · Krea 2");
        cut.FindAll(".dl-ver > .vm").Select(e => e.TextContent.Trim()).Should().Equal("100.0 MB", "228.0 MB");
        cut.FindAll(".dl-ver input").Should().OnlyContain(i => i.HasAttribute("checked"), "every free one is ticked");
        cut.Find(".dest .path").TextContent.Should().Be(Root + @"\base model \ category");
        cut.Find(".dest .path em").TextContent.Should().Be(@"base model \ category");
        Foot(cut).Should().Be("2 files · 328.0 MB · 1000.0 GB free on X:");
        Go(cut).TextContent.Should().Be("Download 2");
    }

    [Fact]
    public void Several_UntickableRows_SayWhy()
    {
        var cut = OpenSeveral(
            Lora(1, "A", OfferState.Installed), Lora(2, "B", OfferState.InQueue), Lora(3, "C", OfferState.EarlyAccess), Lora(4, "D", OfferState.Paid), Lora(5, "E"));

        cut.FindAll(".dl-ver").Select(r => r.QuerySelector(".dl-ver-state")!.TextContent.Trim()).Should().Equal("Installed", "Downloading", "Early access", "Paid", "");
        cut.FindAll(".dl-ver input").Select(i => i.HasAttribute("disabled")).Should().Equal(true, true, true, true, false);
        Go(cut).TextContent.Should().Be("Download");
    }

    [Fact]
    public void Several_Download_AddsAll_AndClearsTheSelection()
    {
        var cut = OpenSeveral(Lora(1, "A"), Lora(2, "B"), Lora(3, "C"));
        cut.FindAll(".dl-ver input")[1].Change(false);

        Go(cut).Click();

        cut.WaitForAssertion(() => _added.Should().Be(2));
        _offers.RequestCalls.Select(c => (c.Offer.ModelId, c.Versions.Single(), c.AskedBy)).Should().Equal((1, 10, "Browse"), (3, 30, "Browse"));
        _downloads.Added.Should().ContainSingle("one hand-over for all of them").Which.Select(r => r.Key).Should().Equal("civitai:file:10", "civitai:file:30");
    }

    [Fact]
    public void Several_SfwMode_DropsTheNsfwRows()
    {
        var cut = OpenSeveral(Lora(1, "A"), Lora(2, "B", nsfw: true));

        cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() => cut.FindAll(".dl-ver .vn").Select(e => e.TextContent.Trim()).Should().Equal("A"));
        cut.FindAll("h4")[0].TextContent.Should().Be("1 LoRA");
        Go(cut).TextContent.Should().Be("Download");
    }

    // ---------- review round 1 of #44: what cannot be downloaded is never offered ----------

    [Fact]
    public void Several_ANonLoraRow_CannotBeTicked()
    {
        var checkpoint = Lora(2, "Big Model") with { Type = "Checkpoint", IsLora = false };
        var cut = OpenSeveral(Lora(1, "A"), checkpoint);

        var row = cut.FindAll(".dl-ver")[1];
        row.QuerySelector(".dl-ver-state")!.TextContent.Trim().Should().Be("Not a LoRA");
        row.QuerySelector("input")!.HasAttribute("disabled").Should().BeTrue();
        Go(cut).TextContent.Should().Be("Download");

        Go(cut).Click();

        cut.WaitForAssertion(() => _added.Should().Be(1));
        _offers.RequestCalls.Select(c => c.Offer.ModelId).Should().Equal(1);
    }

    [Fact]
    public void AnOfferHandedOver_WhileTheLibraryOpens_SaysSo()
    {
        _offers.RefreshAnswer = new OfferAnswer(null, OfferProblem.LibraryNotReady, "Studio's library is still opening.");

        var cut = Render<DownloadDialog>(p => p.Add(d => d.Ask, new DownloadAsk(null, FakeCivitaiOffers.Sample(), "Browse")).Add(d => d.OnClose, () => { }));

        cut.WaitForAssertion(() => cut.Find(".dl-note").TextContent.Should().Be("Studio's library is still opening."));
        cut.FindAll(".dl-ver").Should().BeEmpty("never \"nothing installed\"");
        cut.FindAll(".dlg-go").Should().BeEmpty();
    }

    [Fact]
    public void Several_WhileTheLibraryOpens_SaysSo()
    {
        _offers.RefreshAnswer = new OfferAnswer(null, OfferProblem.LibraryNotReady, "Studio's library is still opening.");

        var cut = Render<DownloadDialog>(p => p.Add(d => d.Ask, new DownloadAsk(null, null, "Browse", [Lora(1, "A"), Lora(2, "B")])).Add(d => d.OnClose, () => { }));

        cut.WaitForAssertion(() => cut.Find(".dl-note").TextContent.Should().Be("Studio's library is still opening."));
        cut.FindAll(".dl-ver").Should().BeEmpty();
    }

    [Fact]
    public void AnOfferHandedOver_IsJudgedAgain_BeforeItIsShown()
    {
        var fresh = FakeCivitaiOffers.Sample() with { Name = "Judged again" };
        _offers.RefreshAnswer = new OfferAnswer(fresh, OfferProblem.None, null);

        var cut = Open(new DownloadAsk(null, FakeCivitaiOffers.Sample(), "Browse"));

        cut.Find(".dl-model .t").TextContent.Should().Be("Judged again");
    }

    // ---------- review round 2 of #44: what the dialog waits for, and one read for several ----------

    [Fact]
    public void AHandedOverOffer_SaysCheckingYourLibrary()
    {
        // Only the library is asked for a handed-over offer: "Asking Civitai" would say something that is not happening.
        _offers.RefreshGate = new TaskCompletionSource();
        var one = Render<DownloadDialog>(p => p.Add(d => d.Ask, new DownloadAsk(null, FakeCivitaiOffers.Sample(), "Browse")).Add(d => d.OnClose, () => { }));
        var several = Render<DownloadDialog>(p => p.Add(d => d.Ask, new DownloadAsk(null, null, "Browse", [Lora(1, "A"), Lora(2, "B")])).Add(d => d.OnClose, () => { }));

        one.Find(".lv-waiting").GetAttribute("aria-label").Should().Be("Checking your library…");
        several.Find(".lv-waiting").GetAttribute("aria-label").Should().Be("Checking your library…");

        _offers.RefreshGate.SetResult();
        one.WaitForAssertion(() => one.FindAll(".dl-ver").Should().NotBeEmpty());
        several.WaitForAssertion(() => several.FindAll(".dl-ver").Should().NotBeEmpty());
    }

    [Fact]
    public void Several_ReadTheLibraryOnce()
    {
        // The real offers over a counting library: one read when the dialog opens, one when it adds, however many models.
        var library = new FakeLoraLibrary();
        var offers = new CivitaiOffers(new Moq.Mock<DiffusionNexus.Studio.Civitai.ICivitaiClient>().Object, library, _downloads, _settings,
            new Moq.Mock<DiffusionNexus.Studio.Core.Settings.IApiKeys>().Object);
        _realOffers = offers;
        var models = Enumerable.Range(1, 5).Select(i => offers.OfferFor(DiffusionNexus.Studio.Electron.Tests.Services.Downloads.BrowseSessionTests.Model(i), DiffusionNexus.Studio.Core.Library.InstalledLoras.None)).ToArray();

        var cut = OpenSeveral(models);

        library.InstalledReads.Should().Be(1, "one read judges all five");
        Go(cut).TextContent.Should().Be("Download 5");
        Go(cut).Click();

        cut.WaitForAssertion(() => _added.Should().Be(5));
        library.InstalledReads.Should().Be(2, "one read makes all five requests");
    }

    [Fact]
    public void Several_AModelInstalledMeanwhile_IsLeftOut_AndTheCountFollows()
    {
        var cut = OpenSeveral(Lora(1, "A"), Lora(2, "B"), Lora(3, "C"));
        Go(cut).TextContent.Should().Be("Download 3");
        _offers.InstalledNow.Add(20);

        Go(cut).Click();

        cut.WaitForAssertion(() => cut.Find(".dl-error").TextContent.Should().Be("B v1 is already in your library."));
        _added.Should().BeNull("\"Download 3\" never adds two");
        _downloads.Added.Should().BeEmpty();
        cut.FindAll(".dl-ver")[1].QuerySelector(".dl-ver-state")!.TextContent.Trim().Should().Be("Installed");
        Go(cut).TextContent.Should().Be("Download 2");

        Go(cut).Click();

        cut.WaitForAssertion(() => _added.Should().Be(2));
        _downloads.Added.Single().Select(r => r.Key).Should().Equal("civitai:file:10", "civitai:file:30");
    }

    [Fact]
    public void AVersionInstalledMeanwhile_IsNotAdded_AndSaysSo()
    {
        var cut = Open(new DownloadAsk(null, FakeCivitaiOffers.Sample(), "Browse"));
        _offers.InstalledNow.Add(101);

        Go(cut).Click();

        cut.WaitForAssertion(() => cut.Find(".dl-error").TextContent.Should().Be("Mihaila Krea V1 is already in your library."));
        _added.Should().BeNull();
        Row(cut, "V1").QuerySelector(".chip")!.TextContent.Should().Be("Installed");
        Box(cut, "V1").HasAttribute("checked").Should().BeFalse();
        Go(cut).HasAttribute("disabled").Should().BeTrue("nothing is ticked any more");
    }

    // ---------- #45: the LoRA Viewer asks for a version beside the one the user has ----------

    private const string Beside = @"Y:\Second\Pony";

    private static DownloadAsk BesideAsk() => new(null, FakeCivitaiOffers.Sample(), "LoRA Viewer") { Folder = Beside };

    private static string Why(IRenderedComponent<DownloadDialog> cut) => cut.Find(".dest .why").TextContent;

    [Fact]
    public void AnAskWithAFolder_StartsThere_Unsorted_AndSaysBeside()
    {
        var cut = Open(BesideAsk());

        cut.Find(".dest .path").TextContent.Should().Be(Beside);
        cut.FindAll(".dest .path em").Single().TextContent.Should().BeEmpty("nothing is sorted in");
        Why(cut).Should().Contain("Beside the version you have.");
        cut.FindAll(".dest .text-button").Select(b => b.TextContent).Should().Contain("Sort into subfolders");
        cut.FindAll(".dl-outside").Should().BeEmpty("the folder lies in a LoRA folder");
    }

    [Fact]
    public void AnAskWithAFolder_RequestsGoThere_Unsorted()
    {
        var cut = Open(BesideAsk());

        Go(cut).Click();

        cut.WaitForAssertion(() => _added.Should().Be(1));
        var call = _offers.RequestCalls.Single();
        (call.Folder, call.Sort, call.AskedBy).Should().Be((Beside, false, "LoRA Viewer"));
        call.Versions.Should().Equal(101);
    }

    [Fact]
    public void AnAskWithAFolder_SortingOn_UsesTheOldSentence()
    {
        var cut = Open(BesideAsk());

        cut.FindAll(".dest .text-button").Single(b => b.TextContent == "Sort into subfolders").Click();

        cut.WaitForAssertion(() => cut.Find(".dest .path").TextContent.Should().Be(Beside + @"\Flux.1 D\Character"));
        Why(cut).Should().Contain("The folder you chose, sorted as set in Settings.").And.NotContain("Beside");

        cut.FindAll(".dest .text-button").Single(b => b.TextContent == "Do not sort").Click();
        cut.FindAll(".dest .text-button").Single(b => b.TextContent == "Change folder…").Click();
        cut.FindAll(".dl-folders button").Single(b => b.TextContent.Trim() == Root).Click();

        cut.WaitForAssertion(() => cut.Find(".dest .path").TextContent.Should().Be(Root));
        Why(cut).Should().Contain("The folder you chose, sorted as set in Settings.").And.NotContain("Beside");
    }

    [Fact]
    public void AnAskWithoutAFolder_IsAsBefore()
    {
        var cut = Open(new DownloadAsk(null, FakeCivitaiOffers.Sample(), "Browse"));

        cut.Find(".dest .path").TextContent.Should().Be(Root + @"\Flux.1 D\Character");
        Why(cut).Should().Contain("Your LoRA folder for downloads, sorted as set in Settings.").And.NotContain("Beside");
        Go(cut).Click();
        cut.WaitForAssertion(() => _added.Should().Be(1));
        var call = _offers.RequestCalls.Single();
        (call.Folder, call.Sort).Should().Be((null, true));
    }

    [Fact]
    public void AnAskWithAFolder_WithNoLoraFolderSet_SaysNothingFalse()
    {
        // Review round 1: with no LoRA folder in the settings the library counts every file (LoraFolderMatcher), so the
        // viewer shows the card; "will not show in the LoRA Viewer" would be untrue.
        _offers.Root = null;
        _settings.Settings = new StudioSettings(UpdateChannel.Stable, Imported: ImportedSettings.None with { LoraFolders = [] });

        var cut = Open(new DownloadAsk(null, FakeCivitaiOffers.Sample(), "LoRA Viewer") { Folder = @"D:\Old\Loras" });

        Why(cut).Should().Contain("Beside the version you have.");
        cut.FindAll(".dl-outside").Should().BeEmpty();

        // No list at all is the same.
        _settings.Settings = new StudioSettings(UpdateChannel.Stable);
        var none = Open(new DownloadAsk(null, FakeCivitaiOffers.Sample(), "LoRA Viewer") { Folder = @"D:\Old\Loras" });
        none.FindAll(".dl-outside").Should().BeEmpty();

        // A list whose folders are all off claims nothing (LoraFolderMatcher): there the note is true and stays.
        _settings.Settings = new StudioSettings(UpdateChannel.Stable, Imported: ImportedSettings.None with { LoraFolders = [new(@"Z:\Off", false)] });
        var off = Open(new DownloadAsk(null, FakeCivitaiOffers.Sample(), "LoRA Viewer") { Folder = @"D:\Old\Loras" });
        off.Find(".dl-outside").TextContent.Should().Be("This folder is not one of your LoRA folders, so the LoRA will not show in the LoRA Viewer.");
    }

    [Fact]
    public void NoLoraFolderSet_TheDialogWithoutAFolder_StillSaysSo()
    {
        _offers.Root = null;
        _settings.Settings = new StudioSettings(UpdateChannel.Stable, Imported: ImportedSettings.None with { LoraFolders = [] });

        var cut = Open(new DownloadAsk(null, FakeCivitaiOffers.Sample(), "Browse"));

        cut.Find(".dest").TextContent.Should().Contain("No LoRA folder is set.");
        Go(cut).HasAttribute("disabled").Should().BeTrue();
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData(@"Y:\Second\Pony", @"Y:\Second\Pony")]
    public void Prompt_ABlankFolder_IsNone(string? folder, string? expected)
    {
        var prompt = new DownloadPrompt();

        prompt.Ask(FakeCivitaiOffers.Sample(), "LoRA Viewer", folder);

        prompt.Current!.Folder.Should().Be(expected);
        prompt.Current.Offer.Should().NotBeNull();
        prompt.Current.AskedBy.Should().Be("LoRA Viewer");
    }

    private sealed class FakeFreeSpace : IFreeSpace
    {
        public long? Free { get; set; } = 1000L * 1024 * MB;

        public long? FreeBytes(string folder) => Free;
    }
}
