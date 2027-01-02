using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Datasets;

/// <summary>Handing a version over for training: as files, as a ZIP file, or into AI-Toolkit.</summary>
public sealed class DatasetExportTests : IDisposable
{
    private readonly DatasetFolder _folder = new();
    private readonly DatasetFolder _target = new();
    private readonly FakeRecycleBin _bin = new();
    private readonly DatasetExport _export;
    private readonly IReadOnlyList<DatasetItem> _items;

    public DatasetExportTests()
    {
        _export = new DatasetExport(_bin, new FakePng());
        _folder.Write(@"set\V2\a.png", "a");
        _folder.Write(@"set\V2\a.txt", "caption a");
        _folder.Write(@"set\V2\b.png", "b");
        _folder.Write(@"set\V2\b.txt", "");
        _folder.Write(@"set\V2\.ratings.json", """{ "version": 1, "ratings": {} }""");
        _folder.Write(@"set\V2\.studio-check.json", "{}");
        _folder.Write(@"set\V2\.studio-trainings.json", "{}");
        var reader = new DatasetReader();
        _items = reader.ReadContent(reader.Read(_folder.Root, "set")!.Versions.Single()).Items;
    }

    public void Dispose()
    {
        _folder.Dispose();
        _target.Dispose();
        _bin.Dispose();
    }

    [Fact]
    public void Names()
    {
        DatasetExport.FolderName("My set", 2).Should().Be("My set_V2");
        DatasetExport.ZipName("My set", 2, new DateOnly(2026, 12, 4)).Should().Be("My set_V2-2026-12-04.zip");
    }

    [Fact]
    public async Task ToFolder_PicturesWithTheirCaptions_AndNothingElse()
    {
        var seen = new List<FileProgress>();

        var path = await _export.ToFolderAsync(_items, _target.Root, "set_V2", new Progress(seen.Add));

        path.Should().Be(_target.PathOf("set_V2"));
        _target.Names("set_V2").Should().Equal("a.png", "a.txt", "b.png");
        File.ReadAllText(_target.PathOf("set_V2", "a.txt")).Should().Be("caption a");
        seen.Should().Equal(new FileProgress(1, 2), new FileProgress(2, 2));
    }

    [Fact]
    public async Task ToFolder_Again_GetsAFolderOfItsOwn()
    {
        await _export.ToFolderAsync(_items, _target.Root, "set_V2", null);
        (await _export.ToFolderAsync(_items, _target.Root, "set_V2", null)).Should().Be(_target.PathOf("set_V2 (2)"));
        (await _export.ToFolderAsync(_items, _target.Root, "set_V2", null)).Should().Be(_target.PathOf("set_V2 (3)"));
    }

    [Fact]
    public async Task ToFolder_Cancelled_LeavesNothing()
    {
        using var cancel = new CancellationTokenSource();

        var export = () => _export.ToFolderAsync(_items, _target.Root, "set_V2", new Progress(_ => cancel.Cancel()), cancel.Token);

        await export.Should().ThrowAsync<OperationCanceledException>();
        _target.Names().Should().BeEmpty();
    }

    [Fact]
    public async Task ToFolder_APictureThatIsGone_FailsAndLeavesNothing()
    {
        File.Delete(_items[1].Media.Path);

        var export = () => _export.ToFolderAsync(_items, _target.Root, "set_V2", null);

        (await export.Should().ThrowAsync<DatasetFileException>()).Which.Message.Should().Contain("b.png");
        _target.Names().Should().BeEmpty();
    }

    [Fact]
    public async Task ToZip_HoldsPicturesAndCaptions()
    {
        var path = await _export.ToZipAsync(_items, _target.PathOf("set.zip"), null);

        using var archive = ZipFile.OpenRead(path);
        archive.Entries.Select(e => e.FullName).Should().BeEquivalentTo("a.png", "a.txt", "b.png");
        _target.Names().Should().Equal("set.zip");
    }

    // The save dialog already asked whether to replace it; the old file must survive an export that fails.
    [Fact]
    public async Task ToZip_AnExistingFile_IsReplacedOnlyByAWholeOne()
    {
        var zip = _target.Write("set.zip", "old");
        using var cancel = new CancellationTokenSource();

        var cancelled = () => _export.ToZipAsync(_items, zip, new Progress(_ => cancel.Cancel()), cancel.Token);
        await cancelled.Should().ThrowAsync<OperationCanceledException>();
        File.ReadAllText(zip).Should().Be("old");
        _target.Names().Should().Equal("set.zip");

        await _export.ToZipAsync(_items, zip, null);
        using var archive = ZipFile.OpenRead(zip);
        archive.Entries.Should().HaveCount(3);
    }

    // ---------- AI-Toolkit ----------

    public enum Way
    {
        Folder,
        Zip,
        Toolkit,
        ToolkitWithFiles
    }

    // AI-Toolkit opens captions strictly as UTF-8 and stops at any other; a mark would become part of the words.
    [Theory]
    [InlineData(Way.Folder), InlineData(Way.Zip), InlineData(Way.Toolkit), InlineData(Way.ToolkitWithFiles)]
    public async Task ACaptionInAnotherEncoding_ArrivesAsUtf8(Way way)
    {
        const string text = "Tr\u00e4gerkleid,\r\nred";
        foreach (var (name, bytes) in new Dictionary<string, byte[]>
                 {
                     ["old"] = [.. text.Select(c => (byte)c)], ["wide"] = [.. Encoding.Unicode.Preamble, .. Encoding.Unicode.GetBytes(text)],
                     ["marked"] = [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(text)], ["plain"] = Encoding.UTF8.GetBytes(text)
                 })
        {
            _folder.Write($@"enc\V1\{name}.png", name);
            File.WriteAllBytes(_folder.PathOf("enc", "V1", name + ".txt"), bytes);
        }

        var there = await HandOverAsync(ItemsOf("enc"), way);

        foreach (var name in new[] { "old", "wide", "marked", "plain" }) there[name + ".txt"].Should().Equal(Encoding.UTF8.GetBytes(text), name);
        File.ReadAllBytes(_folder.PathOf("enc", "V1", "old.txt")).Should().HaveCount(text.Length, "the dataset stays as it is");
    }

