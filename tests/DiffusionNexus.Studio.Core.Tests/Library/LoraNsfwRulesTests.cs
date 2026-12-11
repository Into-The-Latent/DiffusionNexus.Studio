using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Library;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Library;

/// <summary>
/// The old app's NSFW rule (#631, #647), ported with its tests: PG and PG-13 are safe, anything carrying
/// R, X, XXX or Blocked is not, an unrated Civitai image fails closed, and a LoRA is rated by the user
/// first, then by Civitai (the creator's flag, then the picture the card shows).
/// </summary>
public class LoraNsfwRulesTests
{
    private const string LocalPreview = "file:///X:/Fixture/Loras/a.preview.png";

    private static PictureFacts Web(int id, NsfwLevel level = NsfwLevel.None, bool isVideo = false) =>
        new(level, $"https://image.civitai.com/t/u{id}/original=true/{id}.jpeg", isVideo);

    private static PictureFacts Local(NsfwLevel level = NsfwLevel.None) => new(level, LocalPreview, false);

    private static bool HasCivitaiImages(IReadOnlyList<PictureFacts> pictures) =>
        pictures.Any(p => LoraNsfwRules.IsWebImage(p.Url));

    /// <summary>
    /// The old tests' <c>Lora(...)</c> builder as plain inputs. Its defaults are the old ones: the shown
    /// version has a Civitai ID (700), and the images step has not answered for the model yet.
    /// </summary>
    private static NsfwVerdict Judge(
        bool? userRating = null, bool creatorFlag = false, bool hasCivitaiId = true,
        bool imagesStepChecked = false, params PictureFacts[] pictures) =>
        LoraNsfwRules.Judge(userRating, creatorFlag, pictures, hasCivitaiId, imagesStepChecked);

    // ---- From the old NsfwPolicyTests ----

    [Theory]
    [InlineData(NsfwLevel.PG)]
    [InlineData(NsfwLevel.PG13)]
    [InlineData(NsfwLevel.PG | NsfwLevel.PG13)]
    public void SafeLevels_AreSafe(NsfwLevel level)
        => LoraNsfwRules.IsSafe(level).Should().BeTrue();

    [Theory]
    [InlineData(NsfwLevel.None)] // unrated fails closed
    [InlineData(NsfwLevel.R)]
    [InlineData(NsfwLevel.X)]
    [InlineData(NsfwLevel.XXX)]
    [InlineData(NsfwLevel.Blocked)]
    [InlineData(NsfwLevel.PG | NsfwLevel.R)] // any unsafe bit makes the whole rating unsafe
    public void EverythingElse_IsNotSafe(NsfwLevel level)
        => LoraNsfwRules.IsSafe(level).Should().BeFalse();

    /// <summary>
    /// The old <c>IsSafe(int?)</c> overload is not ported (Studio stores the enum); a raw stored number read
    /// as <see cref="NsfwLevel"/> must still give the old answers, null and 0 being unrated.
    /// </summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(16, false)]
    [InlineData(0, false)]
    [InlineData(null, false)]
    public void RawCivitaiLevels_UseTheSameRule(int? raw, bool safe)
        => LoraNsfwRules.IsSafe((NsfwLevel)(raw ?? 0)).Should().Be(safe);

    [Theory]
    [InlineData("https://image.civitai.com/x/a.jpeg")]
    [InlineData("http://example.com/a.png")]
    public void UnratedRemoteImage_IsNsfw(string url)
        => LoraNsfwRules.IsNsfwImage(NsfwLevel.None, url, versionHasCivitaiImages: false).Should().BeTrue();

    [Theory]
    [InlineData(LocalPreview)]
    [InlineData(LoraNsfwRules.UserThumbnailScheme + "abc")]
    public void UnratedLocalOrUserImage_IsNotNsfw(string url)
        => LoraNsfwRules.IsNsfwImage(NsfwLevel.None, url, versionHasCivitaiImages: false).Should().BeFalse();

