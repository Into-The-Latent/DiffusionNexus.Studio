using DiffusionNexus.Studio.Core.Installations;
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
        (await FluentActions.Awaiting(() => Look()).Should().ThrowAsync<UpdateProblemException>()).Which.Should().Match<UpdateProblemException>(e => e.Message == "The newest code could not be fetched. Is the internet there?" && e.Words!.Contains("fatal"));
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
        Environment();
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
        Environment();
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

    // Git does not take "I could not count" for "nothing".
    [Fact]
    public async Task WhatCannotBeCounted_IsNotUpToDate()
    {
        _tools.Answers = (p, a) => p == "git" && a.Contains("rev-list") ? StandInTools.Bad("fatal") : null;
        await FluentActions.Awaiting(() => Look()).Should().ThrowAsync<UpdateProblemException>();
    }

    // The requirements name git addresses: pip and uv call git themselves, and nobody would see it ask.
    [Fact]
    public async Task ThePackagesGetTheirEnvironmentsPrograms_AndAGitThatAsksNothing()
    {
        var venv = Environment();
        await Update();
        _tools.Calls.Where(c => c.Program != "git").Should().NotBeEmpty().And.OnlyContain(c =>
            c.Variables["PATH"]!.StartsWith(Path.Combine(venv, "Scripts") + ";") && c.Variables["GIT_TERMINAL_PROMPT"] == "0" && c.Variables["GCM_INTERACTIVE"] == "Never" && c.Variables["GIT_LFS_SKIP_SMUDGE"] == "1");
    }

    // The output file could not be read any more: what git did is done all the same.
    [Fact]
    public async Task AFaultAfterTheCodeCame_DoesNotHideIt()
    {
        Environment();
        _git.Publish("run.py", "two");
        _tools.After = a => { if (a.Contains("merge --ff-only")) throw new IOException("no room"); };
        await Update();
        _git.ReadHere("run.py").Should().Be("two");
        _tools.Packages.Should().Contain(p => p.Contains(" -r "));
    }

    // ---------- a move that fails in the middle ----------

    private FileStream Hold(string file) => File.Open(Path.Combine(_git.Here, file), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

    private void PublishSome()
    {
        MadeRepository.Write(_git.There, "a.py", "new");
        MadeRepository.Write(_git.There, "toolkit/x", "two");
        MadeRepository.Write(_git.There, "zz.py", "new");
        _git.Publish("run.py", "two");
    }

    [Fact]
    public async Task AFileThatIsHeld_LeavesEverythingAsItWas_AndTheNextTryWorks()
    {
        Environment();
        PublishSome();
        MadeRepository.Write(_git.Here, "requirements.txt", "mine\n");
        using (Hold("run.py"))
        {
            (await FluentActions.Awaiting(() => Update()).Should().ThrowAsync<UpdateProblemException>()).Which.Message.Should().Be("The new code could not be put in place, so everything is as it was. Close what uses its folder, then try again.");
        }

        _git.Git(_git.Here, "status", "--porcelain").Should().Be("M requirements.txt");
        await Update();
        (_git.ReadHere("run.py"), _git.ReadHere("a.py"), _git.ReadHere("toolkit/x"), _git.ReadHere("requirements.txt")).Should().Be(("two", "new", "two", "mine\n"));
    }

    // What could not be put back then is put back before the next try. A file the user has written in since is his.
    [Fact]
    public async Task OneThatIsHalfNew_SaysSo_AndIsMendedByTheNextTry()
    {
        Environment();
        PublishSome();
        List<FileStream> held = [];
        _tools.Answers = (_, a) => { if (a.Contains("merge --ff-only")) held.Add(Hold("run.py")); return null; };
        _tools.After = a => { if (a.Contains("merge --ff-only")) held.AddRange([Hold("toolkit/x"), Hold("a.py")]); };
        (await FluentActions.Awaiting(() => Update()).Should().ThrowAsync<UpdateProblemException>()).Which.Message.Should().Be("The new code could not be put in place, and some of its files are new already, so it may not start. Close what uses its folder, then update it again.");
        UpdateState.IsUnfinished(Installed).Should().BeTrue();
        held.ForEach(h => h.Dispose());
        (_tools.Answers, _tools.After) = ((_, _) => null, _ => { });

        await Update();

        (_git.ReadHere("run.py"), _git.ReadHere("a.py"), _git.ReadHere("toolkit/x")).Should().Be(("two", "new", "two"));
        _git.Git(_git.Here, "status", "--porcelain").Should().BeEmpty();
        UpdateState.IsUnfinished(Installed).Should().BeFalse();
    }

    private Installation Installed => new("1", "x", _git.Here, InstallationKind.AiToolkit, null, false);

    [Fact]
    public async Task OneWhosePackagesAreNotIn_IsUnfinished()
    {
        Environment();
        UpdateState.IsUnfinished(Installed).Should().BeFalse();
        _tools.Answers = (_, a) => a.Contains(" -r ") ? StandInTools.Bad("no room") : null;
        await FluentActions.Awaiting(() => Update()).Should().ThrowAsync<UpdateProblemException>();
        UpdateState.IsUnfinished(Installed).Should().BeTrue();
    }

    // ---------- what an ended git leaves ----------

    private const string NotInPlace = "The new code could not be put in place, so everything is as it was. Close what uses its folder, then try again.";
    private const string HalfNew = "The new code could not be put in place, and some of its files are new already, so it may not start. Close what uses its folder, then update it again.";
    private const string GitAtWork = "Another program works with its git right now, or one was ended in the middle. Try again in a moment; the console has git's own words.";

    private string Lock(string name, TimeSpan age)
    {
        var path = Path.Combine(_git.Here, ".git", name);
        MadeRepository.Write(_git.Here, Path.Combine(".git", name), "");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow - age);
        return path;
    }

    private async Task<string> Problem(string? folder = null) => (await FluentActions.Awaiting(() => Update(folder)).Should().ThrowAsync<UpdateProblemException>()).Which.Message;

    /// <summary>As when the PC goes off while git writes: its record is there, and the files are as the test leaves them.</summary>
    private async Task EndInTheMiddle(Action leave, string folder = ".git")
    {
        var mark = Path.Combine(_git.Here, folder, GitFolder.MoveMark);
        string? record = null;
        _tools.Answers = (p, a) =>
        {
            if (p != "git" || !a.Contains("merge --") && !a.Contains(" checkout --no") && !a.Contains(" -B ")) return null;
            record = File.ReadAllText(mark);
            return StandInTools.Bad("the PC went off");
        };
        await Problem();
        _tools.Answers = (_, _) => null;
        File.WriteAllText(mark, record!);
        leave();
    }

    // On no branch git goes on after a file it cannot replace, and says that all is well.
    [Fact]
    public async Task OnNoBranch_AFileThatIsHeld_LeavesEverythingAsItWas()
    {
        Environment();
        PublishSome();
        _git.Git(_git.Here, "checkout", "-q", "--detach");
        var before = _git.HeadOf(_git.Here);
        using (Hold("run.py")) (await Problem()).Should().Be(NotInPlace);

        _git.HeadOf(_git.Here).Should().Be(before);
        _git.Git(_git.Here, "status", "--porcelain").Should().BeEmpty();
        await Update();
        _git.ReadHere("run.py").Should().Be("two");
    }

    // Git opens a file and is ended before it has written it.
    [Fact]
    public async Task FilesGitHadOnlyBegun_AreNotTakenForTheUsers()
    {
        Environment();
        PublishSome();
        await EndInTheMiddle(() =>
        {
            MadeRepository.Write(_git.Here, "run.py", "");
            MadeRepository.Write(_git.Here, "toolkit/x", "tw");
            MadeRepository.Write(_git.Here, "a.py", "ne");
        });
        await Update();
        (_git.ReadHere("run.py"), _git.ReadHere("a.py"), _git.ReadHere("toolkit/x"), _git.ReadHere("zz.py")).Should().Be(("two", "new", "two", "new"));
        _git.Git(_git.Here, "status", "--porcelain").Should().BeEmpty();
    }

    [Fact]
    public async Task WhatTheUserWroteSince_IsStillHis()
    {
        Environment();
        PublishSome();
        await EndInTheMiddle(() =>
        {
            MadeRepository.Write(_git.Here, "run.py", "mine");
            MadeRepository.Write(_git.Here, "toolkit/x", "two");
        });
        (await Problem()).Should().Be("You have changed files that the update changes too, so nothing was updated: run.py.");
        (_git.ReadHere("run.py"), _git.ReadHere("toolkit/x")).Should().Be(("mine", ""));
    }

    // Git has written files and its list of them, and cannot say where it stands now.
    [Fact]
    public async Task ABranchThatCannotMove_LeavesNothingBehind_AndTheNextTryHasAllFiles()
    {
        Environment();
        _git.Publish("old.py", "a file long enough to be known again under another name");
        await Update();
        PublishSome();
        _git.Withdraw("old.py");
        _git.Publish("renamed.py", "a file long enough to be known again under another name");
        var left = Lock("refs/heads/main.lock", TimeSpan.Zero);
        (await Problem()).Should().Be(GitAtWork);
        _git.Git(_git.Here, "status", "--porcelain").Should().BeEmpty();
        (File.Exists(Path.Combine(_git.Here, "old.py")), File.Exists(Path.Combine(_git.Here, "a.py")), File.Exists(Path.Combine(_git.Here, "renamed.py"))).Should().Be((true, false, false));

        File.SetLastWriteTimeUtc(left, DateTime.UtcNow - TimeSpan.FromMinutes(5));
        await Update();
        (File.Exists(Path.Combine(_git.Here, "old.py")), File.Exists(Path.Combine(_git.Here, "a.py")), File.Exists(Path.Combine(_git.Here, "renamed.py"))).Should().Be((false, true, true));
        _git.Git(_git.Here, "status", "--porcelain").Should().BeEmpty();
    }

    [Fact]
    public async Task AFileTheUserHasDeleted_IsInNobodysWay_AfterAMoveThatFailed()
    {
        Environment();
        PublishSome();
        File.Delete(Path.Combine(_git.Here, "toolkit", "x"));
        var left = Lock("refs/heads/main.lock", TimeSpan.Zero);
        await Problem();
        _git.Git(_git.Here, "status", "--porcelain").Should().Be("D toolkit/x");
        File.Delete(left);
        await Update();
        _git.ReadHere("toolkit/x").Should().Be("two");
    }

    [Fact]
    public async Task AFolderThatWasAFile_KeepsWhatTheUserHasPutThere()
    {
        Environment();
        _git.Publish("thing", "a file");
        await Update();
        _git.Withdraw("thing");
        _git.Publish("thing/a.py", "new");
        await EndInTheMiddle(() =>
        {
            File.Delete(Path.Combine(_git.Here, "thing"));
            MadeRepository.Write(_git.Here, "thing/a.py", "new");
            MadeRepository.Write(_git.Here, "thing/mine.txt", "mine");
        });
        await Problem();
        _git.ReadHere("thing/mine.txt").Should().Be("mine");
    }

    [Fact]
    public async Task AnotherCaseOfAName_IsNoFileMore_AndNoneLess()
    {
        Environment();
        _git.Publish("Nodes.py", "nodes");
        await Update();
        _git.Git(_git.There, "mv", "Nodes.py", "nodes.py");
        _git.Publish("run.py", "two");
        var left = Lock("refs/heads/main.lock", TimeSpan.Zero);
        await Problem();
        (_git.ReadHere("nodes.py"), _git.Git(_git.Here, "status", "--porcelain")).Should().Be(("nodes", ""));
        File.Delete(left);
        await Update();
        (_git.ReadHere("nodes.py"), _git.Git(_git.Here, "status", "--porcelain")).Should().Be(("nodes", ""));
    }

    [Fact]
    public async Task NamesInOtherLetters_AndLongOnes_AreMovedAndPutBack()
    {
        Environment();
        var deep = string.Join('/', Enumerable.Repeat(new string('d', 60), 5)) + "/x.py";
        _git.Git(_git.There, "config", "core.longpaths", "true");
        _git.Publish("ü ö/日本.py", "one");
        await Update();
        MadeRepository.Write(_git.There, deep, "deep");
        _git.Publish("ü ö/日本.py", "two");
        var left = Lock("refs/heads/main.lock", TimeSpan.Zero);
        await Problem();
        (_git.ReadHere("ü ö/日本.py"), File.Exists(Path.Combine(_git.Here, deep))).Should().Be(("one", false));
        File.Delete(left);
        await Update();
        (_git.ReadHere("ü ö/日本.py"), _git.ReadHere(deep)).Should().Be(("two", "deep"));
    }

    // Its git may lie elsewhere, and a file says where.
    [Fact]
    public async Task OneWhoseGitLiesElsewhere_SaysThatItIsHalfNew()
    {
        Environment();
        PublishSome();
        _git.Git(_git.Here, "init", "-q", "--separate-git-dir", Path.Combine(_git.Root, "own"));
        await EndInTheMiddle(() => MadeRepository.Write(_git.Here, "run.py", "two"), @"..\own");
        (UpdateState.IsUnfinished(Installed), UpdateState.IsPlacingCode(Installed)).Should().Be((true, true));
        await Update();
        (UpdateState.IsUnfinished(Installed), _git.ReadHere("a.py")).Should().Be((false, "new"));
    }

    // ---------- fetching ----------

    // Git puts a lock beside each branch it is about to write, and one that was ended leaves them there.
    [Fact]
    public async Task AFetchThatIsEnded_LeavesNoLocks()
    {
        var left = Path.Combine(_git.Here, ".git", "refs", "remotes", "origin", "x.lock");
        _tools.Answers = (p, a) =>
        {
            if (!a.Contains("fetch")) return null;
            MadeRepository.Write(_git.Here, ".git/refs/remotes/origin/x.lock", "");
            MadeRepository.Write(_git.Here, ".git/packed-refs.lock", "");
            throw new OperationCanceledException();
        };
        await FluentActions.Awaiting(() => Look()).Should().ThrowAsync<OperationCanceledException>();
        (File.Exists(left), File.Exists(Path.Combine(_git.Here, ".git", "packed-refs.lock"))).Should().Be((false, false));
    }

    [Fact]
    public async Task OldLocks_AreTakenAway_AndANewOneIsSomebodyElses()
    {
        _git.Publish("run.py", "two");
        var left = Lock("refs/remotes/origin/main.lock", TimeSpan.Zero);
        (await FluentActions.Awaiting(() => Look()).Should().ThrowAsync<UpdateProblemException>()).Which.Message.Should().Be(GitAtWork);
        File.Exists(left).Should().BeTrue();
        File.SetLastWriteTimeUtc(left, DateTime.UtcNow - TimeSpan.FromMinutes(5));
        (await Look())!.Summary.Should().Be("1 commit behind main.");
    }

    [Fact]
    public async Task ABranchThatBecomesAFolderOfBranches_StopsNoFetch()
    {
        _git.Git(_git.There, "branch", "fix");
        await Look();
        _git.Git(_git.There, "branch", "-D", "fix");
        _git.Git(_git.There, "branch", "fix/one");
        _git.Publish("run.py", "two");
        (await Look())!.Summary.Should().Be("1 commit behind main.");
    }

    // ---------- what is the user's ----------

    [Fact]
    public async Task AFileGitWasToldToIgnore_IsTheUsersToo()
    {
        Environment();
        MadeRepository.Write(_git.Here, ".git/info/exclude", "mine.yaml\n");
        MadeRepository.Write(_git.Here, "mine.yaml", "mine");
        _git.Publish("mine.yaml", "theirs");
        (await Problem()).Should().Contain("mine.yaml");
        _git.ReadHere("mine.yaml").Should().Be("mine");
    }

    [Fact]
    public async Task OnNoBranch_CommitsOfItsOwn_AreNotLeftBehind()
    {
        Environment();
        _git.Publish("run.py", "two");
        _git.Git(_git.Here, "checkout", "-q", "--detach");
        MadeRepository.Write(_git.Here, "own.py", "own");
        _git.Git(_git.Here, "add", "own.py");
        _git.Git(_git.Here, "commit", "-q", "-m", "mine");
        (await Problem()).Should().Be("This copy has changes of its own in its history, so it cannot simply be brought up to date. Nothing was changed.");
        _git.ReadHere("own.py").Should().Be("own");
    }

    [Fact]
    public async Task AGitThatSetsChangesAside_DoesNotDoItHere()
    {
        Environment();
        _git.Publish("run.py", "two");
        _git.Git(_git.Here, "config", "merge.autoStash", "true");
        MadeRepository.Write(_git.Here, "run.py", "mine");
        (await Problem()).Should().Contain("run.py");
        _git.ReadHere("run.py").Should().Be("mine");
    }

    [Theory]
    [InlineData("MERGE_HEAD")]
    [InlineData("CHERRY_PICK_HEAD")]
    [InlineData("rebase-merge/onto")]
    public async Task SomethingOfTheUsersThatIsNotFinished_IsSaid(string file)
    {
        Environment();
        _git.Publish("run.py", "two");
        MadeRepository.Write(_git.Here, $".git/{file}", _git.HeadOf(_git.Here));
        (await Problem()).Should().Be("A merge or rebase of your own is not finished in this copy, so nothing was changed. Finish it or take it back first.");
    }

    [Fact]
    public async Task ARecordThatCannotBeWritten_StopsIt_AndNamesNoPath()
    {
        Environment();
        _git.Publish("run.py", "two");
        Directory.CreateDirectory(Path.Combine(_git.Here, ".git", GitFolder.MoveMark));
        (await Problem()).Should().Be("Studio could not write into its git folder, so nothing was changed.");
        _git.ReadHere("run.py").Should().Be("one");
    }
}