    // Trainers load neither and say nothing.
    [Theory]
    [InlineData(Way.Folder), InlineData(Way.Zip), InlineData(Way.Toolkit), InlineData(Way.ToolkitWithFiles)]
    public async Task ABmpOrGif_ArrivesAsAPng_WithItsCaption(Way way)
    {
        _folder.Write(@"bmp\V1\a.BMP", "a");
        _folder.Write(@"bmp\V1\a.txt", "words of a");
        _folder.Write(@"bmp\V1\b.gif", "b");
        _folder.Write(@"bmp\V1\c.webp", "c");

        var there = await HandOverAsync(ItemsOf("bmp"), way);

        there.Keys.Should().BeEquivalentTo("a.png", "a.txt", "b.png", "c.webp");
        Encoding.UTF8.GetString(there["a.png"]).Should().Be("png of a");
        Encoding.UTF8.GetString(there["a.txt"]).Should().Be("words of a");
        _folder.Names("bmp", "V1").Should().Equal("a.BMP", "a.txt", "b.gif", "c.webp");
    }

    [Theory]
    [InlineData(Way.Folder), InlineData(Way.Zip), InlineData(Way.Toolkit), InlineData(Way.ToolkitWithFiles)]
    public async Task ABmpBesideAPngOfItsName_ReplacesNothing(Way way)
    {
        _folder.Write(@"two\V1\a.bmp", "bmp");
        _folder.Write(@"two\V1\a.png", "png");
        _folder.Write(@"two\V1\a.txt", "words");
        _folder.Write(@"two\V1\a_bmp.png", "in the way");

        var there = await HandOverAsync(ItemsOf("two"), way);

        there.ToDictionary(f => f.Key, f => Encoding.UTF8.GetString(f.Value)).Should().BeEquivalentTo(new Dictionary<string, string>
        {
            ["a.png"] = "png", ["a.txt"] = "words", ["a_bmp.png"] = "in the way", ["a_bmp_2.png"] = "png of bmp", ["a_bmp_2.txt"] = "words"
        });
    }

    // The ratings choose others the next time. A name that depended on them would let the BMP replace the PNG it had stood beside.
    [Fact]
    public async Task ABmp_HasTheSameNameWhicheverPicturesAreChosen()
    {
        foreach (var name in new[] { "a.bmp", "a.gif", "a.png" }) _folder.Write($@"two\V1\{name}", name);
        var items = ItemsOf("two");

        await HandOverAsync(items, Way.ToolkitWithFiles);
        await HandOverAsync([.. items.Where(i => i.Media.Name == "a.gif")], Way.ToolkitWithFiles);
        await HandOverAsync([.. items.Where(i => i.Media.Name == "a.bmp")], Way.ToolkitWithFiles);

        _target.Names("out").Should().Equal("a.png", "a_bmp.png", "a_gif.png", "there.png");
        File.ReadAllText(_target.PathOf("out", "a.png")).Should().Be("a.png");
        File.ReadAllText(_target.PathOf("out", "a_bmp.png")).Should().Be("png of a.bmp");
    }

    [Theory]
    [InlineData(Way.Folder), InlineData(Way.Zip)]
    public async Task AMadeUpName_TakesNoOtherPicturesCaption(Way way)
    {
        foreach (var name in new[] { "a.bmp", "a.png", "a_bmp.jpg" }) _folder.Write($@"two\V1\{name}", name);
        _folder.Write(@"two\V1\a.txt", "words of a");
        _folder.Write(@"two\V1\a_bmp.txt", "words of the jpg");

        var there = await HandOverAsync(ItemsOf("two"), way);

        there.Keys.Should().BeEquivalentTo("a.png", "a.txt", "a_bmp.jpg", "a_bmp.txt", "a_bmp_2.png", "a_bmp_2.txt");
        Encoding.UTF8.GetString(there["a_bmp.txt"]).Should().Be("words of the jpg");
    }

    // An older Studio exported the BMP itself. Nobody trains with it, and its words are not those of the PNG.
    [Fact]
    public async Task ToToolkit_Keep_TheBmpOfAnOlderExport_KeepsNoOldWords()
    {
        _folder.Write(@"bmp\V1\a.bmp", "a");
        _target.Write(@"datasets\set\a.bmp", "a");
        _target.Write(@"datasets\set\a.txt", "old words");

        await _export.ToToolkitAsync(ItemsOf("bmp"), _target.PathOf("datasets"), "set", emptyFirst: false, null);

        _target.Names("datasets", "set").Should().Equal("a.bmp", "a.png");
        _bin.ContentOf("a.txt").Should().Be("old words");
    }

    [Fact]
    public async Task ABmpThatCannotBeRead_IsNamed_AndNothingIsExported()
    {
        _folder.Write(@"bad\V1\a.bmp", FakePng.Broken);

        var export = () => _export.ToFolderAsync(ItemsOf("bad"), _target.Root, "out", null);

        (await export.Should().ThrowAsync<DatasetFileException>()).Which.Message.Should().Contain("a.bmp");
        _target.Names().Should().BeEmpty();
    }

    [Theory]
    [InlineData("a.bmp", true), InlineData("a.GIF", true), InlineData("a.png", false), InlineData("a.jpeg", false), InlineData("a.webp", false), InlineData("a.mp4", false)]
    public void WhatBecomesAPng(string name, bool expected) => DatasetExport.BecomesPng(name).Should().Be(expected);

    private async Task<Dictionary<string, byte[]>> HandOverAsync(IReadOnlyList<DatasetItem> items, Way way)
    {
        if (way == Way.Zip)
        {
            using var zip = ZipFile.OpenRead(await _export.ToZipAsync(items, _target.PathOf("out.zip"), null));
            return zip.Entries.ToDictionary(e => e.FullName, e =>
            {
                using var from = e.Open();
                using var to = new MemoryStream();
                from.CopyTo(to);
                return to.ToArray();
            });
        }

        // With a file there the pictures go in one by one.
        if (way == Way.ToolkitWithFiles) _target.Write(@"out\there.png", "there");
        var folder = way == Way.Folder
            ? await _export.ToFolderAsync(items, _target.Root, "out", null)
            : await _export.ToToolkitAsync(items, _target.Root, "out", emptyFirst: false, null);
        return Directory.GetFiles(folder).Where(f => Path.GetFileName(f) != "there.png").ToDictionary(f => Path.GetFileName(f), File.ReadAllBytes);
    }

