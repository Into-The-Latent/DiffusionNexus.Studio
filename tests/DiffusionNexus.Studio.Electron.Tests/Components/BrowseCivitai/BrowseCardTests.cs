using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Downloads.Civitai;
using DiffusionNexus.Studio.Downloads.Civitai.Browse;
using DiffusionNexus.Studio.Electron.Components.Pages.BrowseCivitai;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.BrowseCivitai;

/// <summary>
/// A card's one badge for what is installed (#63): "Installed" when the newest is the only installed version, else
/// "N versions installed". The other version is often for another base model, not an older one. And a pasted link's NSFW
/// model in SFW mode (#63): shown, its picture blurred when it has no safe one.
/// </summary>
public sealed class BrowseCardTests
{
    private static readonly IReadOnlySet<int> NothingRunning = new HashSet<int>();

    private static ModelOffer Offer(bool model, params OfferState[] states) =>
        new(1, "Model 1", "maker", model ? "Checkpoint" : "LORA", null, false, null, null,
            [.. states.Select((s, i) => new VersionOffer(100 - i, $"v{states.Length - i}", "SDXL 1.0", 1024, s, null, $"v{i}.safetensors"))],
            null, !model)
        {
            IsModel = model,
        };

    private static BrowseCard Card(ModelOffer offer) =>
        BrowseCard.Of(new BrowseResult(new CivitaiModel { Id = offer.ModelId, Name = offer.Name }, false, false, false, false, false), offer, NothingRunning);

    // The newest version first, as the offers list them.
    public static TheoryData<OfferState[], int, string?> Badges => new()
    {
        { [OfferState.Free], 0, null },
        { [OfferState.Installed], 1, "Installed" },
        { [OfferState.Installed, OfferState.Free], 1, "Installed" },
        { [OfferState.Free, OfferState.Installed], 1, "1 version installed" },
        { [OfferState.Free, OfferState.Installed, OfferState.Installed], 2, "2 versions installed" },
        { [OfferState.Installed, OfferState.Installed], 2, "2 versions installed" },
        { [OfferState.Installed, OfferState.Free, OfferState.Installed], 2, "2 versions installed" },
        { [OfferState.EarlyAccess, OfferState.Installed, OfferState.Installed, OfferState.Installed], 3, "3 versions installed" },
    };

    [Theory]
    [MemberData(nameof(Badges))]
    public void ALora_CountsItsInstalledVersions(OfferState[] states, int count, string? badge)
    {
        var card = Card(Offer(model: false, states));

        card.InstalledVersions.Should().Be(count);
        card.InstalledBadge.Should().Be(badge);
    }

    [Theory]
    [MemberData(nameof(Badges))]
    public void AModel_FollowsTheSameRule(OfferState[] states, int count, string? badge)
    {
        var card = Card(Offer(model: true, states));

        card.InstalledVersions.Should().Be(count);
        card.InstalledBadge.Should().Be(badge);
    }

    private const string Nsfw = "https://image.civitai.com/x/nsfw.jpeg";
    private const string Safe = "https://image.civitai.com/x/safe.jpeg";

    // linked, NSFW, the picture, the safe picture, mode → shown though NSFW, blurred
    public static TheoryData<bool, bool, string?, string?, ContentMode, bool, bool> Blur => new()
    {
        { true, true, Nsfw, null, ContentMode.Sfw, true, true },
        { true, true, Nsfw, Safe, ContentMode.Sfw, true, false },
        { true, true, null, null, ContentMode.Sfw, true, false },
        { true, true, Nsfw, null, ContentMode.Nsfw, false, false },
        { true, false, Safe, Safe, ContentMode.Sfw, false, false },
        { false, true, Nsfw, null, ContentMode.Sfw, false, false },
    };

    [Theory]
    [MemberData(nameof(Blur))]
    public void ALinkedNsfwCard_IsBlurredInSfwMode_OnlyWithoutASafePicture(
        bool linked, bool nsfw, string? picture, string? safe, ContentMode mode, bool thoughNsfw, bool blurred)
    {
        var offer = Offer(model: false, OfferState.Free) with { IsNsfw = nsfw, PictureUrl = picture, SafePictureUrl = safe };
        var card = BrowseCard.Of(
            new BrowseResult(new CivitaiModel { Id = 1, Name = "Model 1" }, nsfw, false, false, false, linked) { IsPastedAddress = linked }, offer, NothingRunning);

        card.IsShownThoughNsfw(mode).Should().Be(thoughNsfw);
        card.IsBlurredIn(mode).Should().Be(blurred);
    }

    [Fact]
    public void ABareNumbersNsfwCard_IsNeverShownThoughNsfw_NorBlurred()
    {
        // Review round 2 of #63 (G2): linked by a typed number, not by a pasted address.
        var offer = Offer(model: false, OfferState.Free) with { IsNsfw = true, PictureUrl = Nsfw, SafePictureUrl = null };
        var card = BrowseCard.Of(new BrowseResult(new CivitaiModel { Id = 1, Name = "Model 1" }, true, false, false, false, true), offer, NothingRunning);

        card.IsShownThoughNsfw(ContentMode.Sfw).Should().BeFalse();
        card.IsBlurredIn(ContentMode.Sfw).Should().BeFalse();
    }
}
