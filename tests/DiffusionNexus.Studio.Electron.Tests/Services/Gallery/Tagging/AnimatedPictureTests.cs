using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using SkiaSharp;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Gallery.Tagging;

/// <summary>Which pictures move (#82, review round 2): each format that can, and its twin that does not.</summary>
public sealed class AnimatedPictureTests : IDisposable
{
    private readonly GalleryFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private string Save(string name, byte[] bytes)
    {
        var path = Path.Combine(_fixture.Root, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public static TheoryData<string, byte[], bool> Files => new()
    {
        { "two.gif", AnimatedFiles.Gif(frames: 2), true },
        { "one.gif", AnimatedFiles.Gif(frames: 1), false },
        { "two.webp", AnimatedFiles.Webp(SKColors.Red, SKColors.Blue), true },
        { "one.webp", AnimatedFiles.Webp(SKColors.Red), false },
        { "still.webp", AnimatedFiles.StillWebp(SKColors.Red), false },
        { "animated.png", AnimatedFiles.Png(), true },
        { "still.png", AnimatedFiles.StillPng(), false },
        { "too late.png", AnimatedFiles.Png(isBehindThePicture: true), false },
        { "a gif in truth.png", AnimatedFiles.Gif(frames: 2), true },
        { "still.jpg", DatasetFixture.Encode(8, 8, SKColors.Red, SKEncodedImageFormat.Jpeg), false },
        { "words.png", "words"u8.ToArray(), false },
        { "cut off.png", AnimatedFiles.StillPng()[..20], false },
        { "nothing.gif", [], false },
    };

    [Theory]
    [MemberData(nameof(Files))]
    public void ItIsKnown_FromWhatIsInTheFile(string name, byte[] bytes, bool isAnimated) => AnimatedPicture.Is(Save(name, bytes)).Should().Be(isAnimated);

    /// <summary>What each kind of content is (#101), by a name for the test's list.</summary>
    private static readonly Dictionary<string, (byte[] Bytes, PictureKind Kind)> Contents = new()
    {
        ["jpg"] = (DatasetFixture.Encode(8, 8, SKColors.Red, SKEncodedImageFormat.Jpeg), PictureKind.Still),
        ["bmp"] = (Bmp(), PictureKind.Still),
        ["png"] = (AnimatedFiles.StillPng(), PictureKind.Still),
        ["png that is animated"] = (AnimatedFiles.Png(), PictureKind.Animated),
        ["gif with one frame"] = (AnimatedFiles.Gif(frames: 1), PictureKind.Still),
        ["gif with two frames"] = (AnimatedFiles.Gif(frames: 2), PictureKind.Animated),
        ["webp"] = (AnimatedFiles.StillWebp(SKColors.Red), PictureKind.Still),
        ["webp that is animated"] = (AnimatedFiles.Webp(SKColors.Red, SKColors.Blue), PictureKind.Animated),
        ["words"] = ("Only words, and more of them than any picture's first bytes."u8.ToArray(), PictureKind.NotAPicture),
        ["nothing"] = ([], PictureKind.NotAPicture),
        ["two bytes"] = ([0xFF, 0xD8], PictureKind.NotAPicture),
    };

    /// <summary>One white pixel, 24 bits: Skia writes no BMP.</summary>
    private static byte[] Bmp() =>
        [.. "BM"u8, 58, 0, 0, 0, 0, 0, 0, 0, 54, 0, 0, 0, 40, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 24, .. new byte[24], 255, 255, 255, 0];

    public static TheoryData<string> ContentNames => [.. Contents.Keys];

    // Under every name Studio lists: only one of them is the right one, if any.
    [Theory]
    [MemberData(nameof(ContentNames))]
    public void WhatAFileIs_IsKnownFromItsBytes_NeverFromItsName(string content)
    {
        var (bytes, kind) = Contents[content];

        foreach (var extension in DatasetFiles.ImageExtensions)
        {
            var path = Save("a" + extension, bytes);
            AnimatedPicture.Of(path).Should().Be(kind, "it is {0} under the name {1}", content, extension);
            AnimatedPicture.Is(path).Should().Be(kind == PictureKind.Animated);
        }
    }

    // Skia could not say anything of it: whoever asks Skia first takes it for no picture.
    [Theory]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF })]
    [InlineData(new byte[] { (byte)'B', (byte)'M' })]
    public void JpegAndBmp_AreToldByTheirFirstBytes_WithoutADecoder(byte[] start)
    {
        var path = Save("a.gif", start);
        using (var codec = SKCodec.Create(path)) codec.Should().BeNull();

        AnimatedPicture.Of(path).Should().Be(PictureKind.Still);
    }

    // They are checked, so they have to be pictures the tagger can see.
    [Theory]
    [InlineData("gif")]
    [InlineData("webp")]
    [InlineData("png")]
    [InlineData("bmp")]
    public void ATwinWithOneFrame_IsSeen(string format)
    {
        var path = Save("one." + format, format switch
        {
            "gif" => AnimatedFiles.Gif(frames: 1),
            "webp" => AnimatedFiles.Webp(SKColors.Red),
            "bmp" => Bmp(),
            _ => AnimatedFiles.Png(isBehindThePicture: true)
        });

        using var square = TaggerPicture.Square(path, 32);

        square.Width.Should().Be(32);
    }

    [Fact]
    public void AFileThatIsGone_IsAnError() =>
        ((Action)(() => AnimatedPicture.Is(Path.Combine(_fixture.Root, "gone.gif")))).Should().Throw<IOException>();

    [Fact]
    public void AFileThatCannotBeOpened_IsAnError_AndNoKind()
    {
        // Held from its first byte on: nobody else can have it open by then.
        var path = Path.Combine(_fixture.Root, "locked.jpg");
        using var held = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        held.Write(DatasetFixture.Encode(8, 8, SKColors.Red, SKEncodedImageFormat.Jpeg));
        held.Flush();

        ((Action)(() => AnimatedPicture.Of(path))).Should().Throw<IOException>();
        ((Action)(() => AnimatedPicture.Of(Path.Combine(_fixture.Root, "gone.jpg")))).Should().Throw<IOException>();
    }

    // Whoever adds a format has to say here whether it can move, and AnimatedPicture has to know it.
    [Fact]
    public void TheFormatsStudioLists_AreThoseThisWasDecidedFor() =>
        DatasetFiles.ImageExtensions.Should().BeEquivalentTo(".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif");
}
