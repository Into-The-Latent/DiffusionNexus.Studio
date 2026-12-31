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

    // Read as UTF-8 there would be a zero after every letter, on screen and at the trainer. No caption has one.
    [Theory]
    [InlineData("utf-16")]
    [InlineData("utf-16BE")]
    public void WideLettersWithoutAMark_AreRecognized(string name)
    {
        const string text = "ein K\u00e4tzchen \u2013 5 \u20ac";
        File.WriteAllBytes(_caption, Encoding.GetEncoding(name).GetBytes(text));

        DatasetCaptions.Read(_picture).Should().Be(text);
    }

    // Review round 3: of these not every letter has a zero, and some have it on the other side.
    [Theory]
    [InlineData("a cat \U0001F600")]
    [InlineData("a sunny day \u2600 beach")]
    [InlineData("a girl, \u4e00")]
    [InlineData("\u732b\u304c\u5ea7\u3063\u3066\u3044\u308b, a cat")]
    [InlineData("\u043a\u0440\u0430\u0441\u043d\u044b\u0439 \u0434\u043e\u043c \u0443 \u0440\u0435\u043a\u0438")]
    [InlineData("\uac00\uac00\uac00 a")]
    [InlineData("a red house\0")]
    public void WideTextWithoutAMark_InAnyScript_IsRecognized(string text)
    {
        foreach (var wide in new[] { Encoding.Unicode, Encoding.BigEndianUnicode })
        {
            File.WriteAllBytes(_caption, wide.GetBytes(text));
            DatasetCaptions.Read(_picture).Should().Be(text, wide.WebName);
        }
    }

    // What an ordinary text can hold by accident makes nothing wide.
    [Theory]
    [InlineData("cat\0")]
    [InlineData("\u732b\0")]
    [InlineData("a red\vhouse at a lake.")]
    [InlineData("\u001fa cat")]
    public void AnOrdinaryTextWithAnOddCharacter_StaysOne(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        (bytes.Length % 2).Should().Be(0);
        File.WriteAllBytes(_caption, bytes);

        DatasetCaptions.Read(_picture).Should().Be(text);
    }

    [Fact]
    public void AWesternTextWithAStrayZero_StaysOne()
    {
        File.WriteAllBytes(_caption, [.. "Tr\u00e4ger\0 rot".Select(c => (byte)c)]);

        DatasetCaptions.Read(_picture).Should().Be("Tr\u00e4ger\0 rot");
    }

    // A stray zero does not make the rest of a text wide.
    [Theory]
    [InlineData("a red house\0")]
    [InlineData("a red\0 house with a tree")]
    public void AZeroInAnOrdinaryText_ChangesNoLetter(string text)
    {
        File.WriteAllBytes(_caption, Encoding.UTF8.GetBytes(text));
        (text.Length % 2).Should().Be(0);

        DatasetCaptions.Read(_picture).Should().Be(text);
    }

    // ---------- only when nobody changed it (#117) ----------

    [Fact]
    public void SaveIfStill_WritesOverTheExpectedText()
    {
        File.WriteAllText(_caption, "one\r\ntwo");

        DatasetCaptions.SaveIfStill(_picture, "mine", expected: "one\ntwo").Should().BeTrue("line ends are no change");

        File.ReadAllText(_caption).Should().Be("mine");
    }

    [Fact]
    public void SaveIfStill_NoFileYet_IsAnEmptyCaption()
    {
        DatasetCaptions.SaveIfStill(_picture, "mine", expected: "").Should().BeTrue();

        File.ReadAllText(_caption).Should().Be("mine");
    }

    [Theory]
    [InlineData("typed meanwhile", "")]
    [InlineData("typed meanwhile", "what was there")]
    [InlineData("", "what was there")]
    public void SaveIfStill_AnotherText_StaysAsItIs(string inFile, string expected)
    {
        File.WriteAllText(_caption, inFile);
        File.SetLastWriteTimeUtc(_caption, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        DatasetCaptions.SaveIfStill(_picture, "mine", expected).Should().BeFalse();

        File.ReadAllText(_caption).Should().Be(inFile);
        File.GetLastWriteTimeUtc(_caption).Year.Should().Be(2026);
        File.GetLastWriteTimeUtc(_caption).Month.Should().Be(1, "it was not even written with the same text");
    }

    [Fact]
    public void SaveIfStill_TheFileWasDeleted_StaysAway()
    {
        DatasetCaptions.SaveIfStill(_picture, "mine", expected: "what was there").Should().BeFalse();

        File.Exists(_caption).Should().BeFalse();
    }

    [Fact]
    public void SaveIfStill_ThePictureIsGone_IsRefused()
    {
        File.Delete(_picture);

        var save = () => DatasetCaptions.SaveIfStill(_picture, "mine", expected: "");

        save.Should().Throw<DatasetFileException>();
        File.Exists(_caption).Should().BeFalse();
    }
}
