using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Core.Tests.Support;
using DiffusionNexus.Studio.Core.Training;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Datasets;

/// <summary>Everything that changes datasets on disk: whole or not at all, and deleted files can be brought back.</summary>
public sealed class DatasetEditorTests : IDisposable
{
    private readonly DatasetFolder _folder = new();
    private readonly FakeRecycleBin _bin = new();
    private readonly DatasetReader _reader = new();
    private readonly DatasetEditor _editor;

    public DatasetEditorTests() => _editor = new DatasetEditor(_reader, _bin);

    public void Dispose()
    {
        _folder.Dispose();
        _bin.Dispose();
    }

    private Dataset Read(string name = "set") => _reader.Read(_folder.Root, name)!;

    private DatasetVersion Version(int number, string name = "set") => Read(name).Versions.Single(v => v.Number == number);

    private IReadOnlyList<DatasetItem> Items(int version) => _reader.ReadContent(Version(version)).Items;

    private DatasetMedia Media(string name, int version = 1) => Items(version).Select(i => i.Media).Single(m => m.Name == name);

    private static VersionCopy All(DatasetVersion from) => new(from, true, true, true, true, true, true, true);

    // a: ready, b: trash, c: not rated and without a caption, clip: a video.
    private void Seed()
    {
        foreach (var name in new[] { "a.png", "b.png", "c.png", "clip.mp4" }) _folder.Write($@"set\V1\{name}", name);
        _folder.Write(@"set\V1\a.txt", "caption a");
        _folder.Write(@"set\V1\b.txt", "caption b");
        _folder.Write(@"set\V1\.ratings.json", """{ "version": 1, "ratings": { "a.png": "Approved", "b.png": "Rejected" } }""");
        _folder.Write(@"set\V1\TrainingRuns\first\notes.txt");
        _folder.Settings("set", """{ "CategoryOrder": 1, "VersionDescriptions": { "1": "one" }, "VersionNsfwFlags": { "1": false } }""");
    }

    // ---------- create ----------

    [Fact]
    public async Task Create_MakesAnEmptyVersionOne()
    {
        var dataset = await _editor.CreateAsync(_folder.Root, "My set", 2, DatasetType.Video, nsfw: true);

        (dataset.Name, dataset.Category, dataset.Type, dataset.IsNsfw).Should().Be(("My set", 2, DatasetType.Video, true));
        _folder.Names("My set").Should().Equal(".dataset", "V1");
        var read = Read("My set");
        read.Versions.Single().IsDatasetRoot.Should().BeFalse();
        (read.Category, read.Type, read.IsNsfw).Should().Be((2, DatasetType.Video, true));
    }

    [Theory]
    [InlineData("SET")]
    [InlineData(@"..\out")]
    public async Task Create_ANameThatCannotBe_MakesNothing(string name)
    {
        _folder.Folder(@"set\V1");
        var before = _folder.Snapshot();

        var create = () => _editor.CreateAsync(_folder.Root, name, null, null, nsfw: false);

        await create.Should().ThrowAsync<DatasetFileException>();
        _folder.Snapshot().Should().Equal(before);
    }

    // ---------- new version ----------

    [Fact]
    public async Task AddVersion_Empty_IsMadeFromTheOpenOne()
    {
        Seed();
        _folder.Folder(@"set\V4");

        var number = await _editor.AddVersionAsync(Read(), Version(1), copy: null, progress: null);

        number.Should().Be(5, "the next number after the highest one");
        var added = Version(5);
        (added.Media, added.MadeFrom, added.IsNsfw, added.Description).Should().Be((0, 1, false, ""));
        Read().Category.Should().Be(1);
    }

    [Fact]
    public async Task AddVersion_Copy_TakesEverythingChosen()
    {
        Seed();
        var before = _folder.Snapshot(@"set\V1");

        await _editor.AddVersionAsync(Read(), Version(1), All(Version(1)), null);

        Items(2).Select(i => (i.Media.Name, i.Caption, i.Rating)).Should().Equal(
            ("a.png", "caption a", ImageRating.Ready), ("b.png", "caption b", ImageRating.Trash),
            ("c.png", "", ImageRating.None), ("clip.mp4", "", ImageRating.None));
        Version(2).TrainingRuns.Should().Be(0, "a training run belongs to the version it was made with");
        _folder.Snapshot(@"set\V1").Should().Equal(before);
    }

