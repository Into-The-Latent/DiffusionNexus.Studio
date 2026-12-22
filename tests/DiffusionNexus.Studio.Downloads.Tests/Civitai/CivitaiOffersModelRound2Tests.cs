using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Downloads.Civitai;
using DiffusionNexus.Studio.Downloads.Tests.Support;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Moq;
using Xunit;
using static DiffusionNexus.Studio.Downloads.Tests.Civitai.CivitaiFixtures;

namespace DiffusionNexus.Studio.Downloads.Tests.Civitai;

/// <summary>
/// Review round 2 of #46, the offers: a library read that fails while the library is open (BIG 1), what the library's
/// version id marks (SMALL 1), the access of a version's other files (SMALL 2), and several refused files of one version
/// (SMALL 3). Started from the reviewer's scratch tests, turned around.
/// </summary>
public sealed class CivitaiOffersModelRound2Tests
{
    private const string Loras = @"X:\Fixture\Loras";
    private const string Models = @"X:\Fixture\Models";
    private const string CheckpointLink = "https://civitai.com/models/500/zimage-turbo";
    private const string LoraLink = "https://civitai.com/models/2833924/mihaila-krea";
    private const string CouldNotRead = "Your library could not be read right now. Try again in a moment.";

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

    public CivitaiOffersModelRound2Tests()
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

    private async Task<ModelOffer> OfferAsync()
    {
        var answer = await Offers().FindAsync(CheckpointLink);
        answer.Problem.Should().Be(OfferProblem.None, answer.Text);
        return answer.Offer!;
    }

    private static DownloadJob Job(DownloadRequest request, DownloadState state = DownloadState.Done) =>
        new(Guid.NewGuid(), request, state, 1, 1, 0, DownloadFailureKind.None, null, Path.Combine(request.TargetDirectory, request.FileName),
            DateTimeOffset.UtcNow, state == DownloadState.Done ? DateTimeOffset.UtcNow : null);

    private async Task<DownloadRequest> RequestFor(ModelOffer offer, int fileId) =>
        (await Offers().RequestsAsync([new OfferPick(offer, [CkV2]) { FileIds = [fileId] }], TargetChoice.AsSet, "x")).Requests.Single();

    public static TheoryData<string> ReadErrors => ["sqlite", "io"];

    private static Exception ReadError(string kind) => kind == "sqlite"
        ? new SqliteException("database is locked", 5)
        : new IOException("disk I/O error");

    // ---- BIG 1: a read that fails while the library is open ----

    [Theory]
    [MemberData(nameof(ReadErrors))]
    public async Task AFailingLibraryRead_NeverStopsAModel(string error)
    {
        var offer = Offers().OfferFor(Checkpoint(), InstalledLoras.None);
        _installed = () => throw ReadError(error);

        var found = await Offers().FindAsync(CheckpointLink);
        found.Problem.Should().Be(OfferProblem.None);
        found.Offer!.Versions.Single(v => v.VersionId == CkV2).State.Should().Be(OfferState.Free);

        (await Offers().RefreshAsync(offer)).Problem.Should().Be(OfferProblem.None);
        (await Offers().RequestsAsync([new OfferPick(offer, [CkV2])], TargetChoice.AsSet, "x")).Requests.Should().ContainSingle();
    }

    [Theory]
    [MemberData(nameof(ReadErrors))]
    public async Task AFailingLibraryRead_RefusesALora_WithItsSentence(string error)
    {
        var lora = Offers().OfferFor(Model(), InstalledLoras.None);
        var model = Offers().OfferFor(Checkpoint(), InstalledLoras.None);
        _installed = () => throw ReadError(error);

        var requests = () => Offers().RequestsAsync([new OfferPick(lora, [V1])], TargetChoice.AsSet, "x");
        var refused = (await requests.Should().ThrowAsync<OfferRefusedException>()).Which;
        (refused.Problem, refused.Message).Should().Be((OfferProblem.LibraryNotReady, CouldNotRead));

        var mixed = () => Offers().RequestsAsync([new OfferPick(lora, [V1]), new OfferPick(model, [CkV2])], TargetChoice.AsSet, "x");
        (await mixed.Should().ThrowAsync<OfferRefusedException>()).Which.Message.Should().Be(CouldNotRead, "a LoRA is never asked for on a guess");

        (await Offers().FindAsync(LoraLink)).Should().Be(new OfferAnswer(null, OfferProblem.LibraryNotReady, CouldNotRead));
        (await Offers().RefreshAsync(lora)).Should().Be(new OfferAnswer(null, OfferProblem.LibraryNotReady, CouldNotRead));
    }

    [Fact]
    public async Task ALibraryThatIsNotOpen_KeepsItsOwnSentence_ForALora()
    {
        var lora = Offers().OfferFor(Model(), InstalledLoras.None);
        _installed = () => throw new LibraryNotOpenException("Studio's library is still opening.");

        var requests = () => Offers().RequestsAsync([new OfferPick(lora, [V1])], TargetChoice.AsSet, "x");
        (await requests.Should().ThrowAsync<OfferRefusedException>()).Which.Message.Should().Be("Studio's library is still opening.");
    }

