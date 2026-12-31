using System.Numerics;

namespace DiffusionNexus.Studio.Core.Datasets.Checking;

/// <summary>What of a picture is compared with the others of its set. Holds about 150 KB: made for the comparing, and not kept.</summary>
/// <param name="Content">The hash of the file.</param>
/// <param name="Hash">Of the picture (<see cref="PictureMath.Hash"/>).</param>
/// <param name="MirrorHash">Of its mirror image.</param>
public sealed record PictureLook(byte[] Content, ulong Hash, ulong MirrorHash, PreparedPicture Grey)
{
    /// <param name="grey"><see cref="SamePictures.LongSide"/> px on its longer side.</param>
    public static PictureLook Of(byte[] content, GreyPicture grey) =>
        new(content, PictureMath.Hash(grey), PictureMath.Hash(grey.Mirrored()), new PreparedPicture(grey));
}

/// <summary>
/// Finds the same picture twice (#139): the same file, the same picture saved another way, its mirror image, or a part of it. A part is found by sliding the
/// one over the other in eleven sizes. That is done small first, and looked at closely only where it may fit.
/// </summary>
public static class SamePictures
{
    /// <summary>The size the pictures are compared from.</summary>
    public const int LongSide = 192;

    // Copies differ by nothing, different pictures of a set by 6 and more (the design's measurements).
    private const int MostDistance = 4;
    private const double SureToFit = 0.9, MayFit = 0.75;

    /// <returns>Null: they are different pictures. For <see cref="SameHow.Crop"/> the smaller part may be either of them.</returns>
    public static SameHow? Compare(PictureLook a, PictureLook b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        if (a.Content.AsSpan().SequenceEqual(b.Content)) return SameHow.File;

        // The hash sees a picture from far away: two figures on white are one to it, however they stand. So a closer look has to agree.
        var fits = LiesIn(a.Grey, b.Grey) || LiesIn(b.Grey, a.Grey);
        if (fits) return PictureMath.Distance(a.Hash, b.Hash) <= MostDistance ? SameHow.Picture : SameHow.Crop;
        if (PictureMath.Distance(a.MirrorHash, b.Hash) > MostDistance) return null;

        var mirrored = a.Grey.Mirrored();
        return LiesIn(mirrored, b.Grey) || LiesIn(b.Grey, mirrored) ? SameHow.Mirrored : null;
    }

    public static bool LiesIn(GreyPicture part, GreyPicture whole) => LiesIn(new PreparedPicture(part), new PreparedPicture(whole));

    public static bool LiesIn(PreparedPicture part, PreparedPicture whole)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(whole);

        // The best place of each size, and of these the best three.
        var places = new List<(double Fit, int Size, int X, int Y)>();
        for (var size = 0; size < PreparedPicture.Sizes; size++)
        {
            if (Fitted(part.Small[size], whole.SmallWhole) is not { } piece) continue;

            var best = Best(piece, whole.SmallWhole, 0, 0, int.MaxValue, int.MaxValue);
            if (best.Fit > MayFit) places.Add((best.Fit, size, best.X, best.Y));
        }

        if (places.Count == 0) return false;

        var large = whole.LargeWhole();
        foreach (var (_, at, x, y) in places.OrderByDescending(p => p.Fit).Take(3))
        {
            for (var size = Math.Max(0, at - 1); size <= Math.Min(PreparedPicture.Sizes - 1, at + 1); size++)
            {
                if (Fitted(part.Large(size), large) is { } piece && Best(piece, large, 2 * x - 3, 2 * y - 3, 2 * x + 3, 2 * y + 3).Fit > SureToFit) return true;
            }
        }

