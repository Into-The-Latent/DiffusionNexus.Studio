using System.Text.Json;
using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Downloads.Civitai;
using DiffusionNexus.Studio.Downloads.Tests.Support;
using FluentAssertions;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests.Civitai;

/// <summary>
/// #54 (review round 5 of #46): the kind of each version and of each file. A page can hold versions of two families
/// (STOIQO NewReality, PixelWave: SDXL and Flux on one page), and a version can ship more than its model file.
/// </summary>
public sealed class CivitaiOffersModelKindTests
{
    private const string Models = @"X:\Fixture\Models";
    private const int PageId = 900, Newest = 9002, Older = 9001, NewestFile = 90021, OlderFile = 90011;
    private const string OlderLink = "https://civitai.com/models/900/mixed?modelVersionId=9001";

    private readonly Mock<ICivitaiClient> _civitai = new();
    private readonly Mock<ILoraLibrary> _library = new();
    private readonly Mock<IDownloads> _downloads = new();

    private readonly StudioSettings _settings = new(
        UpdateChannel.Stable,
        Imported: ImportedSettings.None with { LoraFolders = [new(@"X:\Fixture\Loras", true)], BaseModelFolders = [new(Models, true, true)] });

    public CivitaiOffersModelKindTests()
    {
        _library.Setup(l => l.GetInstalledAsync(It.IsAny<CancellationToken>())).ReturnsAsync(InstalledLoras.None);
        _downloads.SetupGet(d => d.Current).Returns(DownloadsSnapshot.Empty);
    }

    private CivitaiOffers Offers()
    {
        var settings = new Mock<IStudioSettingsStore>();
        settings.Setup(s => s.LoadAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => new SettingsLoad(_settings, false));
        return new CivitaiOffers(_civitai.Object, _library.Object, _downloads.Object, settings.Object, new FakeKeys());
    }

    /// <summary>A page with two versions of different base models, each with one model file.</summary>
    internal static CivitaiModel Mixed(string newestBase, string newestFile, string olderBase, string olderFile) =>
        JsonSerializer.Deserialize<CivitaiModel>($$"""
            {"id":{{PageId}},"name":"Mixed","type":"Checkpoint","nsfw":false,"creator":{"username":"m"},"tags":[],"modelVersions":[
              {"id":{{Newest}},"name":"newest","baseModel":"{{newestBase}}","publishedAt":"2026-11-01T00:00:00Z","files":[
                {"id":{{NewestFile}},"sizeKB":6000000,"name":"{{newestFile}}","type":"Model","primary":true,"downloadUrl":"https://civitai.com/api/download/models/{{Newest}}"}],"images":[]},
              {"id":{{Older}},"name":"older","baseModel":"{{olderBase}}","publishedAt":"2026-10-01T00:00:00Z","files":[
                {"id":{{OlderFile}},"sizeKB":11000000,"name":"{{olderFile}}","type":"Model","primary":true,"downloadUrl":"https://civitai.com/api/download/models/{{Older}}"}],"images":[]}]}
            """)!;

