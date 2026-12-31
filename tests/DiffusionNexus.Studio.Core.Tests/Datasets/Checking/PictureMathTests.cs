using DiffusionNexus.Studio.Core.Datasets.Checking;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Datasets.Checking;

/// <summary>What is measured of a picture (#139), on made ones: the formulas are in the design of the pre-check.</summary>
public class PictureMathTests
{
    private const int Side = 512;

    [Fact]
    public void FineDetail_IsSharp_AndTheSameBlurred_IsSoft()
    {
        var sharp = Scene(seed: 1);
        var soft = new GreyPicture(Blur(Blur(sharp.Pixels, Side, Side, 2), Side, Side, 2), Side, Side);

        SharpnessOf(sharp).Should().BeGreaterThan(0.6);
        SharpnessOf(soft).Should().BeLessThan(0.33);
    }

    [Fact]
    public void ASoftBackground_IsNoFault()
    {
        // One half is as sharp as can be, the other has only the light of a wall.
        var pixels = Scene(seed: 2).Pixels;
        for (var i = 0; i < pixels.Length; i++)
            if (i % Side >= Side / 2) pixels[i] = (byte)(100 + i / Side / 16);

        SharpnessOf(new GreyPicture(pixels, Side, Side)).Should().BeGreaterThan(0.6);
    }

