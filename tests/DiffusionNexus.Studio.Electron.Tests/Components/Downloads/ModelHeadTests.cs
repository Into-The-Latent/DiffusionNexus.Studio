using Bunit;
using DiffusionNexus.Studio.Electron.Components.Downloads;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Downloads;

/// <summary>
/// The download dialog's head (#63): the picture is 120 × 160, drawn as an img the way a Browse card draws it, with "No
/// preview" (or "Video preview") when there is none or it fails to load.
/// </summary>
public sealed class ModelHeadTests : BunitContext
{
    private const string Url = "https://image.civitai.com/x/width=450/safe.jpeg";

    [Fact]
    public void APicture_IsAnImg_WithoutNoPic()
    {
        var cut = Render<ModelHead>(p => p.Add(h => h.Offer, FakeCivitaiOffers.Sample()).Add(h => h.Picture, Url));

        var box = cut.Find(".dl-model .dl-pic");
        box.ClassList.Should().NotContain("no-pic");
        var img = box.QuerySelector("img")!;
        img.GetAttribute("src").Should().Be(Url);
        img.GetAttribute("loading").Should().Be("lazy");
        img.GetAttribute("alt").Should().BeEmpty();
        img.GetAttribute("onerror").Should().Be("this.parentElement.classList.add('no-pic')");
        img.GetAttribute("draggable").Should().Be("false", "a drag picture is the image's own bitmap (review round 2 of #63, G1)");
        box.GetAttribute("style").Should().BeNull("the picture is no background any more");
    }

    [Fact]
    public void NoPicture_NoImg_AndNoPreview()
    {
        var cut = Render<ModelHead>(p => p.Add(h => h.Offer, FakeCivitaiOffers.Sample()).Add(h => h.Picture, null));

        var box = cut.Find(".dl-model .dl-pic");
        box.ClassList.Should().Contain("no-pic");
        box.QuerySelector("img").Should().BeNull();
        box.QuerySelector(".dl-nopic")!.TextContent.Should().Be("No preview");
    }

    [Fact]
    public void AVideoOnlyOffer_SaysVideoPreview()
    {
        var offer = FakeCivitaiOffers.Sample() with { IsVideoOnly = true };
        var cut = Render<ModelHead>(p => p.Add(h => h.Offer, offer).Add(h => h.Picture, null));

        cut.Find(".dl-model .dl-pic .dl-nopic").TextContent.Should().Be("Video preview");
    }

    [Fact]
    public void TheNameAndMaker_StayBesideThePicture()
    {
        var cut = Render<ModelHead>(p => p.Add(h => h.Offer, FakeCivitaiOffers.Sample()).Add(h => h.Picture, Url));

        cut.Find(".dl-model .t").TextContent.Should().Be("Mihaila Krea");
        cut.Find(".dl-model .m").TextContent.Should().Be("LORA · by kestinek");
    }
}
