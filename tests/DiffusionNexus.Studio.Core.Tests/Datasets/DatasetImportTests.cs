using System.IO.Compression;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Core.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Datasets;

/// <summary>Adding pictures to a version: what comes in, under which name, and that nothing that was there is lost.</summary>
public sealed class DatasetImportTests : IDisposable
{
    private readonly DatasetFolder _folder = new();
    private readonly DatasetFolder _source = new();
    private readonly DatasetFolder _temp = new();
    private readonly FakeRecycleBin _bin = new();
    private readonly DatasetReader _reader = new();
    private readonly DatasetImport _import;
    private readonly DiffusionNexus.Studio.Tests.Support.TestLog _log = new();

    public DatasetImportTests()
    {
        _import = new DatasetImport(new DatasetEditor(_reader, _bin), _temp.Root, _log.For<DatasetImport>());
        _folder.Folder(@"set\V1");
    }

    public void Dispose()
    {
        _folder.Dispose();
        _source.Dispose();
        _temp.Dispose();
        _bin.Dispose();
    }

    // ---------- before there is a version (#157) ----------

    [Fact]
    public async Task ALookForAVersionThatIsStillToBeMade()
    {
        _source.Folder(@"in\sub");
        _source.Folder(@"in\.hidden");
        foreach (var (name, text) in new[] { ("a.png", "a"), ("a.txt", "words"), ("b.png", "b"), ("b.txt", " \n"), ("c.png", "c") }) File.WriteAllText(_source.PathOf("in", name), text);

        using var plan = await _import.PlanAsync(null, [_source.PathOf("in")]);

        plan.New.Select(f => (Path.GetFileName(f.MediaPath), f.HasCaption)).Should().Equal(("a.png", true), ("b.png", false), ("c.png", false));
        plan.SubFolders.Should().Be(1);

        // One that is gone meanwhile has nothing to show, and costs the others nothing (#164).
        File.Delete(_source.PathOf("in", "b.png"));
        plan.ReadNew().Select(m => (m.Name, m.Path, m.Length)).Should().Equal(("a.png", _source.PathOf("in", "a.png"), 1), ("c.png", _source.PathOf("in", "c.png"), 1));
    }

    // ---------- the log (#99) ----------

    [Fact]
    public async Task Log_AnImport_SaysWhatWasPlannedAndWhatCame()
    {
        File.WriteAllText(_source.PathOf("secret name.png"), "a");
        File.WriteAllText(_source.PathOf("broken.zip"), "no archive");

        await Add(_source.PathOf("secret name.png"), _source.PathOf("broken.zip"), _source.PathOf("not there.png"));

        var planned = _log.Line("Looking at files for a dataset: done in * (1 new, 0 with a name that is taken, 0 captions alone, 0 left out, 2 not readable)");
        planned.Level.Should().Be(LineLevel.Warning);
        planned.Detail.Should().Contain("broken.zip: ").And.Contain("not there.png: not there");
        _log.Line("Adding files to a dataset: done in * (1 added, 0 replaced, 0 ignored, 0 failed)").Should().Match<LogLine>(
            l => l.Level == LineLevel.Info && l.Detail!.EndsWith("V1"));
        _log.NoMessageHolds("secret", "broken", "V1");
    }

    [Fact]
    public async Task Log_AFileThatCannotBeAdded_IsNamedInTheDetail()
    {
        var path = _source.PathOf("secret name.png");
        File.WriteAllText(path, "a");
        using var plan = await Plan(path);
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            await _import.RunAsync(Version, plan, progress: null);

        var line = _log.Line("Adding files to a dataset: done in * (0 added, 0 replaced, 0 ignored, 1 failed)");
        line.Level.Should().Be(LineLevel.Warning);
        line.Detail.Should().Contain("secret name.png: ");
        _log.NoMessageHolds("secret");
    }

    private DatasetVersion Version => _reader.Read(_folder.Root, "set")!.Versions.Single();

    private IReadOnlyList<DatasetItem> Items => _reader.ReadContent(Version).Items;

    private string InVersion(string name) => File.ReadAllText(_folder.PathOf("set", "V1", name));

    private Task<ImportPlan> Plan(params string[] paths) => _import.PlanAsync(Version, paths);

    private async Task<ImportResult> Add(params string[] paths)
    {
        using var plan = await Plan(paths);
        return await _import.RunAsync(Version, plan, progress: null);
    }

