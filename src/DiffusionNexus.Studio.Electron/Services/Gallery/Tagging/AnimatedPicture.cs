using System.Buffers.Binary;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using SkiaSharp;

namespace DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;

/// <summary>What a file in the gallery is, as far as its frames go (#101).</summary>
internal enum PictureKind
{
    /// <summary>One picture and no more.</summary>
    Still,

    /// <summary>It moves, or it says that it does.</summary>
    Animated,

    /// <summary>Nothing Studio can read as a picture. Never taken for a still one: nobody knows what the window makes of it.</summary>
    NotAPicture
}

/// <summary>
/// Whether a picture moves (#82, review round 2). The tagger would judge it by its first frame, and SFW mode would then show all the others sharp: so a
/// run leaves it out, as it does a video. It is asked of what is in the file, never of its name: the viewer plays a GIF that is called .png.
/// </summary>
internal static class AnimatedPicture
{
    private static ReadOnlySpan<byte> PngSignature => [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    private static ReadOnlySpan<byte> JpegStart => [0xFF, 0xD8, 0xFF];

    /// <summary>The picture moves (<see cref="Of"/>). False too for a file that is no picture: the tagger says so.</summary>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static bool Is(string path) => Of(path) == PictureKind.Animated;

    /// <summary>
    /// GIF and WebP with more than one frame, and PNG that says it is animated, move. JPEG and BMP cannot: they are told by their first bytes, as a
    /// browser tells them, and need no decoder, because most of a gallery is of them.
    /// </summary>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static PictureKind Of(string path)
    {
        using var stream = DatasetPreviews.Open(path);
        return Of(stream);
    }

    /// <summary><see cref="Of(string)"/> for a file that is open, or in memory, at its beginning.</summary>
    public static PictureKind Of(Stream stream)
    {
        Span<byte> head = stackalloc byte[8];
        var start = head[..stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false)];
        if (start.StartsWith(JpegStart) || start.StartsWith("BM"u8)) return PictureKind.Still;
        if (start.SequenceEqual(PngSignature)) return SaysItIsAnimated(stream) ? PictureKind.Animated : PictureKind.Still;

        stream.Position = 0;
        using var codec = SKCodec.Create(stream);
        return codec is null ? PictureKind.NotAPicture : codec.FrameCount > 1 ? PictureKind.Animated : PictureKind.Still;
    }

    /// <summary>
    /// Skia shows the one picture of an animated PNG that older programs see; a browser plays it when an <c>acTL</c> chunk stands before the first
    /// <c>IDAT</c>. However many frames that names: with one alone, it may still be another picture than the one Skia shows.
    /// </summary>
    private static bool SaysItIsAnimated(Stream stream)
    {
        // Each chunk: length, name, that many bytes, a checksum. The length is asked for once: for a shared file it is a call to Windows each time.
        var end = stream.Length;
        Span<byte> head = stackalloc byte[8];
        while (stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) == head.Length)
        {
            if (head[4..].SequenceEqual("acTL"u8)) return true;
            if (head[4..].SequenceEqual("IDAT"u8)) return false;

            // Damaged, and no stream in memory takes such a jump. The decoder says it of the file.
            var next = stream.Position + BinaryPrimitives.ReadUInt32BigEndian(head) + 4L;
            if (next > end) return false;

            stream.Position = next;
        }

        return false;
    }
}