    [Fact]
    public async Task TheCallersCancel_GoesOn()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        _library.Setup(l => l.GetInstalledAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException(cts.Token));
        var model = Offers().OfferFor(Checkpoint(), InstalledLoras.None);

        var act = () => Offers().RequestsAsync([new OfferPick(model, [CkV2])], TargetChoice.AsSet, "x", cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    // ---- SMALL 1: the library's version id marks the version's own file only ----

    [Fact]
    public async Task AVersionIdInTheLibrary_MarksOnlyTheVersionsOwnFile()
    {
        _installed = () => new InstalledLoras(new HashSet<int> { CkV2 }, new HashSet<string>(StringComparer.Ordinal));

        var v2 = (await OfferAsync()).Versions.Single(v => v.VersionId == CkV2);

        v2.State.Should().Be(OfferState.Installed);
        v2.Files.Single(f => f.FileId == CkPrimary).State.Should().Be(OfferState.Installed);
        v2.Files.Single(f => f.FileId == CkFp8).State.Should().Be(OfferState.Free, "the library holds the fp16 (its own file), not the fp8");

        var made = await Offers().RequestsAsync([new OfferPick(Offers().OfferFor(Checkpoint(), InstalledLoras.None), [CkV2]) { FileIds = [CkFp8] }], TargetChoice.AsSet, "x");
        made.Requests.Should().ContainSingle("the fp8 was never downloaded");
    }

    // ---- SMALL 2: the other files of an early-access or paid version ----

    public static TheoryData<string> Access => ["early", "paid"];

    [Theory]
    [MemberData(nameof(Access))]
    public async Task AnEarlyAccessOrPaidVersion_KeepsItsOtherFilesClosed(string access)
    {
        var model = Checkpoint();
        var v2 = model.ModelVersions.Single(v => v.Id == CkV2);
        v2 = access == "early"
            ? v2 with { EarlyAccessDeadline = DateTimeOffset.UtcNow.AddYears(50) }
            : v2 with { PaidAccess = new CivitaiPaidAccess { Permanent = true } };
        _checkpoint = model with { ModelVersions = [.. model.ModelVersions.Select(v => v.Id == CkV2 ? v2 : v)] };
        var expected = access == "early" ? OfferState.EarlyAccess : OfferState.Paid;

        var offer = await OfferAsync();
        var own = await RequestFor(offer, CkPrimary);
        var gguf = await RequestFor(offer, CkGguf);
        _queue = new DownloadsSnapshot([Job(own), Job(gguf, DownloadState.Queued)], false);

        var again = (await OfferAsync()).Versions.Single(v => v.VersionId == CkV2);
        again.Files.Single(f => f.FileId == CkPrimary).State.Should().Be(OfferState.Installed);
        again.Files.Single(f => f.FileId == CkGguf).State.Should().Be(OfferState.InQueue);
        again.Files.Single(f => f.FileId == CkFp8).State.Should().Be(expected, "the fp8 is still behind the version's access");
    }

    // ---- SMALL 3: several refused files of one version ----

    [Fact]
    public async Task TwoRefusedFilesOfOneVersion_AreNamedEach_AndTheFreeOneIsRequested()
    {
        var offer = await OfferAsync();
        _queue = new DownloadsSnapshot([Job(await RequestFor(offer, CkPrimary)), Job(await RequestFor(offer, CkFp8))], false);

        var made = await Offers().RequestsAsync([new OfferPick(offer, [CkV2]) { FileIds = [CkPrimary, CkFp8, CkGguf] }], TargetChoice.AsSet, "x");

        made.AlreadyInstalled.Should().Equal(
            new InstalledVersion(CheckpointId, CkV2, "ZImage Turbo v2 · ZImage fp16.safetensors is already downloaded.") { FileId = CkPrimary },
            new InstalledVersion(CheckpointId, CkV2, "ZImage Turbo v2 · ZImage fp8.safetensors is already downloaded.") { FileId = CkFp8 });
        made.Requests.Select(r => r.Key).Should().Equal($"civitai:file:{CkGguf}");
    }

    [Fact]
    public async Task AVersionWithOneModelFile_KeepsTheShortSentence()
    {
        var offer = await OfferAsync();
        _queue = new DownloadsSnapshot([Job((await Offers().RequestsAsync([new OfferPick(offer, [CkV1])], TargetChoice.AsSet, "x")).Requests.Single())], false);

        var again = () => Offers().RequestsAsync([new OfferPick(offer, [CkV1])], TargetChoice.AsSet, "x");

        (await again.Should().ThrowAsync<OfferRefusedException>()).Which.Message.Should().Be("ZImage Turbo v1 is already downloaded.");
    }
}
