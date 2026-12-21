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
}
