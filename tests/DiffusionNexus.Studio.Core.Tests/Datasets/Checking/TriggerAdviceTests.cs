using DiffusionNexus.Studio.Core.Datasets.Checking;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Datasets.Checking;

/// <summary>What speaks against a trigger word (#201). It is a hint and refuses nothing, so a word that is fine must not get one.</summary>
public class TriggerAdviceTests
{
    [Theory]
    [InlineData("woman")]
    [InlineData(" Woman ")]
    [InlineData("a dog")]
    [InlineData("1girl")]
    [InlineData("style")]
    [InlineData("the red car")]
    [InlineData("my_woman")]
    [InlineData("anime-style")]
    [InlineData("woman.")]
    [InlineData("1 girl")]
    public void AnEverydayWord_IsKnownToTheModel(string word) => TriggerAdvice.Of(word).Should().Be(TriggerDoubt.KnownWord);

    [Theory]
    [InlineData("xq7zk9w")]
    [InlineData("a8f3kd92")]
    [InlineData("xkcdqwz")]
    public void ALongRandomString_IsNoBetter(string word) => TriggerAdvice.Of(word).Should().Be(TriggerDoubt.Random);

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("Lena Varo")]
    [InlineData("lenavaro")]
    [InlineData("ohwx")]
    [InlineData("ohwx woman")]
    [InlineData("mychar01")]
    [InlineData("ink harbour style")]
    [InlineData("Hirschsprung")]
    [InlineData("strengths")]
    [InlineData("R2-D2")]
    [InlineData("小林")]
    // Names are written in capitals, or with digits for letters.
    [InlineData("Porsche911GT3RS")]
    [InlineData("BMWM3E46GTR")]
    [InlineData("NieR2B9S")]
    [InlineData("R2D2C3PO")]
    [InlineData("Borschtsch")]
    [InlineData("j3nn1f3r")]
    [InlineData("l3n4v4r0")]
    public void AnythingElse_IsFine(string? word) => TriggerAdvice.Of(word).Should().Be(TriggerDoubt.None);
}