    [Theory]
    [InlineData(NsfwLevel.PG13, false)]
    [InlineData(NsfwLevel.R, true)]
    public void RatedImage_FollowsItsRating_WhateverItsSource(NsfwLevel level, bool nsfw)
    {
        LoraNsfwRules.IsNsfwImage(level, "https://image.civitai.com/x/a.jpeg", versionHasCivitaiImages: false).Should().Be(nsfw);
        LoraNsfwRules.IsNsfwImage(level, "file:///X:/Fixture/Loras/a.png", versionHasCivitaiImages: false).Should().Be(nsfw);
    }

    /// <summary>
    /// A local preview file beside a LoRA is, for a Civitai version, a copy one of the downloaders saved
    /// from its gallery, often the X-rated cover. Next to Civitai pictures it is judged like them (unknown =
    /// not safe); a local-only version has nothing else to show and keeps it. A thumbnail the user uploaded
    /// is their choice either way.
    /// </summary>
    [Fact]
    public void UnratedLocalPreview_IsNsfw_OnlyBesideCivitaiImages()
    {
        LoraNsfwRules.IsNsfwImage(NsfwLevel.None, LocalPreview, versionHasCivitaiImages: true).Should().BeTrue();
        LoraNsfwRules.IsNsfwImage(NsfwLevel.None, LocalPreview, versionHasCivitaiImages: false).Should().BeFalse();
        LoraNsfwRules.IsNsfwImage(NsfwLevel.None, LoraNsfwRules.UserThumbnailScheme + "x", versionHasCivitaiImages: true)
            .Should().BeFalse();
    }

    [Fact]
    public void PrimaryImage_PrefersARatedSafeCivitaiImage_OverALocalPreview()
    {
        var pictures = new[] { Local(), Web(2, NsfwLevel.PG), Web(3, NsfwLevel.X) };

        LoraNsfwRules.PrimaryPictureIndex(pictures).Should().Be(1);
        LoraNsfwRules.IsNsfwImage(pictures[1].Rating, pictures[1].Url, HasCivitaiImages(pictures)).Should().BeFalse();
    }

    [Fact]
    public void PrimaryImage_ALocalPreviewBesideOnlyNsfwCivitaiImages_IsShownButJudgedNsfw()
    {
        var pictures = new[] { Local(), Web(2, NsfwLevel.XXX) };

        LoraNsfwRules.PrimaryPictureIndex(pictures).Should().Be(0, "with Show NSFW on, the first still is still the preview");
        LoraNsfwRules.IsNsfwImage(pictures[0].Rating, pictures[0].Url, HasCivitaiImages(pictures)).Should().BeTrue();
    }

    [Fact]
    public void PrimaryImage_ALocalOnlyVersion_KeepsItsPreviewAsSafe()
    {
        var pictures = new[] { Local() };

        LoraNsfwRules.PrimaryPictureIndex(pictures).Should().Be(0);
        LoraNsfwRules.IsNsfwImage(pictures[0].Rating, pictures[0].Url, HasCivitaiImages(pictures)).Should().BeFalse();
    }

    [Fact]
    public void IsImageNsfw_FollowsTheRating_AndUnratedCivitaiImagesAreNsfw()
    {
        const string url = "https://image.civitai.com/x/a.jpeg";
        LoraNsfwRules.IsNsfwImage(NsfwLevel.None, url, versionHasCivitaiImages: true)
            .Should().BeTrue("an unrated Civitai image is not known to be safe");
        LoraNsfwRules.IsNsfwImage(NsfwLevel.PG13, url, versionHasCivitaiImages: true).Should().BeFalse();
        LoraNsfwRules.IsNsfwImage(NsfwLevel.XXX, url, versionHasCivitaiImages: true).Should().BeTrue();
    }

    // ---- The rest of the old ModelVersion.PrimaryImage order: still before video, then safe before NSFW ----

    [Fact]
    public void PrimaryPicture_OfNoPictures_IsNone()
        => LoraNsfwRules.PrimaryPictureIndex([]).Should().BeNull();

    [Fact]
    public void PrimaryPicture_PrefersAnNsfwStill_OverASafeVideo()
        => LoraNsfwRules.PrimaryPictureIndex([Web(1, NsfwLevel.PG, isVideo: true), Web(2, NsfwLevel.X)]).Should().Be(1);

