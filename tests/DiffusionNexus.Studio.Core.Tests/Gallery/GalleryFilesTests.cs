using System.Collections;
using System.Diagnostics;
using System.Runtime.Versioning;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Gallery;

/// <summary>Reading the gallery folders (#74): which files, each once, newest first, and nothing changed in them.</summary>
[SupportedOSPlatform("windows")]
public sealed class GalleryFilesTests : IDisposable
{
    private static readonly DateTime Noon = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly DatasetFolder _folder = new();
    private readonly List<string> _links = [];

    public void Dispose()
    {
        // The links first: emptying a folder through one would empty what it leads to.
        foreach (var link in _links.Where(Directory.Exists)) Directory.Delete(link);
        _folder.Dispose();
    }

    private string Gallery => _folder.Folder("gallery");

    /// <summary>A file created <paramref name="minutes"/> after noon.</summary>
    private string Write(string relative, int minutes = 0, string content = "x")
    {
        var path = _folder.Write(relative, content);
        File.SetCreationTimeUtc(path, Noon.AddMinutes(minutes));
        return path;
    }

    // mklink /J needs no elevation, unlike a symbolic link.
    private string Junction(string relative, string target)
    {
        var link = _folder.PathOf(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        using var process = Process.Start(new ProcessStartInfo("cmd.exe")
        {
            ArgumentList = { "/c", "mklink", "/J", link, target },
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        new DirectoryInfo(link).Attributes.HasFlag(FileAttributes.ReparsePoint).Should().BeTrue("the test needs the junction");
        _links.Add(link);
        return link;
    }

    private static IEnumerable<string> Paths(GalleryRead read) => read.Files.Select(f => f.Media.Path);

    [Fact]
    public void PicturesAndVideosOfAllSubFolders_AreFound_AndCounted()
    {
        var expected = new[]
        {
            Write(@"gallery\a.png"), Write(@"gallery\b\c.JPG"), Write(@"gallery\b\d\e.webp"), Write(@"gallery\b\d\f.gif"),
            Write(@"gallery\clip.mp4"), Write(@"gallery\b\clip.WebM"),
        };

        var read = GalleryFiles.Read([Gallery]);

        Paths(read).Should().BeEquivalentTo(expected);
        (read.Pictures, read.Videos).Should().Be((4, 2));
        read.NotReachable.Should().BeEmpty();
        read.FoldersNotRead.Should().Be(0);
        read.Files.Should().OnlyContain(f => f.Root == Gallery);
    }

    [Fact]
    public void OtherFiles_AreNoPictures()
    {
        Write(@"gallery\a.txt");
        Write(@"gallery\.favorites.json");
        Write(@"gallery\workflow.json");
        Write(@"gallery\png");

        GalleryFiles.Read([Gallery]).Files.Should().BeEmpty();
    }

    // ---------- the favorites files (#77) ----------

    [Fact]
    public void AFavoritesFile_IsNoted_WithItsSizeAndTime_NeverRead()
    {
        Write(@"gallery\a.png");
        var list = Write(@"gallery\.favorites.json", content: "no list at all");
        var inner = Write(@"gallery\sub\deep\.FAVORITES.json", content: "[]");
        Write(@"gallery\.thumbnails\.favorites.json");
        Write(@"gallery\sub\favorites.json");
        Directory.CreateDirectory(_folder.PathOf(@"gallery\none\.favorites.json"));
        File.SetLastWriteTimeUtc(list, Noon.AddDays(1));
        File.SetLastWriteTimeUtc(inner, Noon.AddDays(2));
        using var held = new FileStream(list, FileMode.Open, FileAccess.Read, FileShare.None);

        GalleryFiles.Read([Gallery]).FavoriteLists.Should().BeEquivalentTo(
        [
            new GalleryFavoriteList(Gallery, "no list at all".Length, Noon.AddDays(1)),
            new GalleryFavoriteList(Path.Combine(Gallery, "sub", "deep"), 2, Noon.AddDays(2))
        ]);
    }

    [Fact]
    public void AFavoritesFileBehindALink_IsNotedWhereItsFilesAreShown()
    {
        Write(@"outside\deep\a.png");
        var list = Write(@"outside\deep\.favorites.json", content: """["a.png"]""");
        File.SetLastWriteTimeUtc(list, Noon);
        var link = Junction(@"gallery\link", _folder.PathOf("outside"));

        var read = GalleryFiles.Read([Gallery]);

        Paths(read).Should().Equal(Path.Combine(link, "deep", "a.png"));
        read.FavoriteLists.Should().Equal(new GalleryFavoriteList(Path.Combine(link, "deep"), 9, Noon));
    }

    [Fact]
    public void FoldersThatOverlap_NoteAFavoritesFileOnce_WhereTheirFilesAreShown()
    {
        Write(@"gallery\inner\a.png");
        Write(@"gallery\inner\.favorites.json");
        var inner = _folder.PathOf(@"gallery\inner");
        var link = Junction("link", Gallery);

        foreach (var folders in new[] { new[] { Gallery, inner, link }, [inner, Gallery, link], [link, inner, Gallery] })
        {
            var read = GalleryFiles.Read(folders);
            read.FavoriteLists.Should().ContainSingle().Which.Folder.Should().Be(Path.GetDirectoryName(read.Files.Single().Media.Path));
        }
    }

    [Fact]
    public void AFile_IsAsOnTheDisk()
    {
        var path = Write(@"gallery\sub\Cat.png", minutes: 5, content: "meow");
        File.SetLastWriteTimeUtc(path, Noon.AddDays(3));

        var file = GalleryFiles.Read([Gallery]).Files.Should().ContainSingle().Subject;

        file.CreatedUtc.Should().Be(Noon.AddMinutes(5));
        (file.Media.Name, file.Media.Path, file.Media.IsVideo, file.Media.Length, file.Media.LastWriteUtc, file.Media.VideoPreviewPath)
            .Should().Be(("Cat.png", path, false, 4, Noon.AddDays(3), null));
        (file.CreatedUtc.Kind, file.Media.LastWriteUtc.Kind).Should().Be((DateTimeKind.Utc, DateTimeKind.Utc));
    }

    [Fact]
    public void NewestFirst_AndFilesOfOneMomentByPath()
    {
        var old = Write(@"gallery\a.png", minutes: 1);
        var second = Write(@"gallery\Z\b.png", minutes: 2);
        var first = Write(@"gallery\c\b.png", minutes: 2);
        var newest = Write(@"gallery\z.mp4", minutes: 3);

        Paths(GalleryFiles.Read([Gallery])).Should().Equal(newest, first, second, old);
    }

    [Fact]
    public void TheOldAppsPreviewFolder_IsNotSearched_AndGivesAVideoItsPreview()
    {
        var video = Write(@"gallery\clip.mp4", minutes: 1);
        var preview = Write(@"gallery\.thumbnails\clip_thumb.webp");
        Write(@"gallery\clip_thumb.webp");
        Write(@"gallery\.thumbnails\other.png");
        Write(@"gallery\.thumbnails\deeper\other.png");
        var lonely = Write(@"gallery\lonely.mp4");

        var read = GalleryFiles.Read([Gallery]);

        Paths(read).Should().Equal(video, lonely);
        read.Files.Select(f => f.Media.VideoPreviewPath).Should().Equal(preview, null);
    }

    [Fact]
    public void AnOlderPreviewBesideAVideo_IsItsPreview_AndNoPicture()
    {
        Write(@"gallery\clip.mp4");
        var preview = Write(@"gallery\clip_thumb.webp");
        Write(@"gallery\clip_thumb.jpg");

        var file = GalleryFiles.Read([Gallery]).Files.Should().ContainSingle().Subject;

        file.Media.IsVideo.Should().BeTrue();
        file.Media.VideoPreviewPath.Should().Be(preview);
    }

    [Fact]
    public void WhatAMacLeavesBesideAFile_IsSkipped()
    {
        Write(@"gallery\._cat.png");
        Write(@"gallery\__MACOSX\sub\cat.png");
        var cat = Write(@"gallery\cat.png");

        Paths(GalleryFiles.Read([Gallery])).Should().Equal(cat);
    }

    // A gallery folder may be a whole drive: what lies in its Recycle Bin is deleted.
    [Fact]
    public void AFolderOfWindowsItself_IsSkipped_AHiddenOneIsNot()
    {
        Write(@"gallery\$RECYCLE.BIN\S-1\$R123.png");
        new DirectoryInfo(_folder.PathOf(@"gallery\$RECYCLE.BIN")).Attributes |= FileAttributes.Hidden | FileAttributes.System;
        var hidden = Write(@"gallery\hidden\a.png");
        new DirectoryInfo(_folder.PathOf(@"gallery\hidden")).Attributes |= FileAttributes.Hidden;

        try
        {
            Paths(GalleryFiles.Read([Gallery])).Should().Equal(hidden);
        }
        finally
        {
            new DirectoryInfo(_folder.PathOf(@"gallery\$RECYCLE.BIN")).Attributes = FileAttributes.Directory;
        }
    }

    [Fact]
    public void FoldersThatOverlap_ListAFileOnce_UnderTheInnermost_WhateverTheirOrder()
    {
        var inner = _folder.Folder(@"gallery\inner");
        Write(@"gallery\inner\a.png", minutes: 2);
        Write(@"gallery\b.png", minutes: 1);

        GalleryFiles.Read([inner, Gallery]).Files.Select(f => (f.Media.Name, f.Root)).Should().Equal(("a.png", inner), ("b.png", Gallery));
        GalleryFiles.Read([Gallery, inner]).Files.Select(f => (f.Media.Name, f.Root)).Should().Equal(("a.png", inner), ("b.png", Gallery));
    }

    // Review round 1 of #76: with the outer folder first, "Include sub-folders" off hid what lies directly in the inner one.
    [Theory]
    [InlineData(new[] { 0, 1, 2 })]
    [InlineData(new[] { 2, 1, 0 })]
    [InlineData(new[] { 1, 2, 0 })]
    public void AFilesRoot_IsTheInnermostFolderThatHoldsIt(int[] order)
    {
        Write(@"gallery\a.png", minutes: 5);
        Write(@"gallery\portraits\b.png", minutes: 4);
        Write(@"gallery\portraits\old\best\c.png", minutes: 3);
        Write(@"gallery\portraits\older\d.png", minutes: 2);
        Write(@"gallery\portraits new\e.png", minutes: 1);
        string[] roots = [Gallery, Gallery.ToUpperInvariant().Replace('\\', '/') + "/PORTRAITS/", Path.Combine(Gallery, @"portraits\old")];

        var read = GalleryFiles.Read([.. order.Select(i => roots[i])]);

        read.Files.Select(f => (f.Media.Name, f.Root)).Should().Equal(
            ("a.png", roots[0]), ("b.png", roots[1]), ("c.png", roots[2]), ("d.png", roots[1]), ("e.png", roots[0]));
    }

    // What a link leads to is shown below the link, so the link's own place says whose file it is.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFileBehindALink_BelongsToTheFolderTheLinkLiesIn(bool isInnerFirst)
    {
        Write(@"outside\a.png", minutes: 2);
        Write(@"elsewhere\b.png", minutes: 1);
        var inner = _folder.Folder(@"gallery\inner");
        Junction(@"gallery\inner\link", _folder.PathOf("outside"));
        Junction(@"gallery\link", _folder.PathOf("elsewhere"));

        var read = GalleryFiles.Read(isInnerFirst ? [inner, Gallery] : [Gallery, inner]);

        read.Files.Select(f => (f.Media.Name, f.Root)).Should().Equal(("a.png", inner), ("b.png", Gallery));
    }

    [Fact]
    public void TheSameFolderInAnotherSpelling_ListsAFileOnce()
    {
        var path = Write(@"gallery\sub\a.png");

        var read = GalleryFiles.Read([Gallery, Gallery.ToUpperInvariant() + @"\", Gallery.Replace('\\', '/')]);

        Paths(read).Should().Equal(path);
        read.Pictures.Should().Be(1);
        Paths(GalleryFiles.Read([Gallery.Replace('\\', '/') + "/"])).Should().Equal(path);
    }

    [Fact]
    public void AFolderThatIsNotThere_IsNamed_AndTheOthersAreRead()
    {
        var path = Write(@"gallery\a.png");
        var missing = _folder.PathOf("gone") + "/";

        var read = GalleryFiles.Read([missing, Gallery]);

        read.NotReachable.Should().Equal(missing);
        Paths(read).Should().Equal(path);
    }

    [Fact]
    public void AnEntryThatIsNoFullPath_IsIgnored()
    {
        var read = GalleryFiles.Read(["", "  ", "gallery", @"\gallery", "C:gallery"]);

        read.Files.Should().BeEmpty();
        read.NotReachable.Should().BeEmpty();
    }

    [Fact]
    public void ALinkBackIntoTheGallery_IsNotFollowed()
    {
        var path = Write(@"gallery\sub\a.png");
        Write("beside.png");
        Junction(@"gallery\sub\again", Gallery);
        Junction(@"gallery\inside", _folder.PathOf(@"gallery\sub"));
        Junction(@"gallery\above", _folder.Root);

        Paths(GalleryFiles.Read([Gallery])).Should().Equal(path);
    }

    [Fact]
    public void ALinkToAFolderOutside_IsFollowedOnce()
    {
        Write(@"outside\deep\a.png");
        var outside = _folder.PathOf("outside");
        // Two links to it, and one in it that leads back to it.
        Junction(@"gallery\one", outside);
        Junction(@"gallery\two", outside);
        Junction(@"outside\deep\again", outside);

        var file = GalleryFiles.Read([Gallery]).Files.Should().ContainSingle().Subject;

        file.Root.Should().Be(Gallery);
        file.Media.Path.Should().BeOneOf(_folder.PathOf(@"gallery\one\deep\a.png"), _folder.PathOf(@"gallery\two\deep\a.png"));
    }

    // Two folders outside, one in the other: each is followed, no file is listed twice.
    [Fact]
    public void LinksToFoldersOutsideThatOverlap_ListAFileOnce()
    {
        Write(@"outside\a.png");
        Write(@"outside\deep\b.png");
        Junction(@"gallery\one", _folder.PathOf(@"outside\deep"));
        Junction(@"gallery\two", _folder.PathOf("outside"));

        GalleryFiles.Read([Gallery]).Files.Select(f => f.Media.Name).Should().BeEquivalentTo("a.png", "b.png");
    }

    [Fact]
    public void ALinkThatLeadsNowhere_IsLeftOut()
    {
        var path = Write(@"gallery\a.png");
        var target = _folder.Folder("target");
        Junction(@"gallery\broken", target);
        Directory.Delete(target);

        Paths(GalleryFiles.Read([Gallery])).Should().Equal(path);
    }

    [Fact]
    public void AGalleryFolderThatIsALink_IsReadAsUsual_AndAFileInItOnce()
    {
        Write(@"real\sub\a.png");
        var real = _folder.PathOf("real");
        var link = Junction("link", real);
        Junction(@"real\again", real);

        Paths(GalleryFiles.Read([link])).Should().Equal(Path.Combine(link, "sub", "a.png"));
        Paths(GalleryFiles.Read([real, link])).Should().Equal(Path.Combine(real, "sub", "a.png"));
    }

    [Fact]
    public void Reading_ChangesNothing()
    {
        Write(@"gallery\a.png");
        Write(@"gallery\clip.mp4");
        Write(@"gallery\.thumbnails\clip_thumb.webp");
        var before = _folder.Snapshot();

        GalleryFiles.Read([Gallery]);

        _folder.Snapshot().Should().Equal(before);
    }

    [Fact]
    public void ACancelledRead_Throws()
    {
        Write(@"gallery\a.png");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        var read = () => GalleryFiles.Read([Gallery], cancelled.Token);

        read.Should().Throw<OperationCanceledException>();
    }

    /// <summary>Its first enumeration cancels: the read has begun then, and no folder was opened yet.</summary>
    private sealed class CancelsWhenAsked(string folder, CancellationTokenSource source) : IReadOnlyList<string>
    {
        public string this[int index] => folder;

        public int Count => 1;

        public IEnumerator<string> GetEnumerator()
        {
            source.Cancel();
            yield return folder;
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void ACancelDuringTheRead_IsSeenBeforeTheNextFolder()
    {
        Write(@"gallery\a.png");
        using var cancelled = new CancellationTokenSource();

        var read = () => GalleryFiles.Read(new CancelsWhenAsked(Gallery, cancelled), cancelled.Token);

        read.Should().Throw<OperationCanceledException>();
    }

    // ---------- what cannot be read is never "empty" (review round 1) ----------

    [Fact]
    public void AGalleryFolderThatMayNotBeRead_IsNotReachable()
    {
        Write(@"locked\a.png");
        var path = Write(@"gallery\b.png");
        var locked = _folder.PathOf("locked");
        using var denied = DeniedFolder.Create(locked);
        if (denied is null) return;

        var read = GalleryFiles.Read([locked, Gallery, _folder.PathOf("gone")]);

        read.NotReachable.Should().Equal(locked, _folder.PathOf("gone"));
        read.FoldersNotRead.Should().Be(0, "it is named already");
        Paths(read).Should().Equal(path);
    }

    [Fact]
    public void ASubFolderThatMayNotBeRead_IsCounted_AndTheRestIsRead()
    {
        Write(@"gallery\locked\a.png");
        Write(@"gallery\.thumbnails\clip_thumb.webp");
        var path = Write(@"gallery\other\b.png");
        using var denied = DeniedFolder.Create(_folder.PathOf(@"gallery\locked"));
        if (denied is null) return;
        using var previews = DeniedFolder.Create(_folder.PathOf(@"gallery\.thumbnails"));

        var read = GalleryFiles.Read([Gallery]);

        read.FoldersNotRead.Should().Be(1, "the previews are no pictures of the gallery");
        read.NotReachable.Should().BeEmpty();
        Paths(read).Should().Equal(path);

        GalleryFiles.Read([Gallery, _folder.PathOf(@"gallery\other"), Gallery + "/"]).FoldersNotRead.Should().Be(1, "it is one folder, however often it is reached");
        var both = GalleryFiles.Read([Gallery, _folder.PathOf(@"gallery\locked")]);
        (both.NotReachable.Count, both.FoldersNotRead).Should().Be((1, 0), "it is named, so it is not counted too");
    }

    // Windows' usual calls read "..." as the folder above and "sub." as "sub": trying would read those twice, or in circles.
    [Fact]
    public void AFolderWhoseNameWindowsReadsAsAnother_IsCounted_NotRead()
    {
        var path = Write(@"gallery\sub\a.png");
        var odd = new[] { "...", "sub." }.Select(n => @"\\?\" + _folder.PathOf("gallery") + @"\" + n).ToList();
        odd.ForEach(o => Directory.CreateDirectory(o));
        using var forever = new CancellationTokenSource(TimeSpan.FromSeconds(20));

        try
        {
            var read = GalleryFiles.Read([Gallery], forever.Token);

            Paths(read).Should().Equal(path);
            read.FoldersNotRead.Should().Be(2);
        }
        finally
        {
            odd.ForEach(o => Directory.Delete(o));
        }
    }
}
