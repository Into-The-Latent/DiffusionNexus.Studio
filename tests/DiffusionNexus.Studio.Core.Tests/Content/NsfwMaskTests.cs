using DiffusionNexus.Studio.Core.Content;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Content;

/// <summary>
/// The one mask for an NSFW name (#65): the Downloads panel shows an NSFW entry in SFW mode as its first two letters, "…"
/// and an "NSFW" badge.
/// </summary>
public class NsfwMaskTests
{
    [Theory]
    [InlineData("Mihaila Krea", "Mi…")]
    [InlineData("   Mihaila Krea  ", "Mi…")]
    [InlineData("M", "M…")]
    [InlineData("ab", "ab…")]
    [InlineData("😀😁 Smiles", "😀😁…")]
    [InlineData("😀abc", "😀a…")]
    [InlineData("e\u0301tude", "e\u0301t…")]
    [InlineData("東京の夜", "東京…")]
    [InlineData(null, "…")]
    [InlineData("", "…")]
    [InlineData("   ", "…")]
    public void Name_IsTheFirstTwoTextElements_ThenAnEllipsis(string? name, string masked) =>
        NsfwMask.Name(name).Should().Be(masked);

    [Theory]
    [InlineData(true, ContentMode.Sfw, true)]
    [InlineData(false, ContentMode.Sfw, false)]
    [InlineData(true, ContentMode.Nsfw, false)]
    [InlineData(false, ContentMode.Nsfw, false)]
    public void Applies_OnlyToAnNsfwItemInSfwMode(bool isNsfw, ContentMode mode, bool applies) =>
        NsfwMask.Applies(isNsfw, mode).Should().Be(applies);

    [Fact]
    public void TheBadge_SaysNsfw() => NsfwMask.Badge.Should().Be("NSFW");

    [Fact]
    public void Scrub_MasksEveryNameInASentence_CaseIgnored()
    {
        var text = NsfwMask.Scrub(
            @"The download failed: the file 'X:\Loras\MIHAILA_KREA_v3.safetensors.part' of Mihaila Krea is in use.",
            "Mihaila Krea",
            "Mihaila Krea", "mihaila_krea_v3.safetensors", "mihaila_krea_v3");

        text.Should().Be(@"The download failed: the file 'X:\Loras\Mi….part' of Mi… is in use.");
    }

    [Fact]
    public void Scrub_TakesTheLongestNameFirst()
    {
        // The stem first would leave ".safetensors" behind it; the whole name first leaves nothing of it.
        NsfwMask.Scrub("Missing: secret_toy.safetensors and secret_toy_2.", "Secret Toy", "secret_toy", "secret_toy.safetensors")
            .Should().Be("Missing: Se… and Se…_2.");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("ab")]
    public void Scrub_SkipsBlankAndVeryShortNames(string? name) =>
        NsfwMask.Scrub("A sentence about the drive ab: 5 MB free.", "Mihaila", name).Should().Be("A sentence about the drive ab: 5 MB free.");

    [Fact]
    public void Scrub_OfASentenceWithoutTheNames_IsTheSentence() =>
        NsfwMask.Scrub("Civitai refused this download.", "Mihaila Krea", "Mihaila Krea", "v3").Should().Be("Civitai refused this download.");
}