    [Fact]
    public void PrimaryPicture_AmongOnlyVideos_PrefersASafeOne_ThenTakesTheFirst()
    {
        LoraNsfwRules.PrimaryPictureIndex([Web(1, NsfwLevel.X, isVideo: true), Web(2, NsfwLevel.PG, isVideo: true)])
            .Should().Be(1);
        LoraNsfwRules.PrimaryPictureIndex([Web(1, NsfwLevel.X, isVideo: true), Web(2, NsfwLevel.XXX, isVideo: true)])
            .Should().Be(0);
    }

    // ---- The safe picture: what SFW mode shows on a visible card (owner's decision of 2026-12-11) ----

    [Fact]
    public void SafePicture_OfNoPictures_IsNone()
        => LoraNsfwRules.SafePictureIndex([]).Should().BeNull();

    [Fact]
    public void SafePicture_IsTheFirstSafeStill_ThenTheFirstSafeVideo_NeverAnNsfwPicture()
    {
        LoraNsfwRules.SafePictureIndex([Web(1, NsfwLevel.X), Web(2, NsfwLevel.PG, isVideo: true), Web(3, NsfwLevel.PG)])
            .Should().Be(2);
        LoraNsfwRules.SafePictureIndex([Web(1, NsfwLevel.X), Web(2, NsfwLevel.PG, isVideo: true)])
            .Should().Be(1, "a safe video's poster beats an NSFW still");
        LoraNsfwRules.SafePictureIndex([Web(1, NsfwLevel.X), Web(2, NsfwLevel.R, isVideo: true)]).Should().BeNull();
    }

    [Fact]
    public void SafePicture_JudgesEachPictureInItsVersionsContext()
    {
        // Beside Civitai pictures an unrated local preview is not known to be safe; on its own it is.
        LoraNsfwRules.SafePictureIndex([Local(), Web(2, NsfwLevel.XXX)]).Should().BeNull();
        LoraNsfwRules.SafePictureIndex([Local()]).Should().Be(0);
        LoraNsfwRules.SafePictureIndex([Web(1, NsfwLevel.None)]).Should().BeNull("an unrated web picture is NSFW");
    }

    // ---- From the old NsfwVerdictTests ----

    [Fact]
    public void ASafePicture_IsNotHidden()
        => Judge(pictures: Web(1, NsfwLevel.PG13)).Should().Be(new NsfwVerdict(NsfwHideReason.None));

    [Fact]
    public void RatedSfwByTheUser_IsShown_WhateverCivitaiOrTheCreatorSays()
        => Judge(userRating: false, creatorFlag: true, pictures: Web(1, NsfwLevel.XXX)).IsHidden.Should().BeFalse();

    [Fact]
    public void RatedNsfwByTheUser_IsHidden_EvenWithASafePicture()
    {
        var verdict = Judge(userRating: true, pictures: Web(1, NsfwLevel.PG));

        verdict.Reason.Should().Be(NsfwHideReason.RatedNsfwByYou);
        verdict.IsUnrated.Should().BeFalse();
    }

    [Fact]
    public void FlaggedByTheCreator_IsHidden()
        => Judge(creatorFlag: true, pictures: Web(1, NsfwLevel.PG)).Reason.Should().Be(NsfwHideReason.FlaggedByCreator);

    [Fact]
    public void ARatedNsfwPicture_IsHiddenWithItsRating_AndIsNotUnrated()
    {
        // One other picture is unrated, but the shown one is rated XXX: the LoRA is rated.
        var verdict = Judge(imagesStepChecked: true, pictures: [Web(1, NsfwLevel.XXX), Web(2)]);

        verdict.Should().Be(new NsfwVerdict(NsfwHideReason.RatedOnCivitai, NsfwLevel.XXX));
        verdict.IsUnrated.Should().BeFalse();
    }

    [Fact]
    public void AnUnratedPicture_TheBulkRunWillFetch_IsNotRatedYet()
    {
        var verdict = Judge(hasCivitaiId: true, imagesStepChecked: false, pictures: Web(1));

        verdict.Reason.Should().Be(NsfwHideReason.NotRatedYet);
        verdict.IsUnrated.Should().BeTrue();
    }

