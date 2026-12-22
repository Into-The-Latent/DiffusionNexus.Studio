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
using static DiffusionNexus.Studio.Downloads.Tests.Civitai.CivitaiFixtures;

namespace DiffusionNexus.Studio.Downloads.Tests.Civitai;

/// <summary>Civitai offers for checkpoints and VAEs (#46): files of a version, a kind per pick, the model folder.</summary>
public sealed class CivitaiOffersModelTests
{
    private const string Loras = @"X:\Fixture\Loras";
    private const string Models = @"X:\Fixture\Models";
    private const string CheckpointLink = "https://civitai.com/models/500/zimage-turbo";
    private const string LoraLink = "https://civitai.com/models/2833924/mihaila-krea";

    private readonly Mock<ICivitaiClient> _civitai = new();
    private readonly Mock<ILoraLibrary> _library = new();
    private readonly Mock<IDownloads> _downloads = new();
    private readonly FakeKeys _keys = new();
    private DownloadsSnapshot _queue = DownloadsSnapshot.Empty;

    private StudioSettings _settings = new(
        UpdateChannel.Stable,
        Imported: ImportedSettings.None with
        {
            LoraFolders = [new(Loras, true)],
            BaseModelFolders = [new(Models, true, true)],
        });

    public CivitaiOffersModelTests()
    {
        _civitai.Setup(c => c.GetModelAsync(CheckpointId, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => Checkpoint());
        _civitai.Setup(c => c.GetModelAsync(ModelId, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => Model());
        _library.Setup(l => l.GetInstalledAsync(It.IsAny<CancellationToken>())).ReturnsAsync(InstalledLoras.None);
        _downloads.SetupGet(d => d.Current).Returns(() => _queue);
    }

    private CivitaiOffers Offers()
    {
        var settings = new Mock<IStudioSettingsStore>();
        settings.Setup(s => s.LoadAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => new SettingsLoad(_settings, false));
        return new CivitaiOffers(_civitai.Object, _library.Object, _downloads.Object, settings.Object, _keys);
    }

    private async Task<ModelOffer> OfferAsync(string link = CheckpointLink)
    {
        var answer = await Offers().FindAsync(link);
        answer.Problem.Should().Be(OfferProblem.None, answer.Text);
        return answer.Offer!;
    }

    private void LibraryNotReady() =>
        _library.Setup(l => l.GetInstalledAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new LibraryNotOpenException("Studio's library is still opening."));

    private static DownloadJob Done(DownloadRequest request) =>
        new(Guid.NewGuid(), request, DownloadState.Done, 1, 1, 0, DownloadFailureKind.None, null, Path.Combine(request.TargetDirectory, request.FileName),
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);

    // ---- The offer ----

    [Fact]
    public async Task ACheckpoint_IsAModel_WithItsFiles_PrimaryFirst()
    {
        var offer = await OfferAsync();

        offer.IsLora.Should().BeFalse();
        offer.IsModel.Should().BeTrue();
        offer.Type.Should().Be("Checkpoint");

        var v2 = offer.Versions.Single(v => v.VersionId == CkV2);
        v2.Files.Select(f => f.FileId).Should().Equal([CkPrimary, CkFp8, CkGguf], "the primary first, then Civitai's order; no ZIP, nothing without an address");
        v2.Files.Select(f => f.IsPrimary).Should().Equal(true, false, false);
        v2.Files[0].Name.Should().Be("ZImage fp16.safetensors");
        v2.Files[0].SizeBytes.Should().Be(12288L * 1024);
        v2.Files.Should().OnlyContain(f => f.State == OfferState.Free);

        // The version itself stays its primary file's, so cards and the one click work as for LoRAs.
        (v2.FileName, v2.SizeBytes, v2.State).Should().Be(("ZImage fp16.safetensors", 12288L * 1024, OfferState.Free));
        offer.Versions.Single(v => v.VersionId == CkV1).Files.Select(f => f.FileId).Should().Equal(CkV1File);
    }

    [Theory]
    [InlineData("Flux.1 D")]
    [InlineData("ZImageTurbo")]
    [InlineData("Wan Video 14B t2v")]
    public async Task ACheckpointOfASplitFamily_HasNoProposal(string baseModel)
    {
        // Review round 4 of #46 (BIG 1): for these families a Civitai "Checkpoint" is mostly the diffusion model alone; the
        // user chooses, Studio never guesses the checkpoints folder.
        _civitai.Setup(c => c.GetModelAsync(CheckpointId, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => Checkpoint(baseModel: baseModel));

        var offer = await OfferAsync();

        (offer.IsModel, offer.ProposedKind).Should().Be((true, (DownloadKind?)null));
        var act = () => Offers().RequestsAsync([new OfferPick(offer, [CkV2])], TargetChoice.AsSet, "Browse");
        (await act.Should().ThrowAsync<OfferRefusedException>()).Which.Message.Should().Be("Choose what kind of model this is.");
        (await Offers().RequestsAsync([new OfferPick(offer, [CkV2]) { Kind = DownloadKind.DiffusionModel }], TargetChoice.AsSet, "x"))
            .Requests.Single().TargetDirectory.Should().Be(Path.Combine(Models, "diffusion_models"));
    }

    [Fact]
    public async Task ACheckpointOfAWholeFamily_ProposesCheckpoint_ByTheVersionItsFileComesFrom()
    {
        // #54: the two versions are of different families, so the proposal shows whose file it reads.
        _civitai.Setup(c => c.GetModelAsync(CheckpointId, It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => Checkpoint(baseModel: "SDXL 1.0", olderBaseModel: "Flux.1 D"));
        var sdxlNewest = await OfferAsync();

        sdxlNewest.ProposedKind.Should().Be(DownloadKind.Checkpoint, "the page's proposal is its newest version's");
        sdxlNewest.Versions.Single(v => v.VersionId == CkV2).ProposedKind.Should().Be(DownloadKind.Checkpoint);
        sdxlNewest.Versions.Single(v => v.VersionId == CkV1).ProposedKind.Should().BeNull("the Flux.1 D version is judged by its own base model");

        _civitai.Setup(c => c.GetModelAsync(CheckpointId, It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => Checkpoint(baseModel: "Flux.1 D", olderBaseModel: "SDXL 1.0"));
        var fluxNewest = await OfferAsync();

        fluxNewest.ProposedKind.Should().BeNull();
        fluxNewest.Versions.Single(v => v.VersionId == CkV2).ProposedKind.Should().BeNull();
        fluxNewest.Versions.Single(v => v.VersionId == CkV1).ProposedKind.Should().Be(DownloadKind.Checkpoint, "the SDXL 1.0 version's file is a whole checkpoint");
    }

    [Fact]
    public async Task FileLabels_ComeFromTheFileDetails()
    {
        var files = (await OfferAsync()).Versions.Single(v => v.VersionId == CkV2).Files;

        files.Select(f => f.Label).Should().Equal("fp16 · pruned · SafeTensor", "fp8 · SafeTensor", "GGUF");
        (await OfferAsync()).Versions.Single(v => v.VersionId == CkV1).Files.Single().Label.Should().BeEmpty();
    }

    [Fact]
    public async Task ALora_ListsOnlyItsPrimaryFile_AndIsNoModel()
    {
        var offer = await OfferAsync(LoraLink);

        offer.IsModel.Should().BeFalse();
        offer.ProposedKind.Should().BeNull();
        offer.Versions.Single(v => v.VersionId == V1).Files.Should().ContainSingle()
            .Which.Should().Be(new FileOffer(V1File, "Mihaila Krea V1.safetensors", (long)Math.Round(223231.3515625 * 1024), "SafeTensor", OfferState.Free, true));
        offer.Versions.Single(v => v.VersionId == NoFile).Files.Should().BeEmpty();
    }

    [Fact]
    public async Task AVae_ProposesVae_AGgufCheckpoint_ProposesDiffusionModel()
    {
        (await OfferAsync()).ProposedKind.Should().Be(DownloadKind.Checkpoint);

        _civitai.Setup(c => c.GetModelAsync(CheckpointId, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => Checkpoint(type: "VAE"));
        var vae = await OfferAsync();
        (vae.IsModel, vae.ProposedKind).Should().Be((true, DownloadKind.Vae));

        _civitai.Setup(c => c.GetModelAsync(CheckpointId, It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => Checkpoint(primaryName: "ZImage-Q8_0.gguf"));
        (await OfferAsync()).ProposedKind.Should().Be(DownloadKind.DiffusionModel);
    }

    [Theory]
    [InlineData("TextualInversion", "This is a textual inversion. Studio does not download these yet.")]
    [InlineData("Controlnet", "This is a controlnet. Studio does not download these yet.")]
    [InlineData("Upscaler", "This is an upscaler. Studio does not download these yet.")]
    public async Task ATextualInversion_IsRefused_WithTheNewSentence(string type, string sentence)
    {
        var offer = Offers().OfferFor(Model(type), InstalledLoras.None);
        (offer.IsLora, offer.IsModel).Should().Be((false, false));

        var act = () => Offers().RequestsAsync(offer, [V2], TargetChoice.AsSet, "Browse");

        var refused = (await act.Should().ThrowAsync<OfferRefusedException>()).Which;
        refused.Problem.Should().Be(OfferProblem.NotALora);
        refused.Message.Should().Be(sentence);
        CivitaiOffers.NotDownloadedYetText(type).Should().Be(sentence);
    }

    // ---- The requests ----

    [Fact]
    public async Task ModelRequests_GoToTheKindsSubfolder()
    {
        var offer = await OfferAsync();

        var request = (await Offers().RequestsAsync([new OfferPick(offer, [CkV2])], TargetChoice.AsSet, "Browse")).Requests.Single();

        request.TargetDirectory.Should().Be(Path.Combine(Models, "checkpoints"));
        request.Key.Should().Be($"civitai:file:{CkPrimary}");
        request.FileName.Should().Be("ZImage fp16.safetensors");
        request.Url.Should().Be($"https://civitai.com/api/download/models/{CkV2}");
        request.Sha256.Should().Be(CkPrimarySha);
        request.SizeBytes.Should().Be(12288L * 1024);
        request.Title.Should().Be("ZImage Turbo");
        request.Detail.Should().Be("v2 · SDXL 1.0 · fp16 · pruned · SafeTensor");
        request.CollisionSuffix.Should().Be(CkV2.ToString());
        request.Auth.Should().Be(DownloadAuth.Civitai);
        request.CivitaiModelId.Should().Be(CheckpointId);
        request.AskedBy.Should().Be("Browse");
    }

    [Fact]
    public async Task ModelRequests_WithAChosenKind_GoThere()
    {
        var offer = await OfferAsync();

        var request = (await Offers().RequestsAsync([new OfferPick(offer, [CkV2]) { Kind = DownloadKind.DiffusionModel }], TargetChoice.AsSet, "a link")).Requests.Single();

        request.Kind.Should().Be(DownloadKind.DiffusionModel);
        request.TargetDirectory.Should().Be(Path.Combine(Models, "diffusion_models"));
    }

    [Fact]
    public async Task ModelRequests_WithoutAKind_AreRefused()
    {
        // #54: a request reads its version's and its file's proposal, so all of them are taken away here.
        var found = await OfferAsync();
        var offer = found with
        {
            ProposedKind = null,
            Versions = [.. found.Versions.Select(v => v with { ProposedKind = null, Files = [.. v.Files.Select(f => f with { ProposedKind = null })] })],
        };

        var act = () => Offers().RequestsAsync([new OfferPick(offer, [CkV2])], TargetChoice.AsSet, "a link");

        var refused = (await act.Should().ThrowAsync<OfferRefusedException>()).Which;
        (refused.Problem, refused.Message).Should().Be((OfferProblem.NotALora, "Choose what kind of model this is."));
    }

    [Fact]
    public async Task ModelRequests_WithChosenFiles_AskForThoseFiles()
    {
        var offer = await OfferAsync();

        var requests = (await Offers().RequestsAsync(
            [new OfferPick(offer, [CkV2, CkV1]) { FileIds = [CkGguf, CkFp8, CkV1File] }], TargetChoice.AsSet, "a link")).Requests;

        requests.Select(r => r.Key).Should().Equal($"civitai:file:{CkFp8}", $"civitai:file:{CkGguf}", $"civitai:file:{CkV1File}");
        requests[0].Url.Should().Be($"https://civitai.com/api/download/models/{CkV2}?type=Model&format=SafeTensor&fp=fp8");
        requests[1].FileName.Should().Be("ZImage-Q4_K_M.gguf");
        requests[1].Detail.Should().Be("v2 · SDXL 1.0 · GGUF");
        requests[2].Detail.Should().Be("v1 · SDXL 1.0", "a file without a label adds nothing");

        // #54: without a chosen kind each file takes its own proposal: a GGUF beside the checkpoint is a diffusion model.
        requests.Select(r => (r.Kind, r.TargetDirectory)).Should().Equal(
            (DownloadKind.Checkpoint, Path.Combine(Models, "checkpoints")),
            (DownloadKind.DiffusionModel, Path.Combine(Models, "diffusion_models")),
            (DownloadKind.Checkpoint, Path.Combine(Models, "checkpoints")));
    }

    [Fact]
    public async Task ModelRequests_CarryNoPayload_AndTheirKind()
    {
        _keys.Civitai = "fixture-civitai-key-never-in-a-request";
        var offer = await OfferAsync();

        var requests = (await Offers().RequestsAsync([new OfferPick(offer, [CkV2, CkV1])], TargetChoice.AsSet, "a link")).Requests;

        requests.Should().HaveCount(2).And.OnlyContain(r => r.Payload == null && r.Kind == DownloadKind.Checkpoint);
        JsonSerializer.Serialize(requests).Should().NotContain(_keys.Civitai);
    }

    [Fact]
    public async Task ModelRequests_WithAPickedFolder_GoExactlyThere()
    {
        var offer = await OfferAsync();

        var request = (await Offers().RequestsAsync([new OfferPick(offer, [CkV2])], TargetChoice.Exactly(@"Y:\Picked"), "a link")).Requests.Single();

        request.TargetDirectory.Should().Be(@"Y:\Picked");
    }

    [Fact]
    public async Task ModelRequests_BelowAListedFolder_GoToTheKindsSubfolder()
    {
        // #71: several models of different kinds to another model folder than the default: each to its own kind's subfolder.
        var checkpoint = await OfferAsync();
        var vae = Offers().OfferFor(Checkpoint(type: "VAE") with { Id = 501 }, InstalledLoras.None);

        var requests = (await Offers().RequestsAsync(
            [new OfferPick(checkpoint, [CkV2]), new OfferPick(vae, [CkV2])], TargetChoice.Below(@"Y:\OtherModels", false, false), "Browse")).Requests;

        requests.Select(r => r.TargetDirectory).Should().Equal(@"Y:\OtherModels\checkpoints", @"Y:\OtherModels\vae");
    }

    [Fact]
    public async Task ModelRequests_WithoutAModelFolder_Throw()
    {
        _settings = _settings with { Imported = _settings.Imported with { BaseModelFolders = [] } };
        var offer = await OfferAsync();

        var act = () => Offers().RequestsAsync([new OfferPick(offer, [CkV2])], TargetChoice.AsSet, "a link");

        (await act.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be("No model folder is set.");
    }

    [Fact]
    public async Task AModel_IsOfferedAndRequested_WhileTheLibraryIsNotReady()
    {
        LibraryNotReady();
        var offers = Offers();

        var found = await offers.FindAsync(CheckpointLink);
        found.Problem.Should().Be(OfferProblem.None);
        var byId = await offers.FindAsync(CheckpointId);
        byId.Problem.Should().Be(OfferProblem.None);
        var refreshed = await offers.RefreshAsync(found.Offer!);
        refreshed.Problem.Should().Be(OfferProblem.None);
        offers.OfferFor(Checkpoint(), InstalledLoras.None).IsModel.Should().BeTrue();

        var made = await offers.RequestsAsync([new OfferPick(found.Offer!, [CkV2])], TargetChoice.AsSet, "a link");

        made.Requests.Should().ContainSingle();
        // Review round 1 (S9): the library is asked, and its "not open" is "nothing known", never a refusal or a wait.
    }

    [Fact]
    public async Task ALora_IsStillRefused_WhileTheLibraryIsNotReady()
    {
        var lora = Offers().OfferFor(Model(), InstalledLoras.None);
        LibraryNotReady();

        var act = () => Offers().RequestsAsync([new OfferPick(lora, [V2])], TargetChoice.AsSet, "a link");

        (await act.Should().ThrowAsync<OfferRefusedException>()).Which.Problem.Should().Be(OfferProblem.LibraryNotReady);
        (await Offers().RefreshAsync(lora)).Problem.Should().Be(OfferProblem.LibraryNotReady);
        (await Offers().FindAsync(LoraLink)).Problem.Should().Be(OfferProblem.LibraryNotReady);
    }

    [Fact]
    public async Task AFinishedModelJob_MakesItsFileInstalled()
    {
        var offer = await OfferAsync();
        var fp8 = (await Offers().RequestsAsync([new OfferPick(offer, [CkV2]) { FileIds = [CkFp8] }], TargetChoice.AsSet, "a link")).Requests.Single();
        var primary = (await Offers().RequestsAsync([new OfferPick(offer, [CkV2])], TargetChoice.AsSet, "a link")).Requests.Single();

        _queue = new DownloadsSnapshot([Done(fp8)], false);
        var v2 = (await OfferAsync()).Versions.Single(v => v.VersionId == CkV2);
        v2.Files.Single(f => f.FileId == CkFp8).State.Should().Be(OfferState.Installed);
        v2.Files.Single(f => f.FileId == CkPrimary).State.Should().Be(OfferState.Free);
        v2.State.Should().Be(OfferState.Free, "the version is its primary file's");

        _queue = new DownloadsSnapshot([Done(primary), Done(fp8) with { State = DownloadState.Running }], false);
        v2 = (await OfferAsync()).Versions.Single(v => v.VersionId == CkV2);
        v2.State.Should().Be(OfferState.Installed);
        v2.Files.Single(f => f.FileId == CkFp8).State.Should().Be(OfferState.InQueue);

        // The only file asked for is refused; of several it is left out and named.
        var only = () => Offers().RequestsAsync([new OfferPick(offer, [CkV2])], TargetChoice.AsSet, "a link");
        var refused = (await only.Should().ThrowAsync<OfferRefusedException>()).Which;
        (refused.Problem, refused.Message).Should().Be((OfferProblem.AlreadyInstalled, "ZImage Turbo v2 · ZImage fp16.safetensors is already downloaded."));

        var several = await Offers().RequestsAsync([new OfferPick(offer, [CkV2, CkV1])], TargetChoice.AsSet, "a link");
        several.Requests.Select(r => r.Key).Should().Equal($"civitai:file:{CkV1File}");
        several.AlreadyInstalled.Should().Equal(new InstalledVersion(CheckpointId, CkV2, "ZImage Turbo v2 · ZImage fp16.safetensors is already downloaded.") { FileId = CkPrimary });
    }

    [Fact]
    public async Task ALoraPick_IgnoresFileIdsAndKind_AndNeverGoesToTheModelFolder()
    {
        var lora = await OfferAsync(LoraLink);

        var request = (await Offers().RequestsAsync(
            [new OfferPick(lora, [V1]) { FileIds = [12345], Kind = DownloadKind.Checkpoint }], TargetChoice.Below(null, false, false), "a link")).Requests.Single();

        request.Kind.Should().Be(DownloadKind.Lora);
        request.Key.Should().Be($"civitai:file:{V1File}");
        request.TargetDirectory.Should().Be(Loras);
        request.Payload.Should().NotBeNull();

        // Without a LoRA folder a LoRA is refused as before, even when a model folder is set.
        _settings = _settings with { Imported = _settings.Imported with { LoraFolders = [] } };
        var act = () => Offers().RequestsAsync([new OfferPick(lora, [V1]) { Kind = DownloadKind.Checkpoint }], TargetChoice.Below(null, false, false), "a link");
        (await act.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be("No LoRA folder is set.");
    }
}
