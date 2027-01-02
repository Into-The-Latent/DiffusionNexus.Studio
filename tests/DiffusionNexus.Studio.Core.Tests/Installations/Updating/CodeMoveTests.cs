using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Core.Installations.Updating;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Installations.Updating;

/// <summary>New code comes whole or not at all (#169): what git leaves when it is ended, or cannot write a file, and what is the user's.</summary>
public sealed class CodeMoveTests : MadeToolkit
{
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

    // A usual way to keep a change of one's own: git does not list the file as changed any more, and refuses to replace it all the same.
    [Theory]
    [InlineData("--assume-unchanged", "mine")]
    [InlineData("--skip-worktree", "mine")]
    [InlineData("--assume-unchanged", "on")]
    [InlineData("--skip-worktree", "")]
    public async Task AFileGitIsNotToLookAt_IsTheUsersToo(string flag, string text)
    {
        Environment();
        PublishSome();
        MadeRepository.Write(_git.Here, "run.py", text);
        _git.Git(_git.Here, "update-index", flag, "run.py");
        for (var i = 0; i < 2; i++)
        {
            (await Problem()).Should().Be("You have changed files that the update changes too, so nothing was updated: run.py.");
            (_git.ReadHere("run.py"), File.Exists(Path.Combine(_git.Here, "a.py")), GitFolder.IsMoving(_git.Here)).Should().Be((text, false, false));
        }
    }

    [Theory]
    [InlineData("--assume-unchanged")]
    [InlineData("--skip-worktree")]
    public async Task AFileGitIsNotToLookAt_ThatIsAsItWas_IsInNobodysWay(string flag)
    {
        Environment();
        PublishSome();

        // The copy of a repository has other times than its list says, and git does not look again at what it was told not to.
        _git.Git(_git.Here, "update-index", "-q", "--refresh");
        _git.Git(_git.Here, "update-index", flag, "run.py");
        await Update();
        (_git.ReadHere("run.py"), _git.ReadHere("a.py")).Should().Be(("two", "new"));
    }

    // Whatever git's reason is: that something uses the folder would be a wrong one.
    [Fact]
    public async Task WhatGitRefusesForAnotherReason_IsNotCalledInUse()
    {
        Environment();
        PublishSome();
        _git.Git(_git.Here, "config", "merge.verifySignatures", "true");
        (await Problem()).Should().Be("Git refused to put the new code in place, so everything is as it was. The console has git's own words.");
        _git.ReadHere("run.py").Should().Be("one");
    }

    [Fact]
    public async Task PuttingItInPlace_IsAStepOfItsOwn_OnlyWhenThereIsSomething()
    {
        Environment();
        await Update();
        _tools.Steps.Should().NotContain("Putting the new code in place");
        PublishSome();
        await Update();
        _tools.Steps.Should().ContainInConsecutiveOrder("Fetching the newest code", "Putting the new code in place", "Installing the packages it asks for");
    }

    // The code is new by then. When nothing says that its packages are not, it is called up to date and does not start.
    [Fact]
    public async Task AfterAHalfNewOne_ThePackagesAreNotForgotten()
    {
        Environment();
        PublishSome();
        _git.Git(_git.Here, "checkout", "-q", "--detach");
        FileStream? held = null;
        _tools.Answers = (_, a) => { if (a.Contains(" -B ")) held = Hold("run.py"); return null; };
        (await Problem()).Should().Be(HalfNew);
        held!.Dispose();
        _tools.Answers = (_, a) => a.Contains("fetch") ? StandInTools.Bad("no internet") : null;
        await Problem();
        _git.ReadHere("run.py").Should().Be("two");
        UpdateState.IsUnfinished(Installed).Should().BeTrue();
        _tools.Answers = (_, _) => null;
        (await Look()).Should().Be(UpdateState.Unfinished);
    }
}