    private string Zip(string name, params (string Entry, string Content)[] entries)
    {
        var path = _source.PathOf(name);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, content) in entries)
        {
            using var writer = new StreamWriter(archive.CreateEntry(entry).Open());
            writer.Write(content);
        }

        return path;
    }

    // ---------- what comes in ----------

    [Fact]
    public async Task FilesAFolderAndAZip_AllAtOnce()
    {
        var file = _source.Write("one.png", "1");
        _source.Write(@"more\two.jpg", "2");
        _source.Write(@"more\two.txt", "caption two");
        _source.Write(@"more\deeper\hidden.png");
        var zip = Zip("three.zip", ("three.webp", "3"), ("three.txt", "caption three"), ("clip.mp4", "v"));
        var before = _source.Snapshot();

        var result = await Add(file, _source.PathOf("more"), zip);

        (result.Added, result.Replaced, result.Ignored, result.Failed.Count, result.Cancelled).Should().Be((4, 0, 0, 0, false));
        Items.Select(i => (i.Media.Name, i.Caption)).Should().Equal(
            ("clip.mp4", ""), ("one.png", ""), ("three.webp", "caption three"), ("two.jpg", "caption two"));
        _source.Snapshot().Should().Equal(before, "the originals stay where they are");
        _temp.Names().Should().BeEmpty("the unpacked ZIP is gone");
    }

    [Fact]
    public async Task WhatIsLeftOut_IsCounted()
    {
        using var plan = await Plan(
            _source.Write("a.png"), _source.Write("a_thumb.webp"), _source.Write("notes.pdf"),
            _source.Write("alone.txt", "nobody's"), _source.Write("broken.zip", "no zip"), _source.PathOf("gone.png"));

        (plan.New.Count, plan.Clashes.Count, plan.CaptionsOnly.Count).Should().Be((1, 0, 0));
        (plan.OrphanCaptions, plan.OtherFiles, plan.Unreadable).Should().Be((1, 2, 2));
    }

    [Fact]
    public async Task CaptionsFromAnotherFolder_FindTheirPicture()
    {
        _source.Write(@"images\a.png");
        _source.Write(@"captions\A.txt", "caption a");

        await Add(_source.PathOf("images"), _source.PathOf("captions"));

        Items.Single().Caption.Should().Be("caption a");
    }

    [Fact]
    public async Task TwoSourcesWithOneName_BothArrive_WithTheirOwnCaptions()
    {
        _source.Write(@"x\cat.png", "x");
        _source.Write(@"x\cat.txt", "cat x");
        _source.Write(@"y\CAT.png", "y");
        _source.Write(@"y\CAT.txt", "cat y");

        (await Add(_source.PathOf("x"), _source.PathOf("y"))).Added.Should().Be(2);

        Items.Select(i => (i.Media.Name, InVersion(i.Media.Name), i.Caption)).Should().Equal(("cat.png", "x", "cat x"), ("CAT_1.png", "y", "cat y"));
    }

    [Fact]
    public async Task TwoPicturesOfOneBaseName_StayTogether()
    {
        _source.Write(@"x\cat.png");
        _source.Write(@"x\cat.jpg");
        _source.Write(@"x\cat.txt", "a cat");

        await Add(_source.PathOf("x"));

        Items.Select(i => (i.Media.Name, i.Caption)).Should().Equal(("cat.jpg", "a cat"), ("cat.png", "a cat"));
    }

    [Fact]
    public async Task AStaleRating_IsNotTheNewPictures()
    {
        _folder.Write(@"set\V1\b.png");
        _folder.Write(@"set\V1\.ratings.json", """{ "version": 1, "ratings": { "a.png": "Rejected", "b.png": "Approved" } }""");

        await Add(_source.Write("a.png"));

        Items.Select(i => i.Rating).Should().Equal(ImageRating.None, ImageRating.Ready);
    }

    // ---------- names that are taken ----------

    private async Task<ImportPlan> Clash(NameClash choice)
    {
        _folder.Write(@"set\V1\cat.png", "old");
        _folder.Write(@"set\V1\cat.txt", "old caption");
        _folder.Write(@"set\V1\.ratings.json", """{ "version": 1, "ratings": { "cat.png": "Approved" } }""");
        _source.Write(@"x\Cat.jpg", "new");
        _source.Write(@"x\Cat.txt", "new caption");
        var plan = await Plan(_source.PathOf("x"));
        plan.New.Should().BeEmpty();
        var clash = plan.Clashes.Should().ContainSingle().Subject;
        clash.Existing.Name.Should().Be("cat.png");
        clash.Choice.Should().Be(NameClash.Rename, "the choice that loses nothing");
        clash.Choice = choice;
        return plan;
    }

    [Fact]
    public async Task Clash_Rename_KeepsBoth_AndThePairTogether()
    {
        using var plan = await Clash(NameClash.Rename);

        (await _import.RunAsync(Version, plan, null)).Added.Should().Be(1);

        Items.Select(i => (i.Media.Name, i.Caption, i.Rating)).Should().Equal(
            ("cat.png", "old caption", ImageRating.Ready), ("Cat_1.jpg", "new caption", ImageRating.None));
    }

    [Fact]
    public async Task Clash_Override_TakesPictureAndCaption_AndClearsTheRating()
    {
        using var plan = await Clash(NameClash.Override);

        var result = await _import.RunAsync(Version, plan, null);

        (result.Added, result.Replaced).Should().Be((0, 1));
        Items.Single().Should().Match<DatasetItem>(i => i.Media.Name == "cat.jpg" && i.Caption == "new caption" && i.Rating == ImageRating.None);
        InVersion("cat.jpg").Should().Be("new");
        _bin.ContentOf("cat.png").Should().Be("old");
        _bin.ContentOf("cat.txt").Should().Be("old caption");
    }

    [Fact]
    public async Task Clash_Override_WithoutANewCaption_KeepsTheOldOne()
    {
        _folder.Write(@"set\V1\cat.png", "old");
        _folder.Write(@"set\V1\cat.txt", "old caption");
        using var plan = await Plan(_source.Write("cat.png", "new"));
        plan.Clashes.Single().Choice = NameClash.Override;

        await _import.RunAsync(Version, plan, null);

        Items.Single().Caption.Should().Be("old caption");
        InVersion("cat.png").Should().Be("new");
    }

    [Fact]
    public async Task Clash_Ignore_ChangesNothing()
    {
        using var plan = await Clash(NameClash.Ignore);
        var before = _folder.Snapshot();

        (await _import.RunAsync(Version, plan, null)).Ignored.Should().Be(1);

        _folder.Snapshot().Should().Equal(before);
    }

    [Fact]
    public async Task Clash_TwoOverridesOfOnePicture_LoseNeither()
    {
        _folder.Write(@"set\V1\cat.png", "old");
        _source.Write(@"x\cat.png", "x");
        _source.Write(@"y\cat.png", "y");
        using var plan = await Plan(_source.PathOf("x"), _source.PathOf("y"));
        plan.Clashes.Should().HaveCount(2);
        foreach (var clash in plan.Clashes) clash.Choice = NameClash.Override;

        var result = await _import.RunAsync(Version, plan, null);

        (result.Replaced, result.Added).Should().Be((1, 1));
        Items.Select(i => InVersion(i.Media.Name)).Should().Equal("x", "y");
    }

    [Fact]
    public async Task Clash_WithItself_ChangesNothing()
    {
        var own = _folder.Write(@"set\V1\cat.png", "old");
        using var plan = await Plan(own);
        plan.Clashes.Single().Choice = NameClash.Override;
        var before = _folder.Snapshot();

        (await _import.RunAsync(Version, plan, null)).Ignored.Should().Be(1);

        _folder.Snapshot().Should().Equal(before);
    }

    // #80, review round 1: by a junction, a file is its own copy under a path that looks like another one's.
    [Fact]
    public async Task Clash_WithItself_ByAnotherPath_ChangesNothing_AndHasNotArrived()
    {
        _folder.Write(@"set\V1\cat.png", "old");
        var link = _source.Junction("link", _folder.PathOf("set", "V1"));
        using var plan = await Plan(Path.Combine(link, "cat.png"));
        plan.Clashes.Single().Choice = NameClash.Override;
        var before = _folder.Snapshot();

        var result = await _import.RunAsync(Version, plan, null);

        (result.Replaced, result.Ignored, result.Arrived.Count).Should().Be((0, 1, 0));
        _folder.Snapshot().Should().Equal(before);
        _bin.Taken.Should().BeEmpty();
    }

    // Asked for: a second one beside the first.
    [Fact]
    public async Task Clash_WithItself_ByAnotherPath_Rename_MakesTheSecondFile()
    {
        _folder.Write(@"set\V1\cat.png", "old");
        var link = _source.Junction("link", _folder.PathOf("set", "V1"));
        using var plan = await Plan(Path.Combine(link, "cat.png"));

        (await _import.RunAsync(Version, plan, null)).Added.Should().Be(1);

        Items.Select(i => InVersion(i.Media.Name)).Should().Equal("old", "old");
    }

    [Fact]
    public async Task Clash_Override_RefusedByTheBin_KeepsTheOldPicture()
    {
        using var plan = await Clash(NameClash.Override);
        _bin.Refused.Add("cat.png");

        var result = await _import.RunAsync(Version, plan, null);

        result.Replaced.Should().Be(0);
        result.Failed.Should().ContainSingle().Which.Should().Contain("cat.png");
        Items.Single().Should().Match<DatasetItem>(i => i.Caption == "old caption" && i.Rating == ImageRating.Ready);
    }

    // ---------- captions for pictures that are there ----------

    [Fact]
    public async Task ACaptionAlone_GoesToItsPicture_WhenThatHasNone()
    {
        _folder.Write(@"set\V1\a.png");
        _folder.Write(@"set\V1\b.png");
        _folder.Write(@"set\V1\b.txt", "same");
        using var plan = await Plan(_source.Write("a.txt", "for a"), _source.Write("b.txt", "same"));

        plan.Clashes.Should().BeEmpty("the same text is no question");
        plan.CaptionsOnly.Should().ContainSingle();
        (await _import.RunAsync(Version, plan, null)).Added.Should().Be(1);

        Items.Select(i => i.Caption).Should().Equal("for a", "same");
    }

    [Theory]
    [InlineData(NameClash.Override, "new words")]
    [InlineData(NameClash.Rename, "old words")]
    [InlineData(NameClash.Ignore, "old words")]
    public async Task ACaptionAlone_ForAPictureThatHasOne_IsAsked(NameClash choice, string expected)
    {
        _folder.Write(@"set\V1\a.png");
        _folder.Write(@"set\V1\a.txt", "old words");
        using var plan = await Plan(_source.Write("a.txt", "new words"));
        var clash = plan.Clashes.Should().ContainSingle().Subject;
        clash.File.MediaPath.Should().BeNull();
        clash.Choice = choice;

        await _import.RunAsync(Version, plan, null);

        Items.Single().Caption.Should().Be(expected);
        if (choice == NameClash.Override) _bin.ContentOf("a.txt").Should().Be("old words");
    }

    // ---------- when something goes wrong ----------

    [Fact]
    public async Task AFileThatCannotBeRead_IsNamed_AndTheRestArrives()
    {
        var bad = _source.Write("bad.png");
        var good = _source.Write("good.png");
        using var held = new FileStream(bad, FileMode.Open, FileAccess.Read, FileShare.None);

        var result = await Add(bad, good);

        result.Added.Should().Be(1);
        result.Failed.Should().ContainSingle().Which.Should().Contain("bad.png");
        Items.Single().Media.Name.Should().Be("good.png");
    }

    [Fact]
    public async Task Cancelled_KeepsWhatArrived_AndSaysSo()
    {
        foreach (var i in Enumerable.Range(0, 5)) _source.Write($@"x\{i}.png");
        using var plan = await Plan(_source.PathOf("x"));
        using var cancel = new CancellationTokenSource();
        var seen = new List<FileProgress>();

        var result = await _import.RunAsync(Version, plan, new Progress(p => { seen.Add(p); if (p.Done == 2) cancel.Cancel(); }), cancel.Token);

        (result.Added, result.Cancelled).Should().Be((2, true));
        seen.Should().Equal(new FileProgress(1, 5), new FileProgress(2, 5));
        Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task AVersionThatIsGone_IsSaid()
    {
        var version = Version;
        Directory.Delete(version.Folder);

        var plan = () => _import.PlanAsync(version, [_source.Write("a.png")]);

        await plan.Should().ThrowAsync<DatasetFileException>();
    }

    // ---------- ZIP files ----------

    [Fact]
    public async Task Zip_NamesThatPointOutside_StayInside()
    {
        var zip = Zip("evil.zip", (@"..\..\evil1.png", "1"), ("../../evil2.png", "2"), (@"C:evil3.png", "3"), (@"a\b\evil4.png", "4"), ("/evil5.png", "5"));

        (await Add(zip)).Added.Should().Be(5);

        Items.Select(i => i.Media.Name).Should().Equal("evil1.png", "evil2.png", "evil3.png", "evil4.png", "evil5.png");
        _source.Names().Should().Equal("evil.zip");
        _temp.Names().Should().BeEmpty();
    }

    [Fact]
    public async Task Zip_FoldersWithTheSameNames_KeepTheirPairs()
    {
        var zip = Zip("two.zip", ("one/cat.png", "1"), ("two/cat.png", "2"), ("two/cat.txt", "caption two"), ("inner.zip", "x"));

        using var plan = await Plan(zip);
        plan.New.Select(f => f.Origin).Should().Equal("two.zip » one/cat.png", "two.zip » two/cat.png");
        await _import.RunAsync(Version, plan, null);

        Items.Select(i => (InVersion(i.Media.Name), i.Caption)).Should().Equal(("1", ""), ("2", "caption two"));
    }

    // Review round 1: the preview of a video that is gone would show for the new one of its name.
    [Fact]
    public async Task AVideo_DoesNotInheritAnOldPreview()
    {
        _folder.Write(@"set\V1\.thumbnails\clip_thumb.webp", "an old video");

        await Add(_source.Write("clip.mp4"));

        Items.Single().Media.VideoPreviewPath.Should().BeNull();
    }

    // ---------- review round 2 ----------

    [Fact]
    public async Task CaptionsThatDifferOnlyInAnUmlaut_AreDifferent()
    {
        var western = System.Text.CodePagesEncodingProvider.Instance.GetEncoding(1252)!;
        _folder.Write(@"set\V1\a.png");
        File.WriteAllBytes(_folder.PathOf("set", "V1", "a.txt"), western.GetBytes("ein schönes Haus"));
        File.WriteAllBytes(_source.PathOf("a.txt"), western.GetBytes("ein schänes Haus"));

        using var plan = await Plan(_source.PathOf("a.txt"));
        plan.Clashes.Single().Choice = NameClash.Override;
        (await _import.RunAsync(Version, plan, progress: null)).Replaced.Should().Be(1);

        Items.Single().Caption.Should().Be("ein schänes Haus");
    }

    [Fact]
    public async Task ARenamedPicture_DoesNotGetACaptionThatWasLeftBehind()
    {
        _folder.Write(@"set\V1\b.png");
        _folder.Write(@"set\V1\b_1.txt", "words of a picture deleted long ago");

        await Add(_source.Write("b.png", "new"));

        Items.Select(i => i.Media.Name).Should().Equal("b.png", "b_2.png");
        InVersion("b_1.txt").Should().Be("words of a picture deleted long ago");
    }

    [Fact]
    public async Task WhatAMacPutsBesideThePictures_IsNoPicture()
    {
        var zip = Zip("mac.zip", ("set/q.png", "q"), ("set/q.txt", "words"), ("__MACOSX/set/._q.png", "junk"), ("__MACOSX/set/._q.txt", "junk"));
        var folder = Path.GetDirectoryName(_source.Write(@"stick\r.png"))!;
        _source.Write(@"stick\._r.png", "junk");

        using var plan = await Plan(zip, folder);
        var result = await _import.RunAsync(Version, plan, progress: null);

        (result.Added, plan.OtherFiles, plan.OrphanCaptions).Should().Be((2, 0, 0));
        Items.Select(i => i.Media.Name).Should().Equal("q.png", "r.png");
    }

    [Fact]
    public async Task ReadOnlySources_GiveFilesThatCanBeChanged()
    {
        File.SetAttributes(_source.Write("a.png"), FileAttributes.ReadOnly);
        File.SetAttributes(_source.Write("a.txt", "words"), FileAttributes.ReadOnly);

        await Add(_source.PathOf("a.png"), _source.PathOf("a.txt"));

        DatasetCaptions.Save(Items.Single().Media.Path, "other words", "words").Should().BeNull();
        InVersion("a.txt").Should().Be("other words");
    }

    // The pictures would land beside "V1", where no version has them.
    [Fact]
    public async Task AnOldDatasetThatGotVersionsMeanwhile_TakesNothingInItsOldPlace()
    {
        _folder.Write(@"old\a.png");
        var old = _reader.Read(_folder.Root, "old")!.Versions.Single();
        using var plan = await _import.PlanAsync(old, [_source.Write("n.png")]);
        Directory.CreateDirectory(_folder.PathOf("old", "V1"));
        File.Move(_folder.PathOf("old", "a.png"), _folder.PathOf("old", "V1", "a.png"));

        var run = () => _import.RunAsync(old, plan, progress: null);

        await run.Should().ThrowAsync<DatasetFileException>();
        File.Exists(_folder.PathOf("old", "n.png")).Should().BeFalse();
    }

    // ---------- what arrived (#80): whoever moves files deletes these originals ----------

    [Fact]
    public async Task Arrived_NamesTheOriginals_WhateverTheyAreCalledInTheVersion()
    {
        _folder.Write(@"set\V1\cat.png", "old cat");
        _folder.Write(@"set\V1\dog.png", "old dog");
        _folder.Write(@"set\V1\owl.png", "old owl");
        var fresh = _source.Write("new.png");
        var clip = _source.Write("clip.mp4");
        var (cat, dog, owl) = (_source.Write("cat.png", "cat"), _source.Write("dog.jpg", "dog"), _source.Write("owl.png", "owl"));
        using var plan = await Plan(fresh, clip, cat, dog, owl);
        foreach (var clash in plan.Clashes)
        {
            clash.Choice = Path.GetFileName(clash.File.MediaPath) switch { "cat.png" => NameClash.Rename, "dog.jpg" => NameClash.Override, _ => NameClash.Ignore };
        }

        var result = await _import.RunAsync(Version, plan, null);

        (result.Added, result.Replaced, result.Ignored).Should().Be((3, 1, 1));
        result.Arrived.Should().BeEquivalentTo(fresh, clip, cat, dog);
    }

    [Fact]
    public async Task Arrived_IsNotWhatFailed()
    {
        _folder.Write(@"set\V1\cat.png", "old");
        var (bad, good, refused) = (_source.Write("bad.png"), _source.Write("good.png"), _source.Write("cat.png", "new"));
        using var held = new FileStream(bad, FileMode.Open, FileAccess.Read, FileShare.None);
        _bin.Refused.Add("cat.png");
        using var plan = await Plan(bad, good, refused);
        plan.Clashes.Single().Choice = NameClash.Override;

        var result = await _import.RunAsync(Version, plan, null);

        result.Failed.Should().HaveCount(2);
        result.Arrived.Should().Equal(good);
    }

    [Fact]
    public async Task Arrived_StopsWhereTheUserStoppedIt()
    {
        var files = Enumerable.Range(0, 5).Select(i => _source.Write($"{i}.png")).ToArray();
        using var plan = await Plan(files);
        using var cancel = new CancellationTokenSource();

        var result = await _import.RunAsync(Version, plan, new Progress(p => { if (p.Done == 2) cancel.Cancel(); }), cancel.Token);

        result.Cancelled.Should().BeTrue();
        result.Arrived.Should().Equal(files.Take(2));
    }

    [Fact]
    public async Task Arrived_NamesNoCaption()
    {
        _folder.Write(@"set\V1\a.png");
        var picture = _source.Write("b.png");

        var result = await Add(_source.Write("a.txt", "words for a"), picture, _source.Write("b.txt", "words for b"));

        result.Added.Should().Be(2);
        result.Arrived.Should().Equal(picture);
    }

    // The picture is there, only its caption is not: its original is no longer needed.
    [Fact]
    public async Task Arrived_HoldsAPicture_WhoseCaptionFailed()
    {
        var picture = _source.Write("a.png");
        var caption = _source.Write("a.txt", "words");
        using var plan = await Plan(picture, caption);
        using var held = new FileStream(caption, FileMode.Open, FileAccess.Read, FileShare.None);

        var result = await _import.RunAsync(Version, plan, null);

        (result.Added, result.Failed.Count).Should().Be((1, 1));
        result.Arrived.Should().Equal(picture);
    }

    private sealed class Progress(Action<FileProgress> seen) : IProgress<FileProgress>
    {
        public void Report(FileProgress value) => seen(value);
    }
}
