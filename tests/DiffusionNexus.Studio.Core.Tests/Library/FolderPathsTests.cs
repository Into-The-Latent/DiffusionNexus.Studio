using DiffusionNexus.Studio.Core.Library;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Library;

/// <summary>Comparing folder paths the way a user means them (#42): the same folder, a folder inside another.</summary>
public class FolderPathsTests
{
    [Theory]
    [InlineData(@"E:\AI\Loras\", "e:/ai/loras")]
    [InlineData(@"E:\AI\Loras", @"E:\AI\Loras")]
    [InlineData(@"E:\AI\Loras", @"e:\ai\LORAS\")]
    [InlineData(@"E:\", "e:")]
    [InlineData(@"\\server\share\Loras", "//SERVER/share/loras/")]
    public void Same_IgnoresCase_SlashKind_AndATrailingSeparator(string a, string b)
    {
        FolderPaths.Same(a, b).Should().BeTrue();
        FolderPaths.Same(b, a).Should().BeTrue();
    }

    [Theory]
    [InlineData(@"E:\AI\Loras", @"E:\AI\Loras2")]
    [InlineData(@"E:\AI\Loras", @"E:\AI")]
    [InlineData(@"E:\AI\Loras", @"F:\AI\Loras")]
    public void Same_DifferentFolders_AreNot(string a, string b) => FolderPaths.Same(a, b).Should().BeFalse();

    [Theory]
    [InlineData(@"D:\Models\Loras", @"D:\Models", true)]
    [InlineData(@"d:/models/loras/sdxl", @"D:\Models\", true)]
    [InlineData(@"D:\ModelsOld", @"D:\Models", false)]
    [InlineData(@"D:\ModelsOld\Loras", @"D:\Models", false)]
    [InlineData(@"D:\Models", @"D:\Models\Loras", false)]
    [InlineData(@"E:\Models\Loras", @"D:\Models", false)]
    public void IsInside_WholeSegmentsOnly(string path, string folder, bool expected) =>
        FolderPaths.IsInside(path, folder).Should().Be(expected);

    [Theory]
    [InlineData(@"D:\Models", @"D:\Models")]
    [InlineData(@"D:\Models\", "d:/models")]
    [InlineData(@"E:\", @"E:\")]
    public void IsInside_AFolderIsNotInsideItself(string path, string folder) =>
        FolderPaths.IsInside(path, folder).Should().BeFalse();

    [Theory]
    [InlineData(@"E:\x", @"E:\")]
    [InlineData(@"E:\x\y", "E:")]
    [InlineData("e:/x", @"E:\")]
    public void IsInside_ADriveRoot(string path, string folder) => FolderPaths.IsInside(path, folder).Should().BeTrue();

    [Fact]
    public void IsInside_ADriveRootIsNotInsideAnotherDrive() => FolderPaths.IsInside(@"F:\x", @"E:\").Should().BeFalse();
}
