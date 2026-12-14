using System.Text;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Core.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Datasets;

/// <summary>Reading the old app's dataset folders: versions, counts, settings, captions and ratings.</summary>
public sealed class DatasetReaderTests : IDisposable
{
    private readonly DatasetFolder _folder = new();
    private readonly DatasetReader _reader = new();

    public void Dispose() => _folder.Dispose();

    private Dataset Read(string name) => _reader.Read(_folder.Root, name)!;

    private DatasetContent Content(string name, int version) =>
        _reader.ReadContent(Read(name).Versions.Single(v => v.Number == version));

    // ---------- datasets and versions ----------

    [Fact]
    public void ReadAll_EveryFolderIsADataset_ByName_WithoutTheHiddenOnes()
    {
        _folder.Folder(@"beta\V1");
        _folder.Folder(@"Alpha\V1");
        _folder.Folder(@".trash\V1");
        _folder.Write("loose.txt");

        _reader.ReadAll(_folder.Root).Select(d => d.Name).Should().Equal("Alpha", "beta");
    }

    [Fact]
    public void Versions_AreTheNumberedFolders_ByNumber()
    {
        foreach (var name in new[] { "V10", "v2", "V1", "V", "V1a", "V01", "Version1", ".new-version-1", "V99999999999" })
            _folder.Folder($@"set\{name}");
        _folder.Write(@"set\V3");

        Read("set").Versions.Select(v => v.Number).Should().Equal(1, 2, 10);
        Read("set").Versions[1].Folder.Should().Be(_folder.PathOf("set", "v2"));
    }

    [Fact]
    public void PicturesWithoutAVersionFolder_AreVersionOne()
    {
        _folder.Write(@"old\a.png");
        _folder.Write(@"old\a.txt", "a cat");

        var version = Read("old").Versions.Should().ContainSingle().Subject;

        version.Number.Should().Be(1);
        version.IsDatasetRoot.Should().BeTrue();
        version.Folder.Should().Be(_folder.PathOf("old"));
        (version.Pictures, version.Captioned).Should().Be((1, 1));
    }

    [Fact]
    public void AnEmptyFolder_IsADatasetWithAnEmptyVersionOne()
    {
        _folder.Folder("empty");

        var version = Read("empty").Versions.Should().ContainSingle().Subject;

        (version.Number, version.IsDatasetRoot, version.Pictures).Should().Be((1, true, 0));
        version.Cover.Should().BeNull();
    }

    [Fact]
    public void PicturesBesideVersionFolders_DoNotCount()
    {
        _folder.Write(@"set\stray.png");
        _folder.Write(@"set\V1\a.png");

        Read("set").Versions.Should().ContainSingle().Which.Pictures.Should().Be(1);
    }

