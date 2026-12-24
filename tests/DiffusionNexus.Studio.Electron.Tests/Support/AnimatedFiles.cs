using System.Buffers.Binary;
using SkiaSharp;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>Small pictures that move, and the same with one frame (#82): put together by hand, because Skia writes neither GIF nor animated files.</summary>
internal static class AnimatedFiles
{
    /// <summary>1 × 1 px, black and white in turn.</summary>
    public static byte[] Gif(int frames)
    {
        var file = new List<byte>();
        file.AddRange("GIF89a"u8);
        file.AddRange([1, 0, 1, 0, 0x80, 0, 0, 0, 0, 0, 255, 255, 255]); // The size, and two colours.
        for (var i = 0; i < frames; i++)
        {
            file.AddRange([0x21, 0xF9, 4, 0, 10, 0, 0, 0]); // Shown for a tenth of a second.
            file.AddRange([0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0]);
            file.AddRange([2, 2, (byte)(i % 2 == 0 ? 0x44 : 0x4C), 1, 0]); // Clear, the one pixel's colour, end: three bits each.
        }

        file.Add(0x3B);
        return [.. file];
    }

    public static byte[] StillWebp(SKColor color) => DatasetFixture.Encode(16, 16, color, SKEncodedImageFormat.Webp);

    public static byte[] Webp(params SKColor[] frames)
    {
        var chunks = new List<byte>();
        chunks.AddRange(Riff("VP8X", [0x02, 0, 0, 0, 15, 0, 0, 15, 0, 0])); // Animated; both sides less one.
        chunks.AddRange(Riff("ANIM", [255, 255, 255, 255, 0, 0]));
        foreach (var color in frames)
        {
            // What a still file holds behind "RIFF", its size and "WEBP".
            byte[] frame = [0, 0, 0, 0, 0, 0, 15, 0, 0, 15, 0, 0, 100, 0, 0, 0, .. StillWebp(color)[12..]];
            chunks.AddRange(Riff("ANMF", frame));
        }

        byte[] body = [.. "WEBP"u8, .. chunks];
        return Riff("RIFF", body);
    }

    public static byte[] StillPng() => DatasetFixture.Encode(4, 4, SKColors.Red, SKEncodedImageFormat.Png);

    /// <summary>A PNG with the chunk that says it is animated right behind its header, or behind its picture, where it means nothing.</summary>
    public static byte[] Png(bool isBehindThePicture = false)
    {
        var still = StillPng();
        byte[] says = [0, 0, 0, 8, .. "acTL"u8, 0, 0, 0, 2, 0, 0, 0, 0, 0xF3, 0x8D, 0x93, 0x70];

        // The header: 8 bytes of signature and one chunk of 25. The end: one chunk of 12.
        var at = isBehindThePicture ? still.Length - 12 : 33;
        return [.. still[..at], .. says, .. still[at..]];
    }

    private static byte[] Riff(string name, byte[] data)
    {
        var size = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(size, data.Length);
        return [.. System.Text.Encoding.ASCII.GetBytes(name), .. size, .. data, .. new byte[data.Length % 2]];
    }
}
