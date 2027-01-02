using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Core.Installations.Updating;
using DiffusionNexus.Studio.Electron.Services.Installs;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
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

        // Whatever it is asked, it has nothing to read and ends: packages that come without a fault.
        var scripts = Directory.CreateDirectory(Path.Combine(mine.Folder, "venv", "Scripts")).FullName;
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), Path.Combine(scripts, "python.exe"));
        var sut = new InstallationUpdater(_programs);
        (await sut.LookAsync(mine, isFetched: false, CancellationToken.None)).Should().Be(new UpdateFinding("1 commit behind main."));
        List<string> steps = [];
        (await sut.UpdateAsync(mine, null, output, steps.Add, CancellationToken.None)).Should().StartWith("It is up to date now: main @ ");

        File.ReadAllText(Path.Combine(mine.Folder, "a.txt")).Should().Be("2");
        steps.Should().StartWith("Fetching the newest code");
        File.ReadAllText(output).Should().Contain("=== Fetching the newest code ===").And.Contain("merge --ff-only").And.Contain("Fast-forward").And.Contain("It is up to date now");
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

        // Windows itself would take this one first.
        var here = Path.Combine(Environment.CurrentDirectory, "dnx-planted.exe");
        File.WriteAllText(here, "");
        try { UpdateTools.Find("dnx-planted", ".;relative").Should().BeNull(); }
        finally { File.Delete(here); }

        // One whose setup has run while Studio was open.
        var usual = Directory.CreateDirectory(Path.Combine(_root, "usual")).FullName;
        File.WriteAllText(Path.Combine(usual, "git.exe"), "");
        UpdateTools.Find("git", "", [usual]).Should().Be(Path.Combine(usual, "git.exe"));
    }

    // It is called between steps that have to be finished or taken back.
    [Fact]
    public async Task AFileThatCannotBeWritten_EndsNoStep()
    {
        var output = Path.Combine(_root, "held.txt");
        await using (new FileStream(output, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            FluentActions.Invoking(() => new UpdateTools(_programs, "x", output, onStep: null).Tell("words")).Should().NotThrow();
        }
    }

    [Fact]
    public async Task WhatAnInstallationAsksGitFor_FindsGit()
    {
        var work = Directory.CreateDirectory(Path.Combine(_root, "work")).FullName;
        var variables = new Dictionary<string, string?> { ["PATH"] = Environment.SystemDirectory };
        var answer = await new UpdateTools(_programs, "x", output: null, onStep: null).AskAsync(new ToolCall(Path.Combine(Environment.SystemDirectory, "cmd.exe"), work, variables, ["/d", "/c", "git", "--version"]), CancellationToken.None);
        answer.Output.Should().StartWith("git version");
    }

    // The console shows the file: who has closed the card's sentence still finds the reason at its end.
    [Fact]
    public async Task WhyItFailed_IsTheEndOfTheFile()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "no repository")).FullName;
        var output = Path.Combine(_root, "out", "x.txt");
        var failed = await FluentActions.Awaiting(() => new InstallationUpdater(_programs).UpdateAsync(new Installation("x", "X", folder, InstallationKind.ComfyUi, null), null, output, _ => { }, CancellationToken.None))
            .Should().ThrowAsync<UpdateProblemException>();
        File.ReadAllText(output).TrimEnd().Should().EndWith(failed.Which.Message);
    }

    [Fact]
    public async Task ACallThatIsStopped_EndsItsProgram()
    {
        var mark = Path.Combine(_root, "work", "mark.txt");
        using var stop = new CancellationTokenSource();
        var asked = Ask("echo x>mark.txt&ping -n 150 127.0.0.1>nul", stop.Token);
        await Wait.Until(() => File.Exists(mark), "the program");
        await stop.CancelAsync();
        await FluentActions.Awaiting(() => asked.WaitAsync(PatientWaits.Guard)).Should().ThrowAsync<OperationCanceledException>();

        // A program's own folder cannot be renamed while it is at work in it.
        await Wait.Until(() => CanBeRenamed(Path.Combine(_root, "work")), "its end");
    }

    // With Studio's own, a Python or a Node of the installation would do something else than in the user's hands.
    [Fact]
    public async Task ACall_GetsNoVariableOfStudiosOwn()
    {
        const string Own = "ELECTRON_DNX_TEST";
        WindowsStartedPrograms.IsStudiosOwn(Own).Should().BeTrue();
        var before = Environment.GetEnvironmentVariable(Own);
        Environment.SetEnvironmentVariable(Own, "1");
        try
        {
            (await Ask("set", CancellationToken.None)).Output.Should().NotContain(Own).And.Contain("PATH", "the others are there");
        }
        finally
        {
            Environment.SetEnvironmentVariable(Own, before);
        }
    }

    private Task<ToolAnswer> Ask(string line, CancellationToken stop) => new UpdateTools(_programs, "x", output: null, onStep: null).AskAsync(
        new ToolCall(Path.Combine(Environment.SystemDirectory, "cmd.exe"), Directory.CreateDirectory(Path.Combine(_root, "work")).FullName, new Dictionary<string, string?>(), ["/d", "/c", .. line.Split(' ')]), stop);

    private static bool CanBeRenamed(string folder)
    {
        try
        {
            Directory.Move(folder, folder + "2");
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }
}
