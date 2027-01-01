using DiffusionNexus.Studio.Core.Installations.Updating;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Installations.Updating;

/// <summary>An AI-Toolkit gets its newest code and the packages that needs (#169), on a made-up one: the old app's rules.</summary>
public sealed class ToolkitUpdateTests : IDisposable
{
    private static readonly Lazy<MadeRepository> Made = new(Make);
    private readonly MadeRepository _git = new(Made.Value);
    private readonly StandInTools _tools = new();

    private static MadeRepository Make()
    {
        var git = new MadeRepository();
        MadeRepository.Write(git.There, "toolkit/x", "");
        MadeRepository.Write(git.There, ".gitignore", "venv/\n.venv/\n.uv/\n");
        MadeRepository.Write(git.There, "requirements.txt", "torch\n");
        git.Publish("run.py", "one");
        git.Install();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => git.Dispose();
        return git;
    }

    public void Dispose() => _git.Dispose();

    private Task<UpdateFinding?> Look(bool isFetched = false) => ToolkitUpdate.LookAsync(_git.Here, _tools, isFetched, CancellationToken.None);

    private Task<string> Update(string? folder = null) => ToolkitUpdate.UpdateAsync(folder ?? _git.Here, _tools, CancellationToken.None);

    private string Environment(string name = "venv", bool hasUv = false)
    {
        MadeRepository.Write(_git.Here, $@"{name}\Scripts\python.exe", "");
        if (hasUv) MadeRepository.Write(_git.Here, $@"{name}\Scripts\uv.exe", "");
        return Path.Combine(_git.Here, name);
    }

    // ---------- is there something new? ----------

    [Fact]
    public async Task NothingNew_IsNoUpdate() => (await Look()).Should().BeNull();

    [Fact]
    public async Task WhatIsNew_IsCounted_AndNoFileIsTouched()
    {
        _git.Publish("run.py", "two");
        (await Look())!.Summary.Should().Be("1 commit behind main.");
        _git.Publish("run.py", "three");
        (await Look())!.Summary.Should().Be("2 commits behind main.");
        _git.ReadHere("run.py").Should().Be("one");
    }

    [Fact]
    public async Task WithoutItsServer_ItIsNotKnown()
    {
        Directory.Move(_git.There, _git.There + "-gone");
        (await FluentActions.Awaiting(() => Look()).Should().ThrowAsync<UpdateProblemException>()).Which.Message.Should().Be("The newest code could not be fetched. Is the internet there?");
        Directory.Move(_git.There + "-gone", _git.There);
    }

