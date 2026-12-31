using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Training;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Training;

/// <summary>How the trainings are that Studio has started (#151), known on every page.</summary>
public sealed class TrainingWatchTests : IDisposable
{
    private readonly DatasetFixture _fixture = new();
    private readonly FakeTrainings _trainings = new();
    private readonly ManualClock _clock = new(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero));
    private readonly TestLog _log = new();
    private readonly DatasetList _list;
    private readonly List<TrainingWatch> _watches = [];
    private readonly string _version;

    public TrainingWatchTests()
    {
        _fixture.Picture(@"Robot\V1\a.png");
        _version = _fixture.PathOf("Robot", "V1");
        _list = new DatasetList(new DatasetReader(), new FakeStudioSettingsStore { Settings = _fixture.StudioSettings() });
    }

    public void Dispose()
    {
        _watches.ForEach(w => w.Dispose());
        _fixture.Dispose();
    }

    private TrainingWatch Watch()
    {
        var watch = new TrainingWatch(_trainings, _list, _clock, _log.For<TrainingWatch>());
        _watches.Add(watch);
        return watch;
    }

    private StartedTraining Made(string id = "1", int daysAgo = 0) => new(id, "secret " + id, _clock.GetUtcNow().UtcDateTime.AddDays(-daysAgo), "old", @"X:\out\" + id);

    private async Task<TrainingWatch> FollowingAsync(ToolkitStatus status = ToolkitStatus.Running, int step = 100)
    {
        _trainings.Job("1", status, step);
        var watch = Watch();
        TrainingFile.Add(_version, Made());
        _trainings.Start(_version, Made());
        await watch.Settled;
        return watch;
    }

    private async Task PassAsync(TrainingWatch watch, int seconds)
    {
        _clock.Advance(TimeSpan.FromSeconds(seconds));
        await watch.Settled;
    }

    [Fact]
    public async Task WithoutATraining_NobodyIsAsked()
    {
        var watch = Watch();

        await _list.RefreshAsync();
        await watch.Settled;
        await PassAsync(watch, 600);

        watch.Current.Should().Be(WatchState.Empty);
        _trainings.Looks.Should().BeEmpty();
        _clock.Timers.Should().Be(0);
    }

    [Fact]
    public async Task OneThatWasStarted_IsFollowed_EveryFifteenSeconds()
    {
        var watch = await FollowingAsync();
        var raised = 0;
        watch.Changed += () => raised++;
        watch.Current.Open.Single().Job!.Step.Should().Be(100);

        _trainings.Job("1", ToolkitStatus.Running, 120);
        await PassAsync(watch, 14);
        _trainings.Looks.Should().ContainSingle();
        await PassAsync(watch, 1);

        _trainings.Looks.Should().HaveCount(2);
        watch.Current.Open.Single().Job!.Step.Should().Be(120);
        raised.Should().Be(1);
        await PassAsync(watch, 15);
        _trainings.Looks.Should().HaveCount(3);
    }

    [Theory]
    [InlineData(ToolkitStatus.Completed, "A training has finished")]
    [InlineData(ToolkitStatus.Error, "A training has failed")]
    public async Task TheEnd_StaysUntilItWasSeen_AndIsNotAskedForAgain(ToolkitStatus status, string says)
    {
        var watch = await FollowingAsync();
        _trainings.Job("1", status, 3000);

        await PassAsync(watch, 15);
        await PassAsync(watch, 600);

        (watch.Current.Open.Count, watch.Current.Ended.Single().Job!.Status).Should().Be((0, status));
        _trainings.Looks.Should().HaveCount(2);
        _clock.Timers.Should().Be(0);
        _log.Line(says).Detail.Should().Contain("secret 1");
        _log.NoMessageHolds("secret");

        watch.Seen(_version);
        await watch.Settled;

        watch.Current.Should().BeEquivalentTo(WatchState.Empty);
        TrainingFile.Read(_version).Trainings.Single().EndWasSeen.Should().BeTrue();
    }

    // The user did that himself.
    [Theory]
    [InlineData(ToolkitStatus.Stopped)]
    [InlineData(null)]
    public async Task OneThatWasStopped_OrTakenAway_GoesWithoutAWord(ToolkitStatus? status)
    {
        var watch = await FollowingAsync();
        if (status is { } now) _trainings.Job("1", now, 200);
        else _trainings.Jobs.Clear();

        await PassAsync(watch, 15);

        watch.Current.Should().BeEquivalentTo(WatchState.Empty);
        _clock.Timers.Should().Be(0);
    }

    [Fact]
    public async Task WhileAiToolkitIsSilent_TheLastKnownStays_AndItIsAskedLessOften()
    {
        var watch = await FollowingAsync();
        _trainings.IsSilent = true;
        await PassAsync(watch, 15);
        (watch.Current.IsSilent, watch.Current.Open.Single().Job!.Step).Should().Be((true, 100));

        await PassAsync(watch, 59);
        _trainings.Looks.Should().HaveCount(2);
        _trainings.IsSilent = false;
        _trainings.Job("1", ToolkitStatus.Running, 900);
        await PassAsync(watch, 1);

        (watch.Current.IsSilent, watch.Current.Open.Single().Job!.Step).Should().Be((false, 900));
        await PassAsync(watch, 15);
        _trainings.Looks.Should().HaveCount(4);
    }

    // It ran overnight, and the PC was started again, or only Studio.
    [Fact]
    public async Task AfterARestart_WhatIsNoted_IsAskedFor_OnceTheDatasetsAreRead()
    {
        TrainingFile.Add(_version, Made("old", daysAgo: 15));
        TrainingFile.Add(_version, Made("seen"));
        TrainingFile.NoteSeen(_version, "seen");
        TrainingFile.Add(_version, Made("done", daysAgo: 13));
        TrainingFile.Add(_version, Made("runs"));
        foreach (var id in new[] { "old", "seen", "done" }) _trainings.Job(id, ToolkitStatus.Completed, 3000);
        _trainings.Job("runs", ToolkitStatus.Running, 5);
        var watch = Watch();
        await watch.Settled;
        _trainings.Looks.Should().BeEmpty("nobody has read the datasets yet, and this is no reason to");

        await _list.RefreshAsync();
        await watch.Settled;

        _trainings.Looks.Single().Should().Equal("done", "runs");
        (watch.Current.Ended.Single().Training.Id, watch.Current.Open.Single().Training.Id).Should().Be(("done", "runs"));
    }

    // The cell is there from the first page on, but a window may be opened later.
    [Fact]
    public async Task AListThatWasReadBefore_CountsToo()
    {
        TrainingFile.Add(_version, Made());
        _trainings.Job("1", ToolkitStatus.Queued);
        await _list.RefreshAsync();

        var watch = Watch();
        await watch.Settled;

        watch.Current.Open.Should().ContainSingle();
    }

    [Fact]
    public async Task AFileThatIsInUse_IsReadWithTheNextLookAtTheDatasets()
    {
        TrainingFile.Add(_version, Made());
        _trainings.Job("1", ToolkitStatus.Running);
        var watch = Watch();
        using (File.Open(Path.Combine(_version, TrainingFile.FileName), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await _list.RefreshAsync();
            await watch.Settled;
            watch.Current.Open.Should().BeEmpty();
        }

        _fixture.Picture(@"Other\V1\a.png");
        await _list.RefreshAsync();
        await watch.Settled;

        watch.Current.Open.Should().ContainSingle();
        _fixture.Picture(@"Third\V1\a.png");
        await _list.RefreshAsync();
        await watch.Settled;
        _trainings.Looks.Should().ContainSingle("it is followed already");
    }

    // More steps were given to it in AI-Toolkit: the Train step finds that.
    [Fact]
    public async Task OneThatGoesOn_IsFollowedAgain()
    {
        var watch = await FollowingAsync(ToolkitStatus.Completed);
        watch.Current.Ended.Should().ContainSingle();
        _trainings.Job("1", ToolkitStatus.Running, 3100);

        watch.Tell(_version, Made(), _trainings.Jobs["1"]);
        watch.Tell(_version, Made(), _trainings.Jobs["1"]);
        await watch.Settled;

        (watch.Current.Ended.Count, watch.Current.Open.Single().Job!.Step).Should().Be((0, 3100));
        _trainings.Looks.Should().ContainSingle("the page has just asked");
        await PassAsync(watch, 15);
        _trainings.Looks.Should().HaveCount(2);
    }

    // The user has just read it there.
    [Theory]
    [InlineData(ToolkitStatus.Completed, true)]
    [InlineData(ToolkitStatus.Error, true)]
    [InlineData(ToolkitStatus.Stopped, false)]
    [InlineData(null, false)]
    public async Task AnEndThePageShows_IsNotSaidAnyMore(ToolkitStatus? status, bool isNoted)
    {
        var watch = await FollowingAsync();
        if (status is { } now) _trainings.Job("1", now, 3000);
        else _trainings.Jobs.Clear();

        watch.Tell(_version, Made(), _trainings.Jobs.GetValueOrDefault("1"));
        watch.Current.Should().BeEquivalentTo(WatchState.Empty);
        await PassAsync(watch, 60);

        watch.Current.Should().BeEquivalentTo(WatchState.Empty);
        _trainings.Looks.Should().ContainSingle();
        TrainingFile.Read(_version).Trainings.Single().EndWasSeen.Should().Be(isNoted);
    }

    // Every old training of a version is told whenever its Train step is opened.
    [Fact]
    public async Task WhatNobodyFollows_AndIsOver_ChangesNothing()
    {
        var watch = Watch();
        var raised = 0;
        watch.Changed += () => raised++;

        watch.Tell(_version, Made(), FakeAiToolkit.Job("1", "x"));
        watch.Tell(_version, Made(), null);
        await watch.Settled;

        (raised, watch.Current).Should().Be((0, WatchState.Empty));
    }

    [Fact]
    public async Task OneThatIsToldWhileALookIsUnderWay_IsNotForgotten_NorBroughtBack()
    {
        var watch = await FollowingAsync();
        var (asked, answer) = (new TaskCompletionSource(), new TaskCompletionSource());
        _trainings.Before = () => { asked.TrySetResult(); return answer.Task; };
        _clock.Advance(TimeSpan.FromSeconds(15));
        await asked.Task;

        _trainings.Job("2", ToolkitStatus.Running, 7);
        watch.Tell(_version, Made("2"), _trainings.Jobs["2"]);
        watch.Tell(_version, Made(), FakeAiToolkit.Job("1", "x"));
        answer.SetResult();
        await watch.Settled;

        watch.Current.Open.Single().Training.Id.Should().Be("2");
    }

    // The user comes back from AI-Toolkit, where he has let the failed one go on.
    [Fact]
    public async Task WhenTheUserComesBack_TheEndsAreAskedForAsWell()
    {
        var watch = await FollowingAsync(ToolkitStatus.Error);
        TrainingFile.Add(_version, Made("2"));
        _trainings.Job("2", ToolkitStatus.Completed);
        _trainings.Start(_version, Made("2"));
        await watch.Settled;
        watch.Current.Ended.Select(e => e.Training.Id).Should().Equal("1", "2");
        _trainings.Job("1", ToolkitStatus.Running, 40);

        watch.LookAgain();
        await watch.Settled;

        (watch.Current.Open.Single().Job!.Step, watch.Current.Ended.Single().Training.Id).Should().Be((40, "2"));
        _log.Messages.Count(m => m.StartsWith("A training has")).Should().Be(2, "the end of the other one is not news");
        _trainings.IsSilent = true;
        watch.LookAgain();
        await watch.Settled;
        watch.Current.Ended.Should().ContainSingle();
    }

    // "AI-Toolkit can go on with it", says the question before a stop. And whoever has read why one failed lets it go on there.
    [Theory]
    [InlineData(ToolkitStatus.Stopped, false)]
    [InlineData(ToolkitStatus.Error, false)]
    [InlineData(ToolkitStatus.Error, true)]
    [InlineData(ToolkitStatus.Completed, true)]
    public async Task OneThatGoesOnThere_IsFollowedAgain(ToolkitStatus status, bool isToldByThePage)
    {
        var watch = await FollowingAsync(isToldByThePage ? ToolkitStatus.Running : status);
        _trainings.Job("1", status, 100);
        if (isToldByThePage) watch.Tell(_version, Made(), _trainings.Jobs["1"]);
        else watch.Seen(_version);
        await watch.Settled;
        watch.Current.Should().BeEquivalentTo(WatchState.Empty);

        watch.LookAgain();
        await watch.Settled;
        watch.Current.Should().BeEquivalentTo(WatchState.Empty, "it is as it was");
        _trainings.Job("1", ToolkitStatus.Running, 250);
        await PassAsync(watch, 60);
        watch.Current.Should().BeEquivalentTo(WatchState.Empty, "nobody was there to let it go on");

        watch.LookAgain();
        await watch.Settled;

        watch.Current.Open.Single().Job!.Step.Should().Be(250);
        TrainingFile.Read(_version).Trainings.Single().EndWasSeen.Should().BeFalse("it will have another end");
        _trainings.Job("1", ToolkitStatus.Completed, 3000);
        await PassAsync(watch, 15);
        watch.Current.Ended.Should().ContainSingle();
    }

    // He let it go on, and it was over before he came back.
    [Fact]
    public async Task ANewEndOfOneThatWasStopped_IsNews()
    {
        var watch = await FollowingAsync(ToolkitStatus.Stopped);
        _trainings.Job("1", ToolkitStatus.Completed, 3000);

        watch.LookAgain();
        await watch.Settled;

        watch.Current.Ended.Single().Job!.Step.Should().Be(3000);
        _log.Line("A training has finished");
    }

    [Theory]
    [InlineData(ToolkitStatus.Stopped)]
    [InlineData(null)]
    public async Task AnEndThatIsNoneAnyMore_IsNotSaid(ToolkitStatus? now)
    {
        var watch = await FollowingAsync(ToolkitStatus.Error);
        if (now is { } status) _trainings.Job("1", status, 200);
        else _trainings.Jobs.Clear();

        watch.LookAgain();
        await watch.Settled;

        watch.Current.Should().BeEquivalentTo(WatchState.Empty);
    }

    // The click on the footer brings the window to the front and leads to the step: both at once.
    [Fact]
    public async Task OneThatGoesOn_AndIsSeenWhileThatIsAsked_IsNotLost()
    {
        var watch = await FollowingAsync(ToolkitStatus.Completed);
        _trainings.Job("1", ToolkitStatus.Running, 3100);
        var (asked, answer) = (new TaskCompletionSource(), new TaskCompletionSource());
        _trainings.Before = () => { asked.TrySetResult(); return answer.Task; };
        watch.LookAgain();
        await asked.Task;

        watch.Seen(_version.ToUpperInvariant());
        watch.Current.Ended.Should().BeEmpty();
        answer.SetResult();
        await watch.Settled;

        watch.Current.Open.Single().Job!.Step.Should().Be(3100);
        TrainingFile.Read(_version).Trainings.Single().EndWasSeen.Should().BeFalse();
    }

    // A backup of the dataset, notes and all, and Studio is started again.
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task ACopyFromBefore_IsNoSecondTraining(bool wasSeen, int followed)
    {
        TrainingFile.Add(_version, Made());
        _trainings.Job("1", ToolkitStatus.Running, 100);
        _fixture.Picture(@"Copy\V1\a.png");
        File.Copy(Path.Combine(_version, TrainingFile.FileName), _fixture.PathOf("Copy", "V1", TrainingFile.FileName));
        if (wasSeen) TrainingFile.NoteSeen(_version, "1", isSeen: true);
        await _list.RefreshAsync();

        var watch = Watch();
        await watch.Settled;

        watch.Current.Open.Should().HaveCount(followed);
    }

    [Fact]
    public async Task RenamedAndCopiedAtOnce_OrRenamedBack_ItStaysInAPlaceThatIsThere()
    {
        var watch = await FollowingAsync();
        Directory.Move(_fixture.PathOf("Robot"), _fixture.PathOf("Renamed"));
        _fixture.Picture(@"Copy\V1\a.png");
        File.Copy(_fixture.PathOf("Renamed", "V1", TrainingFile.FileName), _fixture.PathOf("Copy", "V1", TrainingFile.FileName));
        await _list.RefreshAsync();
        await watch.Settled;
        File.Exists(Path.Combine(watch.Current.Open.Single().VersionFolder, TrainingFile.FileName)).Should().BeTrue();

        Directory.Delete(_fixture.PathOf("Copy"), recursive: true);
        Directory.Move(_fixture.PathOf("Renamed"), _fixture.PathOf("Robot"));
        await _list.RefreshAsync();
        await watch.Settled;

        watch.Current.Open.Single().VersionFolder.Should().Be(_version);
        _log.Messages.Should().NotContain("The trainings could not be followed");
    }

    // Its Train step was opened: that of the copy has the same notes.
    [Fact]
    public async Task WhatTheStepOfACopyTells_LeavesTheTrainingWhereItIs()
    {
        var watch = await FollowingAsync();
        _trainings.Job("1", ToolkitStatus.Running, 700);

        watch.Tell(_fixture.PathOf("Copy", "V1"), Made(), _trainings.Jobs["1"]);

        (watch.Current.Open.Single().VersionFolder, watch.Current.Open.Single().Job!.Step).Should().Be((_version, 700));
    }

    // The step asks three times as often, so it is mostly the first to know.
    [Fact]
    public async Task AnEndThatIsTold_IsInTheConsoleToo_Once()
    {
        var watch = await FollowingAsync();
        _trainings.Job("1", ToolkitStatus.Error, 200);

        watch.Tell(_version, Made(), _trainings.Jobs["1"]);
        watch.Tell(_version, Made(), _trainings.Jobs["1"]);

        _log.Messages.Count(m => m == "A training has failed").Should().Be(1);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(101)]
    public async Task AnAnswerTheStepGot_EndsTheSilence(int step)
    {
        var watch = await FollowingAsync();
        _trainings.IsSilent = true;
        await PassAsync(watch, 15);
        watch.Current.IsSilent.Should().BeTrue();
        _trainings.IsSilent = false;
        _trainings.Job("1", ToolkitStatus.Running, step);

        watch.Tell(_version, Made(), _trainings.Jobs["1"]);

        watch.Current.IsSilent.Should().BeFalse();
        var asked = _trainings.Looks.Count;
        await PassAsync(watch, 15);
        _trainings.Looks.Should().HaveCount(asked + 1);
    }

    // It went on after it was stopped, and the open Train step heard of its end first: the user has seen it.
    [Theory]
    [InlineData(ToolkitStatus.Completed, "A training has finished")]
    [InlineData(ToolkitStatus.Error, "A training has failed")]
    public async Task AnEndOfOneTheFooterHasNoWordFor_IsNotSaidAgainAfterARestart(ToolkitStatus status, string says)
    {
        var watch = await FollowingAsync();
        watch.Tell(_version, Made(), FakeAiToolkit.Job("1", "a", ToolkitStatus.Stopped, step: 100));

        for (var i = 0; i < 3; i++) watch.Tell(_version, Made(), FakeAiToolkit.Job("1", "a", status, step: 3000));
        await watch.Settled;

        watch.Current.Open.Concat(watch.Current.Ended).Should().BeEmpty();
        TrainingFile.Read(_version).Trainings.Single().EndWasSeen.Should().BeTrue();
        _log.Messages.Count(m => m == says).Should().Be(1);
    }

    // It has no more steps than before, but another reason.
    [Fact]
    public async Task OneThatFailsAgainAtOnce_ForAnotherReason_IsNews()
    {
        var watch = await FollowingAsync();
        watch.Tell(_version, Made(), FakeAiToolkit.Job("1", "a", ToolkitStatus.Error, info: "The card is full"));
        watch.Seen(_version);
        _trainings.Jobs["1"] = FakeAiToolkit.Job("1", "a", ToolkitStatus.Error, info: "A file is missing");

        watch.LookAgain();
        await watch.Settled;

        watch.Current.Ended.Single().Job!.Info.Should().Be("A file is missing");
    }

    // What is known from the notes alone: asked for when the user comes back, followed from then on, wherever the version is by then.
    [Fact]
    public async Task AfterARestart_OneWhoseEndWasSeen_MayGoOn_InAnotherPlace()
    {
        foreach (var id in new[] { "1", "2" })
        {
            TrainingFile.Add(_version, Made(id));
            TrainingFile.NoteSeen(_version, id);
            _trainings.Job(id, ToolkitStatus.Completed, 3000);
        }

        await _list.RefreshAsync();
        var watch = Watch();
        await watch.Settled;
        watch.LookAgain();
        await watch.Settled;
        watch.Current.Ended.Should().BeEmpty("how they ended is known");

        Directory.Move(_fixture.PathOf("Robot"), _fixture.PathOf("Android"));
        var there = _fixture.PathOf("Android", "V1");
        await _list.RefreshAsync();
        await watch.Settled;
        _trainings.Job("1", ToolkitStatus.Running, 3100);
        watch.LookAgain();
        await watch.Settled;
        var goesOn = watch.Current.Open.Should().ContainSingle().Which;
        (goesOn.Training.Id, goesOn.VersionFolder).Should().Be(("1", there));

        _trainings.Job("1", ToolkitStatus.Completed, 4000);
        await PassAsync(watch, 15);
        watch.Current.Ended.Should().ContainSingle().Which.VersionFolder.Should().Be(there);
        TrainingFile.Read(there).Trainings.Select(t => t.EndWasSeen).Should().Equal(false, true);
    }

    [Fact]
    public async Task WithNothingToAskFor_ComingBackAsksNobody()
    {
        var watch = Watch();

        watch.LookAgain();
        await watch.Settled;

        _trainings.Looks.Should().BeEmpty();
    }

    // Renamed in Explorer, or an old dataset got its second version, which moves the first one into V1.
    [Theory]
    [InlineData(ToolkitStatus.Running)]
    [InlineData(ToolkitStatus.Completed)]
    public async Task AVersionThatWasMoved_TakesItsTrainingAlong(ToolkitStatus status)
    {
        var watch = await FollowingAsync(status);
        var now = _fixture.PathOf("Renamed", "V1");
        Directory.Move(_fixture.PathOf("Robot"), _fixture.PathOf("Renamed"));

        await _list.RefreshAsync();
        await watch.Settled;

        watch.Current.Open.Concat(watch.Current.Ended).Single().VersionFolder.Should().Be(now);
        watch.Find(watch.Current.Open.Concat(watch.Current.Ended).Single().VersionFolder).Should().NotBeNull();
        _trainings.Looks.Should().ContainSingle();
    }

    // Copied in Explorer, notes and all: the training is still that of the first one.
    [Fact]
    public async Task ACopyOfTheVersion_TakesNothing()
    {
        var watch = await FollowingAsync();
        _fixture.Picture(@"Copy\V1\a.png");
        File.Copy(Path.Combine(_version, TrainingFile.FileName), _fixture.PathOf("Copy", "V1", TrainingFile.FileName));

        await _list.RefreshAsync();
        await watch.Settled;

        watch.Current.Open.Single().VersionFolder.Should().Be(_version);
    }

    [Fact]
    public async Task WhatIsSeenOfOneVersion_LeavesTheEndsOfTheOthers()
    {
        var watch = await FollowingAsync(ToolkitStatus.Completed);
        _trainings.Job("2", ToolkitStatus.Completed);
        _trainings.Start(_fixture.PathOf("Other", "V1"), Made("2"));
        await watch.Settled;
        var raised = 0;
        watch.Changed += () => raised++;

        watch.Seen(_version);

        (raised, watch.Current.Ended.Single().Training.Id).Should().Be((1, "2"));
    }

    [Fact]
    public async Task AFaultInOneLook_DoesNotEndTheNext()
    {
        var watch = await FollowingAsync();
        _trainings.Before = () => throw new InvalidOperationException("nobody thought of this");
        await PassAsync(watch, 15);
        _log.Line("The trainings could not be followed");
        _trainings.Before = null;
        _trainings.Job("1", ToolkitStatus.Running, 300);

        watch.LookAgain();
        await watch.Settled;

        watch.Current.Open.Single().Job!.Step.Should().Be(300);
    }

    // It goes on for hours, and Studio may be closed meanwhile.
    [Fact]
    public async Task OneThatGoesOn_IsNotTakenForSeen_AfterARestart()
    {
        var before = await FollowingAsync(ToolkitStatus.Completed);
        before.Seen(_version);
        _trainings.Job("1", ToolkitStatus.Running, 3100);
        before.Tell(_version, Made(), _trainings.Jobs["1"]);
        await before.Settled;
        TrainingFile.Read(_version).Trainings.Single().EndWasSeen.Should().BeFalse();
        await _list.RefreshAsync();

        var after = Watch();
        await after.Settled;

        after.Current.Open.Should().ContainSingle();
    }

    // The version was deleted, or its drive is away.
    [Fact]
    public async Task ThatItWasSeen_NeedsNoFile()
    {
        var watch = await FollowingAsync(ToolkitStatus.Completed);
        Directory.Delete(_version, recursive: true);

        watch.Seen(_version);
        await watch.Settled;

        watch.Current.Ended.Should().BeEmpty();
        Directory.Exists(_version).Should().BeFalse();
        await PassAsync(watch, 60);
    }

    [Fact]
    public async Task TheVersion_IsFoundByItsFolder()
    {
        var watch = Watch();
        watch.Find(_version).Should().BeNull("the datasets are not known yet");
        await _list.RefreshAsync();

        var found = watch.Find(_version.ToUpperInvariant() + "\\")!.Value;

        (found.Dataset.Name, found.Version.Number).Should().Be(("Robot", 1));
        watch.Find(_fixture.PathOf("Robot", "V2")).Should().BeNull();
    }

    [Fact]
    public async Task ATheirsThatThrows_DoesNotEndTheWatch()
    {
        var watch = await FollowingAsync();
        watch.Changed += () => throw new InvalidOperationException("a page that is gone");
        await PassAsync(watch, 15);

        await PassAsync(watch, 15);

        _trainings.Looks.Should().HaveCount(3);
    }
}
