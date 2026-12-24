using System.Buffers.Binary;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using SkiaSharp;

namespace DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;

/// <summary>
/// Whether a picture moves (#82, review round 2). The tagger would judge it by its first frame, and SFW mode would then show all the others sharp: so a
/// run leaves it out, as it does a video. It is asked of what is in the file, never of its name: the viewer plays a GIF that is called .png.
/// </summary>
internal static class AnimatedPicture
{
    private static ReadOnlySpan<byte> PngSignature => [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>
    /// GIF and WebP with more than one frame, and PNG that says it is animated. The other formats Studio lists (JPEG, BMP) cannot be. False too for a file
    /// that is no picture: the tagger says so.
    /// </summary>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static bool Is(string path)
    {
        using var stream = DatasetPreviews.Open(path);
        if (IsPng(stream)) return SaysItIsAnimated(stream);

        stream.Position = 0;
        using var codec = SKCodec.Create(stream);
        return codec is { FrameCount: > 1 };
    }

    private static bool IsPng(Stream stream)
    {
        Span<byte> start = stackalloc byte[8];
        return stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false) == start.Length && start.SequenceEqual(PngSignature);
    }

    /// <summary>
    /// Skia shows the one picture of an animated PNG that older programs see; a browser plays it when an <c>acTL</c> chunk stands before the first
    /// <c>IDAT</c>. However many frames that names: with one alone, it may still be another picture than the one Skia shows.
    /// </summary>
    private static bool SaysItIsAnimated(Stream stream)
    {
        // Each chunk: length, name, that many bytes, a checksum.
        Span<byte> head = stackalloc byte[8];
        while (stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) == head.Length)
        {
            if (head[4..].SequenceEqual("acTL"u8)) return true;
            if (head[4..].SequenceEqual("IDAT"u8)) return false;

            stream.Seek(BinaryPrimitives.ReadUInt32BigEndian(head) + 4L, SeekOrigin.Current);
        }

        return false;
    }
}
