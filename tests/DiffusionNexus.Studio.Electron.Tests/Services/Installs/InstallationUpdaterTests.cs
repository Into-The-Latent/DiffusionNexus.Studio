using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Core.Installations.Updating;
using DiffusionNexus.Studio.Electron.Services.Installs;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Installs;

/// <summary>An update with this PC's real git (#169), on a made-up repository in a temp folder.</summary>
public sealed class InstallationUpdaterTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("dnx updater ").FullName;
    private readonly WindowsStartedPrograms _programs = new();

    public void Dispose()
    {
        // What git keeps is read-only.
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_root, recursive: true);
    }

    private async Task Git(string folder, params string[] arguments)
    {
        var tools = new UpdateTools(_programs, "x", output: null, onStep: null);
        var answer = await tools.AskAsync(new ToolCall("git", folder, new Dictionary<string, string?>(), ["-c", "user.name=Test", "-c", "user.email=test@example.invalid", "-c", "commit.gpgsign=false", .. arguments]), CancellationToken.None);
        answer.IsGood.Should().BeTrue(answer.All);
    }

    [Fact]
    public async Task AnUpdate_BringsTheNewCode_AndTheFileHasAllOfIt()
    {
        var makers = Directory.CreateDirectory(Path.Combine(_root, "makers")).FullName;
        await Git(makers, "init", "-b", "main");
        File.WriteAllText(Path.Combine(makers, "a.txt"), "1");
        await Git(makers, "add", ".");
        await Git(makers, "commit", "-m", "one \"quoted\" \\ word");
        await Git(_root, "clone", makers, "mine");
        File.WriteAllText(Path.Combine(makers, "a.txt"), "2");
        await Git(makers, "commit", "-am", "two");

        var mine = new Installation(Guid.NewGuid().ToString("N"), "Mine", Path.Combine(_root, "mine"), InstallationKind.AiToolkit, null);
        var output = Path.Combine(_root, "out", "mine.txt");
        var sut = new InstallationUpdater(_programs);
        (await sut.LookAsync(mine, isFetched: false, CancellationToken.None)).Should().Be(new UpdateFinding("1 commit behind main."));
        List<string> steps = [];
        await FluentActions.Awaiting(() => sut.UpdateAsync(mine, null, output, steps.Add, CancellationToken.None)).Should().ThrowAsync<UpdateProblemException>().WithMessage("*no Python environment*");

        File.ReadAllText(Path.Combine(mine.Folder, "a.txt")).Should().Be("2");
        steps.Should().Equal("Fetching the newest code");
        File.ReadAllText(output).Should().Contain("=== Fetching the newest code ===").And.Contain("merge --ff-only").And.Contain("Fast-forward").And.Contain("no Python environment");
    }

    [Theory]
    [InlineData("a", "p a")]
    [InlineData("a b", "p \"a b\"")]
    [InlineData("", "p \"\"")]
    [InlineData("say \"hi\"", "p \"say \\\"hi\\\"\"")]
    [InlineData(@"C:\a b\", @"p ""C:\a b\\""")]
    [InlineData(@"C:\a\b", @"p C:\a\b")]
    [InlineData("a\\\"b", "p \"a\\\\\\\"b\"")]
    public void ACommandLine_IsTakenApartAsItWasMeant(string argument, string line) => ToolCommand.Line("p", [argument]).Should().Be(line);

    [Fact]
    public void AProgram_IsFoundInThePathAlone()
    {
        UpdateTools.Find("git").Should().EndWith(@"\git.exe");
        UpdateTools.Find("no-such-program-dnx").Should().BeNull();
        UpdateTools.Find(Path.Combine(_root, "none.exe")).Should().BeNull();
    }
}
