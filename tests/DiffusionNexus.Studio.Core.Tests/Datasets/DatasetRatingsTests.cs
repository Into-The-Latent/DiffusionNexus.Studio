using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Core.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Datasets;

/// <summary>Writing ratings. The cases are the old app's (<c>ImageRatingStoreTests</c>): both apps write this file.</summary>
public sealed class DatasetRatingsTests : IDisposable
{
    private readonly DatasetFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private string Version => _folder.PathOf("set", "V1");

    private string RatingsPath => Path.Combine(Version, ".ratings.json");

    private void Media(params string[] names)
    {
        foreach (var name in names) _folder.Write($@"set\V1\{name}");
    }

    private void Old(string name, string word) => _folder.Write($@"set\V1\{name}.rating", word);

    private void Set(string name, ImageRating rating) =>
        DatasetRatings.Set(Version, new Dictionary<string, ImageRating> { [name] = rating });

    private Dictionary<string, string> InFile() =>
        JsonNode.Parse(File.ReadAllText(RatingsPath))!["ratings"]!.AsObject().ToDictionary(p => p.Key, p => p.Value!.GetValue<string>());

    private IReadOnlyList<string> OldFiles() => [.. _folder.Names("set", "V1").Where(n => n.EndsWith(".rating"))];

    [Fact]
    public void Set_WritesOneFileForTheFolder()
    {
        Media("b.png", "a.png");

        DatasetRatings.Set(Version, new Dictionary<string, ImageRating> { ["b.png"] = ImageRating.Ready, ["a.png"] = ImageRating.Trash });

        InFile().Should().Equal(new Dictionary<string, string> { ["a.png"] = "Rejected", ["b.png"] = "Approved" });
        JsonNode.Parse(File.ReadAllText(RatingsPath))!["version"]!.GetValue<int>().Should().Be(1);
        _folder.Names("set", "V1").Should().Equal(".ratings.json", "a.png", "b.png");
    }

    [Fact]
    public void Set_None_RemovesTheEntry_AndTheFileStays()
    {
        Media("a.png");
        Set("a.png", ImageRating.Ready);

        Set("A.PNG", ImageRating.None);

        InFile().Should().BeEmpty("an empty file still says that the older files no longer count");
    }

    [Fact]
    public void Set_None_WhereNothingIsRated_WritesNothing()
    {
        Media("a.png", "b.png");
        Old("b", "Approved");
        var before = _folder.Snapshot();

        Set("a.png", ImageRating.None);

        _folder.Snapshot().Should().Equal(before);
    }

    [Fact]
    public void Set_TheSameRatingAgain_WritesNothing()
    {
        Media("a.png");
        Set("a.png", ImageRating.Ready);
        var before = _folder.Snapshot();

        Set("a.png", ImageRating.Ready);

        _folder.Snapshot().Should().Equal(before);
    }

    [Fact]
    public void TheFirstChange_ConvertsTheWholeFolder()
    {
        Media("a.png", "b.png", "b.jpg", "c.png");
        Old("a", "Approved");
        Old("b", "Rejected");
        Old("c", "nonsense");
        Old("gone", "Approved");

        Set("a.png", ImageRating.Trash);

        InFile().Should().BeEquivalentTo(new Dictionary<string, string> { ["a.png"] = "Rejected", ["b.png"] = "Rejected", ["b.jpg"] = "Rejected" });
        OldFiles().Should().BeEmpty();
    }

    [Fact]
    public void Clearing_AnOldRating_ConvertsAndDoesNotComeBack()
    {
        Media("a.png");
        Old("a", "Approved");

        Set("a.png", ImageRating.None);

        InFile().Should().BeEmpty();
        OldFiles().Should().BeEmpty();
    }

