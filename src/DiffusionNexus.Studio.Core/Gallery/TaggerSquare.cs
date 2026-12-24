namespace DiffusionNexus.Studio.Core.Gallery;

/// <summary>
/// Where a picture lies in the square the tagger looks at (#82): its longer side fills the square, the rest is padding on both sides. Ported from
/// the old app's <c>ResizeAndPadToSquare</c>, whose order is kept too: made small first, then padded, so a picture of 6000 × 4000 never needs a
/// square of 6000 × 6000 in memory.
/// </summary>
/// <param name="Left">Where the picture begins; with an odd rest the smaller half is on the left, and above.</param>
public readonly record struct TaggerSquare(int Width, int Height, int Left, int Top)
{
    /// <param name="width">Of the picture as it is shown.</param>
    /// <param name="size">The side of the square.</param>
    public static TaggerSquare Of(int width, int height, int size)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);

        var scale = (double)size / Math.Max(width, height);

        // One pixel at least: a very flat picture would have none, and nothing could be drawn.
        var w = Math.Clamp((int)Math.Round(width * scale), 1, size);
        var h = Math.Clamp((int)Math.Round(height * scale), 1, size);
        return new TaggerSquare(w, h, (size - w) / 2, (size - h) / 2);
    }
}