    private sealed class FakePng : IPngMaker
    {
        public const string Broken = "broken", Odd = "odd";

        public void Make(string picture, Stream png)
        {
            var text = File.ReadAllText(picture);
            if (text == Broken) throw new InvalidDataException("It is no picture.");
            if (text == Odd) throw new InvalidOperationException("Something odd.");
            png.Write(Encoding.UTF8.GetBytes("png of " + text));
        }
    }

    // For a training (#147): AI-Toolkit would learn from whatever else lies in that folder.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ToANewToolkitFolder_TakesNoFolderThatIsThere(bool comesMeanwhile)
    {
        void Somebody() => _target.Write(@"datasets\set\mine.png", "mine");
        if (!comesMeanwhile) Somebody();

        var export = () => _export.ToNewToolkitFolderAsync(_items, _target.PathOf("datasets"), "set", new Seen(p => { if (comesMeanwhile && p.Done == 1) Somebody(); }));

        (await export.Should().ThrowAsync<DatasetFileException>()).Which.Message.Should().Contain("set").And.EndWith(".");
        _target.Names("datasets").Should().Equal("set");
        _target.Names("datasets", "set").Should().Equal("mine.png");
    }

    [Fact]
    public async Task ToANewToolkitFolder_GoesAsAnyOther()
    {
        var folder = await _export.ToNewToolkitFolderAsync(_items, _target.PathOf("datasets"), "new", null);
        await _export.ToToolkitAsync(_items, _target.PathOf("datasets"), "set", emptyFirst: false, null);

        folder.Should().Be(_target.PathOf("datasets", "new"));
        _target.Names("datasets").Should().Equal("new", "set");
        _target.Names("datasets", "new").Should().Equal(_target.Names("datasets", "set")).And.NotBeEmpty();
    }

    private sealed class Seen(Action<FileProgress> seen) : IProgress<FileProgress>
    {
        public void Report(FileProgress value) => seen(value);
    }

    [Fact]
    public void ToolkitDatasets_KnowsBothLayouts()
    {
        _target.Folder(@"direct\datasets");
        _target.Folder(@"nested\AI-Toolkit\datasets");
        _target.Write(@"fresh\run.py");
        _target.Write(@"freshNested\AI-Toolkit\run.py");
        _target.Folder("other");

        DatasetExport.ToolkitDatasets(_target.PathOf("direct")).Should().Be(_target.PathOf("direct", "datasets"));
        DatasetExport.ToolkitDatasets(_target.PathOf("nested")).Should().Be(_target.PathOf("nested", "AI-Toolkit", "datasets"));
        DatasetExport.ToolkitDatasets(_target.PathOf("fresh")).Should().Be(_target.PathOf("fresh", "datasets"));
        DatasetExport.ToolkitDatasets(_target.PathOf("freshNested")).Should().Be(_target.PathOf("freshNested", "AI-Toolkit", "datasets"));
        DatasetExport.ToolkitDatasets(_target.PathOf("other")).Should().BeNull();
        DatasetExport.ToolkitDatasets(_target.PathOf("gone")).Should().BeNull();
    }

    [Fact]
    public async Task ToToolkit_Keep_ReplacesSameNamesOnly()
    {
        _target.Write(@"datasets\set\a.png", "old a");
        _target.Write(@"datasets\set\other.png", "other");

        var path = await _export.ToToolkitAsync(_items, _target.PathOf("datasets"), "set", emptyFirst: false, null);

        path.Should().Be(_target.PathOf("datasets", "set"));
        _target.Names("datasets", "set").Should().Equal("a.png", "a.txt", "b.png", "other.png");
        File.ReadAllText(_target.PathOf("datasets", "set", "a.png")).Should().Be("a");
        DatasetExport.FilesIn(_target.PathOf("datasets"), "set").Should().Be(4);
        DatasetExport.FilesIn(_target.PathOf("datasets"), "nope").Should().Be(0);
    }

    // A picture without a caption must not be trained with the caption of the one it replaced.
    [Fact]
    public async Task ToToolkit_Keep_DropsTheCaptionOfAReplacedPicture()
    {
        _target.Write(@"datasets\set\b.png", "old b");
        _target.Write(@"datasets\set\b.txt", "caption of the old b");

        await _export.ToToolkitAsync(_items, _target.PathOf("datasets"), "set", emptyFirst: false, null);

        _target.Names("datasets", "set").Should().Equal("a.png", "a.txt", "b.png");
    }

    [Fact]
    public async Task ToToolkit_EmptyFirst_GoesThroughTheBin()
    {
        _target.Write(@"datasets\set\other.png", "other");

        await _export.ToToolkitAsync(_items, _target.PathOf("datasets"), "set", emptyFirst: true, null);

        _target.Names("datasets", "set").Should().Equal("a.png", "a.txt", "b.png");
        _bin.Taken.Should().Equal(_target.PathOf("datasets", "set"));
    }

    [Fact]
    public async Task ToToolkit_EmptyFirst_Refused_ChangesNothing()
    {
        _target.Write(@"datasets\set\other.png", "other");
        _bin.Refused.Add("set");
        var before = _target.Snapshot();

        var export = () => _export.ToToolkitAsync(_items, _target.PathOf("datasets"), "set", emptyFirst: true, null);

        await export.Should().ThrowAsync<DatasetFileException>();
        _target.Snapshot().Should().Equal(before);
    }

    [Theory]
    [InlineData(@"..\x")]
    [InlineData("..")]
    [InlineData("")]
    [InlineData(@"C:\x")]
    public async Task ToToolkit_ANameThatLeadsElsewhere_IsRefused(string name)
    {
        _target.Folder("datasets");

        var export = () => _export.ToToolkitAsync(_items, _target.PathOf("datasets"), name, emptyFirst: true, null);

        await export.Should().ThrowAsync<DatasetFileException>();
        _target.Names().Should().Equal("datasets");
        _bin.Taken.Should().BeEmpty();
    }

