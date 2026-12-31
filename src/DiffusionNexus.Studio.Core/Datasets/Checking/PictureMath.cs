using System.Numerics;

namespace DiffusionNexus.Studio.Core.Datasets.Checking;

/// <summary>A picture without its colours, row by row.</summary>
public sealed record GreyPicture(byte[] Pixels, int Width, int Height)
{
    /// <summary>In another size: each new pixel is the average of what it covers.</summary>
    public GreyPicture Resized(int width, int height)
    {
        if (width == Width && height == Height) return this;

        var narrow = new double[width * Height];
        Cover(Width, width, (from, to, share) =>
        {
            for (var y = 0; y < Height; y++) narrow[y * width + to] += Pixels[y * Width + from] * share;
        });

        var small = new double[width * height];
        Cover(Height, height, (from, to, share) =>
        {
            for (var x = 0; x < width; x++) small[to * width + x] += narrow[from * width + x] * share;
        });

        return new GreyPicture([.. small.Select(v => (byte)Math.Clamp(v + 0.5, 0, 255))], width, height);
    }

    public GreyPicture Mirrored()
    {
        var mirrored = Pixels.ToArray();
        for (var y = 0; y < Height; y++) mirrored.AsSpan(y * Width, Width).Reverse();
        return this with { Pixels = mirrored };
    }

    // Which old pixel is in which new one, and what share of it that is.
    private static void Cover(int before, int after, Action<int, int, double> add)
    {
        var step = (double)before / after;
        for (var to = 0; to < after; to++)
        {
            double start = to * step, end = Math.Min(before, start + step);
            for (var from = (int)start; from < before && from < end; from++) add(from, to, (Math.Min(end, from + 1) - Math.Max(start, from)) / (end - start));
        }
    }
}

/// <summary>
/// What is measured of a picture for the check of a dataset (#139). The formulas and what they were tried on are in the design
/// (<c>docs/superpowers/specs/2026-12-30-dataset-pre-check-design.md</c>, "The formulas").
/// </summary>
public static class PictureMath
{
    private const int Tile = 64;

    /// <summary>
    /// How much of the finest detail is left against the next coarser ones: brightness and contrast cancel out. Only the tiles with the most in them count,
    /// so a soft background is no fault. Null: too few tiles.
    /// </summary>
    /// <param name="grey">The picture, 1024 px on its longer side at most.</param>
    /// <param name="half">Made half as large, and enlarged again.</param>
    /// <param name="quarter">The same with a quarter.</param>
    /// <param name="eighth">The same with an eighth.</param>
    public static double? Sharpness(ReadOnlySpan<byte> grey, ReadOnlySpan<byte> half, ReadOnlySpan<byte> quarter, ReadOnlySpan<byte> eighth, int width, int height)
    {
        // What rounding to whole numbers makes by itself.
        const double Rounding = Tile * Tile * 0.17;

        var tiles = new List<(double Coarse, double Ratio)>();
        for (var top = 0; top + Tile <= height; top += Tile)
        {
            for (var left = 0; left + Tile <= width; left += Tile)
            {
                long fine = 0, middle = 0, coarse = 0;
                for (var y = top; y < top + Tile; y++)
                {
                    var end = y * width + left + Tile;
                    for (var i = end - Tile; i < end; i++)
                    {
                        int f = grey[i] - half[i], m = half[i] - quarter[i], c = quarter[i] - eighth[i];
                        fine += f * f;
                        middle += m * m;
                        coarse += c * c;
                    }
                }

                tiles.Add((coarse, Math.Sqrt(Math.Min(
                    Math.Max(fine - Rounding, 0) / Math.Max(middle, Rounding), Math.Max(middle - Rounding, 0) / Math.Max(coarse, Rounding)))));
            }
        }

        if (tiles.Count < 4) return null;

        var used = tiles.OrderByDescending(t => t.Coarse).Take(Math.Max(4, tiles.Count / 3)).Select(t => t.Ratio).OrderDescending().ToArray();
        return used[used.Length / 4];
    }

    /// <summary>
    /// How much the steps at every eighth column and row stand out against the others, wherever the first one is: 1 is not at all. In the picture's full size only,
    /// because any other size mixes the blocks. Pixel art that was enlarged has none of its own accord: there every change is at a block's edge, which no JPEG does.
    /// </summary>
    public static double Grid(ReadOnlySpan<byte> grey, int width, int height) =>
        width < 32 || height < 32 ? 1 : Math.Sqrt(Steps(grey, width, height, columns: true) * Steps(grey, width, height, columns: false));

    // Of all changes from one pixel to the next. The worst JPEG that is still a picture has about 60 % of them there.
    private const double MostAtTheEdges = 0.95;