    private void Page(CivitaiModel model) =>
        _civitai.Setup(c => c.GetModelAsync(PageId, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => model);

    // ---- point 1: a kind per version ----

    [Fact]
    public async Task ALinkToAnOlderFluxVersion_OnAnSdxlPage_ProposesNothing_AndIsRefusedWithoutAKind()
    {
        Page(Mixed("SDXL 1.0", "newXL.safetensors", "Flux.1 D", "fluxDev_fp8.safetensors"));

        var offer = (await Offers().FindAsync(OlderLink)).Offer!;

        offer.LinkedVersionId.Should().Be(Older);
        offer.ProposedKind.Should().Be(DownloadKind.Checkpoint, "the page's proposal stays its newest version's (cards, the dialog of several)");
        offer.Versions.Single(v => v.VersionId == Older).ProposedKind.Should().BeNull("a Flux.1 D \"Checkpoint\" is mostly the diffusion model alone");

        var act = () => Offers().RequestsAsync([new OfferPick(offer, [Older])], null, false, "a link");
        var refused = (await act.Should().ThrowAsync<OfferRefusedException>()).Which;
        (refused.Problem, refused.Message).Should().Be((OfferProblem.NotALora, "Choose what kind of model this is."));

        var chosen = await Offers().RequestsAsync([new OfferPick(offer, [Older]) { Kind = DownloadKind.DiffusionModel }], null, false, "a link");
        chosen.Requests.Single().TargetDirectory.Should().Be(Path.Combine(Models, "diffusion_models"));
    }

    [Fact]
    public async Task ALinkToAnOlderSdxlVersion_OnAFluxGgufPage_ProposesCheckpoint()
    {
        Page(Mixed("Flux.1 D", "flux-Q8_0.gguf", "SDXL 1.0", "oldXL.safetensors"));

        var offer = (await Offers().FindAsync(OlderLink)).Offer!;

        offer.ProposedKind.Should().Be(DownloadKind.DiffusionModel, "the newest version's file is a GGUF");
        offer.Versions.Single(v => v.VersionId == Older).ProposedKind.Should().Be(DownloadKind.Checkpoint);

        var request = (await Offers().RequestsAsync([new OfferPick(offer, [Older])], null, false, "a link")).Requests.Single();
        (request.FileName, request.Kind, request.TargetDirectory).Should().Be(("oldXL.safetensors", DownloadKind.Checkpoint, Path.Combine(Models, "checkpoints")));
    }

    [Fact]
    public async Task BothVersionsAskedFor_WithoutAKind_EachGoesWhereItsOwnProposalSays()
    {
        Page(Mixed("Flux.1 D", "flux-Q8_0.gguf", "SDXL 1.0", "oldXL.safetensors"));
        var offer = (await Offers().FindAsync(PageId)).Offer!;

        var requests = (await Offers().RequestsAsync([new OfferPick(offer, [Newest, Older])], null, false, "a link")).Requests;

        requests.Select(r => (r.FileName, r.Kind, r.TargetDirectory)).Should().Equal(
            ("flux-Q8_0.gguf", DownloadKind.DiffusionModel, Path.Combine(Models, "diffusion_models")),
            ("oldXL.safetensors", DownloadKind.Checkpoint, Path.Combine(Models, "checkpoints")));

        // A version without a proposal among them refuses the whole call: nothing is guessed.
        Page(Mixed("SDXL 1.0", "newXL.safetensors", "Flux.1 D", "fluxDev_fp8.safetensors"));
        var mixed = (await Offers().FindAsync(PageId)).Offer!;
        var act = () => Offers().RequestsAsync([new OfferPick(mixed, [Newest, Older])], null, false, "a link");
        (await act.Should().ThrowAsync<OfferRefusedException>()).Which.Message.Should().Be("Choose what kind of model this is.");
    }

    [Theory]
    [InlineData("SDXL 1.0", "newXL.safetensors", "Flux.1 D", "fluxDev_fp8.safetensors", DownloadKind.Checkpoint, "checkpoints")]
    [InlineData("Flux.1 D", "flux-Q8_0.gguf", "SDXL 1.0", "oldXL.safetensors", DownloadKind.DiffusionModel, "diffusion_models")]
    public async Task TheNewestVersion_AskedForAlone_TakesItsOwnKind(
        string newestBase, string newestFile, string olderBase, string olderFile, DownloadKind kind, string subfolder)
    {
        // Browse's one click and the dialog of several ask for the newest version without a kind.
        Page(Mixed(newestBase, newestFile, olderBase, olderFile));
        var offer = Offers().OfferFor(Mixed(newestBase, newestFile, olderBase, olderFile), InstalledLoras.None);

        var request = (await Offers().RequestsAsync([new OfferPick(offer, [Newest])], null, false, "Browse")).Requests.Single();

        (request.FileName, request.Kind, request.TargetDirectory).Should().Be((newestFile, kind, Path.Combine(Models, subfolder)));
    }

    // ---- point 2: the files of a version ----

    private static CivitaiModel WithExtras(string type = "Checkpoint", string baseModel = "SD 1.5") =>
        JsonSerializer.Deserialize<CivitaiModel>($$"""
            {"id":901,"name":"Counterfeit","type":"{{type}}","nsfw":false,"creator":{"username":"m"},"tags":[],"modelVersions":[
              {"id":9011,"name":"v3","baseModel":"{{baseModel}}","publishedAt":"2026-11-01T00:00:00Z","files":[
                {"id":1,"sizeKB":2000000,"name":"CounterfeitV30_v30.safetensors","type":"Model","primary":true,"downloadUrl":"https://civitai.com/api/download/models/9011"},
                {"id":2,"sizeKB":330000,"name":"Counterfeit-V2.5.vae.pt","type":"VAE","downloadUrl":"https://civitai.com/api/download/models/9011?type=VAE"},
                {"id":3,"sizeKB":2,"name":"EasyNegative.safetensors","type":"Negative","downloadUrl":"https://civitai.com/api/download/models/9011?type=Negative"},
                {"id":4,"sizeKB":1,"name":"v1-inference.ckpt","type":"Config","downloadUrl":"https://civitai.com/api/download/models/9011?type=Config"},
                {"id":5,"sizeKB":9000,"name":"dataset.safetensors","type":"Training Data","downloadUrl":"https://civitai.com/api/download/models/9011?type=Training%20Data"},
                {"id":6,"sizeKB":9000,"name":"extras.bin","type":"Archive","downloadUrl":"https://civitai.com/api/download/models/9011?type=Archive"},
                {"id":7,"sizeKB":1200000,"name":"CounterfeitV30_v30-pruned.safetensors","type":"Pruned Model","downloadUrl":"https://civitai.com/api/download/models/9011?type=Pruned%20Model"},
                {"id":8,"sizeKB":1500000,"name":"Counterfeit-Q8_0.gguf","type":"Model","downloadUrl":"https://civitai.com/api/download/models/9011?type=Model&format=GGUF"}],"images":[]}]}
            """)!;

    [Fact]
    public async Task ACheckpointsVersion_ListsOnlyTheModelsOwnFiles()
    {
        _civitai.Setup(c => c.GetModelAsync(901, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => WithExtras());

        var offer = (await Offers().FindAsync("https://civitai.com/models/901")).Offer!;

        offer.Versions.Single().Files.Select(f => f.Name).Should().Equal(
            ["CounterfeitV30_v30.safetensors", "CounterfeitV30_v30-pruned.safetensors", "Counterfeit-Q8_0.gguf"],
            "a VAE, a negative embedding, a config, training data and an archive are not the checkpoint");
    }

    [Fact]
    public async Task AVaeFileOfACheckpointsVersion_IsNeverAskedForIntoCheckpoints()
    {
        _civitai.Setup(c => c.GetModelAsync(901, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => WithExtras());
        var offer = (await Offers().FindAsync("https://civitai.com/models/901")).Offer!;

        var made = await Offers().RequestsAsync([new OfferPick(offer, [9011]) { FileIds = [1, 2] }], null, false, "a link");

        made.Requests.Select(r => (r.FileName, r.TargetDirectory)).Should().Equal(("CounterfeitV30_v30.safetensors", Path.Combine(Models, "checkpoints")));
    }

    [Fact]
    public async Task AVaePage_KeepsItsFiles()
    {
        // Only a Checkpoint page leaves out the files that are not its model: a VAE page's files are the VAE.
        _civitai.Setup(c => c.GetModelAsync(901, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => WithExtras(type: "VAE"));

        var offer = (await Offers().FindAsync("https://civitai.com/models/901")).Offer!;

        offer.Versions.Single().Files.Select(f => f.FileId).Should().Equal(1, 2, 3, 4, 5, 6, 7, 8);
        offer.Versions.Single().Files.Should().OnlyContain(f => f.ProposedKind == DownloadKind.Vae);
    }

    [Fact]
    public async Task AFileBesideTheModelsOwn_IsProposedItsOwnKind()
    {
        _civitai.Setup(c => c.GetModelAsync(901, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => WithExtras());

        var version = (await Offers().FindAsync("https://civitai.com/models/901")).Offer!.Versions.Single();

        version.ProposedKind.Should().Be(DownloadKind.Checkpoint);
        version.Files.Select(f => (f.Name, f.ProposedKind)).Should().Equal(
            ("CounterfeitV30_v30.safetensors", DownloadKind.Checkpoint),
            ("CounterfeitV30_v30-pruned.safetensors", DownloadKind.Checkpoint),
            ("Counterfeit-Q8_0.gguf", DownloadKind.DiffusionModel));
    }

    [Fact]
    public async Task AFluxVersionsGguf_IsProposed_WhileItsSafetensorsIsNot()
    {
        // The file's own proposal: a GGUF is a diffusion model in any family; a Flux "Checkpoint" safetensors is not known.
        _civitai.Setup(c => c.GetModelAsync(901, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => WithExtras(baseModel: "Flux.1 D"));
        var offer = (await Offers().FindAsync("https://civitai.com/models/901")).Offer!;

        var gguf = (await Offers().RequestsAsync([new OfferPick(offer, [9011]) { FileIds = [8] }], null, false, "a link")).Requests.Single();
        gguf.TargetDirectory.Should().Be(Path.Combine(Models, "diffusion_models"));

        var both = () => Offers().RequestsAsync([new OfferPick(offer, [9011]) { FileIds = [1, 8] }], null, false, "a link");
        (await both.Should().ThrowAsync<OfferRefusedException>()).Which.Message.Should().Be("Choose what kind of model this is.");

        var chosen = await Offers().RequestsAsync([new OfferPick(offer, [9011]) { FileIds = [1, 8], Kind = DownloadKind.DiffusionModel }], null, false, "a link");
        chosen.Requests.Should().HaveCount(2).And.OnlyContain(r => r.Kind == DownloadKind.DiffusionModel);
    }
}
