using Bunit;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Electron.Services.Training;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Engine;
using DiffusionNexus.Studio.Engine.Captions;
using DiffusionNexus.Studio.Engine.Running;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Datasets;

/// <summary>"Write a better caption" beside a finding (#139): nothing is saved before the user has read it.</summary>
public class BetterCaptionTests : DatasetPagesContext
{
    // A caption that is surely a fault, so its row is there.
    private const string Refusal = "I'm sorry, I can't help with that.";

    private readonly List<(string Picture, CaptionWish Wish)> _tries = [];

    public BetterCaptionTests()
    {
        TheEngine.Current = EngineStates.Ready(EnginePower.On);
        for (var i = 0; i < 3; i++)
        {
            Fixture.Picture($@"Robot\V1\{i}.png");
            Fixture.Write($@"Robot\V1\{i}.txt", i < 2 ? Refusal : "sks, a robot");
        }

        var pictures = Fixture.Content("Robot", 1).Items.ToDictionary(
            i => i.Media.Name, i => new PictureMeasure(i.Media.Length, i.Media.LastWriteUtc, MeasureState.Measured, 1024, 1024, 1, 1, null, 0, 0, false));
        CheckFile.Change(Folder, _ => CheckRecord.Empty with
        {
            Settings = CheckSettings.Default with { Trigger = "sks" }, Pictures = pictures, IsComplete = true, History = [new CheckedOnce(DateTime.UtcNow, 0, 0, 0, 0)]
        });
        Writer.Try = (media, wish, _) =>
        {
            _tries.Add((media.Name, wish));
            return Task.FromResult("sks, a better text");
        };
    }

    private string Folder => Fixture.PathOf("Robot", "V1");

    private string Text(int i) => File.ReadAllText(Path.Combine(Folder, $"{i}.txt"));

