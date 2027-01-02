using DiffusionNexus.Studio.Core.Installations;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Installations;

/// <summary>Which version an installation is, read from git's own files (#168).</summary>
public sealed class GitVersionTests : IDisposable
{
    private const string One = "1111111aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", Two = "2222222bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    private readonly string _root = Directory.CreateTempSubdirectory("dnx-git-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Write(string path, string text)
    {
        var file = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private string? Version => GitVersion.Of(_root, InstallationKind.ComfyUi);

    [Fact]
    public void ABranch_IsSaidWithItsCommit()
    {
        Write(@".git\HEAD", "ref: refs/heads/main\n");
        Write(@".git\refs\heads\main", One + "\n");
        Version.Should().Be("main @ 1111111");
    }

    [Fact]
    public void ABranchThatGitHasPacked_IsFoundToo()
    {
        Write(@".git\HEAD", "ref: refs/heads/feature/x\n");
        Write(@".git\packed-refs", $"# pack-refs with: peeled fully-peeled sorted \n{Two} refs/heads/main\n{One} refs/heads/feature/x\n");
        Version.Should().Be("feature/x @ 1111111");
    }

    [Fact]
    public void ACommitWithATag_IsCalledByIt()
    {
        Write(@".git\HEAD", One + "\n");
        Write(@".git\refs\tags\v0.49.3", Two + "\n");
        Write(@".git\refs\tags\v0.50.0", One + "\n");
        Version.Should().Be("v0.50.0");
    }

    // The line after an annotated tag names the commit it is about. One that git has not packed is in an object nobody reads here: then the branch is said.
    [Fact]
    public void APackedTag_CountsByTheCommitItIsAbout()
    {
        Write(@".git\HEAD", "ref: refs/heads/master\n");
        Write(@".git\packed-refs", $"{One} refs/heads/master\n{Two} refs/tags/v1.9.0\n{Two} refs/tags/v1.10.0\n^{One}\n");
        Version.Should().Be("v1.10.0");
    }

    [Fact]
    public void OfSeveralTags_TheHighestVersionIsSaid()
    {
        Write(@".git\HEAD", One);
        foreach (var tag in new[] { "latest", "v0.9.2", "v0.10.0" }) Write(@".git\refs\tags\" + tag, One);
        Version.Should().Be("v0.10.0");
    }

    [Fact]
    public void ACommitWithoutAName_IsSaidShort()
    {
        Write(@".git\HEAD", One);
        Version.Should().Be("1111111");
    }

    [Theory]
    [InlineData("ComfyUI")]
    [InlineData("ai-toolkit")]
    public void AProgramInAFolderOfItsPackage_IsFound(string below)
    {
        if (below == "ai-toolkit")
        {
            Write(@"ai-toolkit\run.py", "");
            Directory.CreateDirectory(Path.Combine(_root, below, "toolkit"));
        }

        Write(below + @"\.git\HEAD", One);
        Version.Should().Be("1111111");
    }

    // The one-click packages: "webui" beside "system", "Fooocus" beside "python_embeded".
    [Theory]
    [InlineData("webui", "https://github.com/lllyasviel/stable-diffusion-webui-forge.git")]
    [InlineData("Fooocus", "https://github.com/lllyasviel/Fooocus")]
    public void AProgramThatIsKnownByItsRepository_IsFoundInItsPackage(string below, string address)
    {
        Write(below + @"\.git\config", $"[remote \"origin\"]\n\turl = {address}\n");
        Write(below + @"\.git\HEAD", One);
        Directory.CreateDirectory(Path.Combine(_root, "system"));
        Version.Should().Be("1111111");
    }

    [Theory]
    [InlineData("v2.0.0-RC", "v2.0.0", "v2.0.0")]
    [InlineData("0.9.5-Beta", "0.9.4", "0.9.5-Beta")]
    [InlineData("latest", "previous", "1111111")]
    public void OfTwoTags_TheReleaseIsSaid_AndNoneThatIsNoVersion(string one, string other, string said)
    {
        Write(@".git\HEAD", One);
        foreach (var tag in new[] { one, other }) Write(@".git\refs\tags\" + tag, One);
        Version.Should().Be(said);
    }

    // Its branches and tags are in the folder of the one it belongs to.
    [Fact]
    public void AWorktree_IsReadWithTheGitItBelongsTo()
    {
        Write(".git", "gitdir: main/.git/worktrees/mine\n");
        Write(@"main\.git\worktrees\mine\HEAD", "ref: refs/heads/mine\n");
        Write(@"main\.git\worktrees\mine\commondir", "../..\n");
        Write(@"main\.git\refs\heads\mine", One);
        Version.Should().Be("mine @ 1111111");

        Write(@"main\.git\refs\tags\v1.2.0", One);
        Version.Should().Be("v1.2.0");
    }

    // A submodule has a file there.
    [Fact]
    public void AGitFolderElsewhere_IsFollowed()
    {
        Write(".git", "gitdir: there/git\n");
        Write(@"there\git\HEAD", One);
        Version.Should().Be("1111111");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ref: refs/heads/main")]
    [InlineData("ref: ../../../secret")]
    [InlineData("<b>no commit</b>")]
    public void WhatCannotBeTold_IsNotSaid(string? head)
    {
        if (head is not null) Write(@".git\HEAD", head);
        Version.Should().BeNull();
    }

    // One folder for all AI programs.
    [Theory]
    [InlineData(InstallationKind.AiToolkit, "1111111")]
    [InlineData(InstallationKind.ComfyUi, "2222222")]
    public void OfSeveralProgramsInOneFolder_ItIsThatOfItsKind(InstallationKind kind, string version)
    {
        Write(@"ai-toolkit\run.py", "");
        Write(@"ai-toolkit\toolkit\x", "");
        Write(@"ai-toolkit\.git\HEAD", One);
        Write(@"ComfyUI\.git\HEAD", Two);
        GitVersion.Of(_root, kind).Should().Be(version);
    }

    // Review round 3.
    [Theory]
    [InlineData(InstallationKind.Forge)]
    [InlineData(InstallationKind.Other)]
    public void TheVersionOfAnotherProgram_IsNotItsOwn(InstallationKind kind)
    {
        Write(@"webui\webui.py", "");
        Write(@"webui\modules_forge\x", "");
        Write(@"ComfyUI\comfy\x", "");
        Write(@"ComfyUI\.git\HEAD", Two);
        GitVersion.Of(_root, kind).Should().BeNull();
    }

    [Fact]
    public void AFolderThatIsNotThere_HasNone() => GitVersion.Of(Path.Combine(_root, "gone"), InstallationKind.ComfyUi).Should().BeNull();
}
