using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Downloads.Civitai;
using DiffusionNexus.Studio.Downloads.Civitai.Browse;
using DiffusionNexus.Studio.Electron.Components.Pages.BrowseCivitai;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.BrowseCivitai;

/// <summary>
/// A card's one badge for what is installed (#63): "Installed" when the newest is the only installed version, else
/// "N versions installed". The other version is often for another base model, not an older one.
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
}