    private IRenderedComponent<IComponent> Page()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("datasets/Robot?v=1&step=check");
        var cut = RenderWithHeader<PageForAddress>();
        cut.WaitForAssertion(() => cut.FindAll(".ck-row").Should().NotBeEmpty(), PatientWaits.Guard);
        return cut;
    }

    private static void Press(IRenderedComponent<IComponent> cut, string text, int which = 0) =>
        Do(cut, () => cut.FindAll("button").Where(b => b.TextContent.Trim() == text).ElementAt(which).Click());

    [Fact]
    public void ATry_StandsBesideTheOldText_AndIsSavedOnlyWithUseIt()
    {
        var cut = Page();

        Press(cut, "Write a better caption");

        cut.WaitForAssertion(() => cut.Find(".ck-new").TextContent.Should().Contain("sks, a better text"), PatientWaits.Guard);
        cut.Find(".ck-old").TextContent.Should().Contain("I'm sorry");
        _tries.Should().Equal(("0.png", new CaptionWish(CaptionDialogSetting.Default.Instruction, "sks", CaptionDialogSetting.Default.MostWords, CaptionDialogSetting.Default.LeaveOut)));
        Text(0).Should().Be(Refusal);

        Press(cut, "Use it");

        cut.WaitForAssertion(() => cut.FindAll(".ck-row")[0].QuerySelector(".ck-state")!.TextContent.Trim().Should().Be("In order now"), PatientWaits.Guard);
        Text(0).Should().Be("sks, a better text");
        cut.FindAll(".ck-better").Should().BeEmpty();

        Do(cut, () => cut.FindAll(".ck-row")[0].QuerySelector(".cap-undo")!.Click());
        cut.WaitForAssertion(() => Text(0).Should().Be(Refusal), PatientWaits.Guard);
    }

    [Fact]
    public void LeaveIt_ChangesNothing_AndTheCardGetsItsMemoryBackAtTheEnd()
    {
        var cut = Page();
        Press(cut, "Write a better caption");
        cut.WaitForAssertion(() => cut.Find(".ck-new").TextContent.Should().Contain("better"), PatientWaits.Guard);

        Press(cut, "Leave it");
        cut.FindAll(".ck-better").Should().BeEmpty();
        Text(0).Should().Be(Refusal);
        Writer.Calls.Should().NotContain("done trying", "the next one may follow at once");

        Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo("datasets/Robot?v=1&step=images"));
        cut.WaitForAssertion(() => Writer.Calls.Should().Contain("done trying"), PatientWaits.Guard);
    }

    [Fact]
    public void AFullCard_IsAQuestion()
    {
        Writer.TooFull = () => Task.FromResult<CardIsFull?>(new CardIsFull(11 * EngineStates.GB, new CardMemory(3 * EngineStates.GB, [])));
        var cut = Page();

        Press(cut, "Write a better caption");
        cut.WaitForAssertion(() => cut.Find(".ck-better").TextContent.Should().Contain("3.0 GB").And.Contain("11.0 GB"), PatientWaits.Guard);
        _tries.Should().BeEmpty();

        Press(cut, "Try it anyway");
        cut.WaitForAssertion(() => cut.Find(".ck-new").TextContent.Should().Contain("better"), PatientWaits.Guard);
        Writer.Calls.Should().Equal("too full", "anyway", "try");
    }

    // Here the click itself starts the engine, so it is a question (#151).
    [Fact]
    public void WhileATrainingRuns_TheEngineIsNotStartedUnasked()
    {
        Watch.Set(new WatchState([new Watched(@"X:\other",
            new StartedTraining("1", "secret", DateTime.UtcNow, "", ""), FakeAiToolkit.Job("1", "secret", ToolkitStatus.Running))], [], false));
        var cut = Page();
        Press(cut, "Write a better caption");
        cut.WaitForAssertion(() => cut.Find(".ck-better .tr-runs").TextContent.Trim().Should()
            .Be("A training runs on this PC. Captions need the graphics card too, and may end it."), PatientWaits.Guard);
        _tries.Should().BeEmpty();
        Do(cut, () => Watch.Set(WatchState.Empty));
        Do(cut, () => cut.Find(".ck-better .tr-runs").TextContent.Trim().Should().NotBeEmpty("two buttons without a question"));

        Press(cut, "Try it anyway");

        cut.WaitForAssertion(() => cut.Find(".ck-new").TextContent.Should().Contain("sks, a better text"), PatientWaits.Guard);
        _tries.Should().ContainSingle();
        Press(cut, "Another one");
        cut.WaitForAssertion(() => _tries.Should().HaveCount(2, "it was asked once"), PatientWaits.Guard);
    }

    [Fact]
    public void AFailedTry_SaysWhy_AndCanBeTriedAgain()
    {
        var works = Writer.Try;
        Writer.Try = (_, _, _) => Task.FromException<string>(new CaptionException("The engine ended."));
        var cut = Page();
        Press(cut, "Write a better caption");
        cut.WaitForAssertion(() => cut.Find(".ck-better [role=alert]").TextContent.Should().Contain("The engine ended."), PatientWaits.Guard);

        Writer.Try = works;
        Press(cut, "Try again");
        cut.WaitForAssertion(() => cut.Find(".ck-new").TextContent.Should().Contain("better"), PatientWaits.Guard);
    }

    // One at a time: the engine writes one, and the answer of the first is not wanted any more.
    [Fact]
    public void AnotherPicture_EndsTheTryBefore()
    {
        var first = new TaskCompletionSource<string>();
        var works = Writer.Try;
        CancellationToken token = default;
        Writer.Try = (_, _, ct) =>
        {
            token = ct;
            return first.Task.WaitAsync(ct);
        };
        var cut = Page();
        Press(cut, "Write a better caption");
        cut.WaitForAssertion(() => token.CanBeCanceled.Should().BeTrue(), PatientWaits.Guard);

        Writer.Try = works;
        Press(cut, "Write a better caption");

        cut.WaitForAssertion(() => cut.Find(".ck-new").TextContent.Should().Contain("better"), PatientWaits.Guard);
        token.IsCancellationRequested.Should().BeTrue();
        cut.FindAll(".ck-better").Should().ContainSingle();
        _tries.Single().Picture.Should().Be("1.png");
    }

    // The engine takes a moment to end what it is at, and refuses a second one until then.
    [Fact]
    public void AnotherPicture_WaitsUntilTheTryBeforeHasEnded()
    {
        var ending = new TaskCompletionSource<string>();
        var works = Writer.Try;
        var busy = false;
        Writer.Try = (media, wish, ct) =>
        {
            if (busy) return Task.FromException<string>(new CaptionException("Studio is writing captions now."));
            if (media.Name != "0.png") return works(media, wish, ct);

            busy = true;
            return ending.Task;
        };
        var cut = Page();
        Press(cut, "Write a better caption");
        cut.WaitForAssertion(() => busy.Should().BeTrue(), PatientWaits.Guard);

        Press(cut, "Write a better caption");
        cut.Find(".ck-better").TextContent.Should().Contain("The engine looks at the picture");
        busy = false;
        ending.SetCanceled();

        cut.WaitForAssertion(() => cut.Find(".ck-new").TextContent.Should().Contain("better"), PatientWaits.Guard);
        _tries.Single().Picture.Should().Be("1.png");
    }

    [Fact]
    public void WithoutAnEngine_ThereIsNoButton()
    {
        TheEngine.Current = EngineStates.None;

        Page().FindAll("button").Should().NotContain(b => b.TextContent.Trim() == "Write a better caption");
    }
}
