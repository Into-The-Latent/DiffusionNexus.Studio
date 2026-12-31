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

    // Seen from far away they are alike: a figure in the middle of white. Only the arms and legs are elsewhere.
    [Fact]
    public void FiguresOnWhite_AreDifferentPictures()
    {
        var figures = Enumerable.Range(1, 60).Select(i => (Look: PictureLook.Of([(byte)i], Figure(i)), Limbs: Limbs(i))).ToList();

        // Those the hash takes for one, though an arm or a leg is clearly elsewhere: in the picture as it is, and in its mirror image.
        var alike = figures.SelectMany((a, i) => figures.Skip(i + 1).Select(b => (A: a, B: b)))
            .Where(p => (PictureMath.Distance(p.A.Look.Hash, p.B.Look.Hash) <= 4 && Differ(p.A.Limbs, p.B.Limbs))
                || (PictureMath.Distance(p.A.Look.MirrorHash, p.B.Look.Hash) <= 4 && Differ([-p.A.Limbs[1], -p.A.Limbs[0], -p.A.Limbs[3], -p.A.Limbs[2]], p.B.Limbs))).ToList();

        alike.Should().HaveCountGreaterThan(3, "or this says nothing");
        alike.Select(p => SamePictures.Compare(p.A.Look, p.B.Look)).Should().OnlyContain(how => how == null);

        static bool Differ(double[] a, double[] b) => a.Zip(b).Any(l => Math.Abs(l.First - l.Second) > .3);
    }

    [Fact]
    public void AFigureOnWhite_IsFoundTwice()
    {
        var figure = Figure(1);
        var darker = new GreyPicture([.. figure.Pixels.Select(p => (byte)(p * 0.8))], figure.Width, figure.Height);
        var look = PictureLook.Of([1], figure);

        SamePictures.Compare(look, PictureLook.Of([2], darker)).Should().Be(SameHow.Picture);
        SamePictures.Compare(look, PictureLook.Of([3], darker.Mirrored())).Should().Be(SameHow.Mirrored);
        SamePictures.Compare(look, PictureLook.Of([1], figure)).Should().Be(SameHow.File);
    }

    /// <summary>How far each arm and leg is from hanging straight down.</summary>
    private static double[] Limbs(int seed)
    {
        var random = new Random(seed);
        return [.. new[] { -2.6, 2.6, -.5, .5 }.Select(to => random.NextDouble() * to)];
    }

    private static GreyPicture Figure(int seed)
    {
        const int Width = 144, Height = 192;
        var limbs = Limbs(seed);
        var pixels = new byte[Width * Height];
        Array.Fill(pixels, (byte)255);
        Line(72, 36, 72, 36, 17, 190);
        Line(72, 65, 72, 105, 15, 70);
        foreach (var (angle, (x, y, length)) in limbs.Zip([(58, 62, 49), (86, 62, 49), (64, 114, 62), (80, 114, 62)]))
        {
            Line(x, y, x + Math.Sin(angle) * length, y + Math.Cos(angle) * length, 2, 65);
        }

        return new GreyPicture(pixels, Width, Height);

        void Line(double x0, double y0, double x1, double y1, double thick, byte grey)
        {
            var length = (x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0);
            for (var i = 0; i < pixels.Length; i++)
            {
                double x = i % Width, y = i / Width;
                var along = length == 0 ? 0 : Math.Clamp(((x - x0) * (x1 - x0) + (y - y0) * (y1 - y0)) / length, 0, 1);
                if (double.Hypot(x - x0 - along * (x1 - x0), y - y0 - along * (y1 - y0)) <= thick) pixels[i] = grey;
            }
        }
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
