using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Training;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Engine;
using DiffusionNexus.Studio.Engine.Captions;
using DiffusionNexus.Studio.Engine.Running;
using DiffusionNexus.Studio.Engine.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using DiffusionNexus.Studio.Core.Logging;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Training;

/// <summary>A training from a dataset to a running job (#147), on a made-up AI-Toolkit and real folders.</summary>
public sealed class TrainingsTests : IDisposable
{
    private static readonly ToolkitException Gone = new(ToolkitProblem.NotThere, "AI-Toolkit is not running.");

    private readonly DatasetFixture _fixture = new();
    private readonly FakeEngine _engine = new() { Current = EngineStates.Ready() };
    private readonly FakeCaptionWriter _writer = new();
    private readonly TestLog _log = new();
    private readonly FakeAiToolkit _toolkit;
    private readonly Trainings _trainings;

    public TrainingsTests()
    {
        _toolkit = new FakeAiToolkit(new ToolkitFolders(Path.Combine(_fixture.Other, "output"), Path.Combine(_fixture.Other, "datasets")));
        _trainings = new Trainings(_toolkit, new DatasetExport(_fixture.Bin, new SkiaPngMaker()), _engine, _writer, TimeProvider.System, _log.For<Trainings>());
        _fixture.Picture(@"set\V1\a.png");
        _fixture.Write(@"set\V1\a.txt", "a caption");
        _fixture.Picture(@"set\V1\b.png");
    }

    public void Dispose() => _fixture.Dispose();

    private string Version => _fixture.PathOf("set", "V1");

    private string Pictures => _toolkit.Folders.Datasets;

    private TrainingOrder Order(string name = "set_V1", string template = "t") =>
        new(Version, new DatasetReader().ReadContent(_fixture.Read("set").Versions.Single()).Items, template, name, "mychar", 3000, ["mychar at the sea"]);

    private static string[] Names(string folder) => Directory.Exists(folder) ? [.. Directory.GetFileSystemEntries(folder).Select(p => Path.GetFileName(p)).Order(StringComparer.Ordinal)] : [];