    [Theory]
    [InlineData(true, false, false, true, true, "a.png")]
    [InlineData(false, true, false, true, true, "c.png|clip.mp4")]
    [InlineData(false, false, true, true, true, "b.png")]
    [InlineData(true, true, false, true, false, "a.png|c.png")]
    [InlineData(true, true, true, false, true, "clip.mp4")]
    public async Task AddVersion_Copy_OnlyTheChosenRatingsAndKinds(bool ready, bool unrated, bool trash, bool pictures, bool videos, string expected)
    {
        Seed();
        var copy = new VersionCopy(Version(1), ready, unrated, trash, pictures, videos, Captions: true, Ratings: true);

        DatasetEditor.Select(_reader.ReadContent(Version(1)), copy).Select(i => i.Media.Name).Should().Equal(expected.Split('|'));
        await _editor.AddVersionAsync(Read(), Version(1), copy, null);

        Items(2).Select(i => i.Media.Name).Should().Equal(expected.Split('|'));
    }

    [Fact]
    public async Task AddVersion_Copy_WithoutCaptionsAndRatings()
    {
        Seed();

        await _editor.AddVersionAsync(Read(), Version(1), All(Version(1)) with { Captions = false, Ratings = false }, null);

        Items(2).Should().OnlyContain(i => i.Caption == "" && i.Rating == ImageRating.None);
        _folder.Names("set", "V2").Should().Equal("a.png", "b.png", "c.png", "clip.mp4");
    }

    // The content-mode rule: what is made from NSFW content is NSFW. And it is "made from" the version it was copied from.
    [Fact]
    public async Task AddVersion_Copy_FollowsItsSource_NotTheOpenVersion()
    {
        Seed();
        _folder.Write(@"set\V2\x.png");
        _folder.Settings("set", """{ "VersionNsfwFlags": { "1": false, "2": true } }""");

        await _editor.AddVersionAsync(Read(), Version(1), All(Version(2)), null);

        (Version(3).MadeFrom, Version(3).IsNsfw).Should().Be((2, true));
    }

    [Fact]
    public async Task AddVersion_AnOldDatasetWithoutVersionFolders_GetsItsVersionOneFirst()
    {
        _folder.Write(@"old\a.png");
        _folder.Write(@"old\a.txt", "caption a");
        _folder.Write(@"old\a.rating", "Approved");
        _folder.Write(@"old\TrainingRuns\first\notes.txt");
        _folder.Write(@"old\readme.md");

        var open = Version(1, "old");
        await _editor.AddVersionAsync(Read("old"), open, All(open), null);

        _folder.Names("old").Should().Equal(".dataset", "readme.md", "V1", "V2");
        _folder.Names("old", "V1").Should().Equal("a.png", "a.rating", "a.txt", "TrainingRuns");
        _reader.ReadContent(Version(2, "old")).Items.Single().Should().Match<DatasetItem>(i => i.Caption == "caption a" && i.Rating == ImageRating.Ready);
    }

    [Fact]
    public async Task AddVersion_Cancelled_LeavesNothingBehind()
    {
        Seed();
        var before = _folder.Snapshot();
        using var cancel = new CancellationTokenSource();
        var progress = new Progress(p => { if (p.Done == 2) cancel.Cancel(); });

        var add = () => _editor.AddVersionAsync(Read(), Version(1), All(Version(1)), progress, cancel.Token);

        await add.Should().ThrowAsync<OperationCanceledException>();
        _folder.Snapshot().Should().Equal(before);
        progress.Seen.Should().StartWith([new FileProgress(1, 4), new FileProgress(2, 4)]);
    }