    [Fact]
    public async Task OneWithoutGit_SaysSo()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_git.Root, "zip")).FullName;
        MadeRepository.Write(folder, @"toolkit\x", "");
        MadeRepository.Write(folder, "run.py", "");
        (await FluentActions.Awaiting(() => Update(folder)).Should().ThrowAsync<UpdateProblemException>()).Which.Message.Should().Be("It did not come with git, so Studio cannot update it.");
    }

    [Fact]
    public async Task AgitThatMayAskForAPassword_NeverWaitsForOne()
    {
        await Look();
        _tools.Calls.Should().NotBeEmpty().And.OnlyContain(c => c.Variables["GIT_TERMINAL_PROMPT"] == "0" && c.Variables["GCM_INTERACTIVE"] == "Never");
    }

    // ---------- the code ----------

    [Fact]
    public async Task AnUpdate_BringsTheCode_ThenWhatItsRequirementsAskFor_ThenChecks()
    {
        var venv = Environment();
        _git.Publish("run.py", "two");
        string? codeAtInstall = null;
        _tools.Answers = (_, a) =>
        {
            if (a.Contains("pip install")) codeAtInstall = _git.ReadHere("run.py");
            return null;
        };

        (await Update()).Should().Be($"It is up to date now: main @ {_git.HeadOf(_git.There)[..7]}.");

        codeAtInstall.Should().Be("two");
        _tools.Packages.Where(p => !p.Contains("--version") && !p.Contains("sysconfig")).Should().Equal(
            "python -u -m pip uninstall -y diffusers kernels", $"python -u -m pip install --progress-bar off -r {Path.Combine(_git.Here, "requirements.txt")}", "python -u -m pip check");
        (await Look()).Should().BeNull();
        Directory.GetFileSystemEntries(venv).Select(Path.GetFileName).Should().BeEquivalentTo("Scripts");
        _tools.Steps.Should().Equal("Fetching the newest code", "Installing the packages it asks for", "Checking that the packages fit together");
    }

    [Theory]
    [InlineData("main")]
    [InlineData("master")]
    public async Task OneThatIsOnNoBranch_GoesToTheUsualOne(string branch)
    {
        _git.Git(_git.There, "branch", "-m", branch);
        _git.Git(_git.Here, "fetch", "-q", "--prune");
        _git.Git(_git.Here, "remote", "set-head", "origin", "-a");
        _git.Git(_git.Here, "checkout", "-q", "--detach");
        Environment();
        _git.Publish("run.py", "two");
        (await Look())!.Summary.Should().Be($"1 commit behind {branch}.");
        await Update();
        _git.ReadHere("run.py").Should().Be("two");
        _git.Git(_git.Here, "symbolic-ref", "--short", "HEAD").Should().Be(branch);
    }

    [Fact]
    public async Task ChangesOfTheUsers_AreKept_AndSaidWhenTheyAreInTheWay()
    {
        var venv = Environment();
        _git.Publish("run.py", "two");
        MadeRepository.Write(_git.Here, "run.py", "mine");

        (await FluentActions.Awaiting(() => Update()).Should().ThrowAsync<UpdateProblemException>()).Which.Message.Should().Be("You have changed files that the update changes too, so nothing was updated: run.py.");

        _git.ReadHere("run.py").Should().Be("mine");
        File.Exists(Path.Combine(venv, PythonPackages.PendingMark)).Should().BeFalse("nothing was begun");
        _tools.Packages.Should().NotContain(p => p.Contains("install"));
        _git.Git(_git.Here, "stash", "list").Should().BeEmpty();
    }

    [Fact]
    public async Task ChangesThatAreInNobodysWay_Stay()
    {
        Environment();
        _git.Publish("new.py", "new");
        MadeRepository.Write(_git.Here, "run.py", "mine");
        await Update();
        (_git.ReadHere("run.py"), _git.ReadHere("new.py")).Should().Be(("mine", "new"));
    }

    [Fact]
    public async Task OneWithCommitsOfItsOwn_IsLeftAlone()
    {
        MadeRepository.Write(_git.Here, "own.py", "");
        _git.Git(_git.Here, "add", "-A");
        _git.Git(_git.Here, "commit", "-q", "-m", "mine");
        var before = _git.HeadOf(_git.Here);
        _git.Publish("run.py", "two");
        (await FluentActions.Awaiting(() => Update()).Should().ThrowAsync<UpdateProblemException>()).Which.Message.Should().Be("This copy has changes of its own in its history, so it cannot simply be brought up to date. Nothing was changed.");
        _git.HeadOf(_git.Here).Should().Be(before);
    }

    [Fact]
    public async Task WithoutGitOnThePc_ThatIsSaid()
    {
        _tools.Answers = (p, _) => p == "git" ? ToolAnswer.Missing : null;
        (await FluentActions.Awaiting(() => Update()).Should().ThrowAsync<UpdateProblemException>()).Which.Message.Should().Be("Studio needs Git for this and does not find it on this PC.");
    }

    [Theory]
    [InlineData("uninstall")]
    [InlineData(" -r ")]
    public async Task PackagesThatFail_CountAsAnUpdate_UntilTheyAreIn(string step)
    {
        Environment();
        _git.Publish("run.py", "two");
        _tools.Answers = (_, a) => a.Contains(step) ? StandInTools.Bad("no room") : null;
        (await FluentActions.Awaiting(() => Update()).Should().ThrowAsync<UpdateProblemException>()).Which.Message.Should().Be("The code is new, but its Python packages could not be installed. Update it again; the console says what went wrong.");
        (await Look())!.Summary.Should().Be("Its Python packages are not all in yet.");

        _tools.Answers = (_, _) => null;
        await Update();
        (await Look()).Should().BeNull();
    }

    // Studio is closed while the code comes: the packages are still to be done.
    [Fact]
    public async Task TheMark_IsThereBeforeTheCodeChanges()
    {
        var venv = Environment();
        _git.Publish("run.py", "two");
        bool? isMarked = null;
        _tools.Answers = (p, a) =>
        {
            if (p == "git" && a.Contains("merge")) isMarked = File.Exists(Path.Combine(venv, PythonPackages.PendingMark));
            return null;
        };
        await Update();
        isMarked.Should().BeTrue();
    }
}
