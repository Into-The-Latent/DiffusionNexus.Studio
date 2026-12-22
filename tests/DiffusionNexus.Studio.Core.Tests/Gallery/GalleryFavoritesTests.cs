using System.Runtime.Versioning;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Tests.Support;
using FluentAssertions;
using Xunit;
using static DiffusionNexus.Studio.Core.Gallery.GalleryFavorites;

namespace DiffusionNexus.Studio.Core.Tests.Gallery;

/// <summary>
/// A folder's <c>.favorites.json</c> (#77): the old app's tests of <c>ImageFavoritesService</c> as far as they are about the file,
/// and where Studio is more careful with it.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class GalleryFavoritesTests : IDisposable
{
    private static readonly DateTime LongAgo = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly DatasetFolder _folder = new();

    public GalleryFavoritesTests()
    {
        foreach (var name in new[] { "a.png", "b.png", "c.png" }) _folder.Write(name);
    }

    public void Dispose() => _folder.Dispose();

    private string ListPath => _folder.PathOf(FileName);

    /// <summary>What another program wrote, long ago: a write of Studio's shows by the time.</summary>
    private void Written(string json)
    {
        _folder.Write(FileName, json);
        File.SetLastWriteTimeUtc(ListPath, LongAgo);
    }

    private IReadOnlySet<string> Star(params string[] names) => Set(_folder.Root, names, true);

    private IReadOnlySet<string> Unstar(params string[] names) => Set(_folder.Root, names, false);

    private string Words => File.ReadAllText(ListPath);

    // ---------- reading ----------

    [Fact]
    public void WithoutAFile_ThereAreNone()
    {
        Load(_folder.Root).Should().BeEquivalentTo(new { State = FileState.Missing, Names = Array.Empty<string>() });
        Load(_folder.PathOf("gone")).State.Should().Be(FileState.Missing);
    }

    [Theory]
    [InlineData("""["a.png","B.PNG"]""", new[] { "a.png", "B.PNG" })]
    [InlineData("""[]""", new string[0])]
    [InlineData("""["a.png",null,3,["b.png"],{"c.png":1},"A.png"]""", new[] { "a.png" })]
    public void AList_IsRead_WithoutWhatIsNoName(string json, string[] names)
    {
        Written(json);

        var loaded = Load(_folder.Root);

        loaded.State.Should().Be(FileState.Valid);
        loaded.Names.Should().BeEquivalentTo(names);
        names.All(n => loaded.Names.Contains(n.ToUpperInvariant()) && loaded.Names.Contains(n.ToLowerInvariant())).Should().BeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("""["a.png",""")]
    [InlineData("""{"a.png":true}""")]
    [InlineData("null")]
    [InlineData("\"a.png\"")]
    [InlineData("""["a.png","\ud800"]""")]
    public void AnythingElse_IsDamaged_AndMeansNone(string content)
    {
        Written(content);

        Load(_folder.Root).Should().BeEquivalentTo(new { State = FileState.Damaged, Names = Array.Empty<string>() });
    }

    [Fact]
    public void AFileInUse_IsUnreadable()
    {
        Written("""["a.png"]""");
        using var held = new FileStream(ListPath, FileMode.Open, FileAccess.Read, FileShare.None);

        var loaded = Load(_folder.Root);

        (loaded.State, loaded.Names.Count).Should().Be((FileState.Unreadable, 0));
        loaded.Error.Should().BeAssignableTo<IOException>();
    }

    // ---------- changing ----------

    [Fact]
    public void Stars_AreInOneFilePerFolder_ByName_Sorted()
    {
        _folder.Write(@"sub\a.png");

        Star("c.png").Should().BeEquivalentTo("c.png");
        Star("b.png", "a.png").Should().BeEquivalentTo("a.png", "b.png", "c.png");

        Load(_folder.Root).Names.Should().BeEquivalentTo("a.png", "b.png", "c.png");
        Words.ReplaceLineEndings("\n").Should().Be("[\n  \"a.png\",\n  \"b.png\",\n  \"c.png\"\n]");
        File.Exists(_folder.PathOf("sub", FileName)).Should().BeFalse();
        _folder.Names().Should().NotContain(n => n.EndsWith(".tmp"));
    }

    [Fact]
    public void TheLastStarTakenBack_DeletesTheFile()
    {
        Star("a.png", "b.png");

        Unstar("a.png").Should().BeEquivalentTo("b.png");
        Unstar("b.png").Should().BeEmpty();

        File.Exists(ListPath).Should().BeFalse();
    }

    [Fact]
    public void ANameInAnotherCase_IsTheSameEntry()
    {
        Written("""["a.png"]""");

        Star("A.PNG").Should().BeEquivalentTo("a.png");
        File.GetLastWriteTimeUtc(ListPath).Should().Be(LongAgo);

        Unstar("A.Png").Should().BeEmpty();
        File.Exists(ListPath).Should().BeFalse();
    }

    [Fact]
    public void WhatAnotherProgramChangedMeanwhile_Stays()
    {
        Star("a.png");
        Written("""["b.png"]""");

        Star("c.png").Should().BeEquivalentTo("b.png", "c.png");

        Load(_folder.Root).Names.Should().BeEquivalentTo("b.png", "c.png");
    }

    // Review round 1: listing 20,000 files takes long enough for the old app to write in between, and its star was lost.
    [Fact]
    public void WhatAnotherProgramWrites_WhileTheFolderIsListed_Stays()
    {
        Written("""["a.png"]""");

        var stars = Set(_folder.Root, ["c.png"], true, folder =>
        {
            var listed = _folder.Names();

            // A star, and one on a picture that was not there yet when the folder was listed.
            _folder.Write("new.png");
            Written("""["a.png","b.png","new.png"]""");
            return listed;
        });

        stars.Should().BeEquivalentTo("a.png", "b.png", "c.png", "new.png");
        Load(_folder.Root).Names.Should().BeEquivalentTo("a.png", "b.png", "c.png", "new.png");
    }

    // Review round 2: looking for 20,000 entries of gone files one by one took more than a second, between the read and the write.
    [Theory]
    [InlineData(16, 1)]
    [InlineData(17, 2)]
    public void ManyEntriesTheListingDoesNotHold_AreLookedForInASecondListing(int count, int listings)
    {
        string[] gone = [.. Enumerable.Range(0, count - 1).Select(i => $"gone {i}.png")];
        var listed = 0;

        var stars = Set(_folder.Root, ["c.png"], true, _ =>
        {
            var names = _folder.Names();
            if (listed++ == 0)
            {
                _folder.Write("new.png");
                Written(System.Text.Json.JsonSerializer.Serialize(gone.Append("a.png").Append("new.png")));
            }

            return names;
        });

        stars.Should().BeEquivalentTo("a.png", "c.png", "new.png");
        listed.Should().Be(listings);
    }

    // Written by hand: neither app writes one. It is no file of this folder, so it goes like that of a file that is gone.
    [Fact]
    public void AnEntryWithAPath_IsDroppedAtTheNextChange()
    {
        _folder.Write(@"sub\c.png");
        Written("""["sub\\c.png","a.png"]""");

        Star("b.png").Should().BeEquivalentTo("a.png", "b.png");
    }

    [Fact]
    public void NoChange_WritesNothing()
    {
        Written("""["b.png", "a.png"]""");

        Star("a.png").Should().BeEquivalentTo("a.png", "b.png");
        Unstar("c.png").Should().BeEquivalentTo("a.png", "b.png");

        (Words, File.GetLastWriteTimeUtc(ListPath)).Should().Be(("""["b.png", "a.png"]""", LongAgo));
        File.Delete(ListPath);
        Unstar("a.png").Should().BeEmpty();
        File.Exists(ListPath).Should().BeFalse();
    }

    // A later file of that name would be born a favorite.
    [Fact]
    public void AnEntryWhoseFileIsGone_IsDroppedAtTheNextChange()
    {
        Written("""["a.png","gone.png","b.png"]""");

        Star("c.png").Should().BeEquivalentTo("a.png", "b.png", "c.png");

        Load(_folder.Root).Names.Should().BeEquivalentTo("a.png", "b.png", "c.png");
    }

    [Fact]
    public void WhenOnlyEntriesOfGoneFilesAreLeft_TheFileGoes()
    {
        Written("""["a.png","gone.png"]""");

        Unstar("a.png").Should().BeEmpty();

        File.Exists(ListPath).Should().BeFalse();
    }

    [Fact]
    public void AStarForAFileThatIsGone_IsRefused_AndNothingIsChanged()
    {
        Written("""["a.png"]""");

        var star = () => Star("b.png", "gone.png");

        star.Should().Throw<GalleryFileException>().WithMessage("gone.png is no longer there, so it was not made a favorite.");
        Words.Should().Be("""["a.png"]""");
    }

    // ---------- what must never be lost ----------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFileInUse_IsNeverReplaced(bool favorite)
    {
        Written("""["a.png"]""");
        var before = _folder.Snapshot();
        using (new FileStream(ListPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var set = () => Set(_folder.Root, [favorite ? "b.png" : "a.png"], favorite);

            set.Should().Throw<GalleryFileException>().WithMessage("*being used by another process*").WithInnerException<IOException>();
        }

        _folder.Snapshot().Should().Equal(before);
    }

    // Readable for others, and neither to be written nor deleted: the change fails after the read.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFileThatCannotBeReplaced_StaysAsItWas(bool favorite)
    {
        Written("""["a.png"]""");
        var before = _folder.Snapshot();
        using (new FileStream(ListPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var set = () => Set(_folder.Root, [favorite ? "b.png" : "a.png"], favorite);

            set.Should().Throw<GalleryFileException>();
        }

        _folder.Snapshot().Should().Equal(before);
    }

    [Fact]
    public void ADamagedFile_IsSetAside_AtTheNextChange()
    {
        _folder.Write(FileName + ".bad", "an older one");
        Written("""["b.png",""");

        Unstar("a.png").Should().BeEmpty();
        Words.Should().Be("""["b.png",""", "nothing was changed");

        Star("a.png").Should().BeEquivalentTo("a.png");

        File.ReadAllText(ListPath + ".bad").Should().Be("""["b.png",""");
        Load(_folder.Root).Names.Should().BeEquivalentTo("a.png");
    }

    // An unplugged drive, a share that is away: every file looks gone then.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFolderThatCannotBeListed_LosesNoEntry(bool favorite)
    {
        Written("""["a.png","gone.png"]""");
        using (var denied = DeniedFolder.Create(_folder.Root))
        {
            if (denied is null) return;

            var set = () => Set(_folder.Root, ["a.png"], favorite);

            set.Should().Throw<GalleryFileException>();
        }

        (Words, File.GetLastWriteTimeUtc(ListPath)).Should().Be(("""["a.png","gone.png"]""", LongAgo));
    }

    [Fact]
    public void AFolderThatIsNotThere_IsAnError_AndIsNotMade()
    {
        var gone = _folder.PathOf("gone");

        foreach (var favorite in new[] { true, false })
        {
            var set = () => Set(gone, ["a.png"], favorite);
            set.Should().Throw<GalleryFileException>();
        }

        Directory.Exists(gone).Should().BeFalse();
    }
}