    [Fact]
    public void AnOldFileThatCannotBeRead_StopsTheConversion()
    {
        Media("a.png", "b.png");
        Old("a", "Approved");
        Old("b", "Approved");
        using (new FileStream(Path.Combine(Version, "b.rating"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var set = () => Set("a.png", ImageRating.Trash);
            set.Should().Throw<DatasetFileException>();
        }

        File.Exists(RatingsPath).Should().BeFalse();
        OldFiles().Should().Equal("a.rating", "b.rating");
    }

    [Fact]
    public void ADamagedFile_IsSetAside()
    {
        Media("a.png");
        _folder.Write(@"set\V1\.ratings.json", "{ broken");

        Set("a.png", ImageRating.Ready);

        InFile().Should().ContainSingle();
        File.ReadAllText(RatingsPath + ".bad").Should().Be("{ broken");
    }

    [Theory]
    [InlineData(ImageRating.Ready)]
    [InlineData(ImageRating.None)]
    public void ALockedFile_IsNeverReplaced(ImageRating rating)
    {
        Media("a.png", "b.png");
        Set("a.png", ImageRating.Trash);
        var content = File.ReadAllText(RatingsPath);
        using (new FileStream(RatingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var set = () => Set("a.png", rating);
            set.Should().Throw<DatasetFileException>();
        }

        File.ReadAllText(RatingsPath).Should().Be(content);
        _folder.Names("set", "V1").Should().Equal(".ratings.json", "a.png", "b.png");
    }

    [Fact]
    public void EntriesOfFilesThatAreGone_AreDropped()
    {
        Media("a.png", "b.png");
        Set("a.png", ImageRating.Ready);
        File.Delete(Path.Combine(Version, "a.png"));

        Set("b.png", ImageRating.Ready);

        InFile().Keys.Should().Equal("b.png");
    }

    [Fact]
    public void AChangeByTheOtherApp_IsKept()
    {
        Media("a.png", "b.png");
        Set("a.png", ImageRating.Ready);
        _folder.Write(@"set\V1\.ratings.json", """{ "version": 1, "ratings": { "a.png": "Rejected" } }""");

        Set("b.png", ImageRating.Ready);

        InFile().Should().Equal(new Dictionary<string, string> { ["a.png"] = "Rejected", ["b.png"] = "Approved" });
    }

    [Fact]
    public void ANameThatIsNoPicture_IsIgnored()
    {
        Media("a.txt");

        Set("a.txt", ImageRating.Ready);

        File.Exists(RatingsPath).Should().BeFalse();
    }

    [Fact]
    public void Forget_DropsTheEntries()
    {
        Media("a.png", "b.png", "c.png");
        DatasetRatings.Set(Version, new Dictionary<string, ImageRating>
            { ["a.png"] = ImageRating.Ready, ["b.png"] = ImageRating.Ready, ["c.png"] = ImageRating.Trash });

        DatasetRatings.Forget(Version, ["A.png", "b.png"]);

        InFile().Keys.Should().Equal("c.png");
    }

    [Fact]
    public void Forget_InAnOldFolder_DeletesOnlyThePicturesOwnFile()
    {
        Media("b.jpg", "c.png");
        Old("a", "Approved");
        Old("b", "Approved");
        Old("c", "Approved");

        // a.png and b.png were just deleted; b.jpg still uses b.rating.
        DatasetRatings.Forget(Version, ["a.png", "b.png"]);

        OldFiles().Should().Equal("b.rating", "c.rating");
        File.Exists(RatingsPath).Should().BeFalse("deleting a picture does not convert the folder");
    }

    [Fact]
    public void Forget_WhileTheFileIsLocked_DoesNotThrow()
    {
        Media("a.png");
        Set("a.png", ImageRating.Ready);
        using var held = new FileStream(RatingsPath, FileMode.Open, FileAccess.Read, FileShare.None);

        var forget = () => DatasetRatings.Forget(Version, ["a.png"]);

        forget.Should().NotThrow("the picture is already gone, and the next change drops the entry anyway");
    }
}
