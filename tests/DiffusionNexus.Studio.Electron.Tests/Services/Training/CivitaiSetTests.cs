using DiffusionNexus.Studio.Civitai.Training;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Electron.Services.Training;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Training;

/// <summary>What speaks against a set, before there is any talk of money (#182).</summary>
public sealed class CivitaiSetTests
{
    private const string Sentence = "A woman stands at the harbour and looks out at the sea.", Tags = "1girl, harbour, sea, standing, night";

    private static DatasetItem Item(string name, string? caption = null, ImageRating rating = ImageRating.None) =>
        new(new DatasetMedia(name, $@"C:\made\{name}", name.EndsWith(".mp4", StringComparison.Ordinal), 1, DateTime.UnixEpoch, null), caption ?? "", rating);

    private static IEnumerable<DatasetItem> Many(int count, string caption) => Enumerable.Range(0, count).Select(i => Item($"{i}.png", caption));

    [Fact]
    public void TrashAndVideos_StayHere()
    {
        var set = CivitaiSet.Of([Item("a.png"), Item("b.png", rating: ImageRating.Ready), Item("c.png", rating: ImageRating.Trash), Item("d.mp4"), Item("e.mp4", rating: ImageRating.Trash)], "");

        (set.Pictures, set.Videos, set.Trash).Should().Be((2, 1, 2));
        set.LeftOut.Should().Be("1 video and 2 files rated Trash stay here.");
        set.WhyNot.Should().BeNull();
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(1000, true)]
    [InlineData(1001, false)]
    public void OnlyASetCivitaiCanCount_HasAPrice(int pictures, bool can) => CivitaiSet.Of([.. Many(pictures, Tags), Item("v.mp4")], "").CanBePriced.Should().Be(can);

    // Another program holds the file: that is no missing caption.
    [Fact]
    public void ACaptionThatCannotBeRead_IsNotCalledMissing()
    {
        IReadOnlyList<DatasetItem> items = [Item("a.png"), Item("b.png"), Item("c.png", rating: ImageRating.Trash)];

        var none = CivitaiSet.Of(items, "", new HashSet<string> { "a.png", "b.png", "c.png" });
        (none.Captions, none.UnreadSaid).Should().Be((CaptionLook.Unclear, "2 captions cannot be read right now and were not looked at."));

        var one = CivitaiSet.Of([.. items, Item("d.png", Tags)], "", new HashSet<string> { "a.png" });
        (one.Captions, one.UnreadSaid).Should().Be((CaptionLook.Tags, "1 caption cannot be read right now and was not looked at."));
        CivitaiSet.Of(items, "").UnreadSaid.Should().BeNull();
    }

    [Theory]
    [InlineData(1, 0, "1 video stays here.")]
    [InlineData(3, 0, "3 videos stay here.")]
    [InlineData(0, 1, "1 file rated Trash stays here.")]
    [InlineData(0, 0, null)]
    public void WhatStaysHere_IsSaid(int videos, int trash, string? said) =>
        CivitaiSet.Of([Item("a.png"), .. Enumerable.Range(0, videos).Select(i => Item($"{i}.mp4")), .. Enumerable.Range(0, trash).Select(i => Item($"{i}.jpg", rating: ImageRating.Trash))], "")
            .LeftOut.Should().Be(said);

    [Fact]
    public void WithoutAPicture_ThereIsNothingToTrain() =>
        CivitaiSet.Of([Item("d.mp4")], "").WhyNot.Should().Be("There is no picture to train with.");

    [Fact]
    public void AThousandPictures_AreTheMost()
    {
        CivitaiSet.Of([.. Many(1000, Tags)], "").WhyNot.Should().BeNull();
        CivitaiSet.Of([.. Many(1001, Tags)], "").WhyNot.Should().Be("Civitai takes at most 1,000 pictures, and this set has 1,001. Rate some as Trash to leave them out.");
    }

    [Fact]
    public void ACaptionThatIsTooLong_IsNamed()
    {
        var (fits, longer) = (new string('x', 8192), new string('x', 8193));

        CivitaiSet.Of([Item("a.png", fits)], "").WhyNot.Should().BeNull();
        CivitaiSet.Of([Item("a.png", longer)], "").WhyNot.Should().Be("The caption of a.png is longer than the 8,192 characters Civitai takes.");
        CivitaiSet.Of([.. Enumerable.Range(0, 5).Select(i => Item($"{i}.png", longer))], "").WhyNot
            .Should().Be("5 captions are longer than the 8,192 characters Civitai takes: 0.png, 1.png, 2.png and 2 more.");
        CivitaiSet.Of([Item("a.png", longer, ImageRating.Trash), Item("b.png")], "").WhyNot.Should().BeNull();
    }

    [Fact]
    public void TheTriggerWord_CountsToo()
    {
        // It is put in front of every caption that lacks it.
        var nearly = new string('x', 8190);

        CivitaiSet.Of([Item("a.png", nearly)], "sks").WhyNot.Should().NotBeNull();
        CivitaiSet.Of([Item("a.png", "sks " + new string('x', 8188))], "sks").WhyNot.Should().BeNull();
    }

    [Theory]
    [InlineData(4, 0, 0, CaptionLook.Tags)]
    [InlineData(0, 4, 0, CaptionLook.Sentences)]
    [InlineData(4, 1, 0, CaptionLook.Tags)]
    [InlineData(3, 1, 0, CaptionLook.Both)]
    [InlineData(0, 0, 4, CaptionLook.None)]
    [InlineData(1, 0, 9, CaptionLook.Tags)]
    public void HowTheCaptionsLook(int tags, int sentences, int without, CaptionLook look) =>
        CivitaiSet.Of([.. Many(tags, Tags), .. Many(sentences, Sentence), .. Many(without, " ")], "").Captions.Should().Be(look);

    [Fact]
    public void ShortCaptions_AreNeither() =>
        CivitaiSet.Of([.. Many(3, "a cat")], "").Captions.Should().Be(CaptionLook.Unclear);

    [Theory]
    [InlineData("illustrious", CaptionLook.Tags, "Illustrious learns best from tags. Your captions are tags, so they fit.", true)]
    [InlineData("illustrious", CaptionLook.Sentences, "Illustrious learns best from tags. Your captions are whole sentences.", false)]
    [InlineData("illustrious", CaptionLook.Both, "Illustrious learns best from tags. Some of your captions are tags, some whole sentences.", false)]
    [InlineData("illustrious", CaptionLook.Unclear, "Illustrious learns best from tags.", true)]
    [InlineData("illustrious", CaptionLook.None, "Illustrious learns best from tags. Your pictures have no captions yet.", false)]
    [InlineData("flux1-dev", CaptionLook.Sentences, "FLUX.1 dev learns best from whole sentences. Your captions are whole sentences, so they fit.", true)]
    [InlineData("flux1-dev", CaptionLook.Tags, "FLUX.1 dev learns best from whole sentences. Your captions are tags.", false)]
    public void WhetherTheyFit(string id, CaptionLook look, string said, bool fits) =>
        CivitaiSet.Fit(TrainingBases.Of(id)!, look).Should().Be((said, fits));
}
