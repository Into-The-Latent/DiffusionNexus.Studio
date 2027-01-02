using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Core.Installations.Updating;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Installations.Updating;

/// <summary>A ComfyUI goes where its own Manager would take it (#169): the newest release, or the newest state.</summary>
public sealed class ComfyUpdateTests : IDisposable
{
    private static readonly Lazy<MadeRepository> Made = new(Make);
    private readonly MadeRepository _git = new(Made.Value);
    private readonly StandInTools _tools = new();

    private static MadeRepository Make()
    {
        var git = new MadeRepository();
        MadeRepository.Write(git.There, "comfy/x", "");
        MadeRepository.Write(git.There, ".gitignore", "venv/\nuser/\ncustom_nodes/\n");
        MadeRepository.Write(git.There, "requirements.txt", "torch\n");
        git.Publish("main.py", "one", "v0.9.0");
        git.Install();
        MadeRepository.Write(git.Here, @"venv\Scripts\python.exe", "");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => git.Dispose();
        return git;
    }

    public void Dispose() => _git.Dispose();

    private Task<UpdateFinding?> Look() => ComfyUpdate.LookAsync(_git.Here, _tools, isFetched: false, CancellationToken.None);

    private Task<string> Update(string? agreed = null, string? folder = null) => ComfyUpdate.UpdateAsync(folder ?? _git.Here, agreed, _tools, CancellationToken.None);

    private void Manager(string policy, string folder = @"user\__manager") => MadeRepository.Write(_git.Here, $@"{folder}\config.ini", $"[default]\nfile_logging = True\nupdate_policy = {policy}\n");

    [Theory]
    [InlineData("stable-comfyui")]
    [InlineData("something-else")]
    public async Task WithTheManagerOnReleases_TheNewestReleaseIsTaken_AndNotTheNewestState(string policy)
    {
        Manager(policy);
        _git.Publish("main.py", "two", "v0.10.0");
        _git.Publish("main.py", "three", "v0.11.0-rc1");
        (await Look()).Should().Be(new UpdateFinding("Release v0.10.0 is there."));
        (await Update()).Should().Be("It is up to date now: v0.10.0.");
        _git.ReadHere("main.py").Should().Be("two");
        (await Look()).Should().BeNull();
    }

    [Theory]
    [InlineData(@"user\__manager")]
    [InlineData(@"user\default\ComfyUI-Manager")]
    public async Task WithTheManagerOnNightly_TheNewestStateIsTaken(string folder)
    {
        Manager("nightly-comfyui", folder);
        _git.Publish("main.py", "two", "v0.10.0");
        _git.Publish("main.py", "three");
        (await Look())!.Summary.Should().Be("2 commits behind main.");
        await Update();
        _git.ReadHere("main.py").Should().Be("three");
    }

    [Fact]
    public async Task WithoutAManager_TheNewestStateIsTaken()
    {
        _git.Publish("main.py", "two", "v0.10.0");
        _git.Publish("main.py", "three");
        await Update();
        _git.ReadHere("main.py").Should().Be("three");
    }

    [Fact]
    public async Task AManagerThatNeverRan_StandsForReleases()
    {
        Directory.CreateDirectory(Path.Combine(_git.Here, "custom_nodes", "comfyui-manager"));
        _git.Publish("main.py", "two");
        (await Look()).Should().BeNull();
    }

    // ---------- back to an older release ----------

    [Fact]
    public async Task GoingBack_IsAskedFirst()
    {
        Manager("nightly-comfyui");
        _git.Publish("main.py", "two");
        await Update();
        Manager("stable-comfyui");

        var finding = (await Look())!;
        finding.BackTo.Should().Be("v0.9.0");
        finding.Question.Should().Contain("goes BACK to v0.9.0").And.NotContain("database");

        (await FluentActions.Awaiting(() => Update()).Should().ThrowAsync<UpdateProblemException>()).Which.Message.Should().Be("This would go back to the older release v0.9.0. Nothing was changed.");
        _git.ReadHere("main.py").Should().Be("two");

        await Update(finding.Question);
        _git.ReadHere("main.py").Should().Be("one");
    }

    // Its makers cut a release beside the branch: the next one does not hold the one before.
    [Fact]
    public async Task FromReleaseToRelease_IsForward_AlsoWhenTheyAreCutBesideTheBranch()
    {
        Manager("stable-comfyui");
        _git.Git(_git.There, "checkout", "-q", "-b", "release");
        _git.Publish("fix.py", "one", "v0.10.0");
        _git.Git(_git.There, "checkout", "-q", "main");
        await Update();
        _git.Publish("main.py", "two", "v0.11.0");
        (await Look()).Should().Be(new UpdateFinding("Release v0.11.0 is there."));
    }

