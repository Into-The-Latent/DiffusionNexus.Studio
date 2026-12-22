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

        var act = () => Offers().RequestsAsync([new OfferPick(offer, [Older])], TargetChoice.AsSet, "a link");
        var refused = (await act.Should().ThrowAsync<OfferRefusedException>()).Which;
        (refused.Problem, refused.Message).Should().Be((OfferProblem.NotALora, "Choose what kind of model this is."));

        var chosen = await Offers().RequestsAsync([new OfferPick(offer, [Older]) { Kind = DownloadKind.DiffusionModel }], TargetChoice.AsSet, "a link");
        chosen.Requests.Single().TargetDirectory.Should().Be(Path.Combine(Models, "diffusion_models"));
    }

    [Fact]
    public async Task AModelFileWithoutAKind_IsRefused_BeforeTheLibraryIsRead()
    {
        // A model is never downloaded on a guess, and the refusal comes before the library is read (review round 1 of #54:
        // no test held that).
        Page(Mixed("SDXL 1.0", "newXL.safetensors", "Flux.1 D", "fluxDev_fp8.safetensors"));
        var offer = (await Offers().FindAsync(PageId)).Offer!;
        _library.Invocations.Clear();

        var act = () => Offers().RequestsAsync([new OfferPick(offer, [Newest, Older])], TargetChoice.AsSet, "a link");

        (await act.Should().ThrowAsync<OfferRefusedException>()).Which.Message.Should().Be("Choose what kind of model this is.");
        _library.Verify(l => l.GetInstalledAsync(It.IsAny<CancellationToken>()), Times.Never());
    }

    [Fact]
    public async Task ALinkToAnOlderSdxlVersion_OnAFluxGgufPage_ProposesCheckpoint()
    {
        Page(Mixed("Flux.1 D", "flux-Q8_0.gguf", "SDXL 1.0", "oldXL.safetensors"));

        var offer = (await Offers().FindAsync(OlderLink)).Offer!;

        offer.ProposedKind.Should().Be(DownloadKind.DiffusionModel, "the newest version's file is a GGUF");
        offer.Versions.Single(v => v.VersionId == Older).ProposedKind.Should().Be(DownloadKind.Checkpoint);

        var request = (await Offers().RequestsAsync([new OfferPick(offer, [Older])], TargetChoice.AsSet, "a link")).Requests.Single();
        (request.FileName, request.Kind, request.TargetDirectory).Should().Be(("oldXL.safetensors", DownloadKind.Checkpoint, Path.Combine(Models, "checkpoints")));
    }

    [Fact]
    public async Task BothVersionsAskedFor_WithoutAKind_EachGoesWhereItsOwnProposalSays()
    {
        Page(Mixed("Flux.1 D", "flux-Q8_0.gguf", "SDXL 1.0", "oldXL.safetensors"));
        var offer = (await Offers().FindAsync(PageId)).Offer!;

        var requests = (await Offers().RequestsAsync([new OfferPick(offer, [Newest, Older])], TargetChoice.AsSet, "a link")).Requests;

        requests.Select(r => (r.FileName, r.Kind, r.TargetDirectory)).Should().Equal(
            ("flux-Q8_0.gguf", DownloadKind.DiffusionModel, Path.Combine(Models, "diffusion_models")),
            ("oldXL.safetensors", DownloadKind.Checkpoint, Path.Combine(Models, "checkpoints")));

        // A version without a proposal among them refuses the whole call: nothing is guessed.
        Page(Mixed("SDXL 1.0", "newXL.safetensors", "Flux.1 D", "fluxDev_fp8.safetensors"));
        var mixed = (await Offers().FindAsync(PageId)).Offer!;
        var act = () => Offers().RequestsAsync([new OfferPick(mixed, [Newest, Older])], TargetChoice.AsSet, "a link");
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

        var request = (await Offers().RequestsAsync([new OfferPick(offer, [Newest])], TargetChoice.AsSet, "Browse")).Requests.Single();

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

        var made = await Offers().RequestsAsync([new OfferPick(offer, [9011]) { FileIds = [1, 2] }], TargetChoice.AsSet, "a link");

        made.Requests.Select(r => (r.FileName, r.TargetDirectory)).Should().Equal(("CounterfeitV30_v30.safetensors", Path.Combine(Models, "checkpoints")));
    }

    [Fact]
    public async Task AVaePage_KeepsItsModelFiles_AndLeavesOutWhatIsNoModel()
    {
        // Review round 1 of #54 (F7): a VAE page keeps its VAE files, but a negative embedding, a config, training data and
        // an archive are no VAE on any page (this test asserted they were proposed as VAEs).
        _civitai.Setup(c => c.GetModelAsync(901, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => WithExtras(type: "VAE"));

        var offer = (await Offers().FindAsync("https://civitai.com/models/901")).Offer!;

        offer.Versions.Single().Files.Select(f => f.FileId).Should().Equal(1, 2, 7, 8);
        offer.Versions.Single().Files.Should().OnlyContain(f => f.ProposedKind == DownloadKind.Vae);
    }

    // ---- review round 1 of #54 (F1): every file type Civitai sends, on a Checkpoint page and on a VAE page ----

    /// <summary>
    /// A page of <paramref name="pageType"/> (base model SDXL 1.0) whose one version has its model file (type Model, the
    /// primary) and one more file of <paramref name="fileType"/> (null: no type at all, as older saved data has).
    /// </summary>
    private static CivitaiModel WithFileType(string pageType, string? fileType) =>
        JsonSerializer.Deserialize<CivitaiModel>($$"""
            {"id":77,"name":"X","type":"{{pageType}}","nsfw":false,"creator":{"username":"u"},"tags":[],"modelVersions":[
              {"id":770,"name":"v1","baseModel":"SDXL 1.0","publishedAt":"2026-09-21T14:45:31Z","files":[
                {"id":1,"sizeKB":300000,"name":"x.safetensors","type":"Model","primary":true,"downloadUrl":"https://civitai.com/api/download/models/770"},
                {"id":2,"sizeKB":1500000,"name":"x_extra.safetensors",{{(fileType is null ? "" : $"\"type\":\"{fileType}\",")}}"downloadUrl":"https://civitai.com/api/download/models/770?type=x"}],"images":[]}]}
            """)!;

    // The file's Civitai type, then on a Checkpoint page: listed, proposed; on a VAE page: listed, proposed.
    public static TheoryData<string?, bool, DownloadKind?, bool, DownloadKind?> FileTypes => new()
    {
        { "Model", true, DownloadKind.Checkpoint, true, DownloadKind.Vae },
        { "Pruned Model", true, DownloadKind.Checkpoint, true, DownloadKind.Vae },
        { null, true, DownloadKind.Checkpoint, true, DownloadKind.Vae },
        { "", true, DownloadKind.Checkpoint, true, DownloadKind.Vae },
        { "Diffusion Model", true, DownloadKind.DiffusionModel, true, DownloadKind.DiffusionModel },
        { "UNet", true, DownloadKind.DiffusionModel, true, DownloadKind.DiffusionModel },
        { "Text Encoder", true, DownloadKind.TextEncoder, true, DownloadKind.TextEncoder },
        { "VAE", false, null, true, DownloadKind.Vae },
        { "Negative", false, null, false, null },
        { "Config", false, null, false, null },
        { "Training Data", false, null, false, null },
        { "Archive", false, null, false, null },
        { "Enhancement LoRA", false, null, false, null },
        { "CLIPVision", false, null, false, null },
        { "Workflow", false, null, false, null },
        { "Other", true, null, true, null },
        { "Something New", true, null, true, null },
        // Case and surrounding blanks ignored.
        { "pruned model", true, DownloadKind.Checkpoint, true, DownloadKind.Vae },
        { "UNET", true, DownloadKind.DiffusionModel, true, DownloadKind.DiffusionModel },
        { "diffusion model", true, DownloadKind.DiffusionModel, true, DownloadKind.DiffusionModel },
        { " Text Encoder ", true, DownloadKind.TextEncoder, true, DownloadKind.TextEncoder },
        { "vae", false, null, true, DownloadKind.Vae },
        { "  training data ", false, null, false, null },
        { "clipvision", false, null, false, null },
        { "OTHER", true, null, true, null },
    };

    [Theory]
    [MemberData(nameof(FileTypes))]
    public async Task EveryFileType_IsListedAndProposed_ByItsType(
        string? fileType, bool listedOnCheckpoint, DownloadKind? onCheckpoint, bool listedOnVae, DownloadKind? onVae)
    {
        foreach (var (page, listed, proposed) in new[] { ("Checkpoint", listedOnCheckpoint, onCheckpoint), ("VAE", listedOnVae, onVae) })
        {
            _civitai.Setup(c => c.GetModelAsync(77, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => WithFileType(page, fileType));

            var files = (await Offers().FindAsync("https://civitai.com/models/77")).Offer!.Versions.Single().Files;

            files[0].FileId.Should().Be(1, "the model's own file stays first");
            var extra = files.SingleOrDefault(f => f.FileId == 2);
            (extra is not null).Should().Be(listed, $"a file of type '{fileType}' on a {page} page");
            extra?.ProposedKind.Should().Be(proposed, $"a file of type '{fileType}' on a {page} page");
        }
    }

    [Fact]
    public async Task AFileOfAnUnknownType_IsRefusedWithoutAKind_AndGoesWhereTheUserChooses()
    {
        _civitai.Setup(c => c.GetModelAsync(77, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => WithFileType("Checkpoint", "Other"));
        var offer = (await Offers().FindAsync("https://civitai.com/models/77")).Offer!;

        var act = () => Offers().RequestsAsync([new OfferPick(offer, [770]) { FileIds = [2] }], TargetChoice.AsSet, "a link");
        (await act.Should().ThrowAsync<OfferRefusedException>()).Which.Message.Should().Be("Choose what kind of model this is.");

        var chosen = await Offers().RequestsAsync([new OfferPick(offer, [770]) { FileIds = [2], Kind = DownloadKind.TextEncoder }], TargetChoice.AsSet, "a link");
        chosen.Requests.Single().TargetDirectory.Should().Be(Path.Combine(Models, "text_encoders"));
    }

    /// <summary>
    /// Civitai model 1307857 "Unholy Desire Mix - Sinister Aesthetic (Illustrious)", version 3345155, its real files (read
    /// anonymously from the public API on 2026-12-21 by the reviewer): the checkpoint, a GGUF typed "Diffusion Model", a
    /// VAE, and the UNet and the CLIPs alone, typed "Other".
    /// </summary>
    internal static CivitaiModel Unholy() =>
        JsonSerializer.Deserialize<CivitaiModel>("""
            {"id":1307857,"name":"Unholy Desire Mix - Sinister Aesthetic (Illustrious)","type":"Checkpoint","nsfw":false,"creator":{"username":"u"},"tags":[],"modelVersions":[
              {"id":3345155,"name":"V5","baseModel":"Illustrious","publishedAt":"2026-09-21T14:45:31Z","files":[
                {"id":3232557,"sizeKB":3469600.17,"name":"UnholyDesireMixSinisterAesthetic_V5_Illustrious_FP8.safetensors","type":"Model","primary":true,"downloadUrl":"https://civitai.com/api/download/models/3345155"},
                {"id":3232592,"sizeKB":2672294.97,"name":"UnholyDesireMixSinisterAesthetic_V5_Illustrious_Q8.gguf","type":"Diffusion Model","downloadUrl":"https://civitai.com/api/download/models/3345155?type=Diffusion%20Model&format=GGUF"},
                {"id":3232149,"sizeKB":1597193.78,"name":"UnholyDesireMixSinisterAesthetic_V5_Illustrious_clips.safetensors","type":"Other","downloadUrl":"https://civitai.com/api/download/models/3345155?type=Other&format=SafeTensor&fp=fp16"},
                {"id":3232128,"sizeKB":163413.54,"name":"UnholyDesireMixSinisterAesthetic_V5_Illustrious_vae.safetensors","type":"VAE","downloadUrl":"https://civitai.com/api/download/models/3345155?type=VAE&format=SafeTensor&fp=fp16"},
                {"id":3232168,"sizeKB":2507535.93,"name":"UnholyDesireMixSinisterAesthetic_V5_Illustrious_FP8_unet.safetensors","type":"Other","downloadUrl":"https://civitai.com/api/download/models/3345155?type=Other&format=SafeTensor&fp=fp8"},
                {"id":3232187,"sizeKB":5014818.80,"name":"UnholyDesireMixSinisterAesthetic_V5_Illustrious_unet.safetensors","type":"Other","downloadUrl":"https://civitai.com/api/download/models/3345155?type=Other&format=SafeTensor&fp=fp16"}],"images":[]}]}
            """)!;

    [Fact]
    public async Task TheUnetAndClipsOfAnIllustriousVersion_AreProposedNothing()
    {
        _civitai.Setup(c => c.GetModelAsync(1307857, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => Unholy());

        var offer = (await Offers().FindAsync("https://civitai.com/models/1307857?modelVersionId=3345155")).Offer!;

        offer.Versions.Single().Files.Select(f => (f.Name, f.ProposedKind)).Should().Equal(
            ("UnholyDesireMixSinisterAesthetic_V5_Illustrious_FP8.safetensors", DownloadKind.Checkpoint),
            ("UnholyDesireMixSinisterAesthetic_V5_Illustrious_Q8.gguf", DownloadKind.DiffusionModel),
            ("UnholyDesireMixSinisterAesthetic_V5_Illustrious_clips.safetensors", null),
            ("UnholyDesireMixSinisterAesthetic_V5_Illustrious_FP8_unet.safetensors", null),
            ("UnholyDesireMixSinisterAesthetic_V5_Illustrious_unet.safetensors", null));

        // One click with the UNet ticked alone asks for a kind: it never goes into checkpoints.
        var act = () => Offers().RequestsAsync([new OfferPick(offer, [3345155]) { FileIds = [3232187] }], TargetChoice.AsSet, "a link");
        (await act.Should().ThrowAsync<OfferRefusedException>()).Which.Message.Should().Be("Choose what kind of model this is.");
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

        var gguf = (await Offers().RequestsAsync([new OfferPick(offer, [9011]) { FileIds = [8] }], TargetChoice.AsSet, "a link")).Requests.Single();
        gguf.TargetDirectory.Should().Be(Path.Combine(Models, "diffusion_models"));

        var both = () => Offers().RequestsAsync([new OfferPick(offer, [9011]) { FileIds = [1, 8] }], TargetChoice.AsSet, "a link");
        (await both.Should().ThrowAsync<OfferRefusedException>()).Which.Message.Should().Be("Choose what kind of model this is.");

        var chosen = await Offers().RequestsAsync([new OfferPick(offer, [9011]) { FileIds = [1, 8], Kind = DownloadKind.DiffusionModel }], TargetChoice.AsSet, "a link");
        chosen.Requests.Should().HaveCount(2).And.OnlyContain(r => r.Kind == DownloadKind.DiffusionModel);
    }
}