    [Fact]
    public async Task AddVersion_AFileThatCannotBeCopied_LeavesNothingBehind()
    {
        Seed();
        var before = _folder.Snapshot();
        using (new FileStream(_folder.PathOf("set", "V1", "c.png"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var add = () => _editor.AddVersionAsync(Read(), Version(1), All(Version(1)), null);
            await add.Should().ThrowAsync<DatasetFileException>();
        }

        _folder.Snapshot().Should().Equal(before);
    }

    [Fact]
    public async Task AddVersion_WithDamagedSettings_IsRefusedBeforeAnythingIsCopied()
    {
        Seed();
        _folder.Settings("set", "{ broken");
        var before = _folder.Snapshot();

        var add = () => _editor.AddVersionAsync(Read(), Version(1), All(Version(1)), null);

        await add.Should().ThrowAsync<DatasetFileException>();
        _folder.Snapshot().Should().Equal(before);
    }

    // ---------- delete versions ----------

    [Fact]
    public async Task DeleteVersions_SomeOfThem()
    {
        Seed();
        await _editor.AddVersionAsync(Read(), Version(1), null, null);
        await _editor.AddVersionAsync(Read(), Version(2), null, null);

        var result = await _editor.DeleteVersionsAsync(Read(), [1, 3], forGood: false);

        (result.Deleted, result.NotDeleted.Count).Should().Be((2, 0));
        Read().Versions.Select(v => v.Number).Should().Equal(2);
        _bin.Taken.Select(p => Path.GetFileName(p)).Should().BeEquivalentTo("V1", "V3");
    }

    [Fact]
    public async Task DeleteVersions_AllOfThem_TakesTheDatasetsFolder()
    {
        Seed();

        await _editor.DeleteVersionsAsync(Read(), [1], forGood: false);

        Read().Should().BeNull();
        _bin.Taken.Should().Equal(_folder.PathOf("set"));
    }

    // SFW mode hands over only what it shows: a version it hides must never go with the others.
    [Fact]
    public async Task DeleteVersions_AVersionTheCallerDoesNotKnowOf_KeepsTheDataset()
    {
        Seed();
        var seen = Read();
        _folder.Write(@"set\V2\x.png");

        await _editor.DeleteVersionsAsync(seen, [1], forGood: false);

        Read().Versions.Select(v => v.Number).Should().Equal(2);
    }

    [Fact]
    public async Task DeleteVersions_Refused_StaysAsItWas()
    {
        Seed();
        _folder.Write(@"set\V2\x.png");
        _bin.Refused.Add("V1");
        var before = _folder.Snapshot();

        var result = await _editor.DeleteVersionsAsync(Read(), [1], forGood: false);

        result.Deleted.Should().Be(0);
        result.NotDeleted.Should().Equal(_folder.PathOf("set", "V1"));
        _folder.Snapshot().Should().Equal(before);
    }

    [Fact]
    public async Task DeleteVersions_ForGood_DoesNotAskTheBin()
    {
        Seed();
        _folder.Write(@"set\V2\x.png");
        _bin.Refused.Add("V1");

        (await _editor.DeleteVersionsAsync(Read(), [1], forGood: true)).Deleted.Should().Be(1);

        Read().Versions.Select(v => v.Number).Should().Equal(2);
        _bin.Taken.Should().BeEmpty();
    }

    // ---------- delete pictures ----------

    [Fact]
    public async Task DeleteMedia_TakesCaptionAndRatingAlong()
    {
        Seed();

        var result = await _editor.DeleteMediaAsync(Version(1), [Media("a.png"), Media("c.png")], forGood: false);

        (result.Deleted, result.NotDeleted.Count).Should().Be((2, 0));
        Items(1).Select(i => i.Media.Name).Should().Equal("b.png", "clip.mp4");
        _bin.Taken.Select(p => Path.GetFileName(p)).Should().BeEquivalentTo("a.png", "a.txt", "c.png");
        File.ReadAllText(_folder.PathOf("set", "V1", ".ratings.json")).Should().NotContain("a.png").And.Contain("b.png");
    }

    // Review Focus 3.
    [Fact]
    public async Task DeleteMedia_ASharedCaption_GoesWithTheLastOfThem()
    {
        _folder.Write(@"set\V1\Cat.PNG");
        _folder.Write(@"set\V1\cat.jpg");
        _folder.Write(@"set\V1\CAT.txt", "a cat");

        await _editor.DeleteMediaAsync(Version(1), [Media("Cat.PNG")], forGood: false);
        Items(1).Single().Caption.Should().Be("a cat");

        await _editor.DeleteMediaAsync(Version(1), [Media("cat.jpg")], forGood: false);
        _folder.Names("set", "V1").Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteMedia_Refused_KeepsCaptionAndRating()
    {
        Seed();
        _bin.Refused.Add("a.png");

        var result = await _editor.DeleteMediaAsync(Version(1), [Media("a.png"), Media("b.png")], forGood: false);

        result.Deleted.Should().Be(1);
        result.NotDeleted.Should().Equal(_folder.PathOf("set", "V1", "a.png"));
        Items(1)[0].Should().Match<DatasetItem>(i => i.Media.Name == "a.png" && i.Caption == "caption a" && i.Rating == ImageRating.Ready);
    }

    [Fact]
    public async Task DeleteMedia_AFileThatIsGoneAlready_CountsAsDeleted()
    {
        Seed();
        var media = Media("a.png");
        File.Delete(media.Path);

        var result = await _editor.DeleteMediaAsync(Version(1), [media], forGood: false);

        (result.Deleted, result.NotDeleted.Count).Should().Be((1, 0));
        File.Exists(_folder.PathOf("set", "V1", "a.txt")).Should().BeFalse();
    }

    [Fact]
    public async Task DeleteMedia_ForGood()
    {
        Seed();
        _bin.Refused.Add("a.png");

        (await _editor.DeleteMediaAsync(Version(1), [Media("a.png")], forGood: true)).Deleted.Should().Be(1);

        _folder.Names("set", "V1").Should().NotContain(["a.png", "a.txt"]);
        _bin.Taken.Should().BeEmpty();
    }

    // ---------- replace ----------

    [Fact]
    public async Task Replace_KeepsNameCaptionAndRating()
    {
        Seed();
        var fresh = _folder.Write(@"elsewhere\better.JPG", "better");

        await _editor.ReplaceAsync(Version(1), Media("a.png"), fresh);

        Items(1)[0].Should().Match<DatasetItem>(i => i.Media.Name == "a.JPG" && i.Caption == "caption a" && i.Rating == ImageRating.Ready);
        File.ReadAllText(_folder.PathOf("set", "V1", "a.JPG")).Should().Be("better");
        File.Exists(fresh).Should().BeTrue();
        _bin.ContentOf("a.png").Should().Be("a.png");
        _folder.Names("set", "V1").Should().NotContain(n => n.Contains("new") || n.EndsWith(".tmp"));
    }

    [Fact]
    public async Task Replace_Refused_KeepsTheOldPicture()
    {
        Seed();
        var fresh = _folder.Write(@"elsewhere\better.png", "better");
        _bin.Refused.Add("a.png");
        var before = _folder.Snapshot();

        var replace = () => _editor.ReplaceAsync(Version(1), Media("a.png"), fresh);

        await replace.Should().ThrowAsync<DatasetFileException>();
        _folder.Snapshot().Should().Equal(before);
    }

    [Fact]
    public async Task Replace_ANameAnotherPictureHas_IsRefused()
    {
        Seed();
        _folder.Write(@"set\V1\a.jpg", "the other a");
        var fresh = _folder.Write(@"elsewhere\better.jpg", "better");
        var before = _folder.Snapshot();

        var replace = () => _editor.ReplaceAsync(Version(1), Media("a.png"), fresh);

        await replace.Should().ThrowAsync<DatasetFileException>();
        _folder.Snapshot().Should().Equal(before);
    }

    // #80, review round 1: a gallery folder may lead to the version through a junction.
    [Fact]
    public async Task Replace_WithItself_ByAnotherPath_ChangesNothing()
    {
        _folder.Write(@"set\V1\a.png", "old");
        var link = _folder.Junction("link", _folder.PathOf("set", "V1"));

        (await _editor.ReplaceAsync(Version(1), Media("a.png"), Path.Combine(link, "a.png"))).Should().BeFalse();

        File.ReadAllText(_folder.PathOf("set", "V1", "a.png")).Should().Be("old");
        _bin.Taken.Should().BeEmpty();
    }

    [Theory]
    [InlineData(@"set\V1\a.png", false)]
    [InlineData(@"elsewhere\notes.pdf", true)]
    [InlineData(@"elsewhere\missing.png", true)]
    public async Task Replace_WithItself_OrWithNoPicture_ChangesNothing(string source, bool throws)
    {
        Seed();
        _folder.Write(@"elsewhere\notes.pdf");
        var before = _folder.Snapshot();

        var replace = () => _editor.ReplaceAsync(Version(1), Media("a.png"), _folder.PathOf(source));

        if (throws) await replace.Should().ThrowAsync<DatasetFileException>();
        else await replace.Should().NotThrowAsync();
        _folder.Snapshot().Should().Equal(before);
    }

    // ---------- small changes ----------

    [Fact]
    public async Task ManyChangesAtOnce_AllArrive()
    {
        Seed();
        var version = Version(1);
        var dataset = Read();

        await Task.WhenAll(
            Enumerable.Range(10, 20).Select(i => _editor.ChangeSettingsAsync(dataset, c => c.SetDescription(i, $"text {i}")))
                .Concat(new[] { "a.png", "b.png", "c.png", "clip.mp4" }.Select(n =>
                    _editor.SetRatingsAsync(version, new Dictionary<string, ImageRating> { [n] = ImageRating.Ready }))));

        Items(1).Should().OnlyContain(i => i.Rating == ImageRating.Ready);
        var settings = File.ReadAllText(_folder.PathOf("set", ".dataset", "config.json"));
        Enumerable.Range(10, 20).Should().OnlyContain(i => settings.Contains($"text {i}"));
    }

    [Fact]
    public async Task SaveCaption_WritesItsFile()
    {
        Seed();

        (await _editor.SaveCaptionAsync(Media("c.png"), "new words", expected: "")).Should().BeNull();

        Items(1)[2].Caption.Should().Be("new words");
    }

    // Two at once find the same text (#117): comparing and writing are one step, or the second would write over the first.
    [Fact]
    public async Task SaveCaptionIfStill_TwoAtOnce_OnlyOneWrites()
    {
        Seed();
        var media = Media("c.png");

        var saved = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => _editor.SaveCaptionIfStillAsync(media, $"text {i}", expected: "")));

        saved.Count(s => s).Should().Be(1);
        Items(1)[2].Caption.Should().Be($"text {Array.IndexOf(saved, true)}");
    }

    // ---------- review round 1 ----------

    // An old dataset gets its "V1" only when the copy is complete: the page still has the old paths after a cancel.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AddVersion_ToAnOldDataset_CancelledOrFailed_MovesNothing(bool cancelled)
    {
        _folder.Write(@"old\a.png");
        _folder.Write(@"old\a.txt", "caption a");
        _folder.Write(@"old\b.png");
        var before = _folder.Snapshot();
        var open = Version(1, "old");
        using var cancel = new CancellationTokenSource();
        using var held = cancelled ? null : new FileStream(_folder.PathOf("old", "b.png"), FileMode.Open, FileAccess.Read, FileShare.None);

        var add = () => _editor.AddVersionAsync(Read("old"), open, All(open), new Progress(_ => { if (cancelled) cancel.Cancel(); }), cancel.Token);

        await add.Should().ThrowAsync<Exception>();
        held?.Dispose();
        _folder.Snapshot().Should().Equal(before);
    }

    // The picture was moved or deleted outside: a caption or rating written now would belong to nothing.
    [Fact]
    public async Task SavingForAPictureThatIsGone_IsRefused()
    {
        Seed();
        var media = Media("c.png");
        File.Delete(media.Path);
        var before = _folder.Snapshot();

        var caption = () => _editor.SaveCaptionAsync(media, "words", expected: "");
        var rating = () => _editor.SetRatingsAsync(Version(1), new Dictionary<string, ImageRating> { ["c.png"] = ImageRating.Ready });

        await caption.Should().ThrowAsync<DatasetFileException>();
        await rating.Should().ThrowAsync<DatasetFileException>();
        _folder.Snapshot().Should().Equal(before);
    }

    [Fact]
    public async Task DeleteMedia_Stopped_SaysWhatWentAndWhatStayed()
    {
        Seed();
        _bin.Refused.Add("a.png");
        using var stop = new CancellationTokenSource();
        var seen = new List<FileProgress>();

        var result = await _editor.DeleteMediaAsync(Version(1), [Media("a.png"), Media("b.png"), Media("c.png"), Media("clip.mp4")], forGood: false,
            new Progress(p => { seen.Add(p); if (p.Done == 2) stop.Cancel(); }), stop.Token);

        (result.Deleted, result.Stopped).Should().Be((1, true));
        result.NotDeleted.Should().Equal(_folder.PathOf("set", "V1", "a.png"));
        seen.Should().Equal(new FileProgress(1, 4), new FileProgress(2, 4));
        Items(1).Select(i => i.Media.Name).Should().Equal("a.png", "c.png", "clip.mp4");
        File.Exists(_folder.PathOf("set", "V1", "b.txt")).Should().BeFalse("what went took its caption along");
    }

    [Fact]
    public async Task DeleteVersions_Stopped_KeepsTheRest()
    {
        Seed();
        _folder.Write(@"set\V2\x.png");
        _folder.Write(@"set\V3\x.png");
        using var stop = new CancellationTokenSource();

        var result = await _editor.DeleteVersionsAsync(Read(), [1, 2], forGood: false, new Progress(_ => stop.Cancel()), stop.Token);

        (result.Deleted, result.Stopped).Should().Be((1, true));
        Read().Versions.Select(v => v.Number).Should().Equal(2, 3);
    }

    // What is in the Recycle Bin can come back, and then it must be what it was: an NSFW version above all.
    [Fact]
    public async Task DeleteVersions_RestoredFromTheBin_AreWhatTheyWere()
    {
        Seed();
        _folder.Write(@"set\V2\x.png");
        _folder.Settings("set", """
            { "VersionDescriptions": { "2": "two" }, "VersionBranchedFrom": { "2": 1 }, "VersionNsfwFlags": { "1": false, "2": true },
              "TrainingRuns": { "2": [ { "Name": "first", "BaseModel": "Krea" } ] } }
            """);

        await _editor.DeleteVersionsAsync(Read(), [2], forGood: false);
        _folder.Write(@"set\V2\x.png");

        var restored = Version(2);
        (restored.IsNsfw, restored.Description, restored.MadeFrom).Should().Be((true, "two", 1));
        File.ReadAllText(_folder.PathOf("set", ".dataset", "config.json")).Should().Contain("Krea");
    }

    [Fact]
    public async Task DeleteVersions_ForGood_ForgetsThem_AndANewVersionInheritsNothing()
    {
        Seed();
        _folder.Write(@"set\V2\x.png");
        _folder.Settings("set", """{ "VersionDescriptions": { "2": "two" }, "VersionNsfwFlags": { "2": true }, "TrainingRuns": { "2": [ { "Name": "first" } ] } }""");
        await _editor.DeleteVersionsAsync(Read(), [2], forGood: true);
        File.ReadAllText(_folder.PathOf("set", ".dataset", "config.json")).Should().NotContain("two").And.NotContain("first");

        _folder.Write(@"set\V2\x.png");
        _folder.Settings("set", """{ "VersionDescriptions": { "2": "two" }, "VersionNsfwFlags": { "2": true }, "TrainingRuns": { "2": [ { "Name": "first" } ] } }""");
        await _editor.DeleteVersionsAsync(Read(), [2], forGood: false);
        await _editor.AddVersionAsync(Read(), Version(1), null, null);

        (Version(2).IsNsfw, Version(2).Description).Should().Be((false, ""));
        File.ReadAllText(_folder.PathOf("set", ".dataset", "config.json")).Should().NotContain("first");
    }

    // The old app looks for the newest version marked safe without checking that it is there.
    [Fact]
    public async Task DeleteVersions_LeavesNoSafeMarkForAVersionThatIsGone()
    {
        Seed();
        _folder.Write(@"set\V2\x.png");
        _folder.Settings("set", """{ "VersionNsfwFlags": { "1": true, "2": false } }""");

        await _editor.DeleteVersionsAsync(Read(), [2], forGood: false);

        File.ReadAllText(_folder.PathOf("set", ".dataset", "config.json")).Should().NotContain("false");
    }

    [Fact]
    public async Task Deleting_WhatIsNoLongerThere_IsNoSuccess()
    {
        Seed();
        _folder.Write(@"set\V2\x.png");
        var dataset = Read();
        var version = Version(1);
        var media = Media("a.png");
        Directory.Delete(version.Folder, recursive: true);

        var pictures = () => _editor.DeleteMediaAsync(version, [media], forGood: false);
        var versions = () => _editor.DeleteVersionsAsync(dataset, [1], forGood: false);

        await pictures.Should().ThrowAsync<DatasetFileException>();
        await versions.Should().ThrowAsync<DatasetFileException>();
    }

    [Fact]
    public async Task DeleteMedia_ACaptionThatIsRefused_IsNamed()
    {
        Seed();
        _bin.Refused.Add("a.txt");

        var result = await _editor.DeleteMediaAsync(Version(1), [Media("a.png")], forGood: false);

        result.Deleted.Should().Be(1);
        result.NotDeleted.Should().Equal(_folder.PathOf("set", "V1", "a.txt"));
    }

    [Theory]
    [InlineData(@"set\V1\.thumbnails\clip_thumb.webp")]
    [InlineData(@"set\V1\clip_thumb.webp")]
    public async Task Replace_AVideo_DropsItsOldPreview(string preview)
    {
        Seed();
        _folder.Write(preview, "the old video");

        await _editor.ReplaceAsync(Version(1), Media("clip.mp4"), _folder.Write(@"elsewhere\other.mp4", "other"));

        Media("clip.mp4").VideoPreviewPath.Should().BeNull("it showed the video that was replaced");
    }

    // ---------- review round 2 ----------

    // Half of a version gone and "nothing was deleted" on the screen: the worst of both.
    [Theory]
    [InlineData(1, 2)]
    [InlineData(1)]
    public async Task DeleteForGood_WithAFileInUse_DeletesNothing(params int[] versions)
    {
        Seed();
        _folder.Write(@"set\V2\x.png");
        var before = _folder.Snapshot();
        using (new FileStream(_folder.PathOf("set", "V1", "b.png"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var result = await _editor.DeleteVersionsAsync(Read(), versions, forGood: true);

            result.Deleted.Should().Be(0);
        }

        _folder.Snapshot().Should().Equal(before);
    }

    [Fact]
    public async Task DeleteForGood_AlsoTakesReadOnlyFiles()
    {
        Seed();
        _folder.Write(@"set\V2\x.png");
        File.SetAttributes(_folder.PathOf("set", "V1", "b.png"), FileAttributes.ReadOnly);
        File.SetAttributes(_folder.PathOf("set", "V1", "a.png"), FileAttributes.ReadOnly);

        (await _editor.DeleteMediaAsync(Version(1), [Media("a.png")], forGood: true)).Deleted.Should().Be(1);
        (await _editor.DeleteVersionsAsync(Read(), [1], forGood: true)).Deleted.Should().Be(1);

        _folder.Names("set").Should().Equal(".dataset", "V2");
    }

    [Fact]
    public async Task Copies_AreNotReadOnly()
    {
        Seed();
        foreach (var name in new[] { "a.png", "a.txt" }) File.SetAttributes(_folder.PathOf("set", "V1", name), FileAttributes.ReadOnly);

        await _editor.AddVersionAsync(Read(), Version(1), All(Version(1)), null);
        await _editor.SaveCaptionAsync(Media("a.png", 2), "new words", "caption a");

        File.ReadAllText(_folder.PathOf("set", "V2", "a.txt")).Should().Be("new words");
        File.GetAttributes(_folder.PathOf("set", "V2", "a.png")).Should().NotHaveFlag(FileAttributes.ReadOnly);
    }

    // The old app gave an old dataset its "V1" meanwhile: its pictures have moved, they were not deleted.
    [Fact]
    public async Task AnOldDatasetThatGotVersionsMeanwhile_IsNotChangedThroughItsOldPlace()
    {
        _folder.Write(@"set\a.png");
        var old = Version(1);
        var media = Media("a.png");
        await _editor.AddVersionAsync(Read(), old, null, null);
        var before = _folder.Snapshot();

        Func<Task>[] changes =
        [
            () => _editor.DeleteMediaAsync(old, [media], forGood: false),
            () => _editor.ReplaceAsync(old, media, _folder.PathOf("set", "V1", "a.png")),
            () => _editor.SetRatingsAsync(old, new Dictionary<string, ImageRating> { ["a.png"] = ImageRating.None }),
        ];

        foreach (var change in changes) await change.Should().ThrowAsync<DatasetFileException>();
        _folder.Snapshot().Should().Equal(before);
    }

    // ---------- review round 3 ----------

    // Explorer makes a folder read-only when it gets a picture of its own.
    [Fact]
    public async Task DeleteForGood_AlsoTakesReadOnlyFolders()
    {
        Seed();
        _folder.Write(@"set\V2\x.png");
        var notes = new DirectoryInfo(_folder.PathOf("set", "V1", "TrainingRuns"));
        notes.Attributes |= FileAttributes.ReadOnly;

        (await _editor.DeleteVersionsAsync(Read(), [1], forGood: true)).Versions.Should().Equal(1);

        _folder.Names("set").Should().Equal(".dataset", "V2");
    }

    // ---------- the check of a dataset (#139) ----------

    [Fact]
    public async Task ACopiedVersion_TakesWhatTheUserDecidedAboutTheCheck_ButNoResult()
    {
        Seed();
        var measure = new PictureMeasure(1, DateTime.UtcNow, MeasureState.Measured, 10, 10, null, 1, null, 0, 0, false);
        var settings = new CheckSettings(LoraKind.Style, TrainingModel.Sdxl, "mychar");
        CheckFile.Change(_folder.PathOf("set", "V1"), _ => new CheckRecord(settings, new Dictionary<string, PictureMeasure> { ["a.png"] = measure },
            [new SamePair("a.png", "b.png", SameHow.File)], true, new HashSet<string> { "abc" }, [new CheckedOnce(DateTime.UtcNow, 100, 0, 0, 0)]));

        await _editor.AddVersionAsync(Read(), Version(1), All(Version(1)), null);
        await _editor.AddVersionAsync(Read(), Version(1), null, null);

        CheckFile.Read(_folder.PathOf("set", "V2")).Record.Should().BeEquivalentTo(CheckRecord.Empty with { Settings = settings, Fine = new HashSet<string> { "abc" } });
        _folder.Names(@"set\V3").Should().BeEmpty();
    }

    [Fact]
    public async Task AVersionThatWasNeverChecked_IsCopiedWithoutAFile()
    {
        Seed();
        await _editor.AddVersionAsync(Read(), Version(1), All(Version(1)), null);

        _folder.Names(@"set\V2").Should().NotContain(CheckFile.FileName);
    }

    // What cannot be read is no reason not to make a version: the settings are asked for again.
    [Fact]
    public async Task ACheckThatCannotBeUsed_DoesNotStopTheCopy()
    {
        Seed();
        _folder.Write(@"set\V1\.studio-check.json", "{ half");

        await _editor.AddVersionAsync(Read(), Version(1), All(Version(1)), null);

        _folder.Names(@"set\V2").Should().Contain("a.png").And.NotContain(CheckFile.FileName);
    }

    [Fact]
    public async Task AnOldDatasetsCheck_GoesIntoItsVersionOne()
    {
        _folder.Write(@"old\a.png");
        CheckFile.Change(_folder.PathOf("old"), r => r with { Fine = new HashSet<string> { "abc" } });

        await _editor.AddVersionAsync(Read("old"), Version(1, "old"), null, null);

        _folder.Names("old").Should().NotContain(CheckFile.FileName);
        CheckFile.Read(_folder.PathOf("old", "V1")).Record.Fine.Should().Equal("abc");
    }

    // ---------- its trainings (#147) ----------

    [Fact]
    public async Task ACopiedVersion_WasNotTrained()
    {
        Seed();
        TrainingFile.Add(_folder.PathOf("set", "V1"), Training);

        await _editor.AddVersionAsync(Read(), Version(1), All(Version(1)), null);

        _folder.Names(@"set\V2").Should().NotContain(TrainingFile.FileName);
    }

    [Fact]
    public async Task AnOldDatasetsTrainings_GoIntoItsVersionOne()
    {
        _folder.Write(@"old\a.png");
        TrainingFile.Add(_folder.PathOf("old"), Training);

        await _editor.AddVersionAsync(Read("old"), Version(1, "old"), null, null);

        _folder.Names("old").Should().NotContain(TrainingFile.FileName);
        TrainingFile.Read(_folder.PathOf("old", "V1")).Trainings.Should().Equal(Training);
    }

    private static StartedTraining Training { get; } = new("1", "a", new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), "t", "f");

    private sealed class Progress(Action<FileProgress> seen) : IProgress<FileProgress>
    {
        public List<FileProgress> Seen { get; } = [];

        void IProgress<FileProgress>.Report(FileProgress value)
        {
            Seen.Add(value);
            seen(value);
        }
    }
}