        return false;
    }

    // A crop of nearly the whole picture in another shape stands out a little: it is cut to fit. More than that lies in nothing.
    private static Piece? Fitted(Piece piece, Whole whole)
    {
        if (piece.Width <= whole.Width && piece.Height <= whole.Height) return piece;
        if (Math.Min((double)whole.Width / piece.Width, (double)whole.Height / piece.Height) < 0.93) return null;
        return piece.Cut(Math.Min(piece.Width, whole.Width), Math.Min(piece.Height, whole.Height));
    }

    private static (double Fit, int X, int Y) Best(Piece piece, Whole whole, int fromX, int fromY, int toX, int toY)
    {
        var best = (Fit: 0.0, X: 0, Y: 0);
        if (piece.Length == 0) return best;

        toX = Math.Min(toX, whole.Width - piece.Width);
        toY = Math.Min(toY, whole.Height - piece.Height);
        for (var y = Math.Max(0, fromY); y <= toY; y++)
        {
            for (var x = Math.Max(0, fromX); x <= toX; x++)
            {
                var length = whole.LengthAt(x, y, piece.Width, piece.Height);
                if (length == 0) continue;

                float sum = 0;
                for (var row = 0; row < piece.Height; row++)
                    sum += Product(whole.Pixels.AsSpan((y + row) * whole.Width + x, piece.Width), piece.Pixels.AsSpan(row * piece.Width, piece.Width));

                var fit = sum / (length * piece.Length);
                if (fit > best.Fit) best = (fit, x, y);
            }
        }

        return best;
    }

    private static float Product(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var sums = Vector<float>.Zero;
        var i = 0;
        for (; i + Vector<float>.Count <= a.Length; i += Vector<float>.Count) sums += new Vector<float>(a[i..]) * new Vector<float>(b[i..]);

        var sum = Vector.Sum(sums);
        for (; i < a.Length; i++) sum += a[i] * b[i];
        return sum;
    }

    /// <summary>How far the pixels are from their average, all together. 0 for a plain area: it would fit everywhere.</summary>
    internal static double LengthOf(double sum, double squares, int count)
    {
        const double LeastSpread = 2;
        var spread = squares - sum * sum / count;
        return spread < LeastSpread * LeastSpread * count ? 0 : Math.Sqrt(spread);
    }

    /// <summary>The picture that slides: each pixel's distance from the average.</summary>
    internal sealed record Piece(float[] Pixels, int Width, int Height, double Length)
    {
        public static Piece Of(GreyPicture picture)
        {
            double sum = 0, squares = 0;
            foreach (var p in picture.Pixels)
            {
                sum += p;
                squares += p * p;
            }

            var average = (float)(sum / picture.Pixels.Length);
            return new Piece([.. picture.Pixels.Select(p => p - average)], picture.Width, picture.Height, LengthOf(sum, squares, picture.Pixels.Length));
        }

        public Piece Cut(int width, int height)
        {
            var pixels = new float[width * height];
            for (var y = 0; y < height; y++) Array.Copy(Pixels, y * Width, pixels, y * width, width);

            var average = pixels.Average();
            for (var i = 0; i < pixels.Length; i++) pixels[i] -= average;
            return new Piece(pixels, width, height, LengthOf(0, pixels.Sum(p => (double)p * p), pixels.Length));
        }
    }

    /// <summary>The picture it slides over, with the sums of every rectangle from its corner.</summary>
    internal sealed class Whole
    {
        private readonly double[] _sums, _squares;

        public Whole(GreyPicture picture)
        {
            (Width, Height) = (picture.Width, picture.Height);
            Pixels = [.. picture.Pixels.Select(p => (float)p)];
            _sums = new double[(Width + 1) * (Height + 1)];
            _squares = new double[(Width + 1) * (Height + 1)];
            for (var y = 0; y < Height; y++)
            {
                double sum = 0, squares = 0;
                for (var x = 0; x < Width; x++)
                {
                    double p = picture.Pixels[y * Width + x];
                    sum += p;
                    squares += p * p;
                    var at = (y + 1) * (Width + 1) + x + 1;
                    _sums[at] = _sums[at - Width - 1] + sum;
                    _squares[at] = _squares[at - Width - 1] + squares;
                }
            }
        }

        public float[] Pixels { get; }

        public int Width { get; }

        public int Height { get; }

        public double LengthAt(int x, int y, int width, int height)
        {
            int top = y * (Width + 1) + x, bottom = (y + height) * (Width + 1) + x;
            return LengthOf(
                _sums[bottom + width] - _sums[bottom] - _sums[top + width] + _sums[top],
                _squares[bottom + width] - _squares[bottom] - _squares[top + width] + _squares[top], width * height);
        }
    }
}

/// <summary>A picture made ready to be compared with many others.</summary>
public sealed class PreparedPicture
{
    // A part of 40 % off each way is 60 % of its picture; smaller ones are not looked for.
    private static readonly double[] Parts = [1, 0.95, 0.9, 0.85, 0.8, 0.75, 0.7, 0.65, 0.6, 0.55, 0.5];

    private const int SmallSide = 48, LargeSide = 96, LeastSide = 8;

    private readonly GreyPicture _picture;

    public PreparedPicture(GreyPicture picture)
    {
        ArgumentNullException.ThrowIfNull(picture);

        _picture = picture;
        SmallWhole = new SamePictures.Whole(At(SmallSide));
        Small = [.. Parts.Select(p => SamePictures.Piece.Of(At(SmallSide * p)))];
    }

    internal static int Sizes => Parts.Length;

    internal PreparedPicture Mirrored() => new(_picture.Mirrored());

    internal SamePictures.Whole SmallWhole { get; }

    internal IReadOnlyList<SamePictures.Piece> Small { get; }

    // Made each time: few pairs come this far, and a thousand pictures would keep 300 MB of them.
    internal SamePictures.Whole LargeWhole() => new(At(LargeSide));

    internal SamePictures.Piece Large(int size) => SamePictures.Piece.Of(At(LargeSide * Parts[size]));

    private GreyPicture At(double longSide)
    {
        var scale = longSide / Math.Max(_picture.Width, _picture.Height);
        return _picture.Resized(Math.Max(LeastSide, (int)Math.Round(_picture.Width * scale)), Math.Max(LeastSide, (int)Math.Round(_picture.Height * scale)));
    }
}
