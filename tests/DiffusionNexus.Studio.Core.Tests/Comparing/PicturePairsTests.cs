using DiffusionNexus.Studio.Core.Comparing;
using DiffusionNexus.Studio.Core.Datasets;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Comparing;

/// <summary>Which two pictures belong together (#113). Names only: "a.png b.png" is a list of files, "x.png>y.png" a pair.</summary>
public class PicturePairsTests
{
    private static readonly DateTime Noon = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private static DatasetMedia Media(string folder, string name, int minutes = 0) =>
        new(name, $@"X:\{folder}\{name}", IsVideo: false, 1, Noon.AddMinutes(minutes), null);

    // Split at the comma: names may hold spaces.
    private static IReadOnlyList<DatasetMedia> Files(string folder, string names) =>
        [.. names.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(n => Media(folder, n))];

    private static string Text(IEnumerable<PicturePair> pairs) => string.Join(",", pairs.Select(p => $"{p.Before.Name}>{p.After.Name}"));

    private static string Text(IEnumerable<DatasetMedia> media) => string.Join(",", media.Select(m => m.Name));

    private static PairResult Between(string before, string after) => PicturePairs.Between(Files("before", before), Files("after", after));

    private static PairResult Within(string names) => PicturePairs.Within(Files("one", names));

    [Fact]
    public void Between_TheSameName_IsAPair_WhateverItsCaseAndExtension()
    {
        var result = Between("A.png,b.jpg", "a.PNG,b.webp,c.png");

        Text(result.Pairs).Should().Be("A.png>a.PNG,b.jpg>b.webp");
        result.UnpairedBefore.Should().BeEmpty();
        Text(result.UnpairedAfter).Should().Be("c.png");
    }

    [Theory]
    [InlineData("x_upscaled")]
    [InlineData("x_upscale")]
    [InlineData("x-upscale2")]
    [InlineData("x_edited_001")]
    [InlineData("x edited")]
    [InlineData("x_edit")]
    [InlineData("x_edit 12")]
    [InlineData("X_Upscaled_3")]
    public void Between_AResultsName_BelongsToItsOriginal(string result) =>
        Text(Between("x.png", result + ".png").Pairs).Should().Be($"x.png>{result}.png");

    [Theory]
    [InlineData("x_2")]
    [InlineData("x (3)")]
    [InlineData("x_final")]
    [InlineData("xupscaled")]
    [InlineData("x_upscaledfoo")]
    [InlineData("x_editor")]
    [InlineData("_upscaled")]
    public void Between_AnyOtherName_IsNoPair(string name)
    {
        var result = Between("x.png", name + ".png");

        result.Pairs.Should().BeEmpty();
        Text(result.UnpairedBefore).Should().Be("x.png");
        Text(result.UnpairedAfter).Should().Be(name + ".png");
    }

    [Fact]
    public void Between_TheDirectionDoesNotMatter()
    {
        var result = Between("x_upscaled.png", "x.png");

        Text(result.Pairs).Should().Be("x_upscaled.png>x.png");
        result.UnpairedBefore.Should().BeEmpty();
        result.UnpairedAfter.Should().BeEmpty();
    }

    [Fact]
    public void Between_AChain_TakesTheNearestThatExists()
    {
        var result = Between("x.png,x_edited_001.png", "x_edited_001_upscaled.png");

        Text(result.Pairs).Should().Be("x_edited_001.png>x_edited_001_upscaled.png");
        Text(result.UnpairedBefore).Should().Be("x.png");
        Text(Between("x.png", "x_edited_001_upscaled.png").Pairs).Should().Be("x.png>x_edited_001_upscaled.png");
    }

    [Fact]
    public void Between_SeveralResults_GiveOnePairEach()
    {
        Text(Between("x.png", "x_edited_001.png,x_edited_002.png").Pairs).Should().Be("x.png>x_edited_001.png,x.png>x_edited_002.png");
        Text(Between("x_edited_001.png,x_edited_002.png", "x.png").Pairs).Should().Be("x_edited_001.png>x.png,x_edited_002.png>x.png");
        Text(Between("x.png", "x.png,x_upscaled.png").Pairs).Should().Be("x.png>x.png,x.png>x_upscaled.png");
    }

