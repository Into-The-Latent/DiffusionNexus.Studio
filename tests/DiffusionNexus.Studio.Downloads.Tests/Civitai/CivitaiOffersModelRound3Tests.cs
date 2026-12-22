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
/// Review round 3 of #46, the offers: what the library's version id marks when the library also holds a file of the
/// version by its hash (F2), and which failure's text is shown as the library's own sentence (F4). From the reviewer's
/// scratch tests, turned around.
/// </summary>
public sealed class CivitaiOffersModelRound3Tests
{
    private const string Loras = @"X:\Fixture\Loras";
    private const string Models = @"X:\Fixture\Models";
    private const string LoraLink = "https://civitai.com/models/2833924/mihaila-krea";
    private const string CheckpointLink = "https://civitai.com/models/500/zimage-turbo";
    private const string Fp8Sha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private readonly Mock<ICivitaiClient> _civitai = new();
    private readonly Mock<ILoraLibrary> _library = new();
    private readonly Mock<IDownloads> _downloads = new();
    private CivitaiModel _checkpoint = Checkpoint();
    private Func<InstalledLoras> _installed = () => InstalledLoras.None;

    private readonly StudioSettings _settings = new(
        UpdateChannel.Stable,
        Imported: ImportedSettings.None with
        {
            LoraFolders = [new(Loras, true)],
            BaseModelFolders = [new(Models, true, true)],
        });

    public CivitaiOffersModelRound3Tests()
    {
        _civitai.Setup(c => c.GetModelAsync(CheckpointId, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => _checkpoint);
        _civitai.Setup(c => c.GetModelAsync(ModelId, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => Model());
        _library.Setup(l => l.GetInstalledAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => _installed());
        _downloads.SetupGet(d => d.Current).Returns(DownloadsSnapshot.Empty);
    }

    private CivitaiOffers Offers()
    {
        var settings = new Mock<IStudioSettingsStore>();
        settings.Setup(s => s.LoadAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => new SettingsLoad(_settings, false));
        return new CivitaiOffers(_civitai.Object, _library.Object, _downloads.Object, settings.Object, new FakeKeys());
    }

    private void Fp8HasItsHash()
    {
        var model = Checkpoint();
        _checkpoint = model with
        {
            ModelVersions = [.. model.ModelVersions.Select(v => v.Id != CkV2 ? v : v with
            {
                Files = [.. v.Files.Select(f => f.Id == CkFp8 ? f with { Hashes = new CivitaiFileHashes { SHA256 = Fp8Sha.ToUpperInvariant() } } : f)],
            })],
        };
    }

    // ---- F2 ----

    [Fact]
    public async Task TheLibraryHoldsTheFp8ByItsHash_OnlyTheFp8IsInstalled()
    {
        Fp8HasItsHash();
        // What the library answers for one row: the fp8 file in a LoRA folder, matched to version CkV2.
        _installed = () => new InstalledLoras(new HashSet<int> { CkV2 }, new HashSet<string>(StringComparer.Ordinal) { Fp8Sha });

        var v2 = (await Offers().FindAsync(CheckpointLink)).Offer!.Versions.Single(v => v.VersionId == CkV2);

        v2.Files.Single(f => f.FileId == CkFp8).State.Should().Be(OfferState.Installed);
        v2.Files.Single(f => f.FileId == CkPrimary).State.Should().Be(OfferState.Free, "the user holds the fp8, never had the fp16");
        v2.State.Should().Be(OfferState.Free, "the version is its own file's");
        (await Offers().RequestsAsync([new OfferPick(Offers().OfferFor(_checkpoint, InstalledLoras.None), [CkV2])], TargetChoice.AsSet, "x"))
            .Requests.Should().ContainSingle("the fp16 can be downloaded");
    }

    [Fact]
    public async Task TheLibraryKnowsOnlyTheVersionId_TheOwnFileIsInstalled()
    {
        Fp8HasItsHash();
        _installed = () => new InstalledLoras(new HashSet<int> { CkV2 }, new HashSet<string>(StringComparer.Ordinal) { "bbbb" });

        var v2 = (await Offers().FindAsync(CheckpointLink)).Offer!.Versions.Single(v => v.VersionId == CkV2);

        v2.Files.Single(f => f.FileId == CkPrimary).State.Should().Be(OfferState.Installed, "the id is all that is known");
        v2.Files.Single(f => f.FileId == CkFp8).State.Should().Be(OfferState.Free);
    }

    // ---- F4 ----

    [Fact]
    public async Task ADisposedLibrary_IsNoSentenceOfTheLibrary()
    {
        _installed = () => throw new ObjectDisposedException("StudioDbContext");
        var lora = Offers().OfferFor(Model(), InstalledLoras.None);

        (await Offers().FindAsync(LoraLink)).Should().Be(new OfferAnswer(null, OfferProblem.LibraryNotReady, CivitaiOffers.LibraryUnreadableText));
        (await Offers().RefreshAsync(lora)).Text.Should().Be(CivitaiOffers.LibraryUnreadableText);
        var act = () => Offers().RequestsAsync([new OfferPick(lora, [V1])], TargetChoice.AsSet, "x");
        (await act.Should().ThrowAsync<OfferRefusedException>()).Which.Message.Should().Be(CivitaiOffers.LibraryUnreadableText);

        (await Offers().FindAsync(CheckpointLink)).Problem.Should().Be(OfferProblem.None, "a model goes on");
    }

    [Fact]
    public async Task AnInvalidOperation_ThatIsNotNotOpen_IsNoSentenceOfTheLibrary()
    {
        _installed = () => throw new InvalidOperationException("Sequence contains no elements");

        (await Offers().FindAsync(LoraLink)).Text.Should().Be(CivitaiOffers.LibraryUnreadableText);
    }

    [Theory]
    [InlineData("Studio's library is still opening.")]
    [InlineData("Studio's library could not be opened: the disk is gone")]
    public async Task ALibraryThatIsNotOpen_KeepsItsSentence(string sentence)
    {
        _installed = () => throw new LibraryNotOpenException(sentence);

        (await Offers().FindAsync(LoraLink)).Should().Be(new OfferAnswer(null, OfferProblem.LibraryNotReady, sentence));
    }
}
