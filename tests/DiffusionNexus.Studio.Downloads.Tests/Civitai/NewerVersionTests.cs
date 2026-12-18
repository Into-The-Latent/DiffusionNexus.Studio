using DiffusionNexus.Studio.Downloads.Civitai;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests.Civitai;

/// <summary>
/// Which version of a page the LoRA Viewer announces as newer (#45): Civitai's order, per base model, and only when the
/// installed version is in the list. Offers built by hand, newest first.
/// </summary>
public sealed class NewerVersionTests
{
    private const string Sdxl = "SDXL 1.0", Pony = "Pony";

    private static VersionOffer V(int id, string name, string? baseModel, OfferState state) =>
        new(id, name, baseModel, 1024, state, null, $"{name}.safetensors");

    private static ModelOffer Offer(params VersionOffer[] newestFirst) =>
        new(1, "A LoRA", "someone", "LORA", null, false, null, null, newestFirst, null, true);

    [Fact]
    public void ANewerFreeVersionOfTheSameBaseModel_IsAnnounced()
    {
        var v3 = V(3, "v3", Sdxl, OfferState.Free);

        NewerVersion.Of(Offer(v3, V(2, "v2", Sdxl, OfferState.Installed))).Should().Be(v3);
    }

    [Fact]
    public void TheNewestOfSeveral_IsAnnounced()
    {
        var v4 = V(4, "v4", Sdxl, OfferState.Free);

        NewerVersion.Of(Offer(v4, V(3, "v3", Sdxl, OfferState.Free), V(2, "v2", Sdxl, OfferState.Installed))).Should().Be(v4);
    }

    [Fact]
    public void AVersionInTheQueue_IsStillAnnounced()
    {
        var v3 = V(3, "v3", Sdxl, OfferState.InQueue);

        NewerVersion.Of(Offer(v3, V(2, "v2", Sdxl, OfferState.Installed))).Should().Be(v3);
    }

    [Fact]
    public void ANewerVersionForAnotherBaseModel_IsNot() =>
        NewerVersion.Of(Offer(V(3, "v3", Pony, OfferState.Free), V(2, "v2", Sdxl, OfferState.Installed))).Should().BeNull();

    [Fact]
    public void EarlyAccessAndPaid_AreNot_ButAFreeOneBelowThemIs()
    {
        var v3 = V(3, "v3", Sdxl, OfferState.Free);

        NewerVersion.Of(Offer(
                V(5, "v5", Sdxl, OfferState.EarlyAccess),
                V(4, "v4", Sdxl, OfferState.Paid),
                v3,
                V(2, "v2", Sdxl, OfferState.Installed)))
            .Should().Be(v3);
    }

    [Fact]
    public void AnOlderVersion_IsNot() =>
        NewerVersion.Of(Offer(V(2, "v2", Sdxl, OfferState.Installed), V(1, "v1", Sdxl, OfferState.Free))).Should().BeNull();

    [Fact]
    public void TheNewestInstalledCounts() =>
        NewerVersion.Of(Offer(
                V(3, "v3", Sdxl, OfferState.Installed),
                V(2, "v2", Sdxl, OfferState.Free),
                V(1, "v1", Sdxl, OfferState.Installed)))
            .Should().BeNull("a version older than an installed one of its base model is not newer");

    [Fact]
    public void PerBaseModel()
    {
        var v3 = V(3, "v3", Sdxl, OfferState.Free);

        NewerVersion.Of(Offer(
                V(4, "v4", Pony, OfferState.Installed),
                v3,
                V(2, "v2", Sdxl, OfferState.Installed),
                V(1, "v1", Pony, OfferState.Free)))
            .Should().Be(v3);
    }

    [Fact]
    public void NothingInstalledInTheList_AnnouncesNothing() =>
        NewerVersion.Of(Offer(V(3, "v3", Sdxl, OfferState.Free), V(2, "v2", Sdxl, OfferState.Free)))
            .Should().BeNull("without the installed version in the list, \"newer\" cannot be known");

    [Fact]
    public void BaseModelsCompareWithoutCase_AndAMissingOneNeverMatches()
    {
        var v3 = V(3, "v3", "sdxl 1.0", OfferState.Free);
        NewerVersion.Of(Offer(v3, V(2, "v2", "SDXL 1.0", OfferState.Installed))).Should().Be(v3);

        NewerVersion.Of(Offer(V(3, "v3", null, OfferState.Free), V(2, "v2", null, OfferState.Installed))).Should().BeNull();
    }

    /// <summary>More cases against the rule, from review round 1 (they held already).</summary>
    public static TheoryData<VersionOffer[], int?> MoreCases => new()
    {
        // Several installed of one base model: the newest installed decides.
        { [V(5, "v5", Sdxl, OfferState.Free), V(4, "v4", Sdxl, OfferState.Installed), V(3, "v3", Sdxl, OfferState.Free), V(2, "v2", Sdxl, OfferState.Installed)], 5 },
        { [V(5, "v5", Sdxl, OfferState.Installed), V(4, "v4", Sdxl, OfferState.Free), V(3, "v3", Sdxl, OfferState.Installed)], null },
        // Two base models each with a newer one: the first in Civitai's order.
        { [V(6, "v6", Pony, OfferState.Free), V(5, "v5", Sdxl, OfferState.Free), V(4, "v4", Sdxl, OfferState.Installed), V(3, "v3", Pony, OfferState.Installed)], 6 },
        // Case differs on both sides.
        { [V(3, "v3", "pony", OfferState.InQueue), V(2, "v2", "PONY", OfferState.Installed)], 3 },
        // The installed one has no base model: nothing, whatever is above.
        { [V(3, "v3", Sdxl, OfferState.Free), V(2, "v2", null, OfferState.Installed)], null },
        // Only a paid one above the installed: nothing.
        { [V(4, "v4", Sdxl, OfferState.Paid), V(3, "v3", Sdxl, OfferState.Installed)], null },
        // A trailing blank is another base model (Civitai sends none).
        { [V(3, "v3", "SDXL 1.0 ", OfferState.Free), V(2, "v2", Sdxl, OfferState.Installed)], null },
        // No versions.
        { [], null },
    };

    [Theory]
    [MemberData(nameof(MoreCases))]
    public void MoreCases_FollowTheRule(VersionOffer[] newestFirst, int? announced) =>
        (NewerVersion.Of(Offer(newestFirst))?.VersionId).Should().Be(announced);

    [Fact]
    public void NoFile_IsNot() =>
        NewerVersion.Of(Offer(V(3, "v3", Sdxl, OfferState.NoFile), V(2, "v2", Sdxl, OfferState.Installed))).Should().BeNull();
}
