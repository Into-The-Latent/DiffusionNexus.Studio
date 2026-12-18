using DiffusionNexus.Studio.Core.Settings;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Settings;

/// <summary>What may be added to a folder list (#42), and the sentence for each refusal.</summary>
public class FolderListEditTests
{
    private static readonly string[] Listed = [@"E:\AI\Loras", @"F:\Models"];

    [Fact]
    public void CanAdd_ANewFolder() => FolderListEdit.CanAdd(Listed, @"G:\More").Should().Be(FolderRefusal.None);

    [Fact]
    public void CanAdd_ToAnEmptyList() => FolderListEdit.CanAdd([], @"G:\More").Should().Be(FolderRefusal.None);

    [Fact]
    public void CanAdd_ASiblingWithTheSameStart() =>
        FolderListEdit.CanAdd(Listed, @"E:\AI\LorasOld").Should().Be(FolderRefusal.None);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void CanAdd_Blank(string? candidate) => FolderListEdit.CanAdd(Listed, candidate).Should().Be(FolderRefusal.Blank);

    [Theory]
    [InlineData(@"E:\AI\Loras")]
    [InlineData("e:/ai/loras/")]
    [InlineData(@"E:\AI\Loras\")]
    public void CanAdd_AlreadyListed_InAnotherSpelling(string candidate)
    {
        FolderListEdit.CanAdd(Listed, candidate, out var other).Should().Be(FolderRefusal.AlreadyListed);
        other.Should().Be(@"E:\AI\Loras");
    }

    [Fact]
    public void CanAdd_InsideListed()
    {
        FolderListEdit.CanAdd(Listed, @"E:\AI\Loras\SDXL", out var other).Should().Be(FolderRefusal.InsideListed);
        other.Should().Be(@"E:\AI\Loras");
    }

    [Fact]
    public void CanAdd_ContainsListed()
    {
        FolderListEdit.CanAdd(Listed, @"E:\AI", out var other).Should().Be(FolderRefusal.ContainsListed);
        other.Should().Be(@"E:\AI\Loras");
    }

    // An imported list may already hold nested entries; the same folder wins over a folder it is inside.
    [Fact]
    public void CanAdd_AlreadyListed_WinsOverInside()
    {
        FolderListEdit.CanAdd([@"E:\AI", @"E:\AI\Loras"], @"e:\ai\loras", out var other).Should().Be(FolderRefusal.AlreadyListed);
        other.Should().Be(@"E:\AI\Loras");
    }

    // Review round 1: an empty entry an older file holds is no folder; it refuses nothing (a UNC path starts with \\).
    [Theory]
    [InlineData(@"\\server\share\Loras")]
    [InlineData(@"G:\More")]
    public void CanAdd_IgnoresAnEmptyListedEntry(string candidate) =>
        FolderListEdit.CanAdd(["", "  ", @"E:\AI\Loras"], candidate).Should().Be(FolderRefusal.None);

    [Theory]
    [InlineData(FolderRefusal.None, "")]
    [InlineData(FolderRefusal.Blank, "Choose a folder.")]
    [InlineData(FolderRefusal.AlreadyListed, "This folder is already in the list.")]
    [InlineData(FolderRefusal.InsideListed, @"This folder is inside E:\AI\Loras, which is already in the list.")]
    [InlineData(FolderRefusal.ContainsListed, @"This folder contains E:\AI\Loras, which is already in the list.")]
    public void Text_IsTheSentenceForThePage(FolderRefusal refusal, string expected) =>
        FolderListEdit.Text(refusal, @"E:\AI\Loras").Should().Be(expected);
}
