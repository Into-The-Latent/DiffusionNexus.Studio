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

    // They are checked, so they have to be pictures the tagger can see.
    [Theory]
    [InlineData("gif")]
    [InlineData("webp")]
    [InlineData("png")]
    public void ATwinWithOneFrame_IsSeen(string format)
    {
        var path = Save("one." + format, format switch
        {
            "gif" => AnimatedFiles.Gif(frames: 1),
            "webp" => AnimatedFiles.Webp(SKColors.Red),
            _ => AnimatedFiles.Png(isBehindThePicture: true)
        });

        using var square = TaggerPicture.Square(path, 32);

        square.Width.Should().Be(32);
    }

    [Fact]
    public void AFileThatIsGone_IsAnError() =>
        ((Action)(() => AnimatedPicture.Is(Path.Combine(_fixture.Root, "gone.gif")))).Should().Throw<IOException>();

    // Whoever adds a format has to say here whether it can move, and AnimatedPicture has to know it.
    [Fact]
    public void TheFormatsStudioLists_AreThoseThisWasDecidedFor() =>
        DatasetFiles.ImageExtensions.Should().BeEquivalentTo(".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif");
}