    private void NothingIsLeft()
    {
        Names(Pictures).Should().BeEmpty();
        TrainingFile.Read(Version).Trainings.Should().BeEmpty();
        _toolkit.Jobs.Should().ContainSingle();
        _engine.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task AStart_GoesFromThePicturesToTheRunningJob()
    {
        _engine.Current = EngineStates.Ready(EnginePower.On);

        var (training, problem) = await _trainings.StartAsync(Order(), null);

        problem.Should().BeNull();
        Names(Path.Combine(Pictures, "set_V1")).Should().Equal("a.png", "a.txt", "b.png");
        var job = _toolkit.Jobs[0];
        (job.Name, job.Card, job.Status).Should().Be(("set_V1", "0", ToolkitStatus.Running));
        TrainingTemplate.FactsOf(job.Config!).Should().BeEquivalentTo(new TemplateFacts("flux", 3000, "mychar", ["mychar at the sea"]));
        var process = job.Config!["config"]!["process"]![0]!;
        ((string?)process["datasets"]![0]!["folder_path"], (string?)process["training_folder"]).Should().Be((Path.Combine(Pictures, "set_V1"), _toolkit.Folders.Output));
        training.Should().BeEquivalentTo(new { Id = "new", Name = "set_V1", Template = "old", Folder = Path.Combine(_toolkit.Folders.Output, "set_V1") });
        TrainingFile.Read(Version).Trainings.Should().Equal(training!);

        // The card is free before the training wants it.
        _engine.Calls.Should().Equal("off");
        _toolkit.Calls[^3..].Should().Equal("create set_V1", "enqueue new", "turn on 0");
        _log.Log.Lines.Should().NotBeEmpty();
        _log.NoMessageHolds("set_V1", "old", "mychar", _fixture.Other);
    }

    // The watch follows it from here on, also when AI-Toolkit could not begin it.
    [Theory]
    [InlineData(null)]
    [InlineData("enqueue")]
    [InlineData("create")]
    public async Task AStart_IsTold_OnceTheJobIsThere(string? fails)
    {
        var told = new List<(string, string)>();
        _trainings.Started += (folder, training) => told.Add((folder, training.Id));
        _toolkit.Before = call => { if (fails is not null && call.StartsWith(fails)) throw Gone; };

        await _trainings.StartAsync(Order(), null);

        told.Should().Equal(fails == "create" ? [] : [(Version, "new")]);
    }

    [Fact]
    public async Task AnEngineThatIsOff_IsLeftAlone()
    {
        (await _trainings.StartAsync(Order(), null)).Problem.Should().BeNull();

        _engine.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task TheOffer_HasWhatTheDialogNeeds()
    {
        Directory.CreateDirectory(Path.Combine(_toolkit.Folders.Output, "deleted job"));
        Directory.CreateDirectory(Path.Combine(Pictures, "only pictures"));
        _toolkit.Jobs.AddRange([FakeAiToolkit.Job("2", "two", ToolkitStatus.Queued), FakeAiToolkit.Job("3", "three", ToolkitStatus.Running, "1"), FakeAiToolkit.Job("4", "four", ToolkitStatus.Queued, "1")]);
        _toolkit.CardsOn.Add("1");

        var offer = await _trainings.OfferAsync();

        offer.Jobs.Should().HaveCount(4);
        offer.Taken.Should().BeEquivalentTo("old", "two", "three", "four", "deleted job", "only pictures");
        (offer.StartsToo("0"), offer.StartsToo("1"), offer.On("0"), offer.On("1")?.Name).Should().Be((1, 0, null, "three"));
    }

    [Fact]
    public async Task TheOffer_OfOneThatIsNotRunning_IsItsSentence()
    {
        _toolkit.Before = _ => throw Gone;

        (await FluentActions.Awaiting(() => _trainings.OfferAsync()).Should().ThrowAsync<ToolkitException>()).Which.Problem.Should().Be(ToolkitProblem.NotThere);
    }

    // It goes on from what lies there, also when the job is gone.
    [Theory]
    [InlineData("old")]
    [InlineData("OLD")]
    [InlineData("in output")]
    [InlineData("in datasets")]
    [InlineData("a[b]")]
    [InlineData("..")]
    [InlineData("")]
    public async Task ANameThatCannotBe_StartsNothing(string name)
    {
        Directory.CreateDirectory(Path.Combine(_toolkit.Folders.Output, "in output"));
        Directory.CreateDirectory(Path.Combine(Pictures, "in datasets"));

        var (training, problem) = await _trainings.StartAsync(Order(name), null);

        training.Should().BeNull();
        problem.Should().EndWith(".");
        Names(Pictures).Should().Equal("in datasets");
        _toolkit.Calls.Should().NotContain(c => c.StartsWith("create"));
    }

    [Fact]
    public async Task ATemplateThatIsGone_OrCannotBeOne_StartsNothing()
    {
        (await _trainings.StartAsync(Order(template: "gone"), null)).Problem.Should().Contain("not in AI-Toolkit any more");
        _toolkit.Jobs[0] = _toolkit.Jobs[0] with { Config = null };
        (await _trainings.StartAsync(Order(), null)).Problem.Should().Be(TrainingTemplate.WhyNot(null));

        NothingIsLeft();
    }

    [Fact]
    public async Task WhileTheEngineIsNeeded_NothingIsStarted()
    {
        _trainings.WhyNotNow.Should().BeNull();

        _writer.Current = EngineStates.Run(1, 3);
        _trainings.WhyNotNow.Should().Contain("captions");
        (await _trainings.StartAsync(Order(), null)).Should().Be(new TrainingOutcome(null, _trainings.WhyNotNow));
        _writer.Current = EngineStates.Run(1, 3, CaptionRunEnd.Done);
        _trainings.WhyNotNow.Should().BeNull();

        _engine.Current = EngineStates.Installing(3);
        _trainings.WhyNotNow.Should().Contain("installed");
        (await _trainings.StartAsync(Order(), null)).Training.Should().BeNull();
        NothingIsLeft();
    }

    [Fact]
    public async Task Cancelled_WhileThePicturesAreCopied_NothingIsLeft()
    {
        using var cancel = new CancellationTokenSource();

        await FluentActions.Awaiting(() => _trainings.StartAsync(Order(), new Progress(_ => cancel.Cancel()), cancel.Token)).Should().ThrowAsync<OperationCanceledException>();

        NothingIsLeft();
        _log.Log.Lines.Should().Contain(l => l.Message.Contains("stopped"));
    }

    [Theory]
    [InlineData(ToolkitProblem.Refused)]
    [InlineData(ToolkitProblem.NameTaken)]
    public async Task AJobThatIsRefused_LeavesNothing(ToolkitProblem why)
    {
        _toolkit.Before = call => { if (call.StartsWith("create")) throw new ToolkitException(why, "No, says AI-Toolkit."); };

        (await _trainings.StartAsync(Order(), null)).Should().Be(new TrainingOutcome(null, "No, says AI-Toolkit."));

        NothingIsLeft();
    }

    [Fact]
    public async Task PicturesThatCannotBeCopied_LeaveNothing()
    {
        var order = Order();
        File.Delete(_fixture.PathOf("set", "V1", "b.png"));

        var (training, problem) = await _trainings.StartAsync(order, null);

        (training, problem!.Contains("b.png")).Should().Be((null, true));
        NothingIsLeft();
    }

    // The job was made, and the answer never came: a second try would find the name taken, and the first one lie there without its pictures.
    [Fact]
    public async Task AnAnswerThatIsLost_IsLookedFor()
    {
        _toolkit.After = call => { if (call.StartsWith("create")) throw Gone; };

        var (training, problem) = await _trainings.StartAsync(Order(), null);

        (training?.Id, problem).Should().Be(("new", null));
        _toolkit.Jobs[0].Status.Should().Be(ToolkitStatus.Running);
    }

    [Fact]
    public async Task WhenItCannotBeToldWhetherTheJobIsThere_ThePicturesStay()
    {
        var isGone = false;
        _toolkit.Before = _ => { if (isGone) throw Gone; };
        _toolkit.After = call => { if (call.StartsWith("create")) { isGone = true; throw Gone; } };

        var (training, problem) = await _trainings.StartAsync(Order(), null);

        training.Should().BeNull();
        problem.Should().Contain("set_V1").And.Contain("AI-Toolkit");
        Names(Pictures).Should().Equal("set_V1");
    }

    [Theory]
    [InlineData("enqueue")]
    [InlineData("turn on")]
    public async Task AJobThatCannotBeStarted_IsKept_AndSaidWhereItIs(string call)
    {
        _toolkit.Before = c => { if (c.StartsWith(call)) throw Gone; };

        var (training, problem) = await _trainings.StartAsync(Order(), null);

        problem.Should().Contain("in AI-Toolkit").And.Contain(Gone.Message);
        TrainingFile.Read(Version).Trainings.Should().Equal(training!);
        Names(Pictures).Should().Equal("set_V1");
    }

    [Fact]
    public async Task ATrainingThatCannotBeNoted_RunsAllTheSame_AndThatIsSaid()
    {
        _fixture.Write(@"set\V1\.studio-trainings.json", """{"version":99}""");

        var (training, problem) = await _trainings.StartAsync(Order(), null);

        _toolkit.Jobs[0].Status.Should().Be(ToolkitStatus.Running);
        training.Should().NotBeNull();
        problem.Should().Contain("newer Studio");
        _log.Log.Lines.Should().Contain(l => l.Level == LineLevel.Warning);
    }

    // Minutes may lie between the click and here.
    [Fact]
    public async Task CaptionsThatWereBegunMeanwhile_AreNotStopped()
    {
        _engine.Current = EngineStates.Ready(EnginePower.On);
        _toolkit.After = call => { if (call.StartsWith("create")) _writer.Current = EngineStates.Run(1, 3); };

        var (training, problem) = await _trainings.StartAsync(Order(), null);

        training.Should().NotBeNull();
        problem.Should().Contain("captions").And.Contain("in AI-Toolkit");
        _engine.Calls.Should().BeEmpty();
        _toolkit.Jobs[0].Status.Should().Be(ToolkitStatus.Stopped);
    }

    // The new folder is another one then, and the one that came meanwhile is nobody's to change.
    [Fact]
    public async Task AFolderThatComesMeanwhile_IsLeftAlone()
    {
        var progress = new Progress(p => { if (p.Done == 1) { Directory.CreateDirectory(Path.Combine(Pictures, "set_V1")); File.WriteAllText(Path.Combine(Pictures, "set_V1", "mine.png"), "mine"); } });
        _toolkit.Before = call => { if (call.StartsWith("create")) throw Gone; };

        (await _trainings.StartAsync(Order(), progress)).Training.Should().BeNull();

        Names(Path.Combine(Pictures, "set_V1")).Should().Equal("mine.png");
    }

    [Fact]
    public async Task OnlyOneIsStartedAtATime()
    {
        TrainingOutcome? second = null;
        var progress = new Progress(p => { if (p.Done == 1) second = _trainings.StartAsync(Order("another"), null).GetAwaiter().GetResult(); });

        (await _trainings.StartAsync(Order(), progress)).Problem.Should().BeNull();

        second!.Training.Should().BeNull();
        second.Problem.Should().Contain("another training");
        Names(Pictures).Should().Equal("set_V1");
        (await _trainings.StartAsync(Order("another"), null)).Problem.Should().BeNull();
    }

    [Fact]
    public async Task ALook_TellsWhatIsKnown()
    {
        static StartedTraining Of(string id) => new(id, id, DateTime.UtcNow, "", "");
        _toolkit.Before = call => { if (call == "job later") throw Gone; };

        var (jobs, problem) = await _trainings.LookAsync([Of("t"), Of("gone"), Of("later"), Of("t2")]);

        jobs.Keys.Should().BeEquivalentTo("t", "gone");
        (jobs["t"]?.Name, jobs["gone"], problem).Should().Be(("old", null, Gone.Message));
    }

    // Review round 2: a list that is asked every five seconds would fill the console.
    [Fact]
    public async Task AnAiToolkitThatDoesNotAnswer_IsInTheLogOnce()
    {
        static StartedTraining Of(string id) => new(id, id, DateTime.UtcNow, "", "");
        int Lines() => _log.Messages.Count(m => m == "AI-Toolkit does not answer");
        _toolkit.Before = _ => throw Gone;
        await _trainings.LookAsync([Of("t")]);
        await _trainings.LookAsync([Of("t")]);
        await FluentActions.Awaiting(() => _trainings.OfferAsync()).Should().ThrowAsync<ToolkitException>();
        Lines().Should().Be(1);
        _log.Line("AI-Toolkit does not answer").Detail.Should().Contain(Gone.Message);

        _toolkit.Before = null;
        await _trainings.LookAsync([Of("t")]);
        _toolkit.Before = _ => throw Gone;
        await _trainings.LookAsync([Of("t")]);
        Lines().Should().Be(2);
    }

    // Review round 3: an error answer, for a job that was made all the same.
    [Fact]
    public async Task AJobThatWasMade_ThoughTheAnswerWasAnError_KeepsItsPictures()
    {
        _toolkit.After = call => { if (call.StartsWith("create")) throw new ToolkitException(ToolkitProblem.Refused, "500"); };

        (await _trainings.StartAsync(Order(), null)).Training!.Id.Should().Be("new");

        Names(Path.Combine(Pictures, "set_V1")).Should().Equal("a.png", "a.txt", "b.png");
    }

    [Fact]
    public async Task TheQueueOfItsOwnCard_IsTurnedOn()
    {
        _toolkit.Jobs[0] = FakeAiToolkit.Job("t", "old", card: "1");

        (await _trainings.StartAsync(Order(), null)).Problem.Should().BeNull();

        _toolkit.CardsOn.Should().Equal("1");
    }

    // AI-Toolkit's folder is Studio's own: the copy would be a dataset SFW mode shows.
    [Fact]
    public async Task TheCopyOfAnNsfwVersion_AmongStudiosDatasets_IsNsfw()
    {
        _toolkit.Folders = _toolkit.Folders with { Datasets = Path.GetDirectoryName(_fixture.PathOf("set"))! };

        (await _trainings.StartAsync(Order() with { IsNsfw = true }, null)).Problem.Should().BeNull();

        _fixture.Read("set_V1").IsNsfw.Should().BeTrue();
    }

    // Somebody else's job of that name, made in the same moment.
    [Fact]
    public async Task AJobOfThatName_WithOtherPictures_IsNotTakenForTheLostOne()
    {
        _toolkit.Before = call =>
        {
            if (!call.StartsWith("create")) return;
            _toolkit.Jobs.Insert(0, FakeAiToolkit.Job("theirs", "set_V1"));
            throw Gone;
        };

        (await _trainings.StartAsync(Order(), null)).Should().Be(new TrainingOutcome(null, Gone.Message));

        Names(Pictures).Should().BeEmpty();
    }

    [Fact]
    public async Task WhatAiToolkitWouldStopAt_IsNotStarted()
    {
        (await _trainings.StartAsync(Order() with { Prompts = ["for ${5}"] }, null)).Problem.Should().Contain("${");

        NothingIsLeft();
    }

    [Theory]
    [InlineData(ToolkitStatus.Running, "stop t")]
    [InlineData(ToolkitStatus.Queued, "take out t")]
    [InlineData(ToolkitStatus.Completed, "job t")]
    [InlineData(ToolkitStatus.Stopping, "job t")]
    public async Task AStop_IsTheOneItsStateNeeds(ToolkitStatus status, string last)
    {
        _toolkit.Jobs[0] = _toolkit.Jobs[0] with { Status = status };

        (await _trainings.StopAsync("t")).Should().BeNull();

        _toolkit.Calls[^1].Should().Be(last);
    }

    [Fact]
    public async Task AStopThatFails_SaysWhy()
    {
        (await _trainings.StopAsync("gone")).Should().Contain("not in AI-Toolkit any more");
        _toolkit.Before = _ => throw Gone;
        (await _trainings.StopAsync("t")).Should().Be(Gone.Message);
    }

    private sealed class Progress(Action<FileProgress> seen) : IProgress<FileProgress>
    {
        public void Report(FileProgress value) => seen(value);
    }
}
