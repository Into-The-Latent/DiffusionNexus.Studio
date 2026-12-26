using DiffusionNexus.Studio.Core.Library;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Library;

/// <summary>What a fetched preview is, by its first bytes (#51): never by a header or a name.</summary>
public class PreviewPictureTypeTests
{
    public static TheoryData<byte[], string, string> Starts => new()
    {
        { [0xFF, 0xD8, 0xFF], "jpg", "image/jpeg" },
        { [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], "png", "image/png" },
        { [.. "RIFF"u8, 0x24, 0x10, 0x00, 0x00, .. "WEBP"u8], "webp", "image/webp" },
        { [.. "GIF87a"u8], "gif", "image/gif" },
        { [.. "GIF89a"u8], "gif", "image/gif" },
        { [0x00, 0x00, 0x00, 0x20, .. "ftypavif"u8], "avif", "image/avif" },
        { [0x00, 0x00, 0x00, 0x20, .. "ftypavis"u8], "avif", "image/avif" },
    };

    [Theory]
    [MemberData(nameof(Starts))]
    public void Of_KnowsTheFiveTypes(byte[] start, string extension, string mimeType)
    {
        var bytes = new byte[16];
        start.CopyTo(bytes, 0);

        PreviewPictureType.Of(bytes).Should().Be(new PreviewPictureType(extension, mimeType));
    }

    [Fact]
    public void Of_AnHtmlPage_IsNull() => PreviewPictureType.Of("<!DOCTYPE html><html>"u8).Should().BeNull();

    [Fact]
    public void Of_AnMp4_IsNull() => PreviewPictureType.Of([0x00, 0x00, 0x00, 0x20, .. "ftypisom"u8, 0x00, 0x00, 0x02, 0x00]).Should().BeNull();

    // A sound file has the same container as a WebP.
    [Fact]
    public void Of_AWave_IsNull() => PreviewPictureType.Of([.. "RIFF"u8, 0x24, 0x10, 0x00, 0x00, .. "WAVEfmt "u8]).Should().BeNull();

    [Fact]
    public void Of_TooFewBytes_IsNull()
    {
        PreviewPictureType.Of([]).Should().BeNull();
        PreviewPictureType.Of([0xFF, 0xD8]).Should().BeNull();
        PreviewPictureType.Of("RIFF"u8).Should().BeNull();
        PreviewPictureType.Of([0x00, 0x00, 0x00, 0x20, .. "ftyp"u8]).Should().BeNull();
    }
}