    [Fact]
    public void APictureOfFewerThanFourTiles_HasNoSharpness()
    {
        SharpnessOf(Noise(190, 64, 60, seed: 1)).Should().BeNull();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void BlocksOfEight_AreFound_WhereverTheyBegin(int cutOff)
    {
        var plain = Noise(Side, Side, 4, seed: 3);
        var blocks = plain.Pixels.ToArray();
        for (var y = 0; y < Side; y++)
            for (var x = 0; x < Side; x++)
                blocks[y * Side + x] += (byte)((((x + cutOff) >> 3) + ((y + cutOff) >> 3)) % 2 * 12);

        PictureMath.Grid(plain.Pixels, Side, Side).Should().BeLessThan(1.02);
        PictureMath.Grid(blocks, Side, Side).Should().BeGreaterThan(1.05);
    }

    [Fact]
    public void ATinyPicture_HasNoBlocks() => PictureMath.Grid(new byte[12 * 9], 12, 9).Should().Be(1);

    [Fact]
    public void TheLight_IsTheColourOfTheBrightParts()
    {
        var (a, b) = PictureMath.Light(Plain(200, 100, 100));
        a.Should().BeGreaterThan(60);
        b.Should().BeApproximately(0, 0.01);
    }

    [Fact]
    public void ABlackPicture_HasAGreyLight() => PictureMath.Light(Plain(0, 0, 0)).Should().Be((0.0, 0.0));

    [Fact]
    public void OneColour_IsEmpty_AndADarkSceneIsNot()
    {
        PictureMath.IsOneColour(Plain(30, 31, 90)).Should().BeTrue();

        var night = Plain(6, 6, 12);
        for (var i = 0; i < night.Length / 5; i++) night[i] = (byte)(i % 4 == 3 ? 255 : 40);
        PictureMath.IsOneColour(night).Should().BeFalse();
    }

    [Fact]
    public void TheHash_IsTheSameForASmallerCopy_AndFarFromAnotherPicture()
    {
        var picture = MadeScene.Of(1, 192, 160);

        PictureMath.Distance(PictureMath.Hash(picture), PictureMath.Hash(picture.Resized(120, 100))).Should().BeLessThanOrEqualTo(4);
        PictureMath.Distance(PictureMath.Hash(picture), PictureMath.Hash(MadeScene.Of(2, 192, 160))).Should().BeGreaterThan(6);
    }

    [Fact]
    public void AMirrorOfTheMirror_IsThePictureItself()
    {
        var picture = MadeScene.Of(3, 192, 128);

        picture.Mirrored().Pixels.Should().NotEqual(picture.Pixels);
        picture.Mirrored().Mirrored().Pixels.Should().Equal(picture.Pixels);
    }

    private static double? SharpnessOf(GreyPicture p) =>
        PictureMath.Sharpness(p.Pixels, Level(p, 2), Level(p, 4), Level(p, 8), p.Width, p.Height);

    private static byte[] Plain(byte r, byte g, byte b) => [.. Enumerable.Range(0, 100 * 100).SelectMany(_ => new[] { r, g, b, (byte)255 })];

    private static GreyPicture Noise(int width, int height, int amount, int seed)
    {
        var random = new Random(seed);
        var pixels = new byte[width * height];
        for (var i = 0; i < pixels.Length; i++) pixels[i] = (byte)(120 + random.Next(-amount, amount + 1));
        return new GreyPicture(pixels, width, height);
    }

    // As much detail of every size as of any other, which is how photos are. Plain noise has far too much of the finest.
    private static GreyPicture Scene(int seed)
    {
        var light = Enumerable.Repeat(128.0, Side * Side).ToArray();
        for (var size = 1; size <= 32; size *= 2)
        {
            var part = Enlarged(Noise(Side / size, Side / size, 40, seed + size), Side, Side);
            for (var i = 0; i < light.Length; i++) light[i] += part[i] - 120;
        }

        return new GreyPicture([.. light.Select(l => (byte)Math.Clamp(l, 0, 255))], Side, Side);
    }

    // What is left of a picture that was made smaller and large again.
    private static byte[] Level(GreyPicture p, int part) => Enlarged(p.Resized(p.Width / part, p.Height / part), p.Width, p.Height);

    // Cubic, as the real one is: a plainer way leaves steps between the pixels, and those count as fine detail.
    private static byte[] Enlarged(GreyPicture small, int width, int height)
    {
        if (small.Width == width && small.Height == height) return small.Pixels;

        var wide = new double[width * small.Height];
        for (var y = 0; y < small.Height; y++)
            for (var x = 0; x < width; x++) wide[y * width + x] = Cubic((x + 0.5) * small.Width / width - 0.5, small.Width, i => small.Pixels[y * small.Width + i]);

        var large = new byte[width * height];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                large[y * width + x] = (byte)Math.Clamp(Math.Round(Cubic((y + 0.5) * small.Height / height - 0.5, small.Height, i => wide[i * width + x])), 0, 255);
        return large;
    }

    private static double Cubic(double at, int count, Func<int, double> value)
    {
        var first = (int)Math.Floor(at);
        double t = at - first, a = At(-1), b = At(0), c = At(1), d = At(2);
        return b + 0.5 * t * (c - a + t * (2 * a - 5 * b + 4 * c - d + t * (3 * (b - c) + d - a)));

        double At(int step) => value(Math.Clamp(first + step, 0, count - 1));
    }

    private static byte[] Blur(byte[] pixels, int width, int height, int reach)
    {
        var result = new byte[pixels.Length];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                int sum = 0, count = 0;
                for (var v = Math.Max(0, y - reach); v <= Math.Min(height - 1, y + reach); v++)
                    for (var u = Math.Max(0, x - reach); u <= Math.Min(width - 1, x + reach); u++, count++) sum += pixels[v * width + u];
                result[y * width + x] = (byte)((sum + count / 2) / count);
            }
        }

        return result;
    }
}

/// <summary>Pictures made of soft discs: large shapes and small ones, another set of them for each seed.</summary>
internal static class MadeScene
{
    public static GreyPicture Of(int seed, int width, int height)
    {
        var random = new Random(seed);
        var light = Enumerable.Repeat(128.0, width * height).ToArray();
        for (var disc = 0; disc < 30; disc++)
        {
            double cx = random.NextDouble() * width, cy = random.NextDouble() * height, r = 6 + random.NextDouble() * width / 4, by = random.Next(-90, 91);
            for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++)
                    light[y * width + x] += by * Math.Clamp((r - Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy))) / 3, 0, 1);
        }

        return new GreyPicture([.. light.Select(l => (byte)Math.Clamp(l, 0, 255))], width, height);
    }
}
