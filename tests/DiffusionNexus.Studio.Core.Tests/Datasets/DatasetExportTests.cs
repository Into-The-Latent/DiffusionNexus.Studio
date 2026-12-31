using System.IO.Compression;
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
        _export = new DatasetExport(_bin);
        _folder.Write(@"set\V2\a.png", "a");
        _folder.Write(@"set\V2\a.txt", "caption a");
        _folder.Write(@"set\V2\b.png", "b");
        _folder.Write(@"set\V2\b.txt", "");
        _folder.Write(@"set\V2\.ratings.json", """{ "version": 1, "ratings": {} }""");
        _folder.Write(@"set\V2\.studio-check.json", "{}");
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
