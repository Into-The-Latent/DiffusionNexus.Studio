using DiffusionNexus.Studio.Core.Comparing;
using DiffusionNexus.Studio.Core.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Comparing;

/// <summary>The pictures of a folder, or of what was dropped (#113).</summary>
public class ComparerFolderTests : IDisposable
{
    private readonly DatasetFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Read_FindsThePicturesByName_CountsTheVideos_AndLeavesTheRest()
    {
        foreach (var name in new[] { "b.png", "a.JPG", "clip.mp4", "a.txt", "clip_thumb.webp", "._a.png", "sub/c.png" }) _folder.Write(name);
        var before = _folder.Snapshot();

        var read = ComparerFolder.Read(_folder.Root);

        read.Pictures.Select(p => p.Name).Should().Equal("a.JPG", "b.png");
        read.Videos.Should().Be(1);
        var file = new FileInfo(_folder.PathOf("b.png"));
        read.Pictures[1].Should().Be(new Core.Datasets.DatasetMedia("b.png", file.FullName, false, file.Length, file.LastWriteTimeUtc, null));
        _folder.Snapshot().Should().Equal(before);
    }

    [Fact]
    public void Read_AFolderThatIsGone_Throws() =>
        FluentActions.Invoking(() => ComparerFolder.Read(_folder.PathOf("gone"))).Should().Throw<DirectoryNotFoundException>();

    [Fact]
    public void ReadPaths_TakesFilesAndWhatLiesDirectlyInFolders_EachOnce()
    {
        var one = _folder.Write("one.png");
        _folder.Write("two/b.png");
        _folder.Write("two/a.png");
        _folder.Write("two/deep/c.png");
        var clip = _folder.Write("clip.webm");
        var text = _folder.Write("notes.txt");

        var read = ComparerFolder.ReadPaths([one, one.ToUpperInvariant(), _folder.PathOf("two"), clip, text, _folder.PathOf("gone.png")]);

        read.Pictures.Select(p => p.Name).Should().Equal("a.png", "b.png", "one.png");
        read.Videos.Should().Be(1);
        read.NotRead.Should().Equal(_folder.PathOf("gone.png"));
    }

    [Fact]
    public void ReadPaths_OneNameInTwoFolders_AreTwoPictures()
    {
        var read = ComparerFolder.ReadPaths([_folder.Write("v2/x.png"), _folder.Write("v1/x.png")]);

        read.Pictures.Select(p => p.Path).Should().Equal(_folder.PathOf("v1", "x.png"), _folder.PathOf("v2", "x.png"));
    }
}
