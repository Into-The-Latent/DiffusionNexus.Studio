using DiffusionNexus.Studio.Core.Files;
using DiffusionNexus.Studio.Core.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Files;

/// <summary>Two paths, one file or two (#80).</summary>
public sealed class FileIdentityTests : IDisposable
{
    private readonly DatasetFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void AFileBehindAJunction_IsTheSameFile()
    {
        var file = _folder.Write(@"real\a.png");
        var link = _folder.Junction("link", _folder.PathOf("real"));

        FileIdentity.IsSameFile(file, Path.Combine(link, "A.PNG")).Should().BeTrue();
        FileIdentity.Of(file).Should().NotBeNull().And.Be(FileIdentity.Of(Path.Combine(link, "a.png")));
    }

    [Fact]
    public void TwoFilesOfOneContent_AreTwo()
    {
        var (a, b) = (_folder.Write(@"x\a.png"), _folder.Write(@"y\a.png"));

        FileIdentity.IsSameFile(a, b).Should().BeFalse();
    }

    [Fact]
    public void WhatCannotBeOpened_IsTheSameOnlyByItsPath()
    {
        var file = _folder.Write(@"real\a.png");
        var gone = _folder.PathOf("gone.png");

        FileIdentity.IsSameFile(gone, gone.ToUpperInvariant()).Should().BeTrue();
        FileIdentity.IsSameFile(file, gone).Should().BeFalse();
        FileIdentity.Of(gone).Should().BeNull();
        FileIdentity.Of("").Should().BeNull();
    }

    [Fact]
    public void AFolder_IsNoFile()
    {
        var file = _folder.Write(@"real\a.png");

        FileIdentity.Of(Path.GetDirectoryName(file)!).Should().BeNull();
        FileIdentity.Of(_folder.Junction("link", _folder.PathOf("real"))).Should().BeNull();
    }

    // Review round 2: nobody may read it, and Windows says all the same which file it is.
    [Fact]
    public void AFileThatAnotherProgramHoldsForItselfAlone_IsRecognized()
    {
        var file = _folder.Write(@"real\a.png");
        var other = Path.Combine(_folder.Junction("link", _folder.PathOf("real")), "a.png");

        using var held = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        FileIdentity.IsSameFile(file, other).Should().BeTrue();
    }

    [Fact]
    public void AVeryLongPath_IsAskedToo()
    {
        var file = _folder.Write(Path.Combine([.. Enumerable.Repeat(new string('d', 60), 5), "a.png"]));
        file.Length.Should().BeGreaterThan(300);

        FileIdentity.Of(file).Should().NotBeNull();
    }

    // Whether Windows takes a long path as it is depends on a setting of the PC, so the spelling is compared.
    [Theory]
    [InlineData(@"C:\", @"\\?\C:\")]
    [InlineData(@"\\server\share\", @"\\?\UNC\server\share\")]
    [InlineData(@"\\?\C:\", @"\\?\C:\")]
    public void OnlyALongPath_GetsWindowsOwnSpelling(string root, string spelled)
    {
        var name = new string('d', 260);

        FileIdentity.ForWindows(root + name).Should().Be(spelled + name);
        FileIdentity.ForWindows(root + "a.png").Should().Be(root + "a.png");
    }

    // Whoever writes the file, as ComfyUI does, is not in the way, and has nobody in his way.
    [Fact]
    public void AFileThatIsBeingWritten_IsRecognized()
    {
        var file = _folder.Write(@"real\a.png");
        var other = Path.Combine(_folder.Junction("link", _folder.PathOf("real")), "a.png");

        using var writing = new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        FileIdentity.IsSameFile(file, other).Should().BeTrue();
    }
}