    private static double Steps(ReadOnlySpan<byte> grey, int width, int height, bool columns)
    {
        Span<double> sums = stackalloc double[8];
        Span<long> counts = stackalloc long[8];
        Span<long> changes = stackalloc long[8];
        var step = columns ? 1 : width;
        for (var y = 2; y < height - 2; y++)
        {
            for (var x = 2; x < width - 2; x++)
            {
                var i = y * width + x;
                var before = grey[i - step];
                var here = grey[i];
                var jump = Math.Abs(here - before) - 0.5 * (Math.Abs(before - grey[i - 2 * step]) + Math.Abs(grey[i + step] - here));
                var place = (columns ? x : y) & 7;
                sums[place] += Math.Clamp(jump, -8, 8) + 8;
                counts[place]++;
                changes[place] += Math.Abs(here - before);
            }
        }

        long all = 0, mostChange = 0;
        foreach (var change in changes)
        {
            all += change;
            mostChange = Math.Max(mostChange, change);
        }

        if (mostChange > MostAtTheEdges * all) return 1;

        double most = 0, second = 0;
        for (var i = 0; i < 8; i++)
        {
            var mean = sums[i] / counts[i];
            if (mean > most) (most, second) = (mean, most);
            else if (mean > second) second = mean;
        }

        return second > 0 ? most / second : 1;
    }

    /// <summary>The colour of the light, as the picture's bright parts show it: red and blue against green, 0 for grey.</summary>
    /// <param name="rgba">Four bytes for each pixel.</param>
    public static (double A, double B) Light(ReadOnlySpan<byte> rgba)
    {
        // How often each value is there: the sixth powers of millions of pixels take long.
        Span<long> red = stackalloc long[256], green = stackalloc long[256], blue = stackalloc long[256];
        red.Clear();
        green.Clear();
        blue.Clear();
        for (var i = 0; i + 3 < rgba.Length; i += 4)
        {
            red[rgba[i]]++;
            green[rgba[i + 1]]++;
            blue[rgba[i + 2]]++;
        }

        double r = Bright(red), g = Bright(green), b = Bright(blue);
        return (100 * Math.Log(r / g), 100 * Math.Log(b / g));

        // One more, so that black has a colour too: grey.
        static double Bright(ReadOnlySpan<long> values)
        {
            double sum = 0, count = 0;
            for (var v = 0; v < 256; v++)
            {
                sum += values[v] * Math.Pow(v, 6);
                count += values[v];
            }

            return count == 0 ? 1 : Math.Pow(sum / count, 1 / 6.0) + 1;
        }
    }

    /// <summary>Nearly nothing but one colour.</summary>
    /// <param name="rgba">Four bytes for each pixel.</param>
    public static bool IsOneColour(ReadOnlySpan<byte> rgba)
    {
        const double MostSpread = 3;
        for (var channel = 0; channel < 3; channel++)
        {
            double sum = 0, squares = 0;
            long count = 0;
            for (var i = channel; i < rgba.Length; i += 4, count++)
            {
                sum += rgba[i];
                squares += rgba[i] * rgba[i];
            }

            if (count > 0 && squares / count - sum / count * (sum / count) > MostSpread * MostSpread) return false;
        }

        return true;
    }

    /// <summary>63 bits that stay nearly the same when a picture is saved again, made smaller or a little darker.</summary>
    public static ulong Hash(GreyPicture picture)
    {
        ArgumentNullException.ThrowIfNull(picture);

        const int Side = 32, Kept = 8;
        var small = picture.Resized(Side, Side).Pixels;

        // The slowest waves of the picture (a cosine transform), first along the rows, then along the columns.
        Span<double> rows = stackalloc double[Side * Kept];
        for (var y = 0; y < Side; y++)
        {
            for (var k = 0; k < Kept; k++)
            {
                double sum = 0;
                for (var x = 0; x < Side; x++) sum += small[y * Side + x] * Waves[k * Side + x];
                rows[y * Kept + k] = sum;
            }
        }

        Span<double> waves = stackalloc double[Kept * Kept];
        for (var k = 0; k < Kept; k++)
        {
            for (var j = 0; j < Kept; j++)
            {
                double sum = 0;
                for (var y = 0; y < Side; y++) sum += rows[y * Kept + j] * Waves[k * Side + y];
                waves[k * Kept + j] = sum;
            }
        }

        // Without the first: that is only how bright the picture is.
        var sorted = waves[1..].ToArray();
        Array.Sort(sorted);
        var middle = sorted[sorted.Length / 2];

        ulong hash = 0;
        for (var i = 1; i < waves.Length; i++)
            if (waves[i] > middle) hash |= 1UL << i;
        return hash;
    }

    public static int Distance(ulong a, ulong b) => BitOperations.PopCount(a ^ b);

    private static readonly double[] Waves =
        [.. Enumerable.Range(0, 8).SelectMany(k => Enumerable.Range(0, 32).Select(x => Math.Cos(Math.PI * (2 * x + 1) * k / 64)))];
}
