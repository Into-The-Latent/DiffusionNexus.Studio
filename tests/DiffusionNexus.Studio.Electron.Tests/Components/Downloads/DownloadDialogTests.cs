using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Downloads;
using DiffusionNexus.Studio.Downloads.Civitai;
using DiffusionNexus.Studio.Downloads.HuggingFace;
using DiffusionNexus.Studio.Electron.Components.Downloads;
using DiffusionNexus.Studio.Electron.Components.Shared;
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

    // Under load (a whole solution's run) bunit's default second is not enough: as the Settings sections' tests (#63 review round 1).
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly FakeCivitaiOffers _offers = new();
    private readonly FakeHuggingFaceOffers _hf = new();
    private readonly FakeDownloads _downloads = new();
    private readonly FakeWaitlist _waitlist = new();
    private readonly FakeContentModeService _mode = new() { Mode = ContentMode.Nsfw };
    private readonly FakeDesktopShell _shell = new();
    private readonly FakeStudioSettingsStore _settings = new();
    private readonly FakeFreeSpace _space = new();
    private int _closed;
    private int? _added;
    private IReadOnlyList<string>? _leftOut;

    // The real offers, for a test that counts the library's reads; the fake answers when it is null.
    private ICivitaiOffers? _realOffers;

    public DownloadDialogTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _offers.Answers[Link] = new OfferAnswer(FakeCivitaiOffers.Sample(), OfferProblem.None, null);
        _settings.Settings = new StudioSettings(UpdateChannel.Stable,
            Imported: ImportedSettings.None with { LoraFolders = [new(Root, true), new(@"Y:\Second", true), new(@"Z:\Off", false)] });

        Services.AddSingleton<ICivitaiOffers>(_ => _realOffers ?? _offers);
        Services.AddSingleton<DiffusionNexus.Studio.Downloads.HuggingFace.IHuggingFaceOffers>(_hf);
        Services.AddSingleton<IDownloads>(_downloads);
        Services.AddSingleton<DiffusionNexus.Studio.Downloads.Waitlist.IWaitlist>(_waitlist);
        Services.AddSingleton(TimeProvider.System);
        Services.AddScoped<DiffusionNexus.Studio.Electron.Services.Downloads.DownloadsPanelState>();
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
            .Add(d => d.OnAdded, n => { _added = n.Count; _leftOut = n.LeftOut; }));
        cut.WaitForAssertion(() => cut.FindAll(".dl-ver").Should().NotBeEmpty(), Patience);
        return cut;
    }

    private static AngleSharp.Dom.IElement Row(IRenderedComponent<DownloadDialog> cut, string version) =>
        cut.FindAll(".dl-ver").Single(r => r.QuerySelector(".vn")!.TextContent.Trim() == version);

    private static AngleSharp.Dom.IElement Box(IRenderedComponent<DownloadDialog> cut, string version) =>
        Row(cut, version).QuerySelector("input[type=checkbox]")!;

    private static string Foot(IRenderedComponent<DownloadDialog> cut) => cut.Find(".dlg-sum").TextContent.Trim();

    private static AngleSharp.Dom.IElement Go(IRenderedComponent<DownloadDialog> cut) => cut.Find(".dlg-go");

    // ---------- "Goes to" (#71): the dropdown and the two ticks ----------

    private const string AnotherFolder = "Another folder…";

    private static AngleSharp.Dom.IElement Select(IRenderedComponent<DownloadDialog> cut) => cut.Find(".dest select.dest-folder");

    private static IReadOnlyList<string> Entries(IRenderedComponent<DownloadDialog> cut) =>
        [.. cut.FindAll(".dest select.dest-folder option").Select(o => o.TextContent)];

    private static AngleSharp.Dom.IElement Tick(IRenderedComponent<DownloadDialog> cut, string box) => cut.Find($".dest {box}");

    private static bool IsOn(IRenderedComponent<DownloadDialog> cut, string box) => Tick(cut, box).HasAttribute("checked");

    private static string PathShown(IRenderedComponent<DownloadDialog> cut) => cut.Find(".dest .path").TextContent;

    private static string Added(IRenderedComponent<DownloadDialog> cut) => cut.Find(".dest .path em").TextContent;

    // The @key of the dropdown as the last render gave it: another key is a new element in the browser, which drops what
    // was chosen there (as BrowseTargetTests.SelectKey). bunit's markup cannot show that. The dropdown lies in the content the
    // dialog hands to its frame, so it is one of the frame's elements.
    private object? SelectKey(IRenderedComponent<DownloadDialog> cut) =>
        RenderedKeys.Of(Renderer, cut.FindComponent<Dialog>().ComponentId, "select", "dest-folder").Single();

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
    public void AnEarlyAccessRow_OffersToWait()
    {
        var cut = Open();

        // The chip stays; the button comes before "Open on Civitai".
        Row(cut, "V4").QuerySelector(".chip")!.TextContent.Should().Be("Early access until 2126-01-01");
        var buttons = Row(cut, "V4").QuerySelectorAll(".text-button").Select(b => b.TextContent.Trim()).ToList();
        buttons.Should().HaveCount(2);
        buttons[0].Should().StartWith("Wait ").And.EndWith(" days");
        buttons[1].Should().Be("Open on Civitai");

        Row(cut, "V4").QuerySelector(".text-button")!.Click();

        _waitlist.Adds.Should().ContainSingle().Which.VersionId.Should().Be(104);
        cut.WaitForAssertion(() => Row(cut, "V4").QuerySelector(".text-button")!.TextContent.Trim().Should().Be("On the waitlist"));
        Box(cut, "V4").HasAttribute("checked").Should().BeFalse("the button never ticks the row");
        _downloads.Added.Should().BeEmpty();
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

        // V4 is in early access: "Wait …" comes first (#47), then "Open on Civitai".
        Row(cut, "V4").QuerySelectorAll(".text-button").Single(b => b.TextContent.Trim() == "Open on Civitai").Click();

        _shell.OpenedUrls.Should().Equal("https://civitai.red/models/2833924?modelVersionId=104");
    }

    [Fact]
    public void GoesTo_ShowsTheFolderDropdownAndTheTwoTicks()
    {
        var cut = Open();

        Entries(cut).Should().Equal(Root, @"Y:\Second", AnotherFolder);
        Select(cut).GetAttribute("value").Should().Be("0");
        Select(cut).GetAttribute("title").Should().Be(Root, "a long path is cut in the dropdown");
        Select(cut).GetAttribute("aria-label").Should().Be("Goes to");
        cut.FindAll(".dest option").Select(o => o.GetAttribute("value")).Should().Equal("0", "1", "other");

        IsOn(cut, ".dest-by-base").Should().BeTrue();
        IsOn(cut, ".dest-by-category").Should().BeTrue();
        cut.FindAll(".dest .dest-tick").Select(l => l.TextContent.Trim()).Should().Equal("Base model folder", "Category folder");
        cut.FindAll(".dest .dest-tick").Select(l => l.GetAttribute("title")).Should().Equal(
            "A subfolder named after the LoRA's base model", "A subfolder named after the LoRA's category");

        PathShown(cut).Should().Be(Root + @"\Flux.1 D\Character");
        Added(cut).Should().Be(@"Flux.1 D\Character");

        // The owner's point (#71): no clickable words, and no sentence that explains what the controls show.
        cut.FindAll(".dest .text-button").Should().BeEmpty();
        cut.FindAll(".dest [role=menu]").Should().BeEmpty("the home-made list of folders is gone");
        cut.FindAll(".dest .why").Should().BeEmpty();
    }

    [Theory]
    [InlineData(true, true, @"Flux.1 D\Character")]
    [InlineData(true, false, "Flux.1 D")]
    [InlineData(false, true, "Character")]
    [InlineData(false, false, "")]
    public void TheTicks_StartAsSettingsHaveThem(bool byBaseModel, bool byCategory, string added)
    {
        _settings.Settings = _settings.Settings with { LoraSortByBaseModel = byBaseModel, LoraSortByCategory = byCategory };

        var cut = Open();

        IsOn(cut, ".dest-by-base").Should().Be(byBaseModel);
        IsOn(cut, ".dest-by-category").Should().Be(byCategory);
        PathShown(cut).Should().Be(added.Length == 0 ? Root : Root + @"\" + added);
        Added(cut).Should().Be(added);
    }

    [Fact]
    public void ATick_ChangesThePath_AndTheRequest_AndNoSetting()
    {
        var cut = Open();

        Tick(cut, ".dest-by-category").Change(false);
        cut.WaitForAssertion(() => PathShown(cut).Should().Be(Root + @"\Flux.1 D"), Patience);
        IsOn(cut, ".dest-by-category").Should().BeFalse();
        IsOn(cut, ".dest-by-base").Should().BeTrue();

        Go(cut).Click();

        cut.WaitForAssertion(() => _added.Should().Be(1), Patience);
        _offers.RequestCalls.Should().ContainSingle().Which.Target.Should().Be(TargetChoice.Below(null, true, false));
        _settings.SavedKeys.Should().BeEmpty("the ticks count for this download only");
        (_settings.Settings.LoraSortByBaseModel, _settings.Settings.LoraSortByCategory).Should().Be((true, true));
    }

    [Fact]
    public void TheFirstTickedVersion_DecidesTheBaseModel()
    {
        var cut = Open();

        Box(cut, "V1").Change(false);
        Box(cut, "V0").Change(true);

        cut.WaitForAssertion(() => PathShown(cut).Should().Be(Root + @"\Krea 2\Character"), Patience);

        // Off and on again: the path follows both ways.
        Tick(cut, ".dest-by-base").Change(false);
        Tick(cut, ".dest-by-category").Change(false);
        cut.WaitForAssertion(() => PathShown(cut).Should().Be(Root), Patience);
        Tick(cut, ".dest-by-base").Change(true);
        Tick(cut, ".dest-by-category").Change(true);
        cut.WaitForAssertion(() => PathShown(cut).Should().Be(Root + @"\Krea 2\Character"), Patience);
    }

    [Fact]
    public void ChoosingAnotherLoraFolder_GoesThere()
    {
        var cut = Open();
        var before = SelectKey(cut);

        Select(cut).Change("1");

        cut.WaitForAssertion(() => PathShown(cut).Should().Be(@"Y:\Second\Flux.1 D\Character"), Patience);
        Select(cut).GetAttribute("value").Should().Be("1");
        Select(cut).GetAttribute("title").Should().Be(@"Y:\Second");
        SelectKey(cut).Should().Be(before, "the browser shows what was chosen: no new element");
        cut.FindAll(".dl-outside").Should().BeEmpty();

        Go(cut).Click();
        cut.WaitForAssertion(() => _offers.RequestCalls.Should().ContainSingle().Which.Target.Should().Be(TargetChoice.Below(@"Y:\Second", true, true)), Patience);
        _settings.SavedKeys.Should().BeEmpty("the folder counts for this download only");
    }

    [Fact]
    public void AnotherFolder_OpensThePicker_AndAddsItsEntry()
    {
        _shell.PickedFolder = @"W:\Picked";
        var cut = Open();
        cut.FindAll(".dl-outside").Should().BeEmpty();

        Select(cut).Change("other");

        cut.WaitForAssertion(() => Entries(cut).Should().Equal(Root, @"Y:\Second", @"W:\Picked", AnotherFolder), Patience);
        _shell.FolderPickCalls.Should().Be(1);
        Select(cut).GetAttribute("value").Should().Be("2");
        PathShown(cut).Should().Be(@"W:\Picked\Flux.1 D\Character", "the ticks hold for a picked folder too");
        cut.Find(".dl-outside").TextContent.Should().Be(
            "This folder is not one of your LoRA folders, so the LoRA will not show in the LoRA Viewer.");
        cut.FindAll(".dest .why").Should().BeEmpty();
    }

    // Review focus 2 of #71: the browser shows "Another folder…" after it was chosen. A picker closed without a choice
    // changes nothing in the markup, so only a new element shows the folder again.
    [Fact]
    public void AClosedPicker_PutsTheDropdownBack()
    {
        _shell.PickedFolder = null;
        var cut = Open();
        var before = SelectKey(cut);

        Select(cut).Change("other");

        cut.WaitForAssertion(() => SelectKey(cut).Should().NotBe(before), Patience);
        _shell.FolderPickCalls.Should().Be(1);
        Entries(cut).Should().Equal(Root, @"Y:\Second", AnotherFolder);
        Select(cut).GetAttribute("value").Should().Be("0");
        PathShown(cut).Should().Be(Root + @"\Flux.1 D\Character");
    }

    [Fact]
    public void APickedFolderThatIsListed_IsThatEntry()
    {
        _shell.PickedFolder = @"Y:\Second\";
        var cut = Open();
        var before = SelectKey(cut);

        Select(cut).Change("other");

        cut.WaitForAssertion(() => Select(cut).GetAttribute("value").Should().Be("1"), Patience);
        Entries(cut).Should().Equal(Root, @"Y:\Second", AnotherFolder);
        PathShown(cut).Should().Be(@"Y:\Second\Flux.1 D\Character");
        cut.FindAll(".dl-outside").Should().BeEmpty();
        SelectKey(cut).Should().NotBe(before, "the browser shows \"Another folder…\" until the dropdown is a new element");
    }

    // Review focus 2 of #71 (review round 1): the picked folder is the one the dropdown showed. Nothing changes in the
    // markup then, so only a new element takes the browser off "Another folder…".
    [Fact]
    public void APickOfTheFolderShown_PutsTheDropdownBack()
    {
        _shell.PickedFolder = Root + @"\";
        var cut = Open();
        var before = SelectKey(cut);

        Select(cut).Change("other");

        cut.WaitForAssertion(() => SelectKey(cut).Should().NotBe(before), Patience);
        Entries(cut).Should().Equal(Root, @"Y:\Second", AnotherFolder);
        Select(cut).GetAttribute("value").Should().Be("0");
        PathShown(cut).Should().Be(Root + @"\Flux.1 D\Character");
    }

    // Review round 1 of #71: a dropdown drawn anew is a new element, and the old one took the keyboard focus with it, so Esc
    // did nothing until a click. The new one gets the focus: after the folder picker, and after a choice that drops the
    // extra entry.
    [Fact]
    public void ADropdownDrawnAnew_TakesTheKeyboardFocus()
    {
        _shell.PickedFolder = @"W:\Picked";
        var cut = Open();
        JSInterop.VerifyNotInvoke("Blazor._internal.domWrapper.focus");

        Select(cut).Change("other");
        cut.WaitForAssertion(() => JSInterop.VerifyFocusAsyncInvoke(1).Last().Arguments[0].ShouldBeElementReferenceTo(Select(cut)), Patience);

        // Back to a listed folder: the picked one is no entry any more, so the dropdown is a new element again.
        Select(cut).Change("0");
        cut.WaitForAssertion(() => Entries(cut).Should().Equal(Root, @"Y:\Second", AnotherFolder), Patience);
        cut.WaitForAssertion(() => JSInterop.VerifyFocusAsyncInvoke(2).Last().Arguments[0].ShouldBeElementReferenceTo(Select(cut)), Patience);
    }

    // Review focus 1 of #71: a list may hold one folder twice, also in another spelling.
    [Fact]
    public void AFolderListedTwice_IsOneEntry()
    {
        _settings.Settings = new StudioSettings(UpdateChannel.Stable,
            Imported: ImportedSettings.None with { LoraFolders = [new(Root, true), new(Root + @"\", true), new("", true), new(@"Y:\Second", true)] });

        var cut = Open();

        Entries(cut).Should().Equal(Root, @"Y:\Second", AnotherFolder);
        Select(cut).GetAttribute("value").Should().Be("0");
    }

    // #63: a folder that ends in a backslash (the owner's "F:\SoftwareTest\LAB\") read "LAB\\Krea 2". Display only: the
    // real target is made with Path.Combine.
    [Theory]
    [InlineData(@"F:\SoftwareTest\LAB\", @"F:\SoftwareTest\LAB\Flux.1 D\Character", @"F:\SoftwareTest\LAB\")]
    [InlineData(@"F:\", @"F:\Flux.1 D\Character", @"F:\")]
    [InlineData(@"F:\SoftwareTest\LAB", @"F:\SoftwareTest\LAB\Flux.1 D\Character", @"F:\SoftwareTest\LAB")]
    public void GoesTo_NeverDoublesTheSeparator(string root, string sorted, string unsorted)
    {
        _offers.Root = root;
        _settings.Settings = new StudioSettings(UpdateChannel.Stable, Imported: ImportedSettings.None with { LoraFolders = [new(root, true)] });
        var cut = Open();

        cut.Find(".dest .path").TextContent.Should().Be(sorted);
        cut.Find(".dest .path em").TextContent.Should().Be(@"Flux.1 D\Character");

        // Nothing follows the folder: it is shown as it is, a bare drive with its backslash.
        Tick(cut, ".dest-by-base").Change(false);
        Tick(cut, ".dest-by-category").Change(false);
        cut.WaitForAssertion(() => cut.Find(".dest .path").TextContent.Should().Be(unsorted), Patience);
    }

    [Theory]
    [InlineData(@"F:\Models\", @"F:\Models\checkpoints", @"F:\Models\")]
    [InlineData(@"F:\", @"F:\checkpoints", @"F:\")]
    public void AModelsGoesTo_NeverDoublesTheSeparator(string root, string withKind, string withoutKind)
    {
        _settings.Settings = _settings.Settings with { Imported = _settings.Settings.Imported with { BaseModelFolders = [new(root, true, true)] } };
        _offers.ModelRoot = root;
        _offers.Answers[ModelLink] = new OfferAnswer(FakeCivitaiOffers.ModelSample(), OfferProblem.None, null);
        var cut = Open(new DownloadAsk(ModelLink, null, "a link"));

        cut.Find(".dest .path").TextContent.Should().Be(withKind);

        // Without a kind nothing follows the folder: no separator after it.
        _offers.Answers[ModelLink] = new OfferAnswer(FakeCivitaiOffers.ModelSample(proposed: null), OfferProblem.None, null);
        var none = Open(new DownloadAsk(ModelLink, null, "a link"));
        none.Find(".dest .path").TextContent.Should().Be(withoutKind);
    }

    [Fact]
    public void NoLoraFolder_OffersTwoButtons()
    {
        _offers.Root = null;
        _settings.Settings = new StudioSettings(UpdateChannel.Stable);
        var cut = Open();

        cut.Find(".dest .why").TextContent.Trim().Should().Be("No LoRA folder is set.");
        cut.FindAll(".dest-actions button").Select(b => b.TextContent).Should().Equal("Open Settings", "Choose a folder…");
        cut.FindAll(".dest select").Should().BeEmpty();
        cut.FindAll(".dest input").Should().BeEmpty("without a folder there is nothing to sort into");
        cut.FindAll(".dest .text-button").Should().BeEmpty();
        Go(cut).HasAttribute("disabled").Should().BeTrue();

        // A closed picker leaves it as it is; a picked folder shows the controls.
        cut.FindAll(".dest-actions button")[1].Click();
        cut.FindAll(".dest-actions button").Should().HaveCount(2);
        _shell.PickedFolder = @"W:\Picked";
        cut.FindAll(".dest-actions button")[1].Click();
        cut.WaitForAssertion(() => Entries(cut).Should().Equal(@"W:\Picked", AnotherFolder), Patience);
        Select(cut).GetAttribute("value").Should().Be("0");
        cut.FindAll(".dest-actions").Should().BeEmpty();
        Go(cut).HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void NoLoraFolder_OpenSettings_ClosesTheDialog()
    {
        _offers.Root = null;
        _settings.Settings = new StudioSettings(UpdateChannel.Stable);
        var cut = Open();

        cut.FindAll(".dest-actions button")[0].Click();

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
        (call.Target, call.AskedBy).Should().Be((TargetChoice.Below(null, true, true), "a link"));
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

        // An NSFW model without a safe picture (#63): no img at all, "No preview" from the start.
        cut.Markup.Should().NotContain("nsfw.jpeg");
        cut.FindAll(".dl-model img").Should().BeEmpty();
        cut.Find(".dl-model .dl-pic").ClassList.Should().Contain("no-pic");

        _mode.SetModeAsync(ContentMode.Nsfw);
        cut.WaitForAssertion(() => cut.Find(".dl-model .dl-pic img").GetAttribute("src").Should().Contain("nsfw.jpeg"), Patience);
        cut.Find(".dl-model .dl-pic").ClassList.Should().NotContain("no-pic");
        cut.Find(".dl-model .dl-pic img").GetAttribute("draggable").Should().Be("false");
    }

    [Fact]
    public void SfwMode_ShowsTheSafePicture_OfASafeModel()
    {
        _mode.Mode = ContentMode.Sfw;
        var cut = Open();

        cut.Find(".dl-model .dl-pic img").GetAttribute("src").Should().Contain("safe.jpeg");
    }

    [Fact]
    public void NotALora_SaysSo()
    {
        _offers.Answers[Link] = new OfferAnswer(FakeCivitaiOffers.Sample(type: "TextualInversion"), OfferProblem.None, null);
        var cut = Render<DownloadDialog>(p => p.Add(d => d.Ask, new DownloadAsk(Link, null, "a link")).Add(d => d.OnClose, () => { _closed++; }));

        cut.WaitForAssertion(() => cut.Find(".dl-note").TextContent.Should().Be("This is a textual inversion. Studio does not download these yet."));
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
            .Add(d => d.OnAdded, n => { _added = n.Count; _leftOut = n.LeftOut; }));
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
        // Review round 1 of #63 (F5): one plain backslash between the parts, as a real path reads.
        cut.Find(".dest .path").TextContent.Should().Be(Root + @"\base model\category");
        cut.Find(".dest .path em").TextContent.Should().Be(@"base model\category");
        Foot(cut).Should().Be("2 files · 328.0 MB · 1000.0 GB free on X:");
        Go(cut).TextContent.Should().Be("Download 2");
    }

    // Review focus 4 of #71: the words follow the dialog's own ticks, not the settings'.
    [Fact]
    public void SeveralLoras_ThePathNamesWhatTheTicksAdd()
    {
        var cut = OpenSeveral(Lora(1, "A"), Lora(2, "B"));
        PathShown(cut).Should().Be(Root + @"\base model\category");

        Tick(cut, ".dest-by-category").Change(false);
        cut.WaitForAssertion(() => PathShown(cut).Should().Be(Root + @"\base model"), Patience);

        Tick(cut, ".dest-by-base").Change(false);
        cut.WaitForAssertion(() => PathShown(cut).Should().Be(Root), Patience);
        Added(cut).Should().BeEmpty();

        Go(cut).Click();
        cut.WaitForAssertion(() => _added.Should().Be(2), Patience);
        _offers.RequestCalls.Should().OnlyContain(c => c.Target == TargetChoice.Below(null, false, false));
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

    // #63: "Download 1" for a pasted link's NSFW model in SFW mode. The ask says so; the dialog neither leaves it out nor
    // unticks it, also when the mode is switched while it is open.
    [Fact]
    public void Several_ForAPastedLink_KeepsAnNsfwRow_InSfwMode()
    {
        _mode.Mode = ContentMode.Sfw;
        var cut = Render<DownloadDialog>(p => p
            .Add(d => d.Ask, new DownloadAsk(null, null, "Browse", [Lora(2, "B", nsfw: true)]) { ShowNsfw = true })
            .Add(d => d.OnClose, () => { _closed++; })
            .Add(d => d.OnAdded, n => { _added = n.Count; _leftOut = n.LeftOut; }));
        cut.WaitForAssertion(() => cut.FindAll(".dl-ver").Should().ContainSingle(), Patience);

        cut.FindAll("h4")[0].TextContent.Should().Be("1 LoRA");
        cut.Find(".dl-ver input").HasAttribute("checked").Should().BeTrue();
        cut.Find(".dl-ver input").HasAttribute("disabled").Should().BeFalse();
        cut.FindAll(".dl-model img").Should().BeEmpty("the dialog of several shows no picture");

        // A switch to NSFW and back changes nothing for such an ask.
        cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));
        cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));
        cut.WaitForAssertion(() => cut.Find(".dl-ver input").HasAttribute("checked").Should().BeTrue(), Patience);
        Go(cut).TextContent.Should().Be("Download");

        Go(cut).Click();

        cut.WaitForAssertion(() => _added.Should().Be(1), Patience);
        _downloads.Added.Should().ContainSingle().Which.Should().ContainSingle();
    }

    [Fact]
    public void Several_WithoutShowNsfw_StillDropsAnNsfwRow_InSfwMode()
    {
        _mode.Mode = ContentMode.Sfw;
        var cut = Render<DownloadDialog>(p => p
            .Add(d => d.Ask, new DownloadAsk(null, null, "Browse", [Lora(1, "A"), Lora(2, "B", nsfw: true)]))
            .Add(d => d.OnClose, () => { _closed++; }));

        cut.WaitForAssertion(() => cut.FindAll(".dl-ver .vn").Select(e => e.TextContent.Trim()).Should().Equal("A"), Patience);
    }

    // #63: the one-model dialog of a pasted link's NSFW model ("▾", a double-click) keeps the rule of its head: the safe
    // picture, or none, in SFW mode.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnNsfwOfferHandedOver_InSfwMode_ShowsTheSafePictureOrNone(bool hasSafe)
    {
        _mode.Mode = ContentMode.Sfw;
        var offer = FakeCivitaiOffers.Sample(nsfw: true) with { SafePictureUrl = hasSafe ? "https://image.civitai.com/x/width=450/safe.jpeg" : null };

        var cut = Open(new DownloadAsk(null, offer, "Browse"));

        cut.Markup.Should().NotContain("nsfw.jpeg");
        if (hasSafe)
            cut.Find(".dl-model .dl-pic img").GetAttribute("src").Should().Contain("safe.jpeg");
        else
            cut.FindAll(".dl-model img").Should().BeEmpty();
    }

    // ---------- review round 1 of #44: what cannot be downloaded is never offered ----------

    [Fact]
    public void Several_ANonLoraRow_CannotBeTicked()
    {
        var checkpoint = Lora(2, "Big Model") with { Type = "TextualInversion", IsLora = false };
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
    public void AnAskWithAFolder_StartsThere_BothTicksOff()
    {
        var cut = Open(BesideAsk());

        Entries(cut).Should().Equal(Root, @"Y:\Second", Beside, AnotherFolder);
        Select(cut).GetAttribute("value").Should().Be("2");
        IsOn(cut, ".dest-by-base").Should().BeFalse();
        IsOn(cut, ".dest-by-category").Should().BeFalse();
        PathShown(cut).Should().Be(Beside);
        cut.FindAll(".dest .path em").Single().TextContent.Should().BeEmpty("nothing is sorted in");
        Why(cut).Trim().Should().Be("Beside the version you have.");
        cut.FindAll(".dl-outside").Should().BeEmpty("the folder lies in a LoRA folder");

        Go(cut).Click();

        cut.WaitForAssertion(() => _added.Should().Be(1), Patience);
        var call = _offers.RequestCalls.Single();
        (call.Target, call.AskedBy).Should().Be((TargetChoice.Below(Beside, false, false), "LoRA Viewer"));
        call.Versions.Should().Equal(101);
    }

    [Fact]
    public void AnAskWithAFolder_ATickOn_DropsTheBesideLine()
    {
        var cut = Open(BesideAsk());

        Tick(cut, ".dest-by-base").Change(true);

        cut.WaitForAssertion(() => PathShown(cut).Should().Be(Beside + @"\Flux.1 D"), Patience);
        cut.FindAll(".dest .why").Should().BeEmpty();

        // Off again it is beside the version again.
        Tick(cut, ".dest-by-base").Change(false);
        cut.WaitForAssertion(() => Why(cut).Trim().Should().Be("Beside the version you have."), Patience);
    }

    [Fact]
    public void AnAskWithAFolder_AnotherFolder_DropsTheBesideLine()
    {
        var cut = Open(BesideAsk());

        Select(cut).Change("0");

        cut.WaitForAssertion(() => PathShown(cut).Should().Be(Root), Patience);
        cut.FindAll(".dest .why").Should().BeEmpty();
        Entries(cut).Should().Equal(Root, @"Y:\Second", AnotherFolder);
        Select(cut).GetAttribute("value").Should().Be("0");
    }

    [Fact]
    public void AnAskWithoutAFolder_IsAsBefore()
    {
        var cut = Open(new DownloadAsk(null, FakeCivitaiOffers.Sample(), "Browse"));

        cut.Find(".dest .path").TextContent.Should().Be(Root + @"\Flux.1 D\Character");
        cut.FindAll(".dest .why").Should().BeEmpty("it is not beside a version");
        Go(cut).Click();
        cut.WaitForAssertion(() => _added.Should().Be(1));
        var call = _offers.RequestCalls.Single();
        call.Target.Should().Be(TargetChoice.Below(null, true, true));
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

    // ---------- models (#46) ----------

    private const string ModelLink = "https://civitai.com/models/500";
    private const string Models = @"X:\Fixture\Models";
    private const string OtherModels = @"Y:\OtherModels";

    // The default, another the user has, and one that is switched off.
    private static readonly IReadOnlyList<BaseModelFolderSetting> ModelFolders =
        [new(Models, true, true), new(OtherModels, true, false), new(@"Z:\OffModels", false, false)];

    private IRenderedComponent<DownloadDialog> OpenModel(ModelOffer? offer = null, bool withModelFolder = true)
    {
        _settings.Settings = _settings.Settings with
        {
            Imported = _settings.Settings.Imported with { BaseModelFolders = withModelFolder ? ModelFolders : [] },
        };
        if (!withModelFolder)
            _offers.ModelRoot = null;
        _offers.Answers[ModelLink] = new OfferAnswer(offer ?? FakeCivitaiOffers.ModelSample(), OfferProblem.None, null);
        return Open(new DownloadAsk(ModelLink, null, "a link"));
    }

    private static IReadOnlyList<AngleSharp.Dom.IElement> Files(IRenderedComponent<DownloadDialog> cut) => cut.FindAll(".dl-file");

    private static AngleSharp.Dom.IElement File(IRenderedComponent<DownloadDialog> cut, string name) =>
        Files(cut).Single(f => f.QuerySelector(".vn")!.TextContent.Trim() == name);

    private static void ChooseKind(IRenderedComponent<DownloadDialog> cut, DownloadKind kind) => cut.Find(".dl-kind select").Change(kind.ToString());

    [Fact]
    public void AModel_ShowsVersionsKindAndTheModelFolder()
    {
        var cut = OpenModel();

        cut.Find(".dl-model .m").TextContent.Should().Be("Checkpoint · by maker");
        cut.FindAll("h4").Select(h => h.TextContent).Should().Equal("Versions", "Kind", "Goes to");
        cut.FindAll(".dl-ver .vn").Select(e => e.TextContent.Trim()).Should().Equal("v3", "v2", "v1");
        Row(cut, "v3").QuerySelector(".chip")!.TextContent.Should().Be("Paid");
        Box(cut, "v2").HasAttribute("checked").Should().BeTrue("the linked version");

        cut.FindAll(".dl-kind option").Select(o => o.TextContent).Should().Equal("Checkpoint", "Diffusion model", "VAE", "Text encoder");
        cut.Find(".dl-kind select").GetAttribute("value").Should().Be("Checkpoint");

        cut.Find(".dest .path").TextContent.Should().Be(Models + @"\checkpoints");
        cut.Find(".dest .path em").TextContent.Should().Be("checkpoints");
        cut.FindAll(".dest .why").Should().BeEmpty("the path shows the kind's subfolder");
        cut.FindAll(".dest .text-button").Should().BeEmpty();
        Foot(cut).Should().Be("1 file · 12.0 GB · 1000.0 GB free on X:");
        Go(cut).TextContent.Should().Be("Download");
    }

    [Fact]
    public void AVersionWithSeveralFiles_ListsThem_PrimaryTicked()
    {
        var cut = OpenModel();

        Files(cut).Select(f => f.QuerySelector(".vn")!.TextContent.Trim())
            .Should().Equal("ZImage fp16.safetensors", "ZImage fp8.safetensors", "ZImage-Q4_K_M.gguf");
        File(cut, "ZImage fp16.safetensors").TextContent.Should().Contain("fp16 · pruned · SafeTensor").And.Contain("12.0 GB");
        File(cut, "ZImage fp16.safetensors").QuerySelector("input")!.HasAttribute("checked").Should().BeTrue();
        File(cut, "ZImage fp8.safetensors").QuerySelector("input")!.HasAttribute("checked").Should().BeFalse();
        File(cut, "ZImage-Q4_K_M.gguf").QuerySelector(".chip")!.TextContent.Should().Be("Installed");
        File(cut, "ZImage-Q4_K_M.gguf").QuerySelector("input")!.HasAttribute("disabled").Should().BeTrue();

        // Ticking the fp8 one as well counts two files; a version with one file lists none under it.
        File(cut, "ZImage fp8.safetensors").QuerySelector("input")!.Change(true);
        Foot(cut).Should().Be("2 files · 18.0 GB · 1000.0 GB free on X:");
        Go(cut).TextContent.Should().Be("Download 2");

        Box(cut, "v1").Change(true);
        Files(cut).Should().HaveCount(3, "v1 has one file: nothing is listed under it");
        Foot(cut).Should().StartWith("3 files · 30.0 GB");
    }

    [Fact]
    public void UntickingTheLastFile_UnticksTheVersion()
    {
        var cut = OpenModel();

        File(cut, "ZImage fp16.safetensors").QuerySelector("input")!.Change(false);

        Box(cut, "v2").HasAttribute("checked").Should().BeFalse();
        Files(cut).Should().BeEmpty("only a ticked version lists its files");
        Foot(cut).Should().Be("Nothing ticked");
        Go(cut).HasAttribute("disabled").Should().BeTrue();

        // Ticking the version again ticks its primary file.
        Box(cut, "v2").Change(true);
        File(cut, "ZImage fp16.safetensors").QuerySelector("input")!.HasAttribute("checked").Should().BeTrue();
    }

    [Fact]
    public void ChangingTheKind_ChangesTheSubfolder()
    {
        var cut = OpenModel();

        ChooseKind(cut, DownloadKind.Vae);

        cut.Find(".dest .path").TextContent.Should().Be(Models + @"\vae");
        cut.Find(".dest .path em").TextContent.Should().Be("vae");
        cut.FindAll(".dest .why").Should().BeEmpty();
    }

    [Fact]
    public void NoProposal_DownloadIsOff_UntilAKindIsChosen()
    {
        var cut = OpenModel(FakeCivitaiOffers.ModelSample(proposed: null));

        cut.FindAll(".dl-kind option").Select(o => o.TextContent).Should().Equal("Choose what it is…", "Checkpoint", "Diffusion model", "VAE", "Text encoder");
        cut.Find(".dl-kind").TextContent.Should().Contain("Studio could not tell what kind of model this is.");
        Go(cut).HasAttribute("disabled").Should().BeTrue();

        ChooseKind(cut, DownloadKind.TextEncoder);

        Go(cut).HasAttribute("disabled").Should().BeFalse();
        cut.Find(".dest .path em").TextContent.Should().Be("text_encoders");
        cut.Find(".dl-kind").TextContent.Should().NotContain("could not tell");
    }

    [Fact]
    public void NoModelFolder_OffersTwoButtons()
    {
        var cut = OpenModel(withModelFolder: false);

        cut.Find(".dest .why").TextContent.Trim().Should().Be("No model folder is set.");
        cut.FindAll(".dest-actions button").Select(b => b.TextContent).Should().Equal("Open Settings", "Choose a folder…");
        cut.FindAll(".dest select").Should().BeEmpty();
        cut.FindAll(".dest input").Should().BeEmpty();
        cut.FindAll(".dest .text-button").Should().BeEmpty();
        Go(cut).HasAttribute("disabled").Should().BeTrue();

        _shell.PickedFolder = @"W:\Picked";
        cut.FindAll(".dest-actions button")[1].Click();

        cut.WaitForAssertion(() => PathShown(cut).Should().Be(@"W:\Picked"), Patience);
        Entries(cut).Should().Equal(@"W:\Picked", AnotherFolder);
        cut.FindAll(".dest-actions").Should().BeEmpty();
        Go(cut).HasAttribute("disabled").Should().BeFalse();
    }

    // ---------- #71: a model's folder is a dropdown too ----------

    [Fact]
    public void AModelsGoesTo_ShowsTheModelFolders()
    {
        var cut = OpenModel();

        Entries(cut).Should().Equal(Models, OtherModels, AnotherFolder);
        Select(cut).GetAttribute("value").Should().Be("0");
        Select(cut).GetAttribute("title").Should().Be(Models);
        cut.FindAll(".dest-tick").Should().BeEmpty("a model is not sorted");
        PathShown(cut).Should().Be(Models + @"\checkpoints");
        Added(cut).Should().Be("checkpoints");
        cut.FindAll(".dest .why").Should().BeEmpty();
        cut.FindAll(".dest .text-button").Should().BeEmpty();
    }

    [Fact]
    public void AModel_ToAnotherListedModelFolder_GoesToItsKindsSubfolder()
    {
        var cut = OpenModel();

        Select(cut).Change("1");

        cut.WaitForAssertion(() => PathShown(cut).Should().Be(OtherModels + @"\checkpoints"), Patience);
        Added(cut).Should().Be("checkpoints");
        Select(cut).GetAttribute("value").Should().Be("1");
        _space.Asked.Should().Be(OtherModels + @"\checkpoints", "the drive's room is asked for the folder the file goes to");

        Go(cut).Click();

        cut.WaitForAssertion(() => _added.Should().Be(1), Patience);
        _offers.RequestCalls.Should().ContainSingle().Which.Target.Should().Be(TargetChoice.Below(OtherModels, false, false));
        _downloads.Added.Single().Single().TargetDirectory.Should().Be(OtherModels + @"\checkpoints");
        _settings.SavedKeys.Should().BeEmpty();
    }

    [Fact]
    public void AModel_ToAPickedFolder_IsTakenAsItIs()
    {
        _shell.PickedFolder = @"W:\Picked";
        var cut = OpenModel();

        Select(cut).Change("other");

        cut.WaitForAssertion(() => PathShown(cut).Should().Be(@"W:\Picked"), Patience);
        Added(cut).Should().BeEmpty("a picked folder is taken as it is, without a subfolder");
        Entries(cut).Should().Equal(Models, OtherModels, @"W:\Picked", AnotherFolder);
        Select(cut).GetAttribute("value").Should().Be("2");
        cut.FindAll(".dest .why").Should().BeEmpty();

        Go(cut).Click();

        cut.WaitForAssertion(() => _added.Should().Be(1), Patience);
        _offers.RequestCalls.Should().ContainSingle().Which.Target.Should().Be(TargetChoice.Exactly(@"W:\Picked"));
    }

    // Review focus 3 of #71: a pick that is one of the user's model folders is that folder, never "as it is".
    [Fact]
    public void AModel_APickedFolderThatIsAModelFolder_CountsAsIt()
    {
        _shell.PickedFolder = OtherModels + @"\";
        var cut = OpenModel();

        Select(cut).Change("other");

        cut.WaitForAssertion(() => Select(cut).GetAttribute("value").Should().Be("1"), Patience);
        Entries(cut).Should().Equal(Models, OtherModels, AnotherFolder);
        PathShown(cut).Should().Be(OtherModels + @"\checkpoints");

        Go(cut).Click();

        cut.WaitForAssertion(() => _added.Should().Be(1), Patience);
        _offers.RequestCalls.Should().ContainSingle().Which.Target.Should().Be(TargetChoice.Below(OtherModels, false, false));
    }

    [Fact]
    public void AModel_AClosedPicker_PutsTheDropdownBack()
    {
        var cut = OpenModel();
        var before = SelectKey(cut);

        Select(cut).Change("other");

        cut.WaitForAssertion(() => SelectKey(cut).Should().NotBe(before), Patience);
        Select(cut).GetAttribute("value").Should().Be("0");
        PathShown(cut).Should().Be(Models + @"\checkpoints");
    }

    [Fact]
    public void AModel_Untouched_AsksAsSet()
    {
        var cut = OpenModel();

        Go(cut).Click();

        cut.WaitForAssertion(() => _added.Should().Be(1), Patience);
        _offers.RequestCalls.Should().ContainSingle().Which.Target.Should().Be(TargetChoice.AsSet);
    }

    [Fact]
    public void SeveralModels_SayEachKindHasItsSubfolder()
    {
        _settings.Settings = _settings.Settings with { Imported = _settings.Settings.Imported with { BaseModelFolders = ModelFolders } };
        var cut = OpenSeveral(OneFileModel(1, "Big Checkpoint", DownloadKind.Checkpoint), OneFileModel(2, "Flux VAE", DownloadKind.Vae, "VAE", 300 * MB));

        PathShown(cut).Should().Be(Models + @"\kind");
        Why(cut).Trim().Should().Be("Each kind has its own subfolder.");

        // Another model folder keeps the kinds' subfolders; a picked folder takes every file as it is.
        Select(cut).Change("1");
        cut.WaitForAssertion(() => PathShown(cut).Should().Be(OtherModels + @"\kind"), Patience);
        Why(cut).Trim().Should().Be("Each kind has its own subfolder.");

        _shell.PickedFolder = @"W:\Picked";
        Select(cut).Change("other");
        cut.WaitForAssertion(() => PathShown(cut).Should().Be(@"W:\Picked"), Patience);
        cut.FindAll(".dest .why").Should().BeEmpty();

        Go(cut).Click();
        cut.WaitForAssertion(() => _added.Should().Be(2), Patience);
        _offers.RequestCalls.Should().HaveCount(2).And.OnlyContain(c => c.Target == TargetChoice.Exactly(@"W:\Picked"));
    }

    [Fact]
    public void AHuggingFaceFile_HasTheSameDropdown()
    {
        var cut = OpenHuggingFace(HfFile());

        Entries(cut).Should().Equal(Models, OtherModels, AnotherFolder);
        Select(cut).GetAttribute("value").Should().Be("0");
        cut.FindAll(".dest-tick").Should().BeEmpty();

        Select(cut).Change("1");
        cut.WaitForAssertion(() => PathShown(cut).Should().Be(OtherModels + @"\text_encoders"), Patience);
        Go(cut).Click();

        cut.WaitForAssertion(() => _added.Should().Be(1), Patience);
        _hf.RequestCalls.Should().ContainSingle().Which.Target.Should().Be(TargetChoice.Below(OtherModels, false, false));
        _downloads.Added.Single().Single().TargetDirectory.Should().Be(OtherModels + @"\text_encoders");
    }

    [Fact]
    public void AModel_NeverShowsTheLoraFolderNote()
    {
        var cut = OpenModel();

        cut.FindAll(".dl-outside").Should().BeEmpty();
        cut.Markup.Should().NotContain("LoRA folders");
    }

    [Fact]
    public void AModel_FromTheLoraViewer_GoesToTheModelFolder_NotBesideTheLora()
    {
        _settings.Settings = _settings.Settings with { Imported = _settings.Settings.Imported with { BaseModelFolders = [new(Models, true, true)] } };
        var cut = Open(new DownloadAsk(null, FakeCivitaiOffers.ModelSample(), "LoRA Viewer") { Folder = Root + @"\Krea 2" });

        cut.Find(".dest .path").TextContent.Should().Be(Models + @"\checkpoints");
    }

    [Fact]
    public void Download_AsksForTheTickedFiles_WithTheKind()
    {
        var cut = OpenModel();
        File(cut, "ZImage fp8.safetensors").QuerySelector("input")!.Change(true);
        ChooseKind(cut, DownloadKind.DiffusionModel);

        Go(cut).Click();

        cut.WaitForAssertion(() => _added.Should().Be(2));
        var pick = _offers.Picks.Should().ContainSingle().Which;
        pick.VersionIds.Should().Equal(5002);
        pick.FileIds.Should().BeEquivalentTo([50021, 50022]);
        pick.Kind.Should().Be(DownloadKind.DiffusionModel);
        _offers.RequestCalls.Single().Should().Match<(ModelOffer Offer, IReadOnlyCollection<int> Versions, TargetChoice Target, string AskedBy)>(
            c => c.Target == TargetChoice.AsSet && c.AskedBy == "a link");
        _downloads.Added.Single().Should().OnlyContain(r => r.Kind == DownloadKind.DiffusionModel && r.TargetDirectory == Models + @"\diffusion_models");
    }

    private static ModelOffer OneFileModel(int id, string name, DownloadKind? proposed, string type = "Checkpoint", long size = 2L * 1024 * MB) =>
        new(id, name, "maker", type, null, false, null, null,
            [
                new VersionOffer(id * 10, "v1", "Flux.1 D", size, OfferState.Free, null, $"{name}.safetensors")
                {
                    Files = [new FileOffer(id * 100, $"{name}.safetensors", size, "", OfferState.Free, true) { ProposedKind = proposed }],
                    ProposedKind = proposed,
                },
            ],
            null, false)
        { IsModel = true, ProposedKind = proposed };

    [Fact]
    public void SeveralModels_ListThem_WithoutAKindSelect()
    {
        _settings.Settings = _settings.Settings with { Imported = _settings.Settings.Imported with { BaseModelFolders = [new(Models, true, true)] } };
        var cut = OpenSeveral(OneFileModel(1, "Big Checkpoint", DownloadKind.Checkpoint), OneFileModel(2, "Flux VAE", DownloadKind.Vae, "VAE", 300 * MB));

        cut.FindAll("h4").Select(h => h.TextContent).Should().Equal("2 models", "Goes to");
        cut.FindAll(".dl-kind").Should().BeEmpty();
        cut.FindAll(".dl-ver .vn").Select(e => e.TextContent.Trim()).Should().Equal("Big Checkpoint", "Flux VAE");
        cut.FindAll(".dl-ver input").Should().OnlyContain(i => i.HasAttribute("checked"));
        cut.Find(".dest .path").TextContent.Should().Be(Models + @"\kind");
        cut.Find(".dest .path em").TextContent.Should().Be("kind");
        Why(cut).Trim().Should().Be("Each kind has its own subfolder.");
        cut.FindAll(".dl-outside").Should().BeEmpty();
        Foot(cut).Should().Be("2 files · 2.3 GB · 1000.0 GB free on X:");
        Go(cut).TextContent.Should().Be("Download 2");

        Go(cut).Click();

        cut.WaitForAssertion(() => _added.Should().Be(2));
        _offers.Picks.Should().HaveCount(2).And.OnlyContain(p => p.FileIds == null && p.Kind == null);
        _downloads.Added.Single().Select(r => r.TargetDirectory).Should().Equal(Models + @"\checkpoints", Models + @"\vae");
    }

    [Fact]
    public void ARowWithoutAProposal_CannotBeTicked()
    {
        _settings.Settings = _settings.Settings with { Imported = _settings.Settings.Imported with { BaseModelFolders = [new(Models, true, true)] } };
        var cut = OpenSeveral(OneFileModel(1, "Big Checkpoint", DownloadKind.Checkpoint), OneFileModel(2, "Unknown", null));

        var row = cut.FindAll(".dl-ver")[1];
        row.QuerySelector("input")!.HasAttribute("disabled").Should().BeTrue();
        row.QuerySelector(".dl-ver-state")!.TextContent.Trim().Should().Be("Open it alone to choose its kind");
        Go(cut).TextContent.Should().Be("Download");
    }

    [Fact]
    public void AnUnsupportedType_SaysSo()
    {
        _offers.Answers[ModelLink] = new OfferAnswer(FakeCivitaiOffers.Sample(type: "TextualInversion"), OfferProblem.None, null);
        var cut = Render<DownloadDialog>(p => p.Add(d => d.Ask, new DownloadAsk(ModelLink, null, "a link")).Add(d => d.OnClose, () => { }));

        cut.WaitForAssertion(() => cut.Find(".dl-note").TextContent.Should().Be("This is a textual inversion. Studio does not download these yet."));
        cut.FindAll(".dlg-go").Should().BeEmpty();
    }

    // ---------- a Hugging Face file (#46) ----------

    private const string HfLink = "https://huggingface.co/Comfy-Org/z_image/blob/main/split_files/text_encoders/qwen_3_4b.safetensors";

    private IRenderedComponent<DownloadDialog> OpenHuggingFace(HuggingFaceAnswer answer, bool withModelFolder = true)
    {
        _settings.Settings = _settings.Settings with
        {
            Imported = _settings.Settings.Imported with { BaseModelFolders = withModelFolder ? ModelFolders : [] },
        };
        _hf.Answers[HfLink] = answer;
        var cut = Render<DownloadDialog>(p => p
            .Add(d => d.Ask, new DownloadAsk(HfLink, null, "a link"))
            .Add(d => d.OnClose, () => { _closed++; })
            .Add(d => d.OnAdded, n => { _added = n.Count; _leftOut = n.LeftOut; }));
        cut.WaitForAssertion(() => cut.FindAll(".lv-waiting").Should().BeEmpty());
        return cut;
    }

    private static HuggingFaceAnswer HfFile(DownloadKind? proposed = DownloadKind.TextEncoder, long? size = 8L * 1024 * 1024 * 1024) =>
        new(new HuggingFaceOffer(HuggingFaceLink.Parse(HfLink)!, size, null, proposed), HuggingFaceProblem.None, null);

    [Fact]
    public void AHuggingFaceFile_ShowsNameSizeKindAndFolder()
    {
        _hf.Gate = new TaskCompletionSource();
        var cut = Render<DownloadDialog>(p => p.Add(d => d.Ask, new DownloadAsk(HfLink, null, "a link")).Add(d => d.OnClose, () => { }));
        cut.Find(".lv-waiting").GetAttribute("aria-label").Should().Be("Asking Hugging Face…");
        _offers.Lookups.Should().BeEmpty("Civitai is not asked for a Hugging Face link");
        _hf.Gate.SetResult();
        _hf.Gate = null;

        var dialog = OpenHuggingFace(HfFile());

        dialog.Find(".dl-model .t").TextContent.Should().Be("qwen_3_4b.safetensors");
        dialog.Find(".dl-model .m").TextContent.Should().Be("Comfy-Org/z_image · Hugging Face · 8.0 GB");
        dialog.FindAll("h4").Select(h => h.TextContent).Should().Equal("Kind", "Goes to");
        dialog.Find(".dl-kind select").GetAttribute("value").Should().Be("TextEncoder");
        dialog.Find(".dest .path").TextContent.Should().Be(Models + @"\text_encoders");
        dialog.Find(".dest .path em").TextContent.Should().Be("text_encoders");
        dialog.FindAll(".dest .why").Should().BeEmpty();
        dialog.FindAll(".dest .text-button").Should().BeEmpty();
        Foot(dialog).Should().Be("1 file · 8.0 GB · 1000.0 GB free on X:");
        Go(dialog).TextContent.Should().Be("Download");
        dialog.FindAll(".dl-outside").Should().BeEmpty();

        // Without a size, and without a proposal.
        var bare = OpenHuggingFace(HfFile(proposed: null, size: null));
        bare.Find(".dl-model .m").TextContent.Should().Be("Comfy-Org/z_image · Hugging Face · Size not named");
        bare.Find(".dl-kind").TextContent.Should().Contain("Studio could not tell what kind of model this is.");
        Go(bare).HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void AGatedFile_SaysSo_AndOpensThePage()
    {
        var cut = OpenHuggingFace(new HuggingFaceAnswer(null, HuggingFaceProblem.NeedsAgreement, HuggingFaceOffers.NeedsAgreementText,
            "https://huggingface.co/black-forest-labs/FLUX.1-dev"));

        cut.Find(".dl-note").TextContent.Should().StartWith(
            "This model needs a Hugging Face account that has accepted its terms. Open its page, accept them, and add your Hugging Face key in Settings.");
        cut.FindAll(".dlg-go").Should().BeEmpty("nothing is queued");

        cut.FindAll(".dl-note .text-button").Single(b => b.TextContent == "Open on Hugging Face").Click();

        _shell.OpenedUrls.Should().Equal("https://huggingface.co/black-forest-labs/FLUX.1-dev");
        _downloads.Added.Should().BeEmpty();
    }

    [Fact]
    public void AnotherHuggingFaceProblem_HasNoPageButton()
    {
        var cut = OpenHuggingFace(new HuggingFaceAnswer(null, HuggingFaceProblem.NotFound, HuggingFaceOffers.NotFoundText));

        cut.Find(".dl-note").TextContent.Trim().Should().Be("Hugging Face has no file under this link.");
        cut.FindAll(".dl-note .text-button").Should().BeEmpty();
    }

    [Fact]
    public void Download_AddsOneRequest_OfTheChosenKind()
    {
        var cut = OpenHuggingFace(HfFile(proposed: DownloadKind.DiffusionModel));
        ChooseKind(cut, DownloadKind.TextEncoder);

        Go(cut).Click();

        cut.WaitForAssertion(() => _added.Should().Be(1));
        _hf.RequestCalls.Should().ContainSingle().Which.Should().Match<(HuggingFaceOffer Offer, DownloadKind Kind, TargetChoice Target, string AskedBy)>(
            c => c.Kind == DownloadKind.TextEncoder && c.Target == TargetChoice.AsSet && c.AskedBy == "a link");
        var request = _downloads.Added.Should().ContainSingle().Which.Should().ContainSingle().Subject;
        request.Kind.Should().Be(DownloadKind.TextEncoder);
        request.Auth.Should().Be(DownloadAuth.HuggingFace);
        request.TargetDirectory.Should().Be(Models + @"\text_encoders");
        _offers.RequestCalls.Should().BeEmpty();
    }

    [Fact]
    public void AHuggingFaceFile_WithoutAModelFolder_Explains()
    {
        _hf.ModelRoot = null;
        var cut = OpenHuggingFace(HfFile(), withModelFolder: false);

        cut.Find(".dest .why").TextContent.Trim().Should().Be("No model folder is set.");
        cut.FindAll(".dest-actions button").Select(b => b.TextContent).Should().Equal("Open Settings", "Choose a folder…");
        Go(cut).HasAttribute("disabled").Should().BeTrue();
    }

    // ---------- review round 1 of #46 (S8): a Hugging Face file the queue already has ----------

    private const string HfKey = "hf:comfy-org/z_image@main:split_files/text_encoders/qwen_3_4b.safetensors";

    private static DownloadJob HfJob(DownloadState state) =>
        FakeDownloads.Job(FakeDownloads.Request(title: "qwen_3_4b.safetensors", key: HfKey, auth: DownloadAuth.HuggingFace) with { Kind = DownloadKind.TextEncoder }, state);

    [Fact]
    public void AHuggingFaceFileAlreadyDownloaded_SaysSo_AndDownloadIsOff()
    {
        _downloads.Current = new DownloadsSnapshot([HfJob(DownloadState.Done)], false);

        var cut = OpenHuggingFace(HfFile());

        cut.Find(".dl-note").TextContent.Trim().Should().Be("This file is already downloaded.");
        Go(cut).HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void AHuggingFaceFileDownloading_SaysSo_AndFollowsTheQueue()
    {
        _downloads.Current = new DownloadsSnapshot([HfJob(DownloadState.Running)], false);
        var cut = OpenHuggingFace(HfFile());

        cut.Find(".dl-note").TextContent.Trim().Should().Be("This file is downloading.");
        Go(cut).HasAttribute("disabled").Should().BeTrue();

        _downloads.Current = new DownloadsSnapshot([HfJob(DownloadState.Done)], false);
        cut.InvokeAsync(_downloads.RaiseChanged);
        cut.WaitForAssertion(() => cut.Find(".dl-note").TextContent.Trim().Should().Be("This file is already downloaded."));

        // Removed from the list: it can be asked for again.
        _downloads.Current = DownloadsSnapshot.Empty;
        cut.InvokeAsync(_downloads.RaiseChanged);
        cut.WaitForAssertion(() => cut.FindAll(".dl-note").Should().BeEmpty());
        Go(cut).HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void AHuggingFaceFile_ThatFailedOrIsElsewhere_CanBeDownloaded()
    {
        _downloads.Current = new DownloadsSnapshot(
            [HfJob(DownloadState.Failed), FakeDownloads.Job(FakeDownloads.Request(key: "hf:other/repo@main:a.safetensors"), DownloadState.Done)], false);

        var cut = OpenHuggingFace(HfFile());

        cut.FindAll(".dl-note").Should().BeEmpty();
        Go(cut).HasAttribute("disabled").Should().BeFalse();
    }

    // ---------- review round 1 of #46: the other files of a version (B1) and a LoRA folder as the target (S1) ----------

    private static ModelOffer TwoFiles(OfferState primary, OfferState other, OfferState version) =>
        new(500, "ZImage Turbo", "maker", "Checkpoint", null, false, null, null,
            [
                new VersionOffer(5002, "v2", "ZImageTurbo", 12L * 1024 * MB, version, null, "ZImage fp16.safetensors")
                {
                    Files =
                    [
                        new FileOffer(50021, "ZImage fp16.safetensors", 12L * 1024 * MB, "fp16", primary, true) { ProposedKind = DownloadKind.Checkpoint },
                        new FileOffer(50022, "ZImage fp8.safetensors", 6L * 1024 * MB, "fp8", other, false) { ProposedKind = DownloadKind.Checkpoint },
                    ],
                    ProposedKind = DownloadKind.Checkpoint,
                },
            ],
            5002, false)
        { IsModel = true, ProposedKind = DownloadKind.Checkpoint };

    [Theory]
    [InlineData(OfferState.Installed, "Installed")]
    [InlineData(OfferState.InQueue, "Downloading")]
    public void APrimaryDownloadedOrDownloading_LeavesTheOtherFilesWithinReach(OfferState primary, string chip)
    {
        var cut = OpenModel(TwoFiles(primary, OfferState.Free, primary));

        Box(cut, "v2").HasAttribute("disabled").Should().BeFalse("a file of the version is free");
        Box(cut, "v2").HasAttribute("checked").Should().BeTrue("the linked version, with its first free file");
        File(cut, "ZImage fp16.safetensors").QuerySelector(".chip")!.TextContent.Should().Be(chip);
        File(cut, "ZImage fp16.safetensors").QuerySelector("input")!.HasAttribute("disabled").Should().BeTrue();
        File(cut, "ZImage fp8.safetensors").QuerySelector("input")!.HasAttribute("checked").Should().BeTrue();
        Foot(cut).Should().StartWith("1 file · 6.0 GB");
        Go(cut).HasAttribute("disabled").Should().BeFalse();

        Go(cut).Click();

        cut.WaitForAssertion(() => _added.Should().Be(1));
        _offers.Picks.Single().FileIds.Should().Equal(50022);
    }

    [Fact]
    public void AVersionWithoutAFreeFile_CannotBeTicked()
    {
        var cut = OpenModel(TwoFiles(OfferState.Installed, OfferState.InQueue, OfferState.Installed));

        Box(cut, "v2").HasAttribute("disabled").Should().BeTrue();
        Row(cut, "v2").QuerySelector(".chip")!.TextContent.Should().Be("Installed");
        Files(cut).Should().BeEmpty();
        Go(cut).HasAttribute("disabled").Should().BeTrue();
    }

    private const string LoraFolderNote = "This folder is inside one of your LoRA folders. Programs that read it may list the file as a LoRA.";

    [Theory]
    [InlineData(Root)]
    [InlineData(Root + @"\Models")]
    public void AModel_PickedIntoALoraFolder_GetsTheNote(string picked)
    {
        _shell.PickedFolder = picked;
        var cut = OpenModel();
        cut.FindAll(".dl-outside").Should().BeEmpty("the model folder is no LoRA folder");

        Select(cut).Change("other");

        cut.WaitForAssertion(() => cut.Find(".dest .dl-outside").TextContent.Should().Be(LoraFolderNote));
        Go(cut).HasAttribute("disabled").Should().BeFalse("it is allowed");
    }

    [Fact]
    public void AModel_PickedElsewhere_GetsNoNote()
    {
        _shell.PickedFolder = @"W:\Elsewhere";
        var cut = OpenModel();

        Select(cut).Change("other");

        cut.WaitForAssertion(() => cut.Find(".dest .path").TextContent.Should().Be(@"W:\Elsewhere"));
        cut.FindAll(".dl-outside").Should().BeEmpty();
    }

    [Fact]
    public void AModelFolderInsideALoraFolder_GetsTheNote_ForAModelAndAHuggingFaceFile()
    {
        _settings.Settings = _settings.Settings with
        {
            Imported = _settings.Settings.Imported with { BaseModelFolders = [new(Root + @"\All models", true, true)] },
        };
        _offers.Answers[ModelLink] = new OfferAnswer(FakeCivitaiOffers.ModelSample(), OfferProblem.None, null);
        var model = Open(new DownloadAsk(ModelLink, null, "a link"));

        model.Find(".dest .path").TextContent.Should().Be(Root + @"\All models\checkpoints");
        model.Find(".dest .dl-outside").TextContent.Should().Be(LoraFolderNote);

        _hf.Answers[HfLink] = HfFile();
        var file = Render<DownloadDialog>(p => p.Add(d => d.Ask, new DownloadAsk(HfLink, null, "a link")).Add(d => d.OnClose, () => { }));
        file.WaitForAssertion(() => file.Find(".dest .dl-outside").TextContent.Should().Be(LoraFolderNote));
    }

    // ---------- review round 2 of #46: refused files (SMALL 3) and an error nobody expected (BIG 1) ----------

    [Fact]
    public void RefusedModelFiles_AreNamedOnce_AndTheFreeOneIsAddedByTheSameClick()
    {
        _offers.RefusedFileIds.Add(50021);
        var cut = OpenModel();
        File(cut, "ZImage fp8.safetensors").QuerySelector("input")!.Change(true);
        Go(cut).TextContent.Should().Be("Download 2");

        Go(cut).Click();

        cut.WaitForAssertion(() => _added.Should().Be(1));
        _downloads.Added.Single().Select(r => r.Key).Should().Equal("civitai:file:50022");
        cut.FindAll(".dl-error").Select(e => e.TextContent).Should().Equal("ZImage Turbo v2 · ZImage fp16.safetensors is already downloaded.");
        File(cut, "ZImage fp16.safetensors").QuerySelector("input")!.HasAttribute("checked").Should().BeFalse("only the refused file is unticked");
        File(cut, "ZImage fp8.safetensors").QuerySelector("input")!.HasAttribute("checked").Should().BeTrue();
    }

    [Fact]
    public void APartlyRefusedClick_ReportsTheCountAndTheSentences()
    {
        // Review round 3 of #46 (F3): the layout closes the dialog, so what was left out travels with the count.
        _offers.RefusedFileIds.Add(50021);
        var cut = OpenModel();
        File(cut, "ZImage fp8.safetensors").QuerySelector("input")!.Change(true);

        Go(cut).Click();

        cut.WaitForAssertion(() => _added.Should().Be(1));
        _leftOut.Should().Equal("ZImage Turbo v2 · ZImage fp16.safetensors is already downloaded.");
    }

    [Fact]
    public void AClickWithNothingLeftOut_ReportsNoSentences()
    {
        var cut = OpenModel();

        Go(cut).Click();

        cut.WaitForAssertion(() => _added.Should().Be(1));
        _leftOut.Should().BeEmpty();
    }

    [Fact]
    public void AllModelFilesRefused_AddNothing_AndNameEachOnce()
    {
        _offers.RefusedFileIds.UnionWith([50021, 50022]);
        var cut = OpenModel();
        File(cut, "ZImage fp8.safetensors").QuerySelector("input")!.Change(true);

        Go(cut).Click();

        cut.WaitForAssertion(() => cut.Find(".dl-error").TextContent.Should().Be(
            "ZImage Turbo v2 · ZImage fp16.safetensors is already downloaded. ZImage Turbo v2 · ZImage fp8.safetensors is already downloaded."));
        _downloads.Added.Should().BeEmpty();
        _added.Should().BeNull();
    }

    [Theory]
    [InlineData("model")]
    [InlineData("lora")]
    public void AnErrorNobodyExpected_OnDownload_IsSaid_NotThrown(string what)
    {
        _offers.RequestError = new NullReferenceException("Something nobody expected.");
        var cut = what == "model" ? OpenModel() : Open();

        var click = () => Go(cut).Click();

        click.Should().NotThrow();
        cut.WaitForAssertion(() => cut.Find(".dl-error").TextContent.Should().Be("The downloads could not be added: Something nobody expected."));
        _added.Should().BeNull();
    }

    private sealed class FakeFreeSpace : IFreeSpace
    {
        public long? Free { get; set; } = 1000L * 1024 * MB;

        /// <summary>The folder last asked for.</summary>
        public string? Asked { get; private set; }

        public long? FreeBytes(string folder)
        {
            Asked = folder;
            return Free;
        }
    }
}
