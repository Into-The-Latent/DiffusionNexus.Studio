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
        var other = Path.Combine(_folder.Junction("link", _folder.PathOf("real")), "a.png");
        var gone = _folder.PathOf("gone.png");

        FileIdentity.IsSameFile(gone, gone.ToUpperInvariant()).Should().BeTrue();
        FileIdentity.IsSameFile(file, gone).Should().BeFalse();
        using var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
        FileIdentity.IsSameFile(file, other).Should().BeFalse();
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
