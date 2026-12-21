using System.Text.Json;
using Bunit;
using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Downloads;
using DiffusionNexus.Studio.Downloads.Civitai;
using DiffusionNexus.Studio.Electron.Components.Downloads;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Downloads;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Downloads;

/// <summary>
/// #54 (review round 5 of #46): "Kind" in the dialog, on the real offers, for a page with versions of two families and for
/// a version with files of two kinds. It starts at the proposal the ticked files share, else at "Choose what it is…"; it
/// follows the ticks until the user picks a kind. From the reviewer's scratch tests, turned around.
/// </summary>
public sealed class DownloadDialogModelKindTests : BunitContext
{
    private const string Models = @"X:\Fixture\Models";
    private const string PageLink = "https://civitai.com/models/900/mixed";
    private const string OlderLink = "https://civitai.com/models/900/mixed?modelVersionId=9001";

    private readonly FakeDownloads _downloads = new();
    private readonly FakeStudioSettingsStore _settings = new();
    private readonly Mock<ILoraLibrary> _library = new();
    private readonly Mock<ICivitaiClient> _civitai = new();
    private readonly CivitaiOffers _offers;

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public DownloadDialogModelKindTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _settings.Settings = new StudioSettings(UpdateChannel.Stable,
            Imported: ImportedSettings.None with { LoraFolders = [new(@"X:\Fixture\Loras", true)], BaseModelFolders = [new(Models, true, true)] });
        _library.Setup(l => l.GetInstalledAsync(It.IsAny<CancellationToken>())).ReturnsAsync(InstalledLoras.None);

        _offers = new CivitaiOffers(_civitai.Object, _library.Object, _downloads, _settings, new Mock<IApiKeys>().Object);
        Services.AddSingleton<ICivitaiOffers>(_offers);
        Services.AddSingleton<DiffusionNexus.Studio.Downloads.HuggingFace.IHuggingFaceOffers>(new FakeHuggingFaceOffers());
        Services.AddSingleton<IDownloads>(_downloads);
        Services.AddSingleton<IContentModeService>(new FakeContentModeService { Mode = ContentMode.Nsfw });
        Services.AddSingleton<IDesktopShell>(new FakeDesktopShell());
        Services.AddSingleton<IStudioSettingsStore>(_settings);
        Services.AddSingleton<IFreeSpace>(new Space());
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    private sealed class Space : IFreeSpace
    {
        public long? FreeBytes(string folder) => long.MaxValue / 4;
    }

    /// <summary>A checkpoint page with a newest version "v2" and an older one "v1" of another base model, one file each.</summary>
    private static CivitaiModel Mixed(string newestBase, string newestFile, string olderBase, string olderFile) =>
        JsonSerializer.Deserialize<CivitaiModel>($$"""
            {"id":900,"name":"Mixed","type":"Checkpoint","nsfw":false,"creator":{"username":"m"},"tags":[],"modelVersions":[
              {"id":9002,"name":"v2","baseModel":"{{newestBase}}","publishedAt":"2026-11-01T00:00:00Z","files":[
                {"id":90021,"sizeKB":6000000,"name":"{{newestFile}}","type":"Model","primary":true,"downloadUrl":"https://civitai.com/api/download/models/9002"}],"images":[]},
              {"id":9001,"name":"v1","baseModel":"{{olderBase}}","publishedAt":"2026-10-01T00:00:00Z","files":[
                {"id":90011,"sizeKB":11000000,"name":"{{olderFile}}","type":"Model","primary":true,"downloadUrl":"https://civitai.com/api/download/models/9001"}],"images":[]}]}
            """, Json)!;

    private static CivitaiModel SdxlNewestFluxOlder => Mixed("SDXL 1.0", "newXL.safetensors", "Flux.1 D", "fluxDev_fp8.safetensors");

    private static CivitaiModel FluxGgufNewestSdxlOlder => Mixed("Flux.1 D", "flux-Q8_0.gguf", "SDXL 1.0", "oldXL.safetensors");

