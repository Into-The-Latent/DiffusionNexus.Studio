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
        SaysItCouldNotTell(cut).Should().BeTrue();
        DownloadIsOff(cut).Should().BeTrue();

        Box(cut, "v2").Change(false);

        Kind(cut).Should().Be("Checkpoint", "the kind follows the ticks while the user has not picked one");
        DownloadIsOff(cut).Should().BeFalse();

        // From the user's pick on, the kind is the user's.
        ChooseKind(cut, DownloadKind.Vae);
        Box(cut, "v2").Change(true);

        Kind(cut).Should().Be("Vae");
        DownloadIsOff(cut).Should().BeFalse();
        cut.Find(".dlg-go").Click();

        cut.WaitForAssertion(() => _downloads.Added.Should().ContainSingle());
        _downloads.Added.Single().Should().HaveCount(2).And.OnlyContain(r => r.Kind == DownloadKind.Vae && r.TargetDirectory == Models + @"\vae");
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
        DownloadIsOff(cut).Should().BeTrue();

        FileBox(cut, "twoFiles.safetensors").Change(false);

        Kind(cut).Should().Be("DiffusionModel");
        cut.Find(".dlg-go").Click();

        cut.WaitForAssertion(() => _downloads.Added.Should().ContainSingle());
        var request = _downloads.Added.Single().Single();
        (request.FileName, request.TargetDirectory).Should().Be(("twoFiles-Q8_0.gguf", Models + @"\diffusion_models"));
    }
}
