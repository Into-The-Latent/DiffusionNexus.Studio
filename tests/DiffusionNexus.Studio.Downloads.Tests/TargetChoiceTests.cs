using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests;

/// <summary>Where a download goes, as one value (#71).</summary>
public sealed class TargetChoiceTests
{
    [Fact]
    public void AsSet_HasNoFolderAndNoTicks()
    {
        var choice = TargetChoice.AsSet;

        (choice.Rule, choice.Folder, choice.ByBaseModel, choice.ByCategory).Should().Be((TargetRule.AsSet, null, false, false));
    }

    [Fact]
    public void Exactly_KeepsTheFolder()
    {
        var choice = TargetChoice.Exactly(@"X:\A");

        (choice.Rule, choice.Folder, choice.ByBaseModel, choice.ByCategory).Should().Be((TargetRule.Exactly, @"X:\A", false, false));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Exactly_ABlankFolder_Throws(string? folder)
    {
        var act = () => TargetChoice.Exactly(folder!);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Below_KeepsFolderAndTicks()
    {
        var choice = TargetChoice.Below(@"X:\A", byBaseModel: true, byCategory: false);

        (choice.Rule, choice.Folder, choice.ByBaseModel, choice.ByCategory).Should().Be((TargetRule.Below, @"X:\A", true, false));
        TargetChoice.Below(null, false, true).ByCategory.Should().BeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Below_ABlankFolder_IsTheSettingsFolder(string? folder) =>
        TargetChoice.Below(folder, true, false).Folder.Should().BeNull();

    [Fact]
    public void TwoEqualChoices_AreEqual()
    {
        var choice = TargetChoice.Below(@"X:\A", true, false);

        choice.Should().Be(TargetChoice.Below(@"X:\A", true, false));
        choice.Should().NotBe(TargetChoice.Below(@"X:\A", false, false));
        choice.Should().NotBe(TargetChoice.Exactly(@"X:\A"));
        TargetChoice.Below(@"X:\A", false, false).Should().NotBe(TargetChoice.Exactly(@"X:\A"), "a model's kind subfolder is added below, never to an exact folder");
        TargetChoice.Below(null, false, false).Should().NotBe(TargetChoice.AsSet);
    }
}