    [Theory]
    [InlineData("nope")]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("")]
    [InlineData(@"set\V1")]
    [InlineData("set/V1")]
    [InlineData(".hidden")]
    [InlineData("*")]
    public void Read_ANameThatIsNoDataset_IsNull(string name)
    {
        _folder.Folder(@"set\V1");
        _folder.Folder(@".hidden\V1");

        _reader.Read(_folder.Root, name).Should().BeNull();
    }

    [Fact]
    public void Read_FindsADatasetInAnyCase_WithItsRealName()
    {
        _folder.Folder(@"100% #1 & more\V1");

        Read("100% #1 & MORE").Name.Should().Be("100% #1 & more");
    }

    // ---------- counts ----------

    [Fact]
    public void Counts_OnlyWhatThePageShows()
    {
        foreach (var name in new[] { "b.png", "a.JPG", "c.jpeg", "d.webp", "e.bmp", "f.gif", "clip.mp4", "clip2.MOV",
                                     "clip_thumb.webp", "x_thumb.png", "notes.md", ".ratings.json", "model.safetensors" })
            _folder.Write($@"set\V1\{name}");
        _folder.Write(@"set\V1\.thumbnails\clip2_thumb.webp");
        _folder.Write(@"set\V1\TrainingRuns\first\Epochs\sample.png");
        _folder.Folder(@"set\V1\TrainingRuns\second");

        var version = Read("set").Versions.Single();

        (version.Pictures, version.Videos, version.TrainingRuns).Should().Be((6, 2, 2));
        version.Cover!.Name.Should().Be("a.JPG");
    }

    [Fact]
    public void Cover_IsAVideoOnlyWithoutAnyPicture_AndNamesTheOldAppsPreview()
    {
        _folder.Write(@"set\V1\a.mp4");
        _folder.Write(@"set\V1\b.mp4");
        var first = _folder.Write(@"set\V1\a_thumb.webp");
        var second = _folder.Write(@"set\V1\.thumbnails\b_thumb.webp");

        Read("set").Versions.Single().Cover!.VideoPreviewPath.Should().Be(first);
        Content("set", 1).Items[1].Media.VideoPreviewPath.Should().Be(second);

        _folder.Write(@"set\V1\z.png");
        Read("set").Versions.Single().Cover!.Name.Should().Be("z.png");
    }

    [Fact]
    public void Captioned_CountsMediaWithAFilledCaptionFile()
    {
        _folder.Write(@"set\V1\a.png");
        _folder.Write(@"set\V1\a.txt", "a cat");
        _folder.Write(@"set\V1\b.png");
        _folder.Write(@"set\V1\b.txt", "");
        _folder.Write(@"set\V1\c.png");
        _folder.Write(@"set\V1\orphan.txt", "nobody's");

        Read("set").Versions.Single().Captioned.Should().Be(1);
    }

    // Review Focus 3: names that differ in case or extension only share one caption file.
    [Fact]
    public void NamesakesInAnotherCase_ShareTheCaption()
    {
        _folder.Write(@"set\V1\Cat.PNG");
        _folder.Write(@"set\V1\cat.jpg");
        _folder.Write(@"set\V1\CAT.txt", "a cat");

        Read("set").Versions.Single().Captioned.Should().Be(2);
        Content("set", 1).Items.Select(i => i.Caption).Should().Equal("a cat", "a cat");
    }

    // ---------- settings ----------

    [Fact]
    public void Settings_EveryValueTheOldAppWrites()
    {
        _folder.Folder(@"set\V1");
        _folder.Folder(@"set\V2");
        _folder.Settings("set", """
            { "CategoryOrder": 2, "Description": null, "Type": 1, "CurrentVersion": 2,
              "VersionDescriptions": { "1": "SDXL", "2": null }, "VersionBranchedFrom": { "2": 1 },
              "VersionNsfwFlags": { "1": false, "2": true }, "TrainingRuns": {} }
            """);

        var dataset = Read("set");

        (dataset.Category, dataset.Type, dataset.SettingsError).Should().Be((2, DatasetType.Video, null));
        dataset.Versions.Select(v => (v.Description, v.IsNsfw, v.MadeFrom)).Should().Equal(("SDXL", false, null), ("", true, 1));
        dataset.IsNsfw.Should().BeFalse();
    }

    [Fact]
    public void Settings_OlderFiles_AreStillUnderstood()
    {
        _folder.Folder(@"a\V1");
        _folder.Write(@"a\.dataset.json", """{ "CategoryId": 1, "Description": "from before versions" }""");
        _folder.Folder(@"b\V1");
        _folder.Write(@"b\.dataset.json", """{ "CategoryOrder": 0 }""");
        _folder.Settings("b", """{ "CategoryOrder": 2 }""");

        Read("a").Category.Should().Be(1);
        Read("a").Versions.Single().Description.Should().Be("from before versions");
        Read("b").Category.Should().Be(2, "config.json wins over the older file");
    }

    [Fact]
    public void Settings_OddValues_CostOnlyThemselves()
    {
        _folder.Folder(@"set\V1");
        _folder.Settings("set", """{ "CategoryOrder": "two", "Type": 7, "VersionDescriptions": { "1": "kept", "x": "no version" }, "VersionNsfwFlags": [] }""");

        var dataset = Read("set");

        (dataset.Category, dataset.Type, dataset.SettingsError).Should().Be((null, null, null));
        dataset.Versions.Single().Description.Should().Be("kept");
    }

    // The marks cannot be read, so SFW mode must not show what may be NSFW.
    [Theory]
    [InlineData("{ broken")]
    [InlineData("[]")]
    [InlineData("""{ "Type": 1, "Type": 2 }""")]
    public void Settings_AFileThatCannotBeUsed_SaysSo_AndCountsAsNsfw(string json)
    {
        _folder.Write(@"set\V1\a.png");
        _folder.Settings("set", json);

        var dataset = Read("set");

        dataset.SettingsError.Should().NotBeNullOrEmpty();
        dataset.Versions.Single().Pictures.Should().Be(1);
        dataset.IsNsfw.Should().BeTrue();
    }

    [Fact]
    public void Settings_ALockedFile_SaysSo_AndTheOtherDatasetsStillShow()
    {
        _folder.Folder(@"a\V1");
        _folder.Settings("a", "{}");
        _folder.Folder(@"b\V1");

        using var held = new FileStream(_folder.PathOf("a", ".dataset", "config.json"), FileMode.Open, FileAccess.Read, FileShare.None);

        var all = _reader.ReadAll(_folder.Root);

        all.Select(d => d.SettingsError is null).Should().Equal(false, true);
    }

    [Fact]
    public void WithoutSettings_NothingIsMarked()
    {
        _folder.Folder(@"set\V1");

        var dataset = Read("set");

        (dataset.Category, dataset.Type, dataset.SettingsError, dataset.IsNsfw).Should().Be((null, null, null, false));
    }

    // ---------- captions ----------

    [Fact]
    public void Content_IsByFileName_WithItsCaptions()
    {
        _folder.Write(@"set\V1\b.png");
        _folder.Write(@"set\V1\A.png");
        _folder.Write(@"set\V1\A.txt", "ein Kätzchen\r\nmit Hut");

        Content("set", 1).Items.Select(i => (i.Media.Name, i.Caption))
            .Should().Equal([("A.png", "ein Kätzchen\nmit Hut"), ("b.png", "")], "a text box only knows \\n; saving keeps the file's own line ends");
    }

    [Fact]
    public void Content_ACaptionInAnOldEncoding_KeepsItsLetters()
    {
        _folder.Write(@"set\V1\a.png");
        File.WriteAllBytes(_folder.PathOf("set", "V1", "a.txt"), Encoding.Latin1.GetBytes("Kätzchen"));
        _folder.Write(@"set\V1\b.png");
        File.WriteAllText(_folder.PathOf("set", "V1", "b.txt"), "Mütze", new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        Content("set", 1).Items.Select(i => i.Caption).Should().Equal("Kätzchen", "Mütze");
    }

    [Fact]
    public void Content_ACaptionThatCannotBeRead_SaysSo()
    {
        _folder.Write(@"set\V1\a.png");
        var caption = _folder.Write(@"set\V1\a.txt", "a cat");
        using var held = new FileStream(caption, FileMode.Open, FileAccess.Read, FileShare.None);

        var item = Content("set", 1).Items.Single();

        item.Caption.Should().BeEmpty();
        item.CaptionError.Should().NotBeNullOrEmpty();
    }

    // ---------- ratings ----------

    [Fact]
    public void Ratings_FromTheFolderFile()
    {
        foreach (var name in new[] { "a.png", "b.png", "c.png", "d.png" })
            _folder.Write($@"set\V1\{name}");
        _folder.Write(@"set\V1\.ratings.json", """{ "version": 1, "ratings": { "A.PNG": "Approved", "b.png": "rejected", "c.png": "Great", "gone.png": "Approved" } }""");
        _folder.Write(@"set\V1\d.rating", "Approved");

        Content("set", 1).Items.Select(i => i.Rating)
            .Should().Equal(ImageRating.Ready, ImageRating.Trash, ImageRating.None, ImageRating.None);
    }

    [Fact]
    public void Ratings_WithoutTheFolderFile_FromTheOldFiles()
    {
        foreach (var name in new[] { "a.png", "b.png", "c.png", "d.png" })
            _folder.Write($@"set\V1\{name}");
        _folder.Write(@"set\V1\a.rating", " approved \r\n");
        _folder.Write(@"set\V1\b.rating", "Rejected");
        _folder.Write(@"set\V1\c.rating", "1");

        Content("set", 1).Items.Select(i => i.Rating)
            .Should().Equal(ImageRating.Ready, ImageRating.Trash, ImageRating.None, ImageRating.None);
    }

    [Fact]
    public void Ratings_AFileThatIsLocked_SaysSo_AndOldFilesDoNotStandIn()
    {
        _folder.Write(@"set\V1\a.png");
        _folder.Write(@"set\V1\a.rating", "Approved");
        var ratings = _folder.Write(@"set\V1\.ratings.json", """{ "version": 1, "ratings": {} }""");
        using var held = new FileStream(ratings, FileMode.Open, FileAccess.Read, FileShare.None);

        var content = Content("set", 1);

        content.RatingsError.Should().NotBeNullOrEmpty();
        content.Items.Single().Rating.Should().Be(ImageRating.None);
    }

    // A damaged file is set aside on the next change (as in the old app), so it is no reason to stop rating.
    [Fact]
    public void Ratings_ADamagedFile_MeansNoRatings()
    {
        _folder.Write(@"set\V1\a.png");
        _folder.Write(@"set\V1\a.rating", "Approved");
        _folder.Write(@"set\V1\.ratings.json", "{ broken");

        var content = Content("set", 1);

        content.RatingsError.Should().BeNull();
        content.Items.Single().Rating.Should().Be(ImageRating.None);
    }

    // ---------- gone, and untouched ----------

    [Fact]
    public void Content_AVersionThatIsGone_Throws()
    {
        _folder.Write(@"set\V1\a.png");
        var version = Read("set").Versions.Single();
        Directory.Delete(version.Folder, recursive: true);

        var read = () => _reader.ReadContent(version);

        read.Should().Throw<DirectoryNotFoundException>();
    }

    [Fact]
    public void ReadAll_AFolderThatIsGone_Throws()
    {
        var read = () => _reader.ReadAll(_folder.PathOf("nope"));

        read.Should().Throw<DirectoryNotFoundException>();
    }

    [Fact]
    public void Reading_ChangesNothing()
    {
        _folder.Write(@"set\V1\a.png");
        _folder.Write(@"set\V1\a.rating", "Approved");
        _folder.Write(@"set\.dataset.json", """{ "CategoryId": 1 }""");
        _folder.Write(@"old\a.png");
        var before = _folder.Snapshot();

        foreach (var dataset in _reader.ReadAll(_folder.Root))
            foreach (var version in dataset.Versions)
                _reader.ReadContent(version);

        _folder.Snapshot().Should().Equal(before);
    }

    // ---------- search ----------

    [Fact]
    public void Search_NameAndTheDescriptionsOfVisibleVersions()
    {
        _folder.Folder(@"Neon City\V1");
        _folder.Folder(@"Neon City\V2");
        _folder.Settings("Neon City", """{ "VersionDescriptions": { "1": "for Flux", "2": "secret words" }, "VersionNsfwFlags": { "2": true } }""");
        var dataset = Read("Neon City");
        var visible = dataset.Versions.Where(v => !v.IsNsfw).ToList();

        DatasetSearch.Matches(dataset, visible, "neon").Should().BeTrue();
        DatasetSearch.Matches(dataset, visible, "FLUX").Should().BeTrue();
        DatasetSearch.Matches(dataset, visible, "secret").Should().BeFalse("SFW mode hides that version");
        DatasetSearch.Matches(dataset, dataset.Versions, "secret").Should().BeTrue();
        DatasetSearch.Matches(dataset, visible, "").Should().BeTrue();
    }

    // Review round 1: one rule for "has a caption", or the version menu and the page count differently.
    [Fact]
    public void Captioned_ABlankFile_IsNoCaption()
    {
        foreach (var (name, text) in new[] { ("a", " \r\n"), ("b", "\uFEFF"), ("c", "x"), ("d", new string('y', 500)) })
        {
            _folder.Write($@"set\V1\{name}.png");
            _folder.Write($@"set\V1\{name}.txt", text);
        }

        Read("set").Versions.Single().Captioned.Should().Be(2);
        Content("set", 1).Items.Count(i => !string.IsNullOrWhiteSpace(i.Caption)).Should().Be(2);
    }

    // Review round 1: while Studio reads, the old app must be able to write: it drops a change it cannot save.
    [Fact]
    public async Task Reading_DoesNotStopOthersFromWriting()
    {
        _folder.Write(@"set\V1\a.png");
        var files = new[] { _folder.Write(@"set\V1\a.txt", "words"), _folder.Write(@"set\V1\.ratings.json", "{}") }.Append(_folder.PathOf("set", ".dataset", "config.json")).ToList();
        _folder.Settings("set", "{}");
        using var stop = new CancellationTokenSource();
        var reading = Task.Run(() => { while (!stop.IsCancellationRequested) Content("set", 1); });

        var write = () =>
        {
            for (var i = 0; i < 300; i++)
                foreach (var file in files) File.WriteAllText(file, "{}");
        };

        write.Should().NotThrow();
        stop.Cancel();
        await reading;
    }

    // ---------- review round 2 ----------

    // Its name can be explicit, and nothing but its marks says so while its folder cannot be read.
    [Theory]
    [InlineData("""{ "VersionNsfwFlags": { "1": true } }""", true)]
    [InlineData("""{ "VersionNsfwFlags": { "1": false } }""", false)]
    [InlineData("not json", true)]
    public void ADatasetThatCannotBeRead_IsNsfwWhenItsSettingsSaySo(string settings, bool nsfw)
    {
        _folder.Write(@"set\V1\a.png");
        _folder.Settings("set", settings);
        Access("/deny", $"{Environment.UserDomainName}\\{Environment.UserName}:(RD)");
        try
        {
            var dataset = new DatasetReader().ReadAll(_folder.Root).Single();

            dataset.Versions.Should().BeEmpty();
            dataset.SettingsError.Should().Contain("cannot be read");
            dataset.IsNsfw.Should().Be(nsfw);
        }
        finally
        {
            Access("/remove:d", $"{Environment.UserDomainName}\\{Environment.UserName}");
        }

        void Access(params string[] arguments)
        {
            var start = new System.Diagnostics.ProcessStartInfo("icacls") { RedirectStandardOutput = true };
            foreach (var argument in (string[])[_folder.PathOf("set", "V1"), .. arguments]) start.ArgumentList.Add(argument);
            using var icacls = System.Diagnostics.Process.Start(start)!;
            icacls.StandardOutput.ReadToEnd();
            icacls.WaitForExit();
        }
    }
}
