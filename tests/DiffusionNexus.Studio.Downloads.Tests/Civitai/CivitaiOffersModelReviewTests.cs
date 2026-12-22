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

/// <summary>
/// Review round 1 of #46, the offers: a model's own file (S3), its refusal sentence (S2), labels of unknown words (S5), the
/// type sentence (S6) and what the library holds of a model (S9). Started from the reviewer's scratch tests.
/// </summary>
public sealed class CivitaiOffersModelReviewTests
{
    private const string Loras = @"X:\Fixture\Loras";
    private const string Models = @"X:\Fixture\Models";
    private const string CheckpointLink = "https://civitai.com/models/500/zimage-turbo";

    private readonly Mock<ICivitaiClient> _civitai = new();
    private readonly Mock<ILoraLibrary> _library = new();
    private readonly Mock<IDownloads> _downloads = new();
    private readonly FakeKeys _keys = new();
    private DownloadsSnapshot _queue = DownloadsSnapshot.Empty;
    private CivitaiModel _checkpoint = Checkpoint();
    private Func<InstalledLoras> _installed = () => InstalledLoras.None;

    private readonly StudioSettings _settings = new(
        UpdateChannel.Stable,
        Imported: ImportedSettings.None with
        {
            LoraFolders = [new(Loras, true)],
            BaseModelFolders = [new(Models, true, true)],
        });

