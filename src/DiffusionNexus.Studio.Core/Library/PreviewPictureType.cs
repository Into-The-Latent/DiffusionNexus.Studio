namespace DiffusionNexus.Studio.Core.Library;

/// <summary>
/// What a fetched preview is, by its first bytes (#51). A server's header and an address's extension only say what it should be: an error page
/// answered with 200 must never be stored as a picture.
/// </summary>
/// <param name="Extension">Without the dot. One the picture endpoint serves as <paramref name="MimeType"/>.</param>
public sealed record PreviewPictureType(string Extension, string MimeType)
{
    private static readonly PreviewPictureType Jpeg = new("jpg", "image/jpeg");
    private static readonly PreviewPictureType Png = new("png", "image/png");
    private static readonly PreviewPictureType WebP = new("webp", "image/webp");
    private static readonly PreviewPictureType Gif = new("gif", "image/gif");
    private static readonly PreviewPictureType Avif = new("avif", "image/avif");

    /// <summary>Null for anything that is not a JPEG, PNG, WebP, GIF or AVIF.</summary>
    public static PreviewPictureType? Of(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith<byte>([0xFF, 0xD8, 0xFF])) return Jpeg;
        if (bytes.StartsWith<byte>([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])) return Png;
        if (bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8)) return Gif;

        // The last two are containers that hold other things too (a sound, a video): what they hold stands behind the length.
        if (bytes.Length < 12) return null;
        var holds = bytes.Slice(8, 4);
        if (bytes.StartsWith("RIFF"u8) && holds.SequenceEqual("WEBP"u8)) return WebP;
        if (bytes.Slice(4, 4).SequenceEqual("ftyp"u8) && (holds.SequenceEqual("avif"u8) || holds.SequenceEqual("avis"u8))) return Avif;

        return null;
    }
}
