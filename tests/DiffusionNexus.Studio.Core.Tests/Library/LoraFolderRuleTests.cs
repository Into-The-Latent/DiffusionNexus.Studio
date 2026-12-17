using DiffusionNexus.Studio.Core.Library;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Library;

/// <summary>
/// The subfolder a downloaded LoRA goes into (#42), ported with the old app's <c>LoraPathBuilderTests</c> cases for the
/// folder name, the placeholder base model, the category and the five-argument target directory.
/// </summary>
public class LoraFolderRuleTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("???")]
    public void PlaceholderBaseModelsAreDetected(string? raw) => LoraFolderRule.IsPlaceholderBaseModel(raw).Should().BeTrue();

    [Fact]
    public void RealBaseModelIsNotPlaceholder() => LoraFolderRule.IsPlaceholderBaseModel("SDXL 1.0").Should().BeFalse();

    [Fact]
    public void SanitizeReplacesInvalidCharsAndTrimsTrailingDots() =>
        LoraFolderRule.SanitizeFolderName("Pony/XL: v2.").Should().Be("Pony_XL_ v2");

    [Fact]
    public void SanitizeTrimsTrailingBlanks() => LoraFolderRule.SanitizeFolderName("Krea 2 . ").Should().Be("Krea 2");

    [Fact]
    public void SanitizeOfOnlyInvalidCharsYieldsUnderscore() => LoraFolderRule.SanitizeFolderName("..").Should().Be("_");

    [Fact]
    public void BaseModelOnlyStructureOmitsCategory() =>
        LoraFolderRule.TargetDirectory(@"E:\Loras", "SDXL 1.0", "Character", byBaseModel: true, byCategory: false)
            .Should().Be(@"E:\Loras\SDXL 1.0");

    [Fact]
    public void CategoryStructureAppendsCategoryFolder() =>
        LoraFolderRule.TargetDirectory(@"E:\Loras", "SDXL 1.0", "Character", byBaseModel: true, byCategory: true)
            .Should().Be(@"E:\Loras\SDXL 1.0\Character");

    [Fact]
    public void PlaceholderBaseModelMapsToUnknownFolder() =>
        LoraFolderRule.TargetDirectory(@"E:\Loras", "???", "Style", byBaseModel: true, byCategory: true)
            .Should().Be(@"E:\Loras\Unknown\Style");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Unknown")]
    [InlineData("unknown")]
    public void UnresolvedCategoryOmitsTheSegment(string? category) =>
        LoraFolderRule.TargetDirectory(@"E:\Loras", "SDXL 1.0", category, byBaseModel: true, byCategory: true)
            .Should().Be(@"E:\Loras\SDXL 1.0");

    [Fact]
    public void UnresolvedCategoryStillKeepsTheUnknownBaseModelFolder() =>
        LoraFolderRule.TargetDirectory(@"E:\Loras", null, "Unknown", byBaseModel: true, byCategory: true)
            .Should().Be(@"E:\Loras\Unknown");

    [Theory]
    [InlineData(null, true)]
    [InlineData("  ", true)]
    [InlineData("Unknown", true)]
    [InlineData("Character", false)]
    public void IsUnresolvedCategoryDetectsTheNoSegmentCases(string? category, bool expected) =>
        LoraFolderRule.IsUnresolvedCategory(category).Should().Be(expected);

    [Fact]
    public void WithoutBaseModelSegment_SkipsUnknownToo() =>
        LoraFolderRule.TargetDirectory(@"C:\root", null, "Style", byBaseModel: false, byCategory: true)
            .Should().Be(@"C:\root\Style");

    [Fact]
    public void DownloadShape_SanitizesTheSegments() =>
        LoraFolderRule.TargetDirectory(@"C:\root", "SD 3.5?", "Chara<cter", byBaseModel: true, byCategory: true)
            .Should().Be(@"C:\root\SD 3.5_\Chara_cter");

    [Fact]
    public void BothOff_IsTheRoot() =>
        LoraFolderRule.TargetDirectory(@"C:\root", "Krea 2", "Style", byBaseModel: false, byCategory: false)
            .Should().Be(@"C:\root");
}
