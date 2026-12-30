using DiffusionNexus.Studio.Core.Datasets.Checking;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Datasets.Checking;

/// <summary>Whether two pictures of a set are the same one (#139).</summary>
public class SamePicturesTests
{
    [Theory]
    [InlineData(0.10, 1)]
    [InlineData(0.24, 2)]
    [InlineData(0.40, 3)]
    [InlineData(0.40, 4)]
    public void ACrop_LiesInItsPicture(double off, int seed)
    {
        var whole = MadeScene.Of(seed, 768, 640);
        var crop = Crop(whole, off, seed);

        SamePictures.LiesIn(Small(crop), Small(whole)).Should().BeTrue();
    }

    [Fact]
    public void AnotherPicture_DoesNot()
    {
        var pictures = Enumerable.Range(10, 8).Select(s => Small(MadeScene.Of(s, 384, 320))).ToList();

        foreach (var a in pictures)
            foreach (var b in pictures.Where(b => b != a)) SamePictures.LiesIn(a, b).Should().BeFalse();
    }

    [Fact]
    public void AFlatPicture_LiesInNothing()
    {
        var flat = new GreyPicture([.. Enumerable.Repeat((byte)90, 192 * 150)], 192, 150);

        SamePictures.LiesIn(flat, Small(MadeScene.Of(1, 384, 320))).Should().BeFalse();
        SamePictures.LiesIn(Small(MadeScene.Of(1, 384, 320)), flat).Should().BeFalse();
        SamePictures.LiesIn(flat, flat).Should().BeFalse();
    }

    [Theory]
    [InlineData(192, 20)]
    [InlineData(20, 192)]
    [InlineData(192, 1)]
    [InlineData(1, 1)]
    public void AnyShape_IsCompared(int width, int height)
    {
        var odd = new GreyPicture([.. Enumerable.Range(0, width * height).Select(i => (byte)(i * 37))], width, height);

        var both = () => (SamePictures.LiesIn(odd, Small(MadeScene.Of(1, 384, 320))), SamePictures.LiesIn(Small(MadeScene.Of(1, 384, 320)), odd));
        both.Should().NotThrow();
    }

    private static GreyPicture Small(GreyPicture p)
    {
        var scale = 192.0 / Math.Max(p.Width, p.Height);
        return p.Resized((int)Math.Round(p.Width * scale), (int)Math.Round(p.Height * scale));
    }

    private static GreyPicture Crop(GreyPicture p, double off, int seed)
    {
        var random = new Random(seed);
        int width = (int)(p.Width * (1 - off)), height = (int)(p.Height * (1 - off)), left = random.Next(p.Width - width + 1), top = random.Next(p.Height - height + 1);
        var pixels = new byte[width * height];
        for (var y = 0; y < height; y++) Array.Copy(p.Pixels, (y + top) * p.Width + left, pixels, y * width, width);
        return new GreyPicture(pixels, width, height);
    }
}
