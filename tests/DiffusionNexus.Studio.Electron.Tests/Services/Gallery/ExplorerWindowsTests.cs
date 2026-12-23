using DiffusionNexus.Studio.Electron.Services.Gallery;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Gallery;

/// <summary>Which Explorer windows the Gallery opens for a selection (#79).</summary>
public class ExplorerWindowsTests
{
    [Fact]
    public void EachFolder_OpensOnce_WithItsFirstFile_InTheSelectionsOrder() =>
        ExplorerWindows.For([@"E:\g\b\2.png", @"E:\g\a\1.png", @"E:\G\B\3.png", @"E:\g\top.png", @"E:\g\a\4.png", @"E:\g\b\deep\5.png"])
            .Should().Equal(@"E:\g\b\2.png", @"E:\g\a\1.png", @"E:\g\top.png", @"E:\g\b\deep\5.png");

    [Fact]
    public void OneFile_IsOneWindow() => ExplorerWindows.For([@"E:\a.png"]).Should().Equal(@"E:\a.png");

    [Fact]
    public void NoFile_IsNoWindow() => ExplorerWindows.For([]).Should().BeEmpty();
}
