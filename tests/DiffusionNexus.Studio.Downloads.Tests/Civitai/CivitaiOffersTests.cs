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

/// <summary>What Civitai offers for a link, against a fake client fed with model JSON. Nothing here calls Civitai.</summary>
public sealed class CivitaiOffersTests
{
    private const string Root = @"X:\Fixture\Loras";
    private const string Link = "https://civitai.com/models/2833924/mihaila-krea";

    private readonly Mock<ICivitaiClient> _civitai = new();
    private readonly Mock<ILoraLibrary> _library = new();
    private readonly Mock<IDownloads> _downloads = new();
    private readonly FakeKeys _keys = new();
    private StudioSettings _settings = new(UpdateChannel.Stable, Imported: ImportedSettings.None with { LoraFolders = [new(Root, true)] });

    public CivitaiOffersTests()
    {
        _civitai.Setup(c => c.GetModelAsync(ModelId, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => Model());
        _library.Setup(l => l.GetInstalledAsync(It.IsAny<CancellationToken>())).ReturnsAsync(InstalledLoras.None);
        _downloads.SetupGet(d => d.Current).Returns(DownloadsSnapshot.Empty);
    }

    private CivitaiOffers Offers()
    {
        var settings = new Mock<IStudioSettingsStore>();
        settings.Setup(s => s.LoadAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => new SettingsLoad(_settings, false));
        return new CivitaiOffers(_civitai.Object, _library.Object, _downloads.Object, settings.Object, _keys);
    }

    private async Task<ModelOffer> OfferAsync(string link = Link)
    {
        var answer = await Offers().FindAsync(link);
        answer.Problem.Should().Be(OfferProblem.None, answer.Text);
        return answer.Offer!;
    }

    // ---- Links ----

    [Theory]
    [InlineData("https://civitai.com/models/2833924", true)]
    [InlineData("https://civitai.com/models/2833924/mihaila-krea?modelVersionId=3198110", true)]
    [InlineData("https://civitai.red/models/2833924", true)]
    [InlineData("civitai.com/models/2833924", true)]
    [InlineData("https://civitai.com/api/download/models/3198110", true)]
    [InlineData("https://civitai.com/images/139221483", false)]
    [InlineData("2833924", false)]
    [InlineData("mihaila krea", false)]
    [InlineData("https://civitai.com/user/kestinek", false)]
    [InlineData("https://example.com/models/2833924", false)]
    public void IsModelLink(string text, bool expected) => Offers().IsModelLink(text).Should().Be(expected);

    [Fact]
    public async Task Find_AModel_GivesItsVersions_NewestFirst()
    {
        var offer = await OfferAsync();

        offer.ModelId.Should().Be(ModelId);
        offer.Name.Should().Be("Mihaila Krea");
        offer.Creator.Should().Be("kestinek");
        offer.Type.Should().Be("LORA");
        offer.IsLora.Should().BeTrue();
        offer.Category.Should().Be("Character");
        offer.Versions.Select(v => v.VersionId).Should().Equal(NoFile, Paid, EarlyAccess, V2, V1);
        offer.LinkedVersionId.Should().Be(NoFile, "without a version in the link it is the newest");

        var v1 = offer.Versions.Single(v => v.VersionId == V1);
        (v1.Name, v1.BaseModel, v1.FileName, v1.State).Should().Be(("V1", "Krea 2", "Mihaila Krea V1.safetensors", OfferState.Free));
        v1.SizeBytes.Should().Be((long)Math.Round(223231.3515625 * 1024));
    }

    [Fact]
    public async Task Find_AVersionLink_TicksThatVersion()
    {
        var offer = await OfferAsync(Link + "?modelVersionId=3198110");

        offer.LinkedVersionId.Should().Be(V1);
    }

    [Fact]
    public async Task Find_VersionOnlyLink_FindsItsModel()
    {
        _civitai.Setup(c => c.GetModelVersionAsync(V2, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Version(V2));

        var offer = await OfferAsync("https://civitai.com/api/download/models/3300000");

        offer.ModelId.Should().Be(ModelId);
        offer.LinkedVersionId.Should().Be(V2);
    }

    [Fact]
    public async Task Find_SendsTheKey_ToTheClient()
    {
        _keys.Civitai = "fixture-key";

        await OfferAsync();

        _civitai.Verify(c => c.GetModelAsync(ModelId, "fixture-key", It.IsAny<CancellationToken>()));
    }

    // ---- By model id (the LoRA Viewer, #45) ----

    [Fact]
    public async Task ById_GivesTheOffer_NewestFirst()
    {
        var answer = await Offers().FindAsync(ModelId);

        answer.Problem.Should().Be(OfferProblem.None, answer.Text);
        answer.Offer!.ModelId.Should().Be(ModelId);
        answer.Offer.Versions.Select(v => v.VersionId).Should().Equal(NoFile, Paid, EarlyAccess, V2, V1);
        answer.Offer.LinkedVersionId.Should().Be(NoFile, "an id names no version: the newest is the one ticked");
        answer.Offer.Versions.Single(v => v.VersionId == V1).State.Should().Be(OfferState.Free);
    }

    [Theory]
    [InlineData(ModelId)]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task ById_UnknownModel_IsNotFound(int modelId)
    {
        _civitai.Setup(c => c.GetModelAsync(ModelId, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync((CivitaiModel?)null);

        var answer = await Offers().FindAsync(modelId);

        answer.Should().Be(new OfferAnswer(null, OfferProblem.NotFound, "Civitai has no model under this link."));
        if (modelId <= 0)
            _civitai.Invocations.Should().BeEmpty("an id that is no model id is never sent");
    }

    [Fact]
    public async Task ById_TooManyRequests_IsTryLater_WithTheWait()
    {
        _civitai.Setup(c => c.GetModelAsync(ModelId, It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CivitaiRateLimitedException("Too many requests.", TimeSpan.FromSeconds(30)));

        var answer = await Offers().FindAsync(ModelId);

        answer.Should().Be(new OfferAnswer(null, OfferProblem.TryLater, "Civitai asks to wait a moment.", TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public async Task ById_ABrokenConnection_IsFailed()
    {
        _civitai.Setup(c => c.GetModelAsync(ModelId, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("No such host."));

        (await Offers().FindAsync(ModelId)).Should().Be(new OfferAnswer(null, OfferProblem.Failed, "Civitai could not be reached."));
    }

    [Fact]
    public async Task ById_WhileTheLibraryOpens_IsLibraryNotReady()
    {
        _library.Setup(l => l.GetInstalledAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new LibraryNotOpenException("Studio's library is still opening."));

        var answer = await Offers().FindAsync(ModelId);

        answer.Should().Be(new OfferAnswer(null, OfferProblem.LibraryNotReady, "Studio's library is still opening."));
    }

    [Fact]
    public async Task ById_AsksCivitaiOnce()
    {
        _keys.Civitai = "fixture-key";

        await Offers().FindAsync(ModelId);

        _civitai.Verify(c => c.GetModelAsync(ModelId, "fixture-key", It.IsAny<CancellationToken>()), Times.Once());
        _civitai.VerifyNoOtherCalls();
    }

    // ---- States ----

    [Fact]
    public async Task States_Installed_ByVersionId()
    {
        _library.Setup(l => l.GetInstalledAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new InstalledLoras(new HashSet<int> { V1 }, new HashSet<string>()));

        (await OfferAsync()).Versions.Single(v => v.VersionId == V1).State.Should().Be(OfferState.Installed);
    }

    [Fact]
    public async Task States_Installed_ByHash()
    {
        _library.Setup(l => l.GetInstalledAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new InstalledLoras(new HashSet<int>(), new HashSet<string> { V2Sha.ToLowerInvariant() }));

        (await OfferAsync()).Versions.Single(v => v.VersionId == V2).State.Should().Be(OfferState.Installed);
    }

    [Fact]
    public async Task States_InQueue()
    {
        var request = (await Offers().RequestsAsync(await OfferAsync(), [V2], TargetChoice.AsSet, "a link")).Requests.Single();
        _downloads.SetupGet(d => d.Current).Returns(new DownloadsSnapshot(
            [new DownloadJob(Guid.NewGuid(), request, DownloadState.Running, 0, null, 0, DownloadFailureKind.None, null, null, DateTimeOffset.UtcNow, null)], false));

        (await OfferAsync()).Versions.Single(v => v.VersionId == V2).State.Should().Be(OfferState.InQueue);
    }

    [Theory]
    [InlineData(DownloadState.Failed)]
    [InlineData(DownloadState.Done)]
    public async Task States_AFailedOrDoneJob_IsNotInQueue(DownloadState state)
    {
        // Found in the running app: a version whose download had failed showed "Downloading" and could not be ticked again.
        var request = (await Offers().RequestsAsync(await OfferAsync(), [V2], TargetChoice.AsSet, "a link")).Requests.Single();
        _downloads.SetupGet(d => d.Current).Returns(new DownloadsSnapshot(
            [new DownloadJob(Guid.NewGuid(), request, state, 0, null, 0, DownloadFailureKind.NeedsKey, "x", null, DateTimeOffset.UtcNow, null)], false));

        (await OfferAsync()).Versions.Single(v => v.VersionId == V2).State.Should().Be(OfferState.Free);
    }

    [Fact]
    public async Task States_Paid()
    {
        (await OfferAsync()).Versions.Single(v => v.VersionId == Paid).State.Should().Be(OfferState.Paid);
    }

    [Fact]
    public async Task States_EarlyAccess_WithItsDate()
    {
        var version = (await OfferAsync()).Versions.Single(v => v.VersionId == EarlyAccess);

        version.State.Should().Be(OfferState.EarlyAccess);
        version.FreeAt.Should().Be(new DateTimeOffset(2126, 1, 1, 0, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public async Task States_NoFile()
    {
        (await OfferAsync()).Versions.Single(v => v.VersionId == NoFile).State.Should().Be(OfferState.NoFile);
    }

    // ---- Problems ----

    [Fact]
    public async Task Find_NotALora_SaysSo()
    {
        _civitai.Setup(c => c.GetModelAsync(ModelId, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => Model(type: "Checkpoint"));

        var offer = await OfferAsync();

        offer.IsLora.Should().BeFalse();
        offer.Type.Should().Be("Checkpoint");
    }

    [Fact]
    public async Task Find_TooManyRequests_IsTryLater()
    {
        _civitai.Setup(c => c.GetModelAsync(ModelId, It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CivitaiRateLimitedException("Too many requests.", TimeSpan.FromSeconds(30)));

        var answer = await Offers().FindAsync(Link);

        answer.Should().Be(new OfferAnswer(null, OfferProblem.TryLater, "Civitai asks to wait a moment.", TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public async Task Find_404_IsNotFound()
    {
        _civitai.Setup(c => c.GetModelAsync(ModelId, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync((CivitaiModel?)null);

        var answer = await Offers().FindAsync(Link);

        answer.Should().Be(new OfferAnswer(null, OfferProblem.NotFound, "Civitai has no model under this link."));
    }

    [Fact]
    public async Task Find_Unreachable_IsFailed()
    {
        _civitai.Setup(c => c.GetModelAsync(ModelId, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("No such host."));

        (await Offers().FindAsync(Link)).Should().Be(new OfferAnswer(null, OfferProblem.Failed, "Civitai could not be reached."));
    }

    [Fact]
    public async Task Find_NotAModelLink_IsNotAModel()
    {
        (await Offers().FindAsync("https://civitai.com/images/1")).Problem.Should().Be(OfferProblem.NotAModel);
        _civitai.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Find_WhileTheLibraryOpens_IsAProblem_NeverNothingInstalled()
    {
        _library.Setup(l => l.GetInstalledAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new LibraryNotOpenException("Studio's library is still opening."));

        var answer = await Offers().FindAsync(Link);

        answer.Should().Be(new OfferAnswer(null, OfferProblem.LibraryNotReady, "Studio's library is still opening."));
    }

    // ---- Requests ----

    [Fact]
    public async Task Requests_CarryKeyUrlHashSuffixAndPayload()
    {
        var offer = await OfferAsync();

        var request = (await Offers().RequestsAsync(offer, [V1], TargetChoice.AsSet, "a link")).Requests.Single();

        request.Key.Should().Be($"civitai:file:{V1File}");
        request.Title.Should().Be("Mihaila Krea");
        request.Detail.Should().Be("V1 · Krea 2");
        request.Kind.Should().Be(DownloadKind.Lora);
        request.Url.Should().Be("https://civitai.com/api/download/models/3198110");
        request.Auth.Should().Be(DownloadAuth.Civitai);
        request.FileName.Should().Be("Mihaila Krea V1.safetensors");
        request.TargetDirectory.Should().Be(Path.Combine(Root, "Krea 2", "Character"));
        request.SizeBytes.Should().Be((long)Math.Round(223231.3515625 * 1024));
        request.Sha256.Should().Be(V1Sha);
        request.CollisionSuffix.Should().Be(V1.ToString());
        request.AskedBy.Should().Be("a link");
        request.IsNsfw.Should().BeFalse();
        request.PictureUrl.Should().Be(offer.SafePictureUrl);

        var lora = JsonSerializer.Deserialize<LoraToAdd>(request.Payload!)!;
        lora.Model.CivitaiModelId.Should().Be(ModelId);
        lora.Version.CivitaiVersionId.Should().Be(V1);
        lora.Version.TriggerWords.Should().Equal("mihaila");
        lora.File.CivitaiFileId.Should().Be(V1File);
        lora.File.Sha256.Should().Be(V1Sha);
        lora.File.LocalPath.Should().BeNull("the path is known only when the file has arrived");
    }

    [Fact]
    public async Task Requests_OfSeveralVersions_InTheOffersOrder_WithoutTheOnesWithoutAFile()
    {
        var offer = await OfferAsync();

        var requests = (await Offers().RequestsAsync(offer, [V1, NoFile, V2], TargetChoice.AsSet, "a link")).Requests;

        requests.Select(r => r.CollisionSuffix).Should().Equal(V2.ToString(), V1.ToString());
    }

    [Fact]
    public async Task Requests_NeverHoldAKey()
    {
        const string key = "fixture-civitai-key-never-in-a-request";
        _keys.Civitai = key;
        var offer = await OfferAsync();

        var requests = (await Offers().RequestsAsync(offer, [V1, V2], TargetChoice.AsSet, "a link")).Requests;

        JsonSerializer.Serialize(requests).Should().NotContain(key);
        requests.Select(r => r.ToString()).Should().NotContain(t => t.Contains(key));
    }

    [Fact]
    public async Task Target_FollowsTheSettings()
    {
        var offer = await OfferAsync();
        var v1 = offer.Versions.Single(v => v.VersionId == V1);
        var offers = Offers();

        (await offers.TargetDirectoryAsync(offer, v1, TargetChoice.AsSet)).Should().Be(Path.Combine(Root, "Krea 2", "Character"));
        (await offers.TargetDirectoryAsync(offer, v1, TargetChoice.Below(null, false, false))).Should().Be(Root, "both ticks off puts it in the folder itself");
        (await offers.TargetDirectoryAsync(offer, v1, TargetChoice.Below(@"Y:\Other", true, true))).Should().Be(Path.Combine(@"Y:\Other", "Krea 2", "Character"));

        _settings = _settings with { LoraSortByCategory = false };
        (await offers.TargetDirectoryAsync(offer, v1, TargetChoice.AsSet)).Should().Be(Path.Combine(Root, "Krea 2"));

        _settings = _settings with { LoraSortByBaseModel = false };
        (await offers.TargetDirectoryAsync(offer, v1, TargetChoice.AsSet)).Should().Be(Root);

        _settings = _settings with { Imported = ImportedSettings.None };
        (await offers.TargetDirectoryAsync(offer, v1, TargetChoice.AsSet)).Should().BeNull("no LoRA folder is set");
    }

    // ---- #71: below a folder with the choice's own ticks ----

    [Fact]
    public async Task TargetDirectory_Below_UsesTheChoicesTicks_NotTheSettings()
    {
        var offer = await OfferAsync();
        var v1 = offer.Versions.Single(v => v.VersionId == V1);

        // The settings have both ticks on.
        (await Offers().TargetDirectoryAsync(offer, v1, TargetChoice.Below(null, true, false))).Should().Be(Path.Combine(Root, "Krea 2"));
        (await Offers().TargetDirectoryAsync(offer, v1, TargetChoice.Below(null, false, true))).Should().Be(Path.Combine(Root, "Character"));
        (await Offers().TargetDirectoryAsync(offer, v1, TargetChoice.Below(null, false, false))).Should().Be(Root);

        _settings = _settings with { LoraSortByBaseModel = false, LoraSortByCategory = false };
        (await Offers().TargetDirectoryAsync(offer, v1, TargetChoice.Below(null, true, true))).Should().Be(Path.Combine(Root, "Krea 2", "Character"));
    }

    [Fact]
    public async Task TargetDirectory_Below_AFolder_IsItsRoot()
    {
        var offer = await OfferAsync();
        var v1 = offer.Versions.Single(v => v.VersionId == V1);

        (await Offers().TargetDirectoryAsync(offer, v1, TargetChoice.Below(@"Y:\Second", true, true))).Should().Be(@"Y:\Second\Krea 2\Character");
        (await Offers().TargetDirectoryAsync(offer, v1, TargetChoice.Exactly(@"Y:\Second"))).Should().Be(@"Y:\Second", "nothing is added to an exact folder");
    }

    [Fact]
    public async Task Requests_Below_GoWhereTargetDirectorySays()
    {
        var offer = await OfferAsync();
        var v1 = offer.Versions.Single(v => v.VersionId == V1);
        var choice = TargetChoice.Below(null, false, true);

        var request = (await Offers().RequestsAsync(offer, [V1], choice, "a link")).Requests.Single();

        request.TargetDirectory.Should().Be(Path.Combine(Root, "Character"));
        request.TargetDirectory.Should().Be(await Offers().TargetDirectoryAsync(offer, v1, choice));
        (await Offers().RequestsAsync(offer, [V1], TargetChoice.Exactly(@"Y:\Second"), "a link")).Requests.Single().TargetDirectory.Should().Be(@"Y:\Second");
    }

    [Fact]
    public async Task Target_ATakenDownloadFolder_IsTheChosenOne()
    {
        _settings = _settings with
        {
            Imported = ImportedSettings.None with { LoraFolders = [new(Root, true), new(@"Y:\Second", true)] },
            LoraDownloadFolder = @"Y:\Second",
        };
        var offer = await OfferAsync();

        (await Offers().TargetDirectoryAsync(offer, offer.Versions.Single(v => v.VersionId == V1), TargetChoice.Below(null, false, false))).Should().Be(@"Y:\Second");
    }

    // ---- An offer for a model a search has (Browse Civitai, #44) ----

    [Fact]
    public void OfferFor_AsksCivitaiNothing_AndCarriesTheCardsNumbers()
    {
        var model = Model() with { Stats = new CivitaiModelStats { DownloadCount = 1234, ThumbsUpCount = 56 } };
        var installed = new InstalledLoras(new HashSet<int> { V1 }, new HashSet<string>(StringComparer.Ordinal));

        var offer = Offers().OfferFor(model, installed);

        _civitai.Invocations.Should().BeEmpty();
        offer.Versions.Single(v => v.VersionId == V1).State.Should().Be(OfferState.Installed, "what is installed is the caller's snapshot");
        offer.Versions.Single(v => v.VersionId == V2).State.Should().Be(OfferState.Free);
        offer.LinkedVersionId.Should().Be(NoFile, "without a link it is the newest");
        (offer.DownloadCount, offer.ThumbsUpCount).Should().Be((1234, 56));
        offer.PictureRatio.Should().BeApproximately(768.0 / 1152, 0.0001);
        offer.SafePictureRatio.Should().BeApproximately(768.0 / 1152, 0.0001);
        offer.IsVideoOnly.Should().BeFalse();
    }

    [Fact]
    public void OfferFor_ALinkedVersion_IsTheOneTicked()
    {
        Offers().OfferFor(Model(), InstalledLoras.None, V2).LinkedVersionId.Should().Be(V2);
        Offers().OfferFor(Model(), InstalledLoras.None, 999).LinkedVersionId.Should().Be(NoFile, "a version the model does not list is the newest");
    }

    [Fact]
    public async Task OfferFor_TheRequests_NeedNoSecondCall()
    {
        var offer = Offers().OfferFor(Model(), InstalledLoras.None);

        var requests = (await Offers().RequestsAsync(offer, [V2], TargetChoice.Below(null, false, false), "Browse")).Requests;

        requests.Should().ContainSingle().Which.AskedBy.Should().Be("Browse");
        _civitai.Invocations.Should().BeEmpty();
    }

    // ---- Review round 1 of #44: the root guards ----

    [Theory]
    [InlineData("TextualInversion", "This is a textual inversion. Studio does not download these yet.")]
    [InlineData("Hypernetwork", "This is a hypernetwork. Studio does not download these yet.")]
    [InlineData("Other", "Studio does not download this type yet.")]
    public async Task Requests_ForAModelThatIsNotALora_AreNeverMade(string type, string sentence)
    {
        var offer = Offers().OfferFor(Model(type), InstalledLoras.None);

        var act = () => Offers().RequestsAsync(offer, [V2], TargetChoice.AsSet, "Browse");

        var refused = (await act.Should().ThrowAsync<OfferRefusedException>()).Which;
        refused.Problem.Should().Be(OfferProblem.NotALora);
        refused.Message.Should().Be(sentence);
        CivitaiOffers.NotDownloadedYetText(type).Should().Be(sentence);
    }

    [Fact]
    public async Task Requests_WhileTheLibraryOpens_AreRefused()
    {
        var offer = Offers().OfferFor(Model(), InstalledLoras.None);
        _library.Setup(l => l.GetInstalledAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new LibraryNotOpenException("Studio's library is still opening."));

        var act = () => Offers().RequestsAsync(offer, [V2], TargetChoice.AsSet, "Browse");

        var refused = (await act.Should().ThrowAsync<OfferRefusedException>()).Which;
        refused.Problem.Should().Be(OfferProblem.LibraryNotReady);
        refused.Message.Should().Be("Studio's library is still opening.");
    }

    [Fact]
    public async Task Refresh_JudgesAnOfferAgain_WithoutAskingCivitai()
    {
        var offer = Offers().OfferFor(Model(), InstalledLoras.None);
        _library.Setup(l => l.GetInstalledAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new InstalledLoras(new HashSet<int> { V2 }, new HashSet<string>(StringComparer.Ordinal)));

        var answer = await Offers().RefreshAsync(offer);

        answer.Problem.Should().Be(OfferProblem.None);
        answer.Offer!.Versions.Single(v => v.VersionId == V2).State.Should().Be(OfferState.Installed);
        _civitai.Invocations.Should().BeEmpty();
    }

    [Fact]
    public async Task Refresh_WhileTheLibraryOpens_IsLibraryNotReady()
    {
        var offer = Offers().OfferFor(Model(), InstalledLoras.None);
        _library.Setup(l => l.GetInstalledAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new LibraryNotOpenException("Studio's library is still opening."));

        var answer = await Offers().RefreshAsync(offer);

        (answer.Problem, answer.Text).Should().Be((OfferProblem.LibraryNotReady, "Studio's library is still opening."));
        answer.Offer.Should().BeNull("never \"nothing installed\"");
    }
    // ---- Review round 2 of #44: what is installed is never asked for again ----

    public static TheoryData<string, bool> InstalledBy => new() { { "id", false }, { "id", true }, { "hash", false }, { "hash", true } };

    [Theory]
    [MemberData(nameof(InstalledBy))]
    public async Task Requests_ForAnInstalledVersion_AreNeverMade(string by, bool several)
    {
        // The offer was made when nothing was installed (a page's old snapshot); the library has V2 now.
        var offer = Offers().OfferFor(Model(), InstalledLoras.None);
        _library.Setup(l => l.GetInstalledAsync(It.IsAny<CancellationToken>())).ReturnsAsync(by == "id"
            ? new InstalledLoras(new HashSet<int> { V2 }, new HashSet<string>(StringComparer.Ordinal))
            : new InstalledLoras(new HashSet<int>(), new HashSet<string>(StringComparer.Ordinal) { V2Sha.ToLowerInvariant() }));

        if (!several)
        {
            var act = () => Offers().RequestsAsync(offer, [V2], TargetChoice.AsSet, "Browse");

            var refused = (await act.Should().ThrowAsync<OfferRefusedException>()).Which;
            refused.Problem.Should().Be(OfferProblem.AlreadyInstalled);
            refused.Message.Should().Be("Mihaila Krea V2 is already in your library.");
            return;
        }

        var made = await Offers().RequestsAsync(offer, [V1, V2], TargetChoice.AsSet, "Browse");
        made.Requests.Select(r => r.CollisionSuffix).Should().Equal(V1.ToString());
        made.AlreadyInstalled.Should().Equal(new InstalledVersion(ModelId, V2, "Mihaila Krea V2 is already in your library."));

        // The same through the plural form, for the dialog of several.
        var picks = await Offers().RequestsAsync([new OfferPick(offer, [V2]), new OfferPick(offer with { Name = "Second" }, [V1])], TargetChoice.AsSet, "Browse");
        picks.Requests.Select(r => r.CollisionSuffix).Should().Equal(V1.ToString());
        picks.AlreadyInstalled.Select(i => i.Text).Should().Equal("Mihaila Krea V2 is already in your library.");

        var onePick = () => Offers().RequestsAsync([new OfferPick(offer, [V2])], TargetChoice.AsSet, "Browse");
        (await onePick.Should().ThrowAsync<OfferRefusedException>()).Which.Problem.Should().Be(OfferProblem.AlreadyInstalled);
    }

    [Fact]
    public async Task Plural_ReadTheLibraryOnce()
    {
        var offers = Offers();
        var many = Enumerable.Range(0, 5).Select(i => offers.OfferFor(Model(), InstalledLoras.None) with { Name = $"M{i}" }).ToList();

        var answers = await offers.RefreshAsync(many);
        answers.Should().HaveCount(5).And.OnlyContain(a => a.Problem == OfferProblem.None);
        _library.Verify(l => l.GetInstalledAsync(It.IsAny<CancellationToken>()), Times.Once());

        var made = await offers.RequestsAsync([.. many.Select(o => new OfferPick(o, [V1]))], TargetChoice.AsSet, "Browse");
        made.Requests.Should().HaveCount(5);
        _library.Verify(l => l.GetInstalledAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
        _civitai.Invocations.Should().BeEmpty();
    }

    [Fact]
    public async Task Plural_WhileTheLibraryOpens_EveryAnswerSaysSo()
    {
        var offers = Offers();
        _library.Setup(l => l.GetInstalledAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new LibraryNotOpenException("Studio's library is still opening."));

        var answers = await offers.RefreshAsync([offers.OfferFor(Model(), InstalledLoras.None), offers.OfferFor(Model(), InstalledLoras.None)]);

        answers.Should().HaveCount(2).And.OnlyContain(a => a.Problem == OfferProblem.LibraryNotReady && a.Offer == null);
        var act = () => offers.RequestsAsync([new OfferPick(offers.OfferFor(Model(), InstalledLoras.None), [V1])], TargetChoice.AsSet, "Browse");
        (await act.Should().ThrowAsync<OfferRefusedException>()).Which.Problem.Should().Be(OfferProblem.LibraryNotReady);
    }

    // ---- A pick that names the file's hash (#47: a waitlisted file followed to a new version) ----

    private const string OursSha = "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC";

    /// <summary>The page with V2 carrying a second file beside its primary: the one a waitlist entry followed by its hash.</summary>
    private static CivitaiModel WithSecondFile(string? secondUrl)
    {
        var model = Model();
        return model with
        {
            ModelVersions =
            [
                .. model.ModelVersions.Select(v => v.Id != V2 ? v : v with
                {
                    Files =
                    [
                        .. v.Files,
                        new CivitaiModelFile
                        {
                            Id = 3200009, Name = "Ours.safetensors", Primary = false, SizeKB = 2048, DownloadUrl = secondUrl,
                            Hashes = new CivitaiFileHashes { SHA256 = OursSha },
                        },
                    ],
                }),
            ],
        };
    }

    [Fact]
    public async Task APickWithAHash_TakesThatFile_ElseThePrimary()
    {
        var offers = Offers();
        var offer = offers.OfferFor(WithSecondFile("https://civitai.com/api/download/models/3300000?fileId=3200009"), InstalledLoras.None);

        // The hash names the second file (any case): its key, name, address, size and hash, and the payload's file.
        var ours = (await offers.RequestsAsync([new OfferPick(offer, [V2]) { Sha256 = OursSha.ToLowerInvariant() }], TargetChoice.AsSet, "Waitlist")).Requests.Single();
        (ours.Key, ours.FileName, ours.Url, ours.SizeBytes, ours.Sha256).Should().Be(
            ("civitai:file:3200009", "Ours.safetensors", "https://civitai.com/api/download/models/3300000?fileId=3200009", 2048L * 1024, OursSha));
        JsonSerializer.Deserialize<LoraToAdd>(ours.Payload!)!.File.Name.Should().Be("Ours.safetensors");

        // A hash the version does not have, or none: the primary.
        var other = (await offers.RequestsAsync([new OfferPick(offer, [V2]) { Sha256 = "DDDD" }], TargetChoice.AsSet, "Waitlist")).Requests.Single();
        other.FileName.Should().Be("Mihaila Krea V2.safetensors");
        (await offers.RequestsAsync([new OfferPick(offer, [V2])], TargetChoice.AsSet, "Waitlist")).Requests.Single().FileName.Should().Be("Mihaila Krea V2.safetensors");
    }

    [Fact]
    public async Task APickWithAHash_OfAFileWithoutAnAddress_TakesThePrimary()
    {
        var offers = Offers();
        var offer = offers.OfferFor(WithSecondFile(secondUrl: null), InstalledLoras.None);

        var request = (await offers.RequestsAsync([new OfferPick(offer, [V2]) { Sha256 = OursSha }], TargetChoice.AsSet, "Waitlist")).Requests.Single();

        // The version's own address downloads its primary file: never the second file's name over the primary's bytes.
        request.FileName.Should().Be("Mihaila Krea V2.safetensors");
    }

    [Fact]
    public async Task APickWithAHash_OfAFileTheLibraryHas_IsRefused()
    {
        _library.Setup(l => l.GetInstalledAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new InstalledLoras(new HashSet<int>(), new HashSet<string>(StringComparer.Ordinal) { OursSha.ToLowerInvariant() }));
        var offers = Offers();
        var offer = offers.OfferFor(WithSecondFile("https://civitai.com/x"), InstalledLoras.None);

        var act = () => offers.RequestsAsync([new OfferPick(offer, [V2]) { Sha256 = OursSha }], TargetChoice.AsSet, "Waitlist");

        (await act.Should().ThrowAsync<OfferRefusedException>()).Which.Problem.Should().Be(OfferProblem.AlreadyInstalled);
    }
}