    private async Task<UpdateFinding> NewerDatabase()
    {
        Manager("nightly-comfyui");
        _git.Publish("alembic_db/versions/0002.py", "newer");
        await Update();
        Manager("stable-comfyui");
        MadeRepository.Write(_git.Here, @"user\comfyui.db", "data");
        return (await Look())!;
    }

    private string[] User => [.. Directory.GetFiles(Path.Combine(_git.Here, "user")).Select(f => Path.GetFileName(f)!)];

    [Fact]
    public async Task ADatabaseTheOlderReleaseCannotRead_IsSetAside_AndThatIsSaidBefore()
    {
        var finding = await NewerDatabase();
        finding.Question.Should().Contain("database").And.Contain(".bak");
        await Update(finding.Question);
        User.Should().ContainSingle().Which.Should().MatchRegex(@"^comfyui\.db\.\d{8}_\d{6}\.bak$");
    }

    [Fact]
    public async Task ADatabaseInUse_StopsIt_BeforeAnythingIsChanged()
    {
        var finding = await NewerDatabase();
        using (File.Open(Path.Combine(_git.Here, "user", "comfyui.db"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            (await FluentActions.Awaiting(() => Update(finding.Question)).Should().ThrowAsync<UpdateProblemException>()).Which.Message.Should().Be("ComfyUI's database is in use, so nothing was changed. Close ComfyUI, then update it again.");
        }

        File.Exists(Path.Combine(_git.Here, "alembic_db", "versions", "0002.py")).Should().BeTrue();
    }

    [Fact]
    public async Task WhenTheReleaseCannotBeTaken_TheDatabaseComesBack()
    {
        var finding = await NewerDatabase();
        MadeRepository.Write(_git.Here, "main.py", "mine");
        _git.Publish("main.py", "two");
        Manager("nightly-comfyui");
        _tools.Answers = (p, a) => p == "git" && a.Contains("checkout") ? StandInTools.Bad("error: Your local changes to the following files would be overwritten by checkout:\n\tmain.py\nPlease commit your changes") : null;
        Manager("stable-comfyui");
        (await FluentActions.Awaiting(() => Update(finding.Question)).Should().ThrowAsync<UpdateProblemException>()).Which.Message.Should().Contain("main.py");
        User.Should().Equal("comfyui.db");
    }

    [Fact]
    public async Task ADatabaseThatCannotBeCompared_StopsIt()
    {
        var finding = await NewerDatabase();
        _tools.Answers = (p, a) => p == "git" && a.Contains("alembic_db") ? StandInTools.Bad("fatal") : null;
        (await FluentActions.Awaiting(() => Update(finding.Question)).Should().ThrowAsync<UpdateProblemException>()).Which.Message.Should().Be("Studio could not tell whether the older release can read ComfyUI's database, so nothing was changed.");
    }

    // ---------- an installer's copy has only a part of the history ----------

    [Fact]
    public async Task ACopyWithoutItsHistory_IsNotTakenForANewerOne()
    {
        Directory.Move(_git.Here, _git.Here + "-old");
        _git.Publish("main.py", "two", "v0.10.0");
        _git.Install("--depth", "1", "--branch", "v0.10.0");
        MadeRepository.Write(_git.Here, @"venv\Scripts\python.exe", "");
        Manager("stable-comfyui");
        Thread.Sleep(1100);
        _git.Publish("main.py", "three");
        _git.Publish("main.py", "four", "v0.11.0");
        (await Look()).Should().Be(new UpdateFinding("Release v0.11.0 is there."));
        await Update();
        _git.ReadHere("main.py").Should().Be("four");
    }

    // ---------- its packages ----------

    [Fact]
    public async Task ItsPackages_ComeWithoutAnythingBeingTakenOut()
    {
        _git.Publish("main.py", "two");
        await Update();
        _tools.Packages.Should().Equal("python -m pip --version", $"python -u -m pip install --progress-bar off -r {Path.Combine(_git.Here, "requirements.txt")}");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThePythonOfItsPackage_IsUsed(bool isWholePackageInTheList)
    {
        Directory.Delete(Path.Combine(_git.Here, "venv"), recursive: true);
        var package = Directory.CreateDirectory(Path.Combine(_git.Root, "package")).FullName;
        Directory.Move(_git.Here, Path.Combine(package, "ComfyUI"));
        MadeRepository.Write(package, @"python_embeded\python.exe", "");
        _git.Publish("main.py", "two");
        await Update(folder: isWholePackageInTheList ? package : Path.Combine(package, "ComfyUI"));
        _tools.Calls.Where(c => c.Program != "git").Should().NotBeEmpty().And.OnlyContain(c => c.Program == Path.Combine(package, "python_embeded", "python.exe") && c.Variables["VIRTUAL_ENV"] == null);
    }

    [Fact]
    public async Task PackagesThatFail_CountAsAnUpdate_UntilTheyAreIn()
    {
        _git.Publish("main.py", "two");
        _tools.Answers = (_, a) => a.Contains(" -r ") ? StandInTools.Bad("no room") : null;
        await FluentActions.Awaiting(() => Update()).Should().ThrowAsync<UpdateProblemException>();
        (await Look())!.Summary.Should().Be("Its Python packages are not all in yet.");
        _git.Git(_git.Here, "status", "--porcelain").Should().BeEmpty("the mark is no file of the user's");

        _tools.Answers = (_, _) => null;
        await Update();
        (await Look()).Should().BeNull();
    }

    // ---------- what review round 1 found ----------

    // The step to the old local branch first would be a step back.
    [Fact]
    public async Task FromAReleaseToTheNewestState_IsOneStep_OrNone()
    {
        Manager("stable-comfyui");
        _git.Publish("main.py", "two", "v0.10.0");
        await Update();
        MadeRepository.Write(_git.There, "settings.py", "theirs");
        _git.Publish("main.py", "three");
        Manager("nightly-comfyui");
        MadeRepository.Write(_git.Here, "settings.py", "mine");

        (await FluentActions.Awaiting(() => Update()).Should().ThrowAsync<UpdateProblemException>()).Which.Message.Should().Contain("settings.py");
        (_git.ReadHere("main.py"), _git.ReadHere("settings.py")).Should().Be(("two", "mine"));

        File.Delete(Path.Combine(_git.Here, "settings.py"));
        await Update();
        _git.ReadHere("main.py").Should().Be("three");
        _git.Git(_git.Here, "symbolic-ref", "--short", "HEAD").Should().Be("main");
    }

    private void CommitOwn()
    {
        MadeRepository.Write(_git.Here, "own.py", "");
        _git.Git(_git.Here, "add", "own.py");
        _git.Git(_git.Here, "commit", "-q", "-m", "mine");
    }

    [Fact]
    public async Task ABranchWithCommitsOfItsOwn_IsNotLost()
    {
        CommitOwn();
        var own = _git.HeadOf(_git.Here);
        _git.Git(_git.Here, "checkout", "-q", "--detach", "v0.9.0");
        _git.Publish("main.py", "two");
        (await FluentActions.Awaiting(() => Update()).Should().ThrowAsync<UpdateProblemException>()).Which.Message.Should().StartWith("This copy has changes of its own in its history");
        (_git.ReadHere("main.py"), _git.Git(_git.Here, "rev-parse", "main")).Should().Be(("one", own));
    }

    // "It is newer than the newest release" would not be true.
    [Fact]
    public async Task OneWithCommitsOfItsOwn_IsNotCalledNewer()
    {
        CommitOwn();
        Manager("stable-comfyui");
        _git.Publish("main.py", "two", "v0.10.0");
        (await FluentActions.Awaiting(() => Look()).Should().ThrowAsync<UpdateProblemException>()).Which.Message.Should().StartWith("This copy has changes of its own in its history");
    }

    // Git says that something failed, but the older code is there: the newer database must not come back under it.
    [Fact]
    public async Task AHookThatFails_DoesNotBringTheDatabaseBack()
    {
        var finding = await NewerDatabase();
        MadeRepository.Write(_git.Here, @".git\hooks\post-checkout", "#!/bin/sh\nexit 2\n");
        await Update(finding.Question);
        File.Exists(Path.Combine(_git.Here, "alembic_db", "versions", "0002.py")).Should().BeFalse();
        User.Should().ContainSingle().Which.Should().EndWith(".bak");
    }

    [Fact]
    public async Task WithoutItsPython_NothingIsChanged()
    {
        Directory.Delete(Path.Combine(_git.Here, "venv"), recursive: true);
        _git.Publish("main.py", "two");
        (await FluentActions.Awaiting(() => Update()).Should().ThrowAsync<UpdateProblemException>()).Which.Message.Should().Be("Studio did not find the Python it runs with, so its packages could not be updated with the code. Nothing was changed.");
        _git.ReadHere("main.py").Should().Be("one");
    }

    // ---------- git says "done" to a release although it could not replace a file ----------

    private const string HalfNew = "The new code could not be put in place, and some of its files are new already, so it may not start. Close what uses its folder, then update it again.";

    private FileStream Hold() => File.Open(Path.Combine(_git.Here, "main.py"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

    private static bool IsMove(string arguments) => arguments.Contains("refs/tags/v0.10.0") && arguments.Contains("checkout");

    [Fact]
    public async Task AFileThatIsHeld_LeavesTheReleaseAsItWas()
    {
        Manager("stable-comfyui");
        MadeRepository.Write(_git.There, "new.py", "new");
        _git.Publish("main.py", "two", "v0.10.0");
        var before = _git.HeadOf(_git.Here);
        using (Hold()) (await FluentActions.Awaiting(() => Update()).Should().ThrowAsync<UpdateProblemException>()).Which.Message.Should().Be("The new code could not be put in place, so everything is as it was. Close what uses its folder, then try again.");
        (_git.HeadOf(_git.Here), _git.ReadHere("main.py"), File.Exists(Path.Combine(_git.Here, "new.py"))).Should().Be((before, "one", false));
        (await Update()).Should().Be("It is up to date now: v0.10.0.");
        _git.ReadHere("main.py").Should().Be("two");
    }

    [Fact]
    public async Task OneThatIsHeldForAMoment_IsNewAllTheSame()
    {
        Manager("stable-comfyui");
        _git.Publish("main.py", "two", "v0.10.0");
        FileStream? held = null;
        _tools.Answers = (_, a) => { if (IsMove(a)) held = Hold(); return null; };
        _tools.After = a => { if (IsMove(a)) held!.Dispose(); };
        await Update();
        _git.ReadHere("main.py").Should().Be("two");
    }

    [Fact]
    public async Task OneThatStaysHeld_IsHalfNew_AndTheNextTryMendsIt()
    {
        Manager("stable-comfyui");
        _git.Publish("main.py", "two", "v0.10.0");
        FileStream? held = null;
        _tools.Answers = (_, a) => { if (IsMove(a)) held = Hold(); return null; };
        (await FluentActions.Awaiting(() => Update()).Should().ThrowAsync<UpdateProblemException>()).Which.Message.Should().Be(HalfNew);
        var installed = new Installation("1", "x", _git.Here, InstallationKind.ComfyUi, null, false);
        UpdateState.IsUnfinished(installed).Should().BeTrue();
        held!.Dispose();
        _tools.Answers = (_, _) => null;
        await Update();
        (_git.ReadHere("main.py"), _git.Git(_git.Here, "status", "--porcelain"), UpdateState.IsUnfinished(installed)).Should().Be(("two", "", false));
    }

    // The older release is there then, but for a file: it could not read the database that would come back.
    [Fact]
    public async Task OneThatIsHalfBack_KeepsTheDatabaseAside()
    {
        var finding = await NewerDatabase();
        _git.Publish("main.py", "two");
        Manager("nightly-comfyui");
        await Update();
        Manager("stable-comfyui");
        FileStream? held = null;
        _tools.Answers = (_, a) => { if (a.Contains("refs/tags/v0.9.0") && a.Contains(" checkout ")) held = Hold(); return null; };
        (await FluentActions.Awaiting(() => Update(finding.Question)).Should().ThrowAsync<UpdateProblemException>()).Which.Message.Should().Be(HalfNew);
        held!.Dispose();
        User.Should().ContainSingle().Which.Should().EndWith(".bak");
    }

    [Fact]
    public async Task AfterAHalfNewOne_ThePackagesAreNotForgotten()
    {
        Manager("stable-comfyui");
        _git.Publish("main.py", "two", "v0.10.0");
        FileStream? held = null;
        _tools.Answers = (_, a) => { if (IsMove(a)) held = Hold(); return null; };
        await FluentActions.Awaiting(() => Update()).Should().ThrowAsync<UpdateProblemException>();
        held!.Dispose();
        _tools.Answers = (_, a) => a.Contains("fetch") ? StandInTools.Bad("no internet") : null;
        await FluentActions.Awaiting(() => Update()).Should().ThrowAsync<UpdateProblemException>();
        _tools.Answers = (_, _) => null;
        (await Look()).Should().Be(UpdateState.Unfinished);
    }

    [Theory]
    [InlineData("--assume-unchanged")]
    [InlineData("--skip-worktree")]
    public async Task AFileGitIsNotToLookAt_IsTheUsersToo(string flag)
    {
        Manager("stable-comfyui");
        _git.Publish("main.py", "two", "v0.10.0");
        MadeRepository.Write(_git.Here, "main.py", "mine");
        _git.Git(_git.Here, "update-index", flag, "main.py");
        (await FluentActions.Awaiting(() => Update()).Should().ThrowAsync<UpdateProblemException>()).Which.Message.Should().Be("You have changed files that the update changes too, so nothing was updated: main.py.");
        _git.ReadHere("main.py").Should().Be("mine");
    }
}