    public CivitaiOffersModelReviewTests()
    {
        _civitai.Setup(c => c.GetModelAsync(CheckpointId, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => _checkpoint);
        _civitai.Setup(c => c.GetModelAsync(ModelId, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => Model());
        _library.Setup(l => l.GetInstalledAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => _installed());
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

    private void LibraryNotReady() => _installed = () => throw new LibraryNotOpenException("Studio's library is still opening.");

    private static DownloadJob Done(DownloadRequest request) =>
        new(Guid.NewGuid(), request, DownloadState.Done, 1, 1, 0, DownloadFailureKind.None, null, Path.Combine(request.TargetDirectory, request.FileName),
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);

    // ---- S2: the refusal sentence ----

    [Fact]
    public async Task AModelFileAlreadyDownloaded_IsRefused_SayingDownloaded_ALoraStillSaysLibrary()
    {
        var offer = await OfferAsync();
        var first = (await Offers().RequestsAsync([new OfferPick(offer, [CkV2])], TargetChoice.AsSet, "a link")).Requests.Single();
        _queue = new DownloadsSnapshot([Done(first)], false);

        var again = () => Offers().RequestsAsync([new OfferPick(offer, [CkV2])], TargetChoice.AsSet, "a link");
        var refused = (await again.Should().ThrowAsync<OfferRefusedException>()).Which;
        (refused.Problem, refused.Message).Should().Be((OfferProblem.AlreadyInstalled, "ZImage Turbo v2 · ZImage fp16.safetensors is already downloaded."));
        CivitaiOffers.AlreadyDownloadedText("ZImage Turbo", "v2").Should().Be("ZImage Turbo v2 is already downloaded.");

        // The other file of that version is still free and can be asked for (B1).
        (await Offers().RequestsAsync([new OfferPick(offer, [CkV2]) { FileIds = [CkFp8] }], TargetChoice.AsSet, "a link")).Requests.Should().ContainSingle();

        _installed = () => new InstalledLoras(new HashSet<int> { V2 }, new HashSet<string>(StringComparer.Ordinal));
        var lora = Offers().OfferFor(Model(), InstalledLoras.None);
        var loraAgain = () => Offers().RequestsAsync([new OfferPick(lora, [V2])], TargetChoice.AsSet, "a link");
        (await loraAgain.Should().ThrowAsync<OfferRefusedException>()).Which.Message.Should().Be("Mihaila Krea V2 is already in your library.");
    }

    // ---- S3: a model's own file is its first model file ----

    [Fact]
    public async Task APrimaryZip_IsNotTheModelsFile_TheFirstModelFileIs()
    {
        _checkpoint = Checkpoint(primaryName: "ZImage diffusers.zip");

        var v2 = (await OfferAsync()).Versions.Single(v => v.VersionId == CkV2);

        // Civitai lists the fp8 file first, then the zip (primary), then the GGUF.
        v2.FileName.Should().Be("ZImage fp8.safetensors");
        v2.SizeBytes.Should().Be(6144L * 1024);
        v2.State.Should().Be(OfferState.Free);
        v2.Files.Select(f => f.FileId).Should().Equal(CkFp8, CkGguf);
        v2.Files.Select(f => f.IsPrimary).Should().Equal(true, false);

        var made = await Offers().RequestsAsync([new OfferPick(await OfferAsync(), [CkV2])], TargetChoice.AsSet, "Browse");
        made.Requests.Single().FileName.Should().Be("ZImage fp8.safetensors", "the one click takes the model's own file, never the zip");
    }

    [Fact]
    public async Task NoPrimaryFlag_AndATrainingZipFirst_TakesTheFirstModelFile()
    {
        _checkpoint = JsonSerializer.Deserialize<CivitaiModel>($$"""
            {"id":{{CheckpointId}},"name":"Zipped","type":"Checkpoint","nsfw":false,"modelVersions":[
              {"id":{{CkV2}},"name":"v2","baseModel":"SDXL 1.0","publishedAt":"2026-11-01T00:00:00Z","files":[
                {"id":1,"sizeKB":10,"name":"training.zip","type":"Training Data","downloadUrl":"https://civitai.com/api/download/models/1"},
                {"id":2,"sizeKB":2048,"name":"zipped-a.safetensors","type":"Model","downloadUrl":"https://civitai.com/api/download/models/2"},
                {"id":3,"sizeKB":1024,"name":"zipped-b.gguf","type":"Model","downloadUrl":"https://civitai.com/api/download/models/3"}],"images":[]},
              {"id":{{CkV1}},"name":"v1","baseModel":"SDXL 1.0","publishedAt":"2026-10-01T00:00:00Z","files":[
                {"id":4,"sizeKB":10,"name":"only.zip","type":"Archive","primary":true,"downloadUrl":"https://civitai.com/api/download/models/4"}],"images":[]}]}
            """)!;

        var offer = await OfferAsync();

        var v2 = offer.Versions.Single(v => v.VersionId == CkV2);
        (v2.FileName, v2.State).Should().Be(("zipped-a.safetensors", OfferState.Free));
        offer.ProposedKind.Should().Be(DownloadKind.Checkpoint, "the proposal reads the model's own file, not the zip");
        offer.Versions.Single(v => v.VersionId == CkV1).State.Should().Be(OfferState.NoFile, "a version without a model file has nothing to download");
        (await Offers().RequestsAsync([new OfferPick(offer, [CkV2])], TargetChoice.AsSet, "a link")).Requests.Single().Key.Should().Be("civitai:file:2");
    }

    // ---- S5: a label leaves out what Civitai named in a word Studio does not know ----

    [Fact]
    public async Task AnUnknownPrecision_IsLeftOutOfTheLabel()
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Converters = { new TolerantEnumConverterFactory() } };
        var raw = JsonSerializer.Serialize(Checkpoint(), options).Replace("\"fp\":\"fp8\"", "\"fp\":\"nf4\"", StringComparison.Ordinal);
        raw.Should().Contain("\"fp\":\"nf4\"");
        _checkpoint = JsonSerializer.Deserialize<CivitaiModel>(raw, options)!;

        var label = (await OfferAsync()).Versions.Single(v => v.VersionId == CkV2).Files.Single(f => f.FileId == CkFp8).Label;

        label.Should().Be("SafeTensor").And.NotContain("fp16");
    }

    // ---- S6: the type sentence ----

    public static TheoryData<CivitaiModelType> EveryType => [.. Enum.GetValues<CivitaiModelType>()];

    [Theory]
    [MemberData(nameof(EveryType))]
    public void TheTypeSentence_NamesOnlyTypesThatReadAsAThing(CivitaiModelType type)
    {
        var expected = type switch
        {
            CivitaiModelType.TextualInversion => "This is a textual inversion. Studio does not download these yet.",
            CivitaiModelType.Hypernetwork => "This is a hypernetwork. Studio does not download these yet.",
            CivitaiModelType.AestheticGradient => "This is an aesthetic gradient. Studio does not download these yet.",
            CivitaiModelType.Controlnet => "This is a controlnet. Studio does not download these yet.",
            CivitaiModelType.Upscaler => "This is an upscaler. Studio does not download these yet.",
            CivitaiModelType.MotionModule => "This is a motion module. Studio does not download these yet.",
            _ => "Studio does not download this type yet.",
        };

        CivitaiOffers.NotDownloadedYetText(type.ToString()).Should().Be(expected);
    }

    // ---- S9: what the library holds of a model ----

    [Fact]
    public async Task ACheckpointTheLibraryHolds_IsInstalled()
    {
        _installed = () => new InstalledLoras(new HashSet<int> { CkV2 }, new HashSet<string>(StringComparer.Ordinal));

        var byId = (await OfferAsync()).Versions.Single(v => v.VersionId == CkV2);
        byId.State.Should().Be(OfferState.Installed);
        // Review round 2 (SMALL 1): the version id marks the version's own file only.
        byId.Files.Single(f => f.FileId == CkPrimary).State.Should().Be(OfferState.Installed);
        byId.Files.Single(f => f.FileId == CkFp8).State.Should().Be(OfferState.Free);

        _installed = () => new InstalledLoras(new HashSet<int>(), new HashSet<string>([CkPrimarySha.ToLowerInvariant()], StringComparer.Ordinal));
        var byHash = (await OfferAsync()).Versions.Single(v => v.VersionId == CkV2);
        byHash.State.Should().Be(OfferState.Installed);
        byHash.Files.Single(f => f.FileId == CkFp8).State.Should().Be(OfferState.Free, "only the file with that hash is held");

        var again = async () => await Offers().RequestsAsync([new OfferPick(await OfferAsync(), [CkV2])], TargetChoice.AsSet, "a link");
        (await again.Should().ThrowAsync<OfferRefusedException>()).Which.Message.Should().Be("ZImage Turbo v2 · ZImage fp16.safetensors is already downloaded.");
    }

    [Fact]
    public async Task ACheckpoint_WhileTheLibraryIsNotReady_IsFree_AndRequested()
    {
        LibraryNotReady();
        var offers = Offers();

        var found = await offers.FindAsync(CheckpointLink);
        found.Problem.Should().Be(OfferProblem.None);
        found.Offer!.Versions.Single(v => v.VersionId == CkV2).State.Should().Be(OfferState.Free);
        (await offers.RefreshAsync(found.Offer)).Problem.Should().Be(OfferProblem.None);
        (await offers.RequestsAsync([new OfferPick(found.Offer, [CkV2])], TargetChoice.AsSet, "a link")).Requests.Should().ContainSingle();
    }

    [Fact]
    public void OfferFor_UsesTheCallersSnapshot_ForAModel()
    {
        var installed = new InstalledLoras(new HashSet<int> { CkV2 }, new HashSet<string>(StringComparer.Ordinal));

        var offer = Offers().OfferFor(Checkpoint(), installed);

        offer.Versions.Single(v => v.VersionId == CkV2).State.Should().Be(OfferState.Installed);
        _library.Invocations.Should().BeEmpty();
    }
}