    private void Page(CivitaiModel model) =>
        _civitai.Setup(c => c.GetModelAsync(900, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => model);

    private IRenderedComponent<DownloadDialog> Open(DownloadAsk ask)
    {
        var cut = Render<DownloadDialog>(p => p
            .Add(d => d.Ask, ask)
            .Add(d => d.OnClose, () => { })
            .Add(d => d.OnAdded, _ => { }));
        cut.WaitForAssertion(() => cut.FindAll(".dl-ver").Should().NotBeEmpty());
        return cut;
    }

    private static AngleSharp.Dom.IElement Box(IRenderedComponent<DownloadDialog> cut, string version) =>
        cut.FindAll(".dl-ver").Single(r => r.QuerySelector(".vn")!.TextContent.Trim() == version).QuerySelector("input")!;

    private static AngleSharp.Dom.IElement FileBox(IRenderedComponent<DownloadDialog> cut, string name) =>
        cut.FindAll(".dl-file").Single(r => r.QuerySelector(".vn")!.TextContent.Trim() == name).QuerySelector("input")!;

    private static string Kind(IRenderedComponent<DownloadDialog> cut) => cut.Find(".dl-kind select").GetAttribute("value") ?? "";

    private static bool SaysItCouldNotTell(IRenderedComponent<DownloadDialog> cut) =>
        cut.Find(".dl-kind").TextContent.Contains("Studio could not tell what kind of model this is.", StringComparison.Ordinal);

    private static bool DownloadIsOff(IRenderedComponent<DownloadDialog> cut) => cut.Find(".dlg-go").HasAttribute("disabled");

    private static void ChooseKind(IRenderedComponent<DownloadDialog> cut, DownloadKind kind) => cut.Find(".dl-kind select").Change(kind.ToString());

    // ---- point 1: an older version of another family ----

    [Fact]
    public void TheLoraViewersDownload_OfAnOlderFluxVersion_OnAnSdxlPage_AsksForTheKind()
    {
        // As LoraCivitaiVersions does: the page's offer with the row's version linked.
        var offer = _offers.OfferFor(SdxlNewestFluxOlder, InstalledLoras.None) with { LinkedVersionId = 9001 };

        var cut = Open(new DownloadAsk(null, offer, "LoRA Viewer"));

        Box(cut, "v1").HasAttribute("checked").Should().BeTrue("the linked Flux version is ticked");
        Box(cut, "v2").HasAttribute("checked").Should().BeFalse();
        Kind(cut).Should().BeEmpty("a Flux.1 D version proposes nothing on its own");
        cut.Find(".dl-kind select option").TextContent.Should().Be("Choose what it is…");
        SaysItCouldNotTell(cut).Should().BeTrue();
        DownloadIsOff(cut).Should().BeTrue();

        ChooseKind(cut, DownloadKind.DiffusionModel);
        cut.Find(".dlg-go").Click();

        cut.WaitForAssertion(() => _downloads.Added.Should().ContainSingle());
        var request = _downloads.Added.Single().Single();
        (request.FileName, request.Kind, request.TargetDirectory).Should().Be(("fluxDev_fp8.safetensors", DownloadKind.DiffusionModel, Models + @"\diffusion_models"));
    }

    [Fact]
    public void APastedLink_ToAnOlderFluxVersion_OnAnSdxlPage_AsksForTheKind()
    {
        Page(SdxlNewestFluxOlder);

        var cut = Open(new DownloadAsk(OlderLink, null, "a link"));

        Box(cut, "v1").HasAttribute("checked").Should().BeTrue();
        Kind(cut).Should().BeEmpty();
        SaysItCouldNotTell(cut).Should().BeTrue();
        DownloadIsOff(cut).Should().BeTrue("one click must never put a diffusion model into checkpoints");
    }

    [Fact]
    public void APastedLink_ToAnOlderSdxlVersion_OnAFluxGgufPage_ProposesCheckpoint()
    {
        Page(FluxGgufNewestSdxlOlder);

        var cut = Open(new DownloadAsk(OlderLink, null, "a link"));

        Box(cut, "v1").HasAttribute("checked").Should().BeTrue();
        Kind(cut).Should().Be("Checkpoint");
        SaysItCouldNotTell(cut).Should().BeFalse();
        DownloadIsOff(cut).Should().BeFalse();

        cut.Find(".dlg-go").Click();

        cut.WaitForAssertion(() => _downloads.Added.Should().ContainSingle());
        var request = _downloads.Added.Single().Single();
        (request.FileName, request.Kind, request.TargetDirectory).Should().Be(("oldXL.safetensors", DownloadKind.Checkpoint, Models + @"\checkpoints"));
    }

    [Fact]
    public void TickingBothVersions_OfDifferentKinds_AsksForAChoice_AndTheKindFollowsTheTicks()
    {
        Page(FluxGgufNewestSdxlOlder);
        var cut = Open(new DownloadAsk(PageLink, null, "a link"));
        Kind(cut).Should().Be("DiffusionModel", "the newest version is ticked");

        Box(cut, "v1").Change(true);

        Kind(cut).Should().BeEmpty("the ticked versions' proposals differ");
        DifferentKindsLine(cut).Should().Be(DifferentKinds("Checkpoint, Diffusion model"));
        SaysItCouldNotTell(cut).Should().BeFalse("the line says which kinds differ instead");
        DownloadIsOff(cut).Should().BeTrue();

        Box(cut, "v2").Change(false);

        Kind(cut).Should().Be("Checkpoint", "the kind follows the ticks while the user has not picked one");
        DifferentKindsLine(cut).Should().BeNull();
        DownloadIsOff(cut).Should().BeFalse();

        // The user's pick holds until a file of another proposal is ticked (review round 1 of #54: it held for good, and the
        // Flux GGUF went into vae with it). Then the ticks decide again.
        ChooseKind(cut, DownloadKind.Vae);
        Box(cut, "v2").Change(true);

        Kind(cut).Should().BeEmpty("v2's own proposal is a diffusion model, not the VAE chosen for v1");
        DifferentKindsLine(cut).Should().Be(DifferentKinds("Checkpoint, Diffusion model"));
        DownloadIsOff(cut).Should().BeTrue();

        // A choice made now is the user's informed one and holds for all ticked files.
        ChooseKind(cut, DownloadKind.Vae);

        Kind(cut).Should().Be("Vae");
        DifferentKindsLine(cut).Should().BeNull();
        DownloadIsOff(cut).Should().BeFalse();
        cut.Find(".dlg-go").Click();

        cut.WaitForAssertion(() => _downloads.Added.Should().ContainSingle());
        _downloads.Added.Single().Should().HaveCount(2).And.OnlyContain(r => r.Kind == DownloadKind.Vae && r.TargetDirectory == Models + @"\vae");
    }

    // ---- review round 1 of #54 (F4): a kind chosen by hand never applies silently to a file of another kind ----

    private static string DifferentKinds(string kinds) =>
        $"The ticked files are of different kinds ({kinds}). Tick one kind at a time, or choose one kind for all.";

    private static string? DifferentKindsLine(IRenderedComponent<DownloadDialog> cut) =>
        cut.FindAll(".dl-kind .why").Select(w => w.TextContent.Trim()).FirstOrDefault(t => t.StartsWith("The ticked files", StringComparison.Ordinal));

    [Fact]
    public void AKindChosenForAnOlderFluxVersion_IsDropped_WhenTheSdxlVersionIsTicked()
    {
        // The reviewer's path: the pasted link of the older Flux version, "Diffusion model" chosen for it, then the SDXL
        // version ticked too. The SDXL checkpoint went to diffusion_models.
        Page(SdxlNewestFluxOlder);
        var cut = Open(new DownloadAsk(OlderLink, null, "a link"));

        ChooseKind(cut, DownloadKind.DiffusionModel);
        DownloadIsOff(cut).Should().BeFalse();
        Box(cut, "v2").Change(true);

        Kind(cut).Should().BeEmpty("the SDXL version has its own proposal; the choice was made for the Flux one");
        SaysItCouldNotTell(cut).Should().BeTrue("the Flux version proposes nothing, so the kinds do not differ: one is not known");
        DifferentKindsLine(cut).Should().BeNull();
        DownloadIsOff(cut).Should().BeTrue();

        Box(cut, "v1").Change(false);

        Kind(cut).Should().Be("Checkpoint");
        cut.Find(".dlg-go").Click();

        cut.WaitForAssertion(() => _downloads.Added.Should().ContainSingle());
        var request = _downloads.Added.Single().Single();
        (request.FileName, request.TargetDirectory).Should().Be(("newXL.safetensors", Models + @"\checkpoints"));
    }

    /// <summary>
    /// An SDXL version with its checkpoint (the primary), its pruned checkpoint, its UNet alone (type Other: no proposal) and
    /// a GGUF (a diffusion model).
    /// </summary>
    private static readonly CivitaiModel FourFiles = JsonSerializer.Deserialize<CivitaiModel>("""
        {"id":900,"name":"Four Files","type":"Checkpoint","nsfw":false,"creator":{"username":"m"},"tags":[],"modelVersions":[
          {"id":9002,"name":"v2","baseModel":"SDXL 1.0","publishedAt":"2026-11-01T00:00:00Z","files":[
            {"id":90021,"sizeKB":6000000,"name":"four.safetensors","type":"Model","primary":true,"downloadUrl":"https://civitai.com/api/download/models/9002"},
            {"id":90022,"sizeKB":2000000,"name":"four-pruned.safetensors","type":"Pruned Model","downloadUrl":"https://civitai.com/api/download/models/9002?type=Pruned%20Model"},
            {"id":90023,"sizeKB":5000000,"name":"four_unet.safetensors","type":"Other","downloadUrl":"https://civitai.com/api/download/models/9002?type=Other"},
            {"id":90024,"sizeKB":3000000,"name":"four-Q8_0.gguf","type":"Diffusion Model","downloadUrl":"https://civitai.com/api/download/models/9002?type=Diffusion%20Model"}],"images":[]}]}
        """, Json)!;

    [Fact]
    public void AKindChosenByHand_SurvivesATickOfTheSameProposal_AndIsDroppedByOneWithNone()
    {
        Page(FourFiles);
        var cut = Open(new DownloadAsk(PageLink, null, "a link"));
        Kind(cut).Should().Be("Checkpoint");

        ChooseKind(cut, DownloadKind.Checkpoint);
        FileBox(cut, "four-pruned.safetensors").Change(true);

        Kind(cut).Should().Be("Checkpoint", "the pick holds for a file of the same proposal");
        DownloadIsOff(cut).Should().BeFalse();

        // Review round 2 of #54: the pick was made before this file was ticked, and nothing says what it is.
        FileBox(cut, "four_unet.safetensors").Change(true);

        Kind(cut).Should().BeEmpty("a file without a proposal was ticked after the pick");
        DifferentKindsLine(cut).Should().BeNull("only one proposal is among the ticked files");
        SaysItCouldNotTell(cut).Should().BeTrue();
        DownloadIsOff(cut).Should().BeTrue();

        // A pick made now is for all that is ticked, and unticking does not take it back.
        ChooseKind(cut, DownloadKind.Checkpoint);
        FileBox(cut, "four-pruned.safetensors").Change(false);

        Kind(cut).Should().Be("Checkpoint", "the pick was made with the UNet ticked; unticking changes nothing");
        DownloadIsOff(cut).Should().BeFalse();

        FileBox(cut, "four-Q8_0.gguf").Change(true);

        Kind(cut).Should().BeEmpty("a diffusion model was ticked after the pick");
        DifferentKindsLine(cut).Should().Be(DifferentKinds("Checkpoint, Diffusion model"));
        DownloadIsOff(cut).Should().BeTrue();

        FileBox(cut, "four-Q8_0.gguf").Change(false);

        DifferentKindsLine(cut).Should().BeNull("one kind is left");
        Kind(cut).Should().BeEmpty("the UNet alone proposes nothing, and the pick was dropped");
        SaysItCouldNotTell(cut).Should().BeTrue();
        DownloadIsOff(cut).Should().BeTrue();
    }

    [Fact]
    public void WithoutAPick_FilesWithoutAProposal_NeverCountAsDifferent()
    {
        Page(FourFiles);
        var cut = Open(new DownloadAsk(PageLink, null, "a link"));

        FileBox(cut, "four_unet.safetensors").Change(true);

        Kind(cut).Should().BeEmpty();
        DifferentKindsLine(cut).Should().BeNull();
        SaysItCouldNotTell(cut).Should().BeTrue();

        FileBox(cut, "four-Q8_0.gguf").Change(true);

        DifferentKindsLine(cut).Should().Be(DifferentKinds("Checkpoint, Diffusion model"));
        SaysItCouldNotTell(cut).Should().BeFalse();
    }

    [Fact]
    public void TheDialog_OpensAtTheLinkedVersionsOwnProposal_WhenNothingCanBeTicked()
    {
        // The linked SDXL version's one file is downloaded already: nothing is ticked, and "Kind" shows the version's own
        // proposal, never the newest version's (a Flux GGUF: Diffusion model).
        _downloads.Current = DownloadsSnapshot.Empty with
        {
            Jobs = [FakeDownloads.Job(FakeDownloads.Request(key: "civitai:file:90011"), DownloadState.Done)],
        };
        Page(FluxGgufNewestSdxlOlder);

        var cut = Open(new DownloadAsk(OlderLink, null, "a link"));

        Box(cut, "v1").HasAttribute("checked").Should().BeFalse();
        Kind(cut).Should().Be("Checkpoint");
        DownloadIsOff(cut).Should().BeTrue("nothing is ticked");
    }

    // ---- review round 1 of #54 (F1): a Checkpoint page's UNet alone, typed Other ----

    private static readonly CivitaiModel Unholy = JsonSerializer.Deserialize<CivitaiModel>("""
        {"id":1307857,"name":"Unholy Desire Mix - Sinister Aesthetic (Illustrious)","type":"Checkpoint","nsfw":false,"creator":{"username":"u"},"tags":[],"modelVersions":[
          {"id":3345155,"name":"V5","baseModel":"Illustrious","publishedAt":"2026-09-21T14:45:31Z","files":[
            {"id":3232557,"sizeKB":3469600.17,"name":"UnholyDesireMixSinisterAesthetic_V5_Illustrious_FP8.safetensors","type":"Model","primary":true,"downloadUrl":"https://civitai.com/api/download/models/3345155"},
            {"id":3232592,"sizeKB":2672294.97,"name":"UnholyDesireMixSinisterAesthetic_V5_Illustrious_Q8.gguf","type":"Diffusion Model","downloadUrl":"https://civitai.com/api/download/models/3345155?type=Diffusion%20Model&format=GGUF"},
            {"id":3232149,"sizeKB":1597193.78,"name":"UnholyDesireMixSinisterAesthetic_V5_Illustrious_clips.safetensors","type":"Other","downloadUrl":"https://civitai.com/api/download/models/3345155?type=Other&format=SafeTensor&fp=fp16"},
            {"id":3232128,"sizeKB":163413.54,"name":"UnholyDesireMixSinisterAesthetic_V5_Illustrious_vae.safetensors","type":"VAE","downloadUrl":"https://civitai.com/api/download/models/3345155?type=VAE&format=SafeTensor&fp=fp16"},
            {"id":3232168,"sizeKB":2507535.93,"name":"UnholyDesireMixSinisterAesthetic_V5_Illustrious_FP8_unet.safetensors","type":"Other","downloadUrl":"https://civitai.com/api/download/models/3345155?type=Other&format=SafeTensor&fp=fp8"},
            {"id":3232187,"sizeKB":5014818.80,"name":"UnholyDesireMixSinisterAesthetic_V5_Illustrious_unet.safetensors","type":"Other","downloadUrl":"https://civitai.com/api/download/models/3345155?type=Other&format=SafeTensor&fp=fp16"}],"images":[]}]}
        """, Json)!;

    [Fact]
    public void TheUnetOfAnIllustriousVersion_TickedAlone_AsksForTheKind()
    {
        // Civitai 1307857 / 3345155, the real files: the UNet alone (type Other) was proposed as Checkpoint with Download on.
        _civitai.Setup(c => c.GetModelAsync(1307857, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => Unholy);
        var cut = Open(new DownloadAsk("https://civitai.com/models/1307857?modelVersionId=3345155", null, "a link"));

        cut.FindAll(".dl-file .vn").Select(f => f.TextContent.Trim()).Should().NotContain(
            "UnholyDesireMixSinisterAesthetic_V5_Illustrious_vae.safetensors", "a Checkpoint page lists no VAE");

        FileBox(cut, "UnholyDesireMixSinisterAesthetic_V5_Illustrious_unet.safetensors").Change(true);
        FileBox(cut, "UnholyDesireMixSinisterAesthetic_V5_Illustrious_FP8.safetensors").Change(false);

        Kind(cut).Should().BeEmpty();
        SaysItCouldNotTell(cut).Should().BeTrue();
        DownloadIsOff(cut).Should().BeTrue("a UNet alone is no checkpoint; Download waits for a kind");

        ChooseKind(cut, DownloadKind.DiffusionModel);
        cut.Find(".dlg-go").Click();

        cut.WaitForAssertion(() => _downloads.Added.Should().ContainSingle());
        var request = _downloads.Added.Single().Single();
        (request.FileName, request.TargetDirectory).Should().Be(("UnholyDesireMixSinisterAesthetic_V5_Illustrious_unet.safetensors", Models + @"\diffusion_models"));
    }

    [Fact]
    public void AKindChosenForTheUnet_DoesNotGoWithTheClipsTickedAfterIt()
    {
        // Review round 2 of #54, the same real files: "Diffusion model" was chosen for the UNet; the CLIPs (type Other, no
        // proposal) ticked afterwards went to diffusion_models with it, Download on and no word.
        _civitai.Setup(c => c.GetModelAsync(1307857, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => Unholy);
        var cut = Open(new DownloadAsk("https://civitai.com/models/1307857?modelVersionId=3345155", null, "a link"));
        FileBox(cut, "UnholyDesireMixSinisterAesthetic_V5_Illustrious_unet.safetensors").Change(true);
        FileBox(cut, "UnholyDesireMixSinisterAesthetic_V5_Illustrious_FP8.safetensors").Change(false);
        ChooseKind(cut, DownloadKind.DiffusionModel);
        DownloadIsOff(cut).Should().BeFalse();

        FileBox(cut, "UnholyDesireMixSinisterAesthetic_V5_Illustrious_clips.safetensors").Change(true);

        Kind(cut).Should().BeEmpty("the CLIPs were not in view when the kind was chosen");
        SaysItCouldNotTell(cut).Should().BeTrue();
        DownloadIsOff(cut).Should().BeTrue();
        _downloads.Added.Should().BeEmpty();
    }

    // ---- point 2: files of two kinds in one version ----

    private static readonly CivitaiModel SafetensorsAndGguf = JsonSerializer.Deserialize<CivitaiModel>("""
        {"id":900,"name":"Two Files","type":"Checkpoint","nsfw":false,"creator":{"username":"m"},"tags":[],"modelVersions":[
          {"id":9002,"name":"v2","baseModel":"SDXL 1.0","publishedAt":"2026-11-01T00:00:00Z","files":[
            {"id":90021,"sizeKB":6000000,"name":"twoFiles.safetensors","type":"Model","primary":true,"downloadUrl":"https://civitai.com/api/download/models/9002"},
            {"id":90022,"sizeKB":3000000,"name":"twoFiles-Q8_0.gguf","type":"Model","downloadUrl":"https://civitai.com/api/download/models/9002?type=Model&format=GGUF"},
            {"id":90023,"sizeKB":330000,"name":"twoFiles.vae.pt","type":"VAE","downloadUrl":"https://civitai.com/api/download/models/9002?type=VAE"}],"images":[]}]}
        """, Json)!;

    [Fact]
    public void TickedFilesWithDifferentProposals_AskForAChoice()
    {
        Page(SafetensorsAndGguf);
        var cut = Open(new DownloadAsk(PageLink, null, "a link"));

        cut.FindAll(".dl-file .vn").Select(f => f.TextContent.Trim()).Should().Equal(
            ["twoFiles.safetensors", "twoFiles-Q8_0.gguf"], "the version's VAE file is not the checkpoint");
        Kind(cut).Should().Be("Checkpoint");

        FileBox(cut, "twoFiles-Q8_0.gguf").Change(true);

        Kind(cut).Should().BeEmpty("a GGUF beside the checkpoint is a diffusion model");
        DifferentKindsLine(cut).Should().Be(DifferentKinds("Checkpoint, Diffusion model"));
        DownloadIsOff(cut).Should().BeTrue();

        FileBox(cut, "twoFiles.safetensors").Change(false);

        Kind(cut).Should().Be("DiffusionModel");
        cut.Find(".dlg-go").Click();

        cut.WaitForAssertion(() => _downloads.Added.Should().ContainSingle());
        var request = _downloads.Added.Single().Single();
        (request.FileName, request.TargetDirectory).Should().Be(("twoFiles-Q8_0.gguf", Models + @"\diffusion_models"));
    }
}