    [Fact]
    public void Between_AResultThatHasItsOwnName_IsNotAlsoPairedWithTheOriginal() =>
        Text(Between("x.png,x_edited.png", "x.png,x_edited.png").Pairs).Should().Be("x.png>x.png,x_edited.png>x_edited.png");

    [Fact]
    public void Between_OfOneName_TheSameExtensionWins_ElseTheFirst()
    {
        var result = Between("x.jpg,x.png", "x.png");

        Text(result.Pairs).Should().Be("x.png>x.png");
        Text(result.UnpairedBefore).Should().Be("x.jpg");
        Text(Between("x.jpg,x.png", "x.webp").Pairs).Should().Be("x.jpg>x.webp");
        Text(Between("x.jpg,x.png", "x_upscaled.png").Pairs).Should().Be("x.png>x_upscaled.png");
    }

    // The same folder chosen as a dataset's version and as a folder (the plan's Review Focus 5).
    [Fact]
    public void Between_AFileIsNeverItsOwnPartner()
    {
        var same = Files("one", "castle.png,castle_upscaled.png,forest.png");
        var asWell = same.Select(m => m with { Path = m.Path.ToUpperInvariant() }).ToList();

        var result = PicturePairs.Between(same, asWell);

        Text(result.Pairs).Should().Be("castle.png>castle_upscaled.png");
        Text(result.UnpairedBefore).Should().Be("forest.png");
        Text(result.UnpairedAfter).Should().Be("forest.png");
    }

    [Fact]
    public void Within_OnlyResultsBelongTogether_AndUnpairedIsOneList()
    {
        var result = Within("castle.png,castle_upscaled.png,forest.png,harbour.png,harbour_edited_001.png,harbour_edited_001_upscaled.png");

        Text(result.Pairs).Should().Be("castle.png>castle_upscaled.png,harbour.png>harbour_edited_001.png,harbour_edited_001.png>harbour_edited_001_upscaled.png");
        Text(result.UnpairedBefore).Should().Be("forest.png");
        result.UnpairedAfter.Should().BeSameAs(result.UnpairedBefore);
    }

    [Fact]
    public void Within_TheSameNameTwice_IsNoPair() => Within("x.jpg,x.png").Pairs.Should().BeEmpty();

    [Fact]
    public void Pairs_AreInTheOrderOfTheirNames() =>
        Text(Between("c.png,a_upscaled.png,b.png", "b.png,c.png,a.png").Pairs).Should().Be("a_upscaled.png>a.png,b.png>b.png,c.png>c.png");

    [Fact]
    public void OfTwo_TheResultIsAfter_WhicheverComesFirst()
    {
        var (original, result) = (Media("a", "x.png", minutes: 9), Media("b", "x_edited_001.png"));

        PicturePairs.OfTwo(original, result).Should().Be(new PicturePair(original, result));
        PicturePairs.OfTwo(result, original).Should().Be(new PicturePair(original, result));
    }

    [Fact]
    public void OfTwo_Strangers_TheOlderIsBefore_ElseTheFirst()
    {
        var (older, newer) = (Media("a", "one.png"), Media("a", "two.png", minutes: 5));

        PicturePairs.OfTwo(newer, older).Should().Be(new PicturePair(older, newer));
        PicturePairs.OfTwo(older, newer).Should().Be(new PicturePair(older, newer));
        var twin = Media("a", "three.png");
        PicturePairs.OfTwo(twin, older).Should().Be(new PicturePair(twin, older));
    }

    [Fact]
    public void Between_ManyFiles_AllFindTheirPartner()
    {
        var names = string.Join(",", Enumerable.Range(1, 2000).Select(i => $"img_{i:0000}.png"));

        Between(names, names).Pairs.Should().HaveCount(2000).And.OnlyContain(p => p.Before.Name == p.After.Name);
    }
}
