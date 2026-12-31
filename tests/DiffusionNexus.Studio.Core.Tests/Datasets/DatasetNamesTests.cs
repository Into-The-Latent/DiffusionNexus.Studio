using DiffusionNexus.Studio.Core.Datasets;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Datasets;

/// <summary>Which names a dataset, or its folder in AI-Toolkit, may have.</summary>
public class DatasetNamesTests
{
    [Theory]
    [InlineData("My dataset")]
    [InlineData("100% #1 & more")]
    [InlineData("Käthe (v2) [final]")]
    [InlineData("a.b")]
    [InlineData("console")]
    public void WhyNot_AUsableName_IsNull(string name) => DatasetNames.WhyNot(name, ["other"]).Should().BeNull();

    [Theory]
    [InlineData("")]
    [InlineData("x")]
    [InlineData("a/b")]
    [InlineData(@"a\b")]
    [InlineData("a:b")]
    [InlineData("what?")]
    [InlineData("CON")]
    [InlineData("con.txt")]
    [InlineData("Lpt1")]
    [InlineData("name.")]
    [InlineData("name ")]
    [InlineData(" name")]
    [InlineData(".hidden")]
    [InlineData("..")]
    [InlineData("tab\there")]
    public void WhyNot_ANameWindowsOrStudioCannotUse_SaysWhy(string name) => DatasetNames.WhyNot(name, []).Should().NotBeNullOrEmpty();

    [Fact]
    public void WhyNot_ATakenName_InAnyCase() => DatasetNames.WhyNot("ALPHA", ["alpha"]).Should().Contain("already");

    [Theory]
    [InlineData("Robot", @"D:\pics\Robot")]
    [InlineData("Robot", @"D:\pics\Robot\")]
    [InlineData("Robot v1.5", @"D:\pics\Robot v1.5")]
    [InlineData("Robot", @"D:\pics\Robot.ZIP")]
    [InlineData("alpha 3", @"D:\pics\alpha")]
    [InlineData("", @"D:\pics\alpha.png")]
    [InlineData("", @"D:\pics\alpha.txt")]
    [InlineData("Hero", @"D:\sets\Hero\V1")]
    [InlineData("Hero", @"D:\sets\Hero\v12\")]
    [InlineData("V1a", @"D:\sets\Hero\V1a")]
    [InlineData("V1", @"D:\V1")]
    [InlineData("", @"D:\pics\one", @"D:\pics\two")]
    [InlineData("", @"D:\")]
    [InlineData("", @"D:\pics\.hidden")]
    [InlineData("", @"D:\pics\x")]
    [InlineData("")]
    public void Proposed_IsTheNameOfTheOneFolderOrZipFile_MadeFree(string expected, params string[] paths) =>
        DatasetNames.Proposed(paths, ["Alpha", "alpha 2"]).Should().Be(expected);

    [Theory]
    [InlineData(150, 100)]
    [InlineData(99, 99)]
    public void Proposed_NeverTooLong(int length, int expected)
    {
        var name = new string('a', length);

        DatasetNames.Proposed([@"D:\" + name], []).Should().HaveLength(expected);
        var free = DatasetNames.Proposed([@"D:\" + name], [name[..expected]]);
        DatasetNames.WhyNot(free, [name[..expected]]).Should().BeNull();
    }

    [Fact]
    public void WhyNot_AVeryLongName() => DatasetNames.WhyNot(new string('a', 101), []).Should().NotBeNullOrEmpty();
}