    // Both apps may use one folder (#147, review round 3): then the copy is a dataset in Studio too, and what is made from NSFW pictures is NSFW.
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, true, false)]
    public async Task ACopyOfNsfwPictures_AmongStudiosDatasets_IsNsfwThereToo(bool forATraining, bool isNew, bool isNsfw)
    {
        if (!isNew) _folder.Write(forATraining ? @"other\x.png" : @"copy\x.png", "x");

        if (forATraining) await _export.ToNewToolkitFolderAsync(_items, _folder.Root, "copy", null, isNsfw: isNsfw);
        else await _export.ToToolkitAsync(_items, _folder.Root, "copy", emptyFirst: false, null, isNsfw: isNsfw);

        var copy = new DatasetReader().Read(_folder.Root, "copy")!;
        (copy.Versions.Single().IsNsfw, copy.SettingsError).Should().Be((isNsfw, null));
        Directory.Exists(_folder.PathOf("copy", ".dataset")).Should().Be(isNsfw);
    }

    // One of the copies is open, so they are moved one by one.
    [Fact]
    public async Task ACopyOfNsfwPictures_ThatIsMovedFileByFile_IsNsfwToo()
    {
        FileStream? held = null;
        var seen = new Progress(p => { if (p.Done == p.Total) held = new FileStream(Directory.GetFiles(Directory.GetDirectories(_folder.Root, ".export-*").Single(), "b.png").Single(), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); });
        try
        {
            await _export.ToToolkitAsync(_items, _folder.Root, "copy", emptyFirst: false, seen, isNsfw: true);
        }
        finally
        {
            held?.Dispose();
        }

        new DatasetReader().Read(_folder.Root, "copy")!.IsNsfw.Should().BeTrue();
    }

    [Fact]
    public async Task ACopyOfNsfwPictures_IntoAFolderAmongTheDatasets_IsNsfwToo()
    {
        await _export.ToFolderAsync(_items, _folder.Root, "copy", null, isNsfw: true);
        var elsewhere = await _export.ToFolderAsync(_items, _target.Root, "copy", null, isNsfw: true);

        new DatasetReader().Read(_folder.Root, "copy")!.IsNsfw.Should().BeTrue();
        Directory.Exists(Path.Combine(elsewhere, ".dataset")).Should().BeFalse();
    }

    // In its own folder nothing of Studio's belongs beside the pictures.
    [Fact]
    public async Task ACopyOfNsfwPictures_InAiToolkitsOwnFolder_HasThePicturesAlone()
    {
        var folder = await _export.ToNewToolkitFolderAsync(_items, _target.PathOf("datasets"), "copy", null, isNsfw: true);

        Directory.EnumerateFileSystemEntries(folder).Select(p => Path.GetFileName(p)).Should().BeEquivalentTo("a.png", "a.txt", "b.png");
    }

    // ---------- review round 1 ----------

    // The dataset folder can be AI-Toolkit's own "datasets": the dataset's name then means the dataset itself.
    [Theory]
    [InlineData("set", true)]
    [InlineData("set", false)]
    public async Task ToToolkit_OntoTheDatasetItself_IsRefused(string name, bool emptyFirst)
    {
        var before = _folder.Snapshot();

        var export = () => _export.ToToolkitAsync(_items, _folder.Root, name, emptyFirst, null);

        await export.Should().ThrowAsync<DatasetFileException>();
        _folder.Snapshot().Should().Equal(before);
        _bin.Taken.Should().BeEmpty();
        DatasetExport.WhyNotTo(_items, _folder.Root, name).Should().NotBeNull();
        DatasetExport.WhyNotTo(_items, _folder.Root, "set for training").Should().BeNull();
    }

    [Fact]
    public async Task ToToolkit_IntoTheVersionItself_IsRefused()
    {
        var export = () => _export.ToToolkitAsync(_items, _folder.PathOf("set", "V2"), "inside", false, null);

        await export.Should().ThrowAsync<DatasetFileException>();
        Directory.Exists(_folder.PathOf("set", "V2", "inside")).Should().BeFalse();
    }

    // ---------- review round 2: what leads to a folder says nothing about which one it is ----------

    // A junction in place of a copy: "Keep" put one more copy of every BMP into the dataset at each export, and "empty first" took the pictures away.
    [Theory]
    [InlineData(@"set\V2", true), InlineData(@"set\V2", false)]
    [InlineData("set", true), InlineData("set", false)]
    public async Task ToToolkit_ThroughALinkToTheDataset_IsRefused(string to, bool emptyFirst)
    {
        _target.Folder("datasets");
        _target.Junction(@"datasets\link", _folder.PathOf(to));
        await IsRefusedAsync(_items, _target.PathOf("datasets"), "link", emptyFirst);
    }

    // AI-Toolkit's whole folder leads to the datasets, and this one is of the time before versions.
    [Theory]
    [InlineData(true), InlineData(false)]
    public async Task ToToolkit_IntoALinkToTheDatasets_IsRefusedForTheDatasetItself(bool emptyFirst)
    {
        _folder.Write(@"old\a.bmp", "a");
        _folder.Write(@"old\trash.png", "t");
        _target.Junction("datasets", _folder.Root);

        await IsRefusedAsync(ItemsOf("old"), _target.PathOf("datasets"), "old", emptyFirst);
    }

    // The new folder would lie in the version, and the next look at the dataset would find it there.
    [Fact]
    public async Task ToToolkit_IntoALinkToTheVersion_IsRefused()
    {
        _target.Junction("datasets", _folder.PathOf("set", "V2"));
        await IsRefusedAsync(_items, _target.PathOf("datasets"), "new", emptyFirst: false);
    }

    private async Task IsRefusedAsync(IReadOnlyList<DatasetItem> items, string datasets, string name, bool emptyFirst)
    {
        var before = _folder.Snapshot();

        await FluentActions.Awaiting(() => _export.ToToolkitAsync(items, datasets, name, emptyFirst, null)).Should().ThrowAsync<DatasetFileException>();

        _folder.Snapshot().Should().Equal(before);
        _bin.Taken.Should().BeEmpty();
        DatasetExport.WhyNotTo(items, datasets, name).Should().Contain("Choose another name.");
    }

    private IReadOnlyList<DatasetItem> ItemsOf(string dataset)
    {
        var reader = new DatasetReader();
        return reader.ReadContent(reader.Read(_folder.Root, dataset)!.Versions.Single()).Items;
    }

    // WSL and some network drives have both names in one folder. Where Windows cannot have them this shows nothing.
    [Fact]
    public async Task TwoPicturesWhoseNamesDifferOnlyInCase()
    {
        var folder = _folder.Folder(@"cased\V1");
        using (var fsutil = Process.Start(new ProcessStartInfo("fsutil.exe", ["file", "setCaseSensitiveInfo", folder, "enable"]) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!)
        {
            await fsutil.StandardOutput.ReadToEndAsync();
            await fsutil.WaitForExitAsync();
        }

        _folder.Write(@"cased\V1\a.bmp", "small");
        _folder.Write(@"cased\V1\A.bmp", "large");
        if (Directory.GetFiles(folder).Length < 2) return;

        var path = await _export.ToFolderAsync(ItemsOf("cased"), _target.Root, "out", null);
        Directory.GetFiles(path).Select(File.ReadAllText).Should().BeEquivalentTo("png of small", "png of large");

        // Of a file that keeps its name the second would replace the first one without a word.
        _folder.Write(@"cased\V1\b.png", "small");
        _folder.Write(@"cased\V1\B.png", "large");
        (await FluentActions.Awaiting(() => _export.ToFolderAsync(ItemsOf("cased"), _target.Root, "out", null)).Should().ThrowAsync<DatasetFileException>())
            .Which.Message.Should().ContainEquivalentOf("b.png");
        _target.Names().Should().Equal("out");
    }

    // Studio ends with its window, in the middle of a copy too: half a set must not look like a whole one.
    [Fact]
    public async Task ToFolder_HasItsNameOnlyWhenItIsWhole()
    {
        var seen = new List<bool>();

        await _export.ToFolderAsync(_items, _target.Root, "set_V2", new Progress(_ => seen.Add(Directory.Exists(_target.PathOf("set_V2")))));

        seen.Should().Equal(false, false);
        _target.Names().Should().Equal("set_V2");
    }

    // Copying takes minutes, and somebody may use the name meanwhile: that folder is not Studio's.
    [Fact]
    public async Task ToFolder_ANameThatIsTakenMeanwhile_IsLeftAlone()
    {
        var path = await _export.ToFolderAsync(_items, _target.Root, "set_V2", new Progress(p =>
        {
            if (p.Done == 1) _target.Write(@"set_V2\mine.png", "mine");
        }));

        path.Should().Be(_target.PathOf("set_V2 (2)"));
        _target.Names("set_V2").Should().Equal("mine.png");
        _target.Names("set_V2 (2)").Should().Equal("a.png", "a.txt", "b.png");
    }

    // The same for a link to the dataset that is made while the copies are.
    [Fact]
    public async Task ToToolkit_ALinkThatIsMadeMeanwhile_IsRefused()
    {
        _target.Folder("datasets");
        var before = _folder.Snapshot();

        var export = () => _export.ToToolkitAsync(_items, _target.PathOf("datasets"), "link", emptyFirst: true, new Progress(p =>
        {
            if (p.Done == 1) _target.Junction(@"datasets\link", _folder.PathOf("set", "V2"));
        }));

        await export.Should().ThrowAsync<DatasetFileException>();
        _folder.Snapshot().Should().Equal(before);
        _bin.Taken.Should().BeEmpty();
        _target.Names("datasets").Should().Equal("link");
    }

    // ---------- review round 3 ----------

    // The version that is exported is not the only one a link can lead to: "Keep" wrote V2 over V1, which was the original, for good.
    [Theory]
    [InlineData(@"set\V1", true), InlineData(@"set\V1", false)]
    [InlineData(@"other\V1", true), InlineData(@"other\V1", false)]
    [InlineData(@"old", true), InlineData(@"old", false)]
    [InlineData(@"", true), InlineData(@"", false)]
    public async Task ToToolkit_ThroughALinkToAnotherDataset_IsRefused(string to, bool emptyFirst)
    {
        foreach (var name in new[] { @"set\V1\a.png", @"other\V1\a.png", @"old\a.png" }) _folder.Write(name, "original");
        _folder.Settings("old", "{}");
        _target.Folder("datasets");
        _target.Junction(@"datasets\link", _folder.PathOf(to));
        Directory.ResolveLinkTarget(_target.PathOf("datasets", "link"), true).Should().NotBeNull();

        await IsRefusedAsync(_items, _target.PathOf("datasets"), "link", emptyFirst);
    }

    // Both apps may have one folder for everything.
    [Fact]
    public async Task ToToolkit_OntoAnotherDatasetWithoutVersions_IsRefused()
    {
        _folder.Write(@"old\a.png", "original");
        _folder.Settings("old", "{}");

        await IsRefusedAsync(_items, _folder.Root, "old", emptyFirst: false);
    }

    // AI-Toolkit's folder leads into the dataset: what would be new there is none of its versions.
    [Theory]
    [InlineData("V1"), InlineData("new")]
    public async Task ToToolkit_IntoALinkToTheDataset_IsRefused(string name)
    {
        _folder.Write(@"set\V1\a.png", "original");
        _target.Junction("datasets", _folder.PathOf("set"));

        await IsRefusedAsync(_items, _target.PathOf("datasets"), name, emptyFirst: false);
    }

    // A name like that of a version is a name like any other in AI-Toolkit.
    [Fact]
    public async Task ToToolkit_CalledLikeAVersion_CanBeDoneAgain()
    {
        for (var i = 0; i < 2; i++) await _export.ToToolkitAsync(_items, _target.PathOf("datasets"), "V7", emptyFirst: false, null);

        _target.Names("datasets", "V7").Should().Equal("a.png", "a.txt", "b.png");
    }

    // Nobody can know whose picture that was. What is the same as before was not replaced.
    [Fact]
    public async Task ToToolkit_Keep_WhatWasReplaced_GoesToTheBin_AsOneFolder()
    {
        _target.Write(@"datasets\set\a.png", "old a");
        _target.Write(@"datasets\set\a.txt", "caption a");
        _target.Write(@"datasets\set\b.png", "old b");

        await _export.ToToolkitAsync(_items, _target.PathOf("datasets"), "set", emptyFirst: false, null);
        await _export.ToToolkitAsync(_items, _target.PathOf("datasets"), "set", emptyFirst: false, null);

        _bin.Taken.Select(p => Path.GetFileName(p)).Should().Equal("set, replaced");
        _bin.FilesOf("set, replaced").Should().BeEquivalentTo("a.png", "b.png");
        _target.Names("datasets").Should().Equal("set");
    }

    // A virus scanner holds a copy: Windows renames no folder with an open file in it.
    [Fact]
    public async Task ToFolder_WhileACopyIsOpen_GoesFileByFile_IntoAFolderOfItsOwn()
    {
        FileStream? held = null;
        _target.Write(@"set_V2\mine.txt", "mine");
        try
        {
            var path = await _export.ToFolderAsync(_items, _target.Root, "set_V2", new Progress(p => { if (p.Done == p.Total) held = Hold(FileShare.ReadWrite | FileShare.Delete); }));

            path.Should().Be(_target.PathOf("set_V2 (2)"));
            _target.Names("set_V2 (2)").Should().Equal("a.png", "a.txt", "b.png");
            _target.Names("set_V2").Should().Equal("mine.txt");
        }
        finally
        {
            held?.Dispose();
        }
    }

    [Fact]
    public async Task ToFolder_WhileACopyIsHeldForGood_LeavesNoFolderOfThatName_AndSaysSo()
    {
        FileStream? held = null;
        try
        {
            var export = () => _export.ToFolderAsync(_items, _target.Root, "set_V2", new Progress(p => { if (p.Done == p.Total) held = Hold(FileShare.Read); }));

            (await export.Should().ThrowAsync<DatasetFileException>()).Which.Message.Should().Contain("b.png").And.Contain("Nothing was exported").And.NotContain("1 of 2");
            Directory.Exists(_target.PathOf("set_V2")).Should().BeFalse();
        }
        finally
        {
            held?.Dispose();
        }
    }

    // Whenever it comes: it is not Studio's, neither to fill nor to take away.
    [Theory]
    [InlineData(FileShare.Read), InlineData(FileShare.ReadWrite | FileShare.Delete)]
    public async Task ToFolder_AFolderThatComesWhileACopyIsHeld_IsLeftAlone(FileShare share)
    {
        FileStream? held = null;
        Task somebody = Task.CompletedTask;
        try
        {
            await FluentActions.Awaiting(() => _export.ToFolderAsync(_items, _target.Root, "set_V2", new Progress(p =>
            {
                if (p.Done != p.Total) return;
                held = Hold(share);
                somebody = Task.Run(async () =>
                {
                    await Task.Delay(120);
                    if (!Directory.Exists(_target.PathOf("set_V2"))) _target.Write(@"set_V2\mine.txt", "mine");
                });
            }))).Should().NotThrowAsync<IOException>();
        }
        catch (DatasetFileException)
        {
            // Held for good.
        }
        finally
        {
            held?.Dispose();
        }

        await somebody;

        // Studio's folder may have come between his look and his file.
        if (File.Exists(_target.PathOf("set_V2", "mine.txt"))) _target.Names("set_V2").Where(n => n != "mine.txt" && share == FileShare.Read).Should().BeEmpty();

        // Somebody came while the folder was Studio's for a moment, before it gave up.
        else if (share == FileShare.Read) Directory.Exists(_target.PathOf("set_V2")).Should().BeFalse();
        else _target.Names("set_V2").Should().Equal("a.png", "a.txt", "b.png");
    }

    // ---------- an export that gives up (#178): file by file it takes a moment, and the folder has its name by then ----------

    /// <summary>One of the copies is held for good, and somebody does something as soon as the first picture has its place. Again until that was in time: how fast a thread is, is not what is tested.</summary>
    private async Task<T> GivesUpAsync<T>(string parent, Func<string, T> somebody, bool isNsfw = false) where T : class
    {
        var folder = Path.Combine(parent, "set_V2");
        for (var tries = 0; tries < 50; tries++)
        {
            FileStream? held = null;
            var isOver = false;
            Task<T?> his = Task.FromResult<T?>(null);
            try
            {
                await FluentActions.Awaiting(() => _export.ToFolderAsync(_items, parent, "set_V2", new Progress(p =>
                {
                    if (p.Done != p.Total) return;
                    held = Hold(FileShare.Read, parent);
                    his = Task.Factory.StartNew(() =>
                    {
                        while (!Volatile.Read(ref isOver))
                        {
                            try { if (File.Exists(Path.Combine(folder, "a.png"))) return somebody(folder); }
                            catch (Exception ex) when (AtomicFile.IsIo(ex)) { }
                        }

                        return null;
                    }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                }), isNsfw: isNsfw)).Should().ThrowAsync<DatasetFileException>().ContinueWith(t => _gaveUp = t.Result.Which.Message);
            }
            finally
            {
                Volatile.Write(ref isOver, true);
                held?.Dispose();
            }

            if (await his is { } done) return done;
            foreach (var left in Directory.GetDirectories(parent, ".export-*").Append(folder).Where(Directory.Exists)) Directory.Delete(left, recursive: true);
        }

        throw new InvalidOperationException("Nobody came in time, fifty times.");
    }

    /// <summary>What the last one that gave up has said.</summary>
    private string? _gaveUp;

    private static string Put(string folder, string name)
    {
        using (var file = new StreamWriter(new FileStream(Path.Combine(folder, name), FileMode.CreateNew))) file.Write("mine");
        return name;
    }

    // "b.png" is a picture Studio had not placed yet, "b.txt" the caption it never had.
    [Theory]
    [InlineData("mine.txt"), InlineData("b.png"), InlineData("b.txt")]
    public async Task ToFolder_WhatSomebodyPutsIntoItMeanwhile_Stays(string name)
    {
        await GivesUpAsync(_target.Root, folder => Put(folder, name));

        _target.Names("set_V2").Should().Equal(name);
        File.ReadAllText(_target.PathOf("set_V2", name)).Should().Be("mine");
    }

    [Fact]
    public async Task ToFolder_TheMarkOfAnNsfwOne_GoesToo()
    {
        var wasMarked = await GivesUpAsync(_folder.Root, folder =>
        {
            var marked = File.Exists(Path.Combine(folder, ".dataset", "config.json"));
            Put(folder, "mine.txt");
            return marked.ToString();
        }, isNsfw: true);

        wasMarked.Should().Be("True");
        Directory.GetFileSystemEntries(Path.Combine(_folder.Root, "set_V2")).Select(Path.GetFileName).Should().Equal("mine.txt");
    }

    // As a drive that is away for a moment: what has its place there is there again when it comes back.
    [Fact]
    public async Task ToFolder_WhenTheFolderIsGone_ItDoesNotSayThatNothingIsThere()
    {
        var elsewhere = Path.Combine(_folder.Root, "elsewhere");

        await GivesUpAsync(_folder.Root, folder =>
        {
            Directory.Move(folder, elsewhere);
            return elsewhere;
        }, isNsfw: true);

        _gaveUp.Should().Contain("could not be taken back").And.NotContain("Nothing was exported");
        File.Exists(Path.Combine(elsewhere, "a.png")).Should().BeTrue();
        File.Exists(Path.Combine(elsewhere, ".dataset", "config.json")).Should().BeTrue();
    }

    // Its picture has no words of its own, so these would be thrown away as old ones, or the picture be replaced.
    [Theory]
    [InlineData("b.png"), InlineData("b.txt")]
    public async Task ToFolder_WhatIsThereBeforeStudiosOwn_StopsIt(string name)
    {
        for (var tries = 0; tries < 200; tries++)
        {
            var folder = _target.PathOf("set_V2");
            FileStream? held = null;
            var isOver = false;
            var his = Task.FromResult(false);
            string? said = null;
            try
            {
                await _export.ToFolderAsync(_items, _target.Root, "set_V2", new Progress(p =>
                {
                    if (p.Done != p.Total) return;

                    // The folder cannot be renamed then, and the file all the same.
                    held = Hold(FileShare.ReadWrite | FileShare.Delete);
                    his = Task.Factory.StartNew(() =>
                    {
                        while (!Volatile.Read(ref isOver))
                        {
                            try { if (Directory.Exists(folder)) { Put(folder, name); return true; } }
                            catch (Exception ex) when (AtomicFile.IsIo(ex)) { }
                        }

                        return false;
                    }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                }));
            }
            catch (DatasetFileException ex)
            {
                said = ex.Message;
            }
            finally
            {
                Volatile.Write(ref isOver, true);
                held?.Dispose();
            }

            if (await his && said is not null)
            {
                said.Should().Contain($"{name} is there already");
                _target.Names("set_V2").Should().Equal(name);
                File.ReadAllText(_target.PathOf("set_V2", name)).Should().Be("mine");
                _bin.Taken.Should().BeEmpty();
                return;
            }

            // Too late: then Studio's own were there first.
            foreach (var left in Directory.GetDirectories(_target.Root)) Directory.Delete(left, recursive: true);
        }

        throw new InvalidOperationException("Nobody came in time.");
    }

    // SFW mode would show it.
    [Fact]
    public async Task ToFolder_TheMarkStays_AsLongAsOneOfItsPicturesDoes()
    {
        using (await GivesUpAsync(_folder.Root, folder => new FileStream(Path.Combine(folder, "a.png"), FileMode.Open, FileAccess.Read, FileShare.Read), isNsfw: true))
        {
            var folder = Path.Combine(_folder.Root, "set_V2");
            File.Exists(Path.Combine(folder, "a.png")).Should().BeTrue();
            File.Exists(Path.Combine(folder, ".dataset", "config.json")).Should().BeTrue();
        }

        _gaveUp.Should().Contain("b.png could not be put into its place").And.Contain("could not be taken back").And.NotContain("Nothing was exported");
    }

    // The copy of b.png, before it has its place.
    private FileStream Hold(FileShare share, string? parent = null) => new(Path.Combine(Directory.GetDirectories(parent ?? _target.Root, ".export-*").Single(), "b.png"), FileMode.Open, FileAccess.Read, share);

    // It would arrive as a text like any other, and be learned.
    [Theory]
    [InlineData("in the\0 middle")]
    [InlineData("\u0081\u008d")]
    public async Task ACaptionThatIsNoText_IsNamed_AndNothingIsExported(string text)
    {
        _folder.Write(@"bad\V1\a.png", "a");
        File.WriteAllBytes(_folder.PathOf("bad", "V1", "a.txt"), [.. text.Select(c => (byte)c)]);

        (await FluentActions.Awaiting(() => _export.ToFolderAsync(ItemsOf("bad"), _target.Root, "out", null)).Should().ThrowAsync<DatasetFileException>())
            .Which.Message.Should().Contain("a.txt").And.Contain("Nothing was exported");
        _target.Names().Should().BeEmpty();
    }

    // Whatever the maker of pictures throws: the window has to outlive it.
    [Fact]
    public async Task AnErrorNobodyExpected_IsASentence()
    {
        _folder.Write(@"odd\V1\a.bmp", FakePng.Odd);

        (await FluentActions.Awaiting(() => _export.ToFolderAsync(ItemsOf("odd"), _target.Root, "out", null)).Should().ThrowAsync<DatasetFileException>())
            .Which.Message.Should().StartWith("The export failed: ");
        _target.Names().Should().BeEmpty();
    }

    [Fact]
    public async Task ToToolkit_Keep_LeavesTheCaptionOfAnotherPicture()
    {
        _target.Write(@"datasets\set\b.jpg", "stays");
        _target.Write(@"datasets\set\b.txt", "caption of b.jpg");

        await _export.ToToolkitAsync(_items, _target.PathOf("datasets"), "set", emptyFirst: false, null);

        File.ReadAllText(_target.PathOf("datasets", "set", "b.txt")).Should().Be("caption of b.jpg");
    }

    [Fact]
    public async Task ToToolkit_Keep_ADroppedCaption_GoesToTheBin()
    {
        _target.Write(@"datasets\set\b.png", "old b");
        _target.Write(@"datasets\set\b.txt", "caption of the old b");

        await _export.ToToolkitAsync(_items, _target.PathOf("datasets"), "set", emptyFirst: false, null);

        _bin.ContentOf("b.txt").Should().Be("caption of the old b");
    }

    // ---------- review round 2 ----------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ToToolkit_Cancelled_LeavesWhatWasThere(bool emptyFirst)
    {
        foreach (var name in new[] { "a", "b" })
        {
            _target.Write($@"datasets\set\{name}.png", "old " + name);
            _target.Write($@"datasets\set\{name}.txt", "old words " + name);
        }

        var before = _target.Snapshot();
        using var cancel = new CancellationTokenSource();

        var export = () => _export.ToToolkitAsync(
            _items, _target.PathOf("datasets"), "set", emptyFirst, new Progress(p => { if (p.Done == p.Total) cancel.Cancel(); }), cancel.Token);

        await export.Should().ThrowAsync<OperationCanceledException>();
        _target.Snapshot().Should().Equal(before);
        _bin.Taken.Should().BeEmpty();
    }

    // The pictures until then are whole, each with its own caption, and the message says how many.
    [Fact]
    public async Task ToToolkit_Keep_AFileInUse_SaysHowFarItCame()
    {
        _target.Write(@"datasets\set\b.png", "old b");
        _target.Write(@"datasets\set\b.txt", "old words b");
        using (new FileStream(_target.PathOf("datasets", "set", "b.png"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var export = () => _export.ToToolkitAsync(_items, _target.PathOf("datasets"), "set", emptyFirst: false, null);

            (await export.Should().ThrowAsync<DatasetFileException>()).Which.Message.Should().Contain("1 of 2").And.Contain("b.png");
        }

        _target.Names("datasets").Should().Equal("set");
        File.ReadAllText(_target.PathOf("datasets", "set", "a.txt")).Should().Be("caption a");
        File.ReadAllText(_target.PathOf("datasets", "set", "b.txt")).Should().Be("old words b");
    }

    // The dataset folder can be AI-Toolkit's own: another dataset's versions are not a place for loose pictures, and not to be emptied.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ToToolkit_IntoADatasetWithVersions_IsRefused(bool emptyFirst)
    {
        _folder.Write(@"other\V1\x.png");
        var before = _folder.Snapshot();

        DatasetExport.WhyNotTo(_items, _folder.Root, "other").Should().Contain("dataset");
        var export = () => _export.ToToolkitAsync(_items, _folder.Root, "other", emptyFirst, null);

        await export.Should().ThrowAsync<DatasetFileException>();
        _folder.Snapshot().Should().Equal(before);
    }

    [Fact]
    public void FilesIn_CountsSubfoldersToo()
    {
        _target.Write(@"datasets\set\a.png");
        _target.Write(@"datasets\set\cache\a.safetensors");

        DatasetExport.FilesIn(_target.PathOf("datasets"), "set").Should().Be(2, "emptying takes them all");
    }

    // ---------- review round 3 ----------

    // What a virus scanner does with a file that was just written. Windows then refuses to rename the folder it is in.
    private FileStream? _held;

    private Progress HoldACopyAtTheEnd(FileShare share) => new(p =>
    {
        if (p.Done < p.Total) return;

        var copies = Directory.GetDirectories(_target.PathOf("datasets"), ".export-*").Single();
        _held = new FileStream(Path.Combine(copies, "b.png"), FileMode.Open, FileAccess.Read, share);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ToToolkit_ACopyThatIsBeingScanned_StillArrives(bool emptyFirst)
    {
        if (emptyFirst) _target.Write(@"datasets\set\other.png", "other");
        else _target.Folder("datasets");

        await _export.ToToolkitAsync(_items, _target.PathOf("datasets"), "set", emptyFirst, HoldACopyAtTheEnd(FileShare.ReadWrite | FileShare.Delete));

        _held!.Dispose();
        _target.Names("datasets", "set").Should().Equal("a.png", "a.txt", "b.png");
    }

    [Fact]
    public async Task ToToolkit_EmptyFirst_ThatFailsAfterwards_SaysWhereTheOldOnesAre()
    {
        _target.Write(@"datasets\set\other.png", "other");

        var export = () => _export.ToToolkitAsync(_items, _target.PathOf("datasets"), "set", emptyFirst: true, HoldACopyAtTheEnd(FileShare.Read));

        (await export.Should().ThrowAsync<DatasetFileException>()).Which.Message.Should().Contain("1 of 2").And.Contain("Recycle Bin");
        _held!.Dispose();
        File.ReadAllText(_target.PathOf("datasets", "set", "a.txt")).Should().Be("caption a");
    }

    [Fact]
    public async Task ToToolkit_Keep_ACaptionInUse_LeavesItsPictureToo()
    {
        _target.Write(@"datasets\set\a.png", "old a");
        _target.Write(@"datasets\set\a.txt", "old words a");
        using (new FileStream(_target.PathOf("datasets", "set", "a.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var export = () => _export.ToToolkitAsync(_items, _target.PathOf("datasets"), "set", emptyFirst: false, null);

            (await export.Should().ThrowAsync<DatasetFileException>()).Which.Message.Should().Contain("0 of 2");
        }

        File.ReadAllText(_target.PathOf("datasets", "set", "a.png")).Should().Be("old a");
        File.ReadAllText(_target.PathOf("datasets", "set", "a.txt")).Should().Be("old words a");
        _target.Names("datasets", "set").Should().Equal("a.png", "a.txt");
    }

    private sealed class Progress(Action<FileProgress> seen) : IProgress<FileProgress>
    {
        public void Report(FileProgress value) => seen(value);
    }
}