    [Fact]
    public void AnUnratedPicture_CivitaiWasAlreadyAskedAbout_HasNoRating()
    {
        // Deleted from Civitai: the images step asked, got nothing, and stamped the model.
        var verdict = Judge(hasCivitaiId: true, imagesStepChecked: true, pictures: Web(1));

        verdict.Reason.Should().Be(NsfwHideReason.NoRating);
        verdict.IsUnrated.Should().BeTrue();
    }

    [Fact]
    public void AnUnratedPicture_OfAVersionWithoutACivitaiId_HasNoRating()
        => Judge(hasCivitaiId: false, pictures: Web(1)).Reason.Should().Be(NsfwHideReason.NoRating);

    [Fact]
    public void ALocalPreviewBesideAnNsfwGallery_IsHiddenByTheGallerysMildestRating()
        => Judge(imagesStepChecked: true, pictures: [Local(), Web(2, NsfwLevel.XXX), Web(3, NsfwLevel.X)])
            .Should().Be(new NsfwVerdict(NsfwHideReason.RatedOnCivitai, NsfwLevel.X));

    /// <summary>
    /// The gallery fallback must not name a safe rating for a hidden LoRA. A PG video beside an XXX still:
    /// the local preview is judged by the NSFW ratings (XXX), not by the video's PG.
    /// </summary>
    [Fact]
    public void ALocalPreviewFallback_IgnoresSafeRatings()
        => Judge(imagesStepChecked: true, pictures: [Local(), Web(2, NsfwLevel.PG, isVideo: true), Web(3, NsfwLevel.XXX)])
            .Should().Be(new NsfwVerdict(NsfwHideReason.RatedOnCivitai, NsfwLevel.XXX));

    /// <summary>
    /// A local preview beside Civitai pictures that are all rated safe but are videos: nothing NSFW is rated,
    /// so the hidden preview has no rating, not "rated PG".
    /// </summary>
    [Fact]
    public void ALocalPreviewBesideOnlySafeVideos_HasNoRating()
    {
        var verdict = Judge(imagesStepChecked: true, pictures: [Local(), Web(2, NsfwLevel.PG, isVideo: true)]);

        verdict.Reason.Should().Be(NsfwHideReason.NoRating);
        verdict.IsHidden.Should().BeTrue();
    }

    /// <summary>
    /// In a card that groups several model rows, the shown version can belong to another row than the
    /// card's first. Whether Civitai was already asked is that row's stamp: the old code read
    /// <c>shownVersion.Model.SyncState.ImagesCheckedAt</c>, so the caller passes the shown row's stamp.
    /// </summary>
    [Fact]
    public void TheShownVersionsOwnRow_DecidesWhetherCivitaiWasAsked()
    {
        const bool shownRowChecked = true;
        const bool firstRowChecked = false;

        Judge(imagesStepChecked: shownRowChecked, pictures: Web(1)).Reason.Should().Be(NsfwHideReason.NoRating,
            "the shown version's row was already asked and Civitai had nothing");
        Judge(imagesStepChecked: firstRowChecked, pictures: Web(1)).Reason.Should().Be(NsfwHideReason.NotRatedYet,
            "the stamp passed in is what decides, so it must be the shown row's");
    }

    /// <summary>The old test also judged a LoRA without a shown version; that is an empty picture list here.</summary>
    [Fact]
    public void ALoraWithoutPictures_IsNotHidden()
        => Judge().IsHidden.Should().BeFalse();

    // ---- The owner rule from slice 3 (old #631) ----

    [Fact]
    public void AnUnratedLora_IsHiddenInSfwMode()
    {
        var verdict = Judge(userRating: null, creatorFlag: false, pictures: Web(1));

        verdict.IsUnrated.Should().BeTrue();
        verdict.IsHidden.Should().BeTrue();
        ContentRules.IsVisible(verdict.IsHidden, ContentMode.Sfw).Should().BeFalse();
        ContentRules.IsVisible(verdict.IsHidden, ContentMode.Nsfw).Should().BeTrue();
    }

    [Fact]
    public void Judge_RejectsANullPictureList()
    {
        var act = () => LoraNsfwRules.Judge(null, false, null!, true, false);

        act.Should().Throw<ArgumentNullException>();
    }
}
