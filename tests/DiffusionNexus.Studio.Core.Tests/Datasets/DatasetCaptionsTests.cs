using System.Text;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Datasets;

/// <summary>Saving a caption: never lose the user's text, and never lose a text somebody else wrote meanwhile.</summary>
public sealed class DatasetCaptionsTests : IDisposable
{
    private readonly DatasetFolder _folder = new();
    private readonly string _picture;
    private readonly string _caption;

    public DatasetCaptionsTests()
    {
        _picture = _folder.Write(@"set\V1\a.png");
        _caption = _folder.PathOf("set", "V1", "a.txt");
    }

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Save_WritesUtf8WithoutAMark()
    {
        DatasetCaptions.Save(_picture, "ein Kätzchen", expected: "").Should().BeNull();

        File.ReadAllBytes(_caption).Should().Equal(Encoding.UTF8.GetBytes("ein Kätzchen"));
        _folder.Names("set", "V1").Should().Equal("a.png", "a.txt");
    }

    [Fact]
    public void Save_AFileThatChangedMeanwhile_HandsItsTextBack()
    {
        File.WriteAllText(_caption, "written by another tool");

        DatasetCaptions.Save(_picture, "mine", expected: "what I read").Should().Be("written by another tool");

        File.ReadAllText(_caption).Should().Be("mine");
    }

    [Fact]
    public void Save_AFileThatWentAway_IsWrittenAgain()
    {
        DatasetCaptions.Save(_picture, "mine", expected: "what I read").Should().BeNull();

        File.ReadAllText(_caption).Should().Be("mine");
    }

    [Fact]
    public void Save_TheSameChangeByBoth_IsNoConflict()
    {
        File.WriteAllText(_caption, "same");

        DatasetCaptions.Save(_picture, "same", expected: "before").Should().BeNull();
    }

    [Fact]
    public void Save_KeepsTheFilesLineEnds()
    {
        File.WriteAllText(_caption, "one\r\ntwo");

        DatasetCaptions.Save(_picture, "one\ntwo\nthree", expected: "one\ntwo").Should().BeNull("line ends are no change");

        File.ReadAllText(_caption).Should().Be("one\r\ntwo\r\nthree");
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \n ")]
    public void Save_ABlankText_EmptiesTheFile_AndMakesNone(string blank)
    {
        DatasetCaptions.Save(_picture, blank, expected: "").Should().BeNull();
        File.Exists(_caption).Should().BeFalse();

        File.WriteAllText(_caption, "words");
        DatasetCaptions.Save(_picture, blank, expected: "words").Should().BeNull();
        new FileInfo(_caption).Length.Should().Be(0);
    }

    [Fact]
    public void Save_AReadOnlyFile_IsLeftAlone()
    {
        File.WriteAllText(_caption, "words");
        File.SetAttributes(_caption, FileAttributes.ReadOnly);

        var save = () => DatasetCaptions.Save(_picture, "mine", expected: "words");

        save.Should().Throw<DatasetFileException>();
        File.ReadAllText(_caption).Should().Be("words");
        _folder.Names("set", "V1").Should().Equal("a.png", "a.txt");
    }

    [Fact]
    public void Save_ALockedFile_IsLeftAlone()
    {
        File.WriteAllText(_caption, "words");
        using (new FileStream(_caption, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var save = () => DatasetCaptions.Save(_picture, "mine", expected: "words");
            save.Should().Throw<DatasetFileException>();
        }

        File.ReadAllText(_caption).Should().Be("words");
    }

    [Fact]
    public void Save_IntoAFolderThatIsGone_Throws_AndMakesNoFolder()
    {
        Directory.Delete(_folder.PathOf("set"), recursive: true);

        var save = () => DatasetCaptions.Save(_picture, "mine", expected: "");

        save.Should().Throw<DatasetFileException>();
        Directory.Exists(_folder.PathOf("set")).Should().BeFalse();
    }

    // Review round 1: a file from Notepad ("Unicode") or an old Windows tool keeps its letters, on screen and when saved.
    [Theory]
    [InlineData("utf-16")]
    [InlineData("utf-16BE")]
    [InlineData("windows-1252")]
    public void OtherEncodings_AreRead_AndSavedAsUtf8(string name)
    {
        const string text = "ein \u201eK\u00e4tzchen\u201c \u2013 5 \u20ac";
        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(name) ?? Encoding.GetEncoding(name);
        File.WriteAllBytes(_caption, [.. encoding.Preamble, .. encoding.GetBytes(text)]);

        DatasetCaptions.Read(_picture).Should().Be(text);
        DatasetCaptions.Save(_picture, text + "!", expected: text).Should().BeNull();

        File.ReadAllBytes(_caption).Should().Equal(Encoding.UTF8.GetBytes(text + "!"));
    }
}
