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

    [Fact]
    public void WhyNot_AVeryLongName() => DatasetNames.WhyNot(new string('a', 101), []).Should().NotBeNullOrEmpty();
}
