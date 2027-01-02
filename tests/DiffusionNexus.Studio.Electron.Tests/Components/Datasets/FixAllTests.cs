using Bunit;
using DiffusionNexus.Studio.Core;
using DiffusionNexus.Studio.Core.Datasets;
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

/// <summary>The two boxes under the rating (#220), on real files, with a caption writer the test plays.</summary>
public class FixAllTests : DatasetPagesContext
{
    private const string Refused = "I'm sorry, I can't help with that.";

    private readonly ManualClock _clock = new(DateTimeOffset.UtcNow);

    protected override TimeProvider Clock => _clock;

    public FixAllTests()
    {
        TheEngine.Current = EngineStates.Ready(EnginePower.On);
        for (var i = 0; i < 12; i++)
        {
            Fixture.Picture($@"Robot\V1\{i:00}.png");
            if (i != 1) Fixture.Write($@"Robot\V1\{i:00}.txt", i == 2 ? Refused : $"A robot stands at place number {i}.");
        }
    }

    private string Folder => Fixture.PathOf("Robot", "V1");

    /// <summary>Picture 3 is small, which only the user can change.</summary>
    private IRenderedComponent<IComponent> Page(string step = "check", Func<string, bool>? isMeasured = null, string? trigger = "sks")
    {
        var pictures = Fixture.Content("Robot", 1).Items.Where(i => !i.Media.IsVideo && isMeasured?.Invoke(i.Media.Name) != false).ToDictionary(i => i.Media.Name, i =>
            new PictureMeasure(i.Media.Length, i.Media.LastWriteUtc, MeasureState.Measured, i.Media.Name == "03.png" ? 300 : 1024, i.Media.Name == "03.png" ? 300 : 1024, 1, 1, null, 0, 0, false), StringComparer.OrdinalIgnoreCase);
        CheckFile.Change(Folder, _ => CheckRecord.Empty with
        {
            Settings = CheckSettings.Default with { Trigger = trigger }, Pictures = pictures, IsComplete = true, History = [new CheckedOnce(DateTime.UtcNow, 100, 0, 0, 0)]
        });
        GoTo(step);
        var cut = RenderWithHeader<PageForAddress>();
        cut.WaitForAssertion(() => cut.FindAll(step == "check" ? ".ck-fix" : ".cap-row").Should().NotBeEmpty(), PatientWaits.Guard);
        return cut;
    }

    private void GoTo(string step) => Services.GetRequiredService<NavigationManager>().NavigateTo($"datasets/Robot?v=1&step={step}");

    private CaptionOrder Begin(IRenderedComponent<IComponent> cut)
    {
        var before = Writer.Orders.Count;
        Press(cut, "Fix all");
        cut.WaitForAssertion(() => Writer.Orders.Should().HaveCount(before + 1), PatientWaits.Guard);
        return Writer.Orders[^1];
    }

    private static string Studio(IRenderedComponent<IComponent> cut) => Text(cut, 0);

    private static string You(IRenderedComponent<IComponent> cut) => Text(cut, 1);

    private static string Text(IRenderedComponent<IComponent> cut, int box)
    {
        var at = cut.FindAll(".ck-fix-box")[box];
        return $"{at.QuerySelector(".ck-fix-n")!.TextContent.Trim()}: {at.QuerySelector("p")!.TextContent.Trim()} [{string.Join(", ", at.QuerySelectorAll(".ck-fix-acts > *").Select(b => b.TextContent.Trim()))}]";
    }

    private void Press(IRenderedComponent<IComponent> cut, string text)
    {
        _clock.Advance(TimeSpan.FromSeconds(1));
        Do(cut, () => cut.FindAll("button").Single(b => b.TextContent.Trim() == text).Click());
    }

    /// <summary>The engine has written them, and the files hold the texts.</summary>
    private void Write(IRenderedComponent<IComponent> cut, params string[] texts)
    {
        var run = Writer.Current!;
        for (var i = 0; i < texts.Length; i++) Fixture.Write($@"Robot\V1\{Path.ChangeExtension(run.Entries[i].Target.Media.Name, ".txt")}", texts[i]);
        Do(cut, () => Writer.Current = run with { End = CaptionRunEnd.Done, Entries = [.. run.Entries.Select((e, i) => e with { Step = CaptionStep.Written, Text = texts[i] })] });
    }

    [Fact]
    public void TheBoxes_SayWhoCanDoWhat()
    {
        var cut = Page();

        Studio(cut).Should().Be("2: Writes 2 captions as whole sentences, beginning with “sks”. “Undo all” brings the old ones back. [Fix all]");
        You(cut).Should().Be("1: Studio says at each what would help. [Show]");
    }

    [Fact]
    public void FixAll_WritesJustThese_AsTheCaptionWindowWasLeft()
    {
        var tags = new CaptionAsk(CaptionSubject.Style, CaptionForm.Tags, CaptionAsk.UsuallyNamed).Instruction;
        Settings.Settings = Settings.Settings with { CaptionDialog = new CaptionDialogSetting(tags, 50, "blurry") };
        var cut = Page();
        Studio(cut).Should().Contain("Writes 2 captions as tags, beginning with “sks”.");

        Press(cut, "Fix all");

        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle(), PatientWaits.Guard);
        var order = Writer.Orders.Single();
        order.Targets.Select(t => (t.Media.Name, t.Text)).Should().Equal(("01.png", ""), ("02.png", Refused));
        order.Wish.Should().Be(new CaptionWish(tags, "sks", 50, "blurry"));
        cut.WaitForAssertion(() => Studio(cut).Should().StartWith("2: Writing").And.EndWith("[Stop]"), PatientWaits.Guard);
    }

    [Fact]
    public void WhenItIsDone_ItSaysWhatCameOfIt_AndTheRatingFollows()
    {
        var cut = Page();
        Press(cut, "Fix all");
        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle(), PatientWaits.Guard);

        Write(cut, "A robot waves from a hill.", Refused);

        cut.WaitForAssertion(() => Studio(cut).Should().Be("0: 2 captions written. 1 is still doubted: see “Only you”. [Undo all]"), PatientWaits.Guard);
        You(cut).Should().StartWith("2:");
        cut.FindAll(".ck-row").Single(r => r.TextContent.Contains("02.png")).QuerySelector(".ck-solve")!.TextContent.Should().Be("You: Studio has written it, and it is still doubted. Write it yourself, or say that it is fine.");
    }

    [Fact]
    public void UndoAll_TakesThemBack()
    {
        var cut = Page();
        Begin(cut);
        Write(cut, "A robot waves from a hill.", "A robot sits by the sea.");
        cut.WaitForAssertion(() => Studio(cut).Should().StartWith("0:"), PatientWaits.Guard);

        Press(cut, "Undo all");

        cut.WaitForAssertion(() => Studio(cut).Should().StartWith("2: Writes 2 captions").And.EndWith("[Fix all]"), PatientWaits.Guard);
        File.ReadAllText(Path.Combine(Folder, "02.txt")).Should().Be(Refused);
        Writer.Current.Should().BeNull();
    }

    [Fact]
    public void Show_ListsWhatOnlyTheUserCanDo()
    {
        var cut = Page();

        Press(cut, "Show");

        cut.WaitForAssertion(() => cut.Find(".ck-filters .on").TextContent.Trim().Should().Be("Only you 1"), PatientWaits.Guard);
        cut.Find(".ck-row .ck-solve").TextContent.Should().Be("You: bring a larger one, or rate it Trash.");
    }

    // Studio would do nothing at the click, and nobody would know why.
    [Fact]
    public void WithoutAnEngine_ItSaysSo_AndLeadsThere()
    {
        TheEngine.Current = EngineStates.None;
        var cut = Page();

        Studio(cut).Should().Be("2: Studio needs its engine for that, and it is not ready. [Get it ready]");
        cut.Find(".ck-fix a").GetAttribute("href").Should().Contain("step=captions");
    }

    [Fact]
    public void WhileOtherCaptionsAreWritten_ItWaits()
    {
        var cut = Page();
        Do(cut, () => Writer.Current = EngineStates.Run(0, 3));

        cut.WaitForAssertion(() => Studio(cut).Should().StartWith("2: Studio is writing other captions right now."), PatientWaits.Guard);
        cut.FindAll(".ck-fix .go").Should().OnlyContain(b => b.HasAttribute("disabled"));
    }

    // "Stop" stands where "Fix all" stood.
    [Fact]
    public void ADoubleClick_BeginsIt_AndDoesNotStopIt()
    {
        var cut = Page();
        Press(cut, "Fix all");
        cut.WaitForAssertion(() => Studio(cut).Should().EndWith("[Stop]"), PatientWaits.Guard);

        Do(cut, () => cut.Find(".ck-fix-acts button").Click());

        Writer.Calls.Should().NotContain("stop");
        Press(cut, "Stop");
        Writer.Calls.Should().Contain("stop");
    }

    // The next one would only be tried for ever.
    [Fact]
    public void WithNothingLeftForStudio_TheButtonIsOff()
    {
        Fixture.Write(@"Robot\V1\01.txt", "A robot waves from a hill.");
        Fixture.Write(@"Robot\V1\02.txt", "A robot sits by the sea.");

        var cut = Page();

        Studio(cut).Should().Be("0: Nothing at the moment. [Fix all]");
        cut.Find(".ck-fix .go").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void WhileATrainingRuns_ItAsksFirst()
    {
        Watch.Set(new WatchState([new Watched(@"X:\other", new StartedTraining("1", "secret", DateTime.UtcNow, "", ""), FakeAiToolkit.Job("1", "secret", ToolkitStatus.Running))], [], false));
        var cut = Page();

        Press(cut, "Fix all");
        cut.WaitForAssertion(() => cut.Find(".dlg").TextContent.Should().Contain("A training runs on this PC."), PatientWaits.Guard);
        Writer.Orders.Should().BeEmpty();

        Press(cut, "Write anyway");
        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle().Which.Targets.Should().HaveCount(2), PatientWaits.Guard);
    }

    // Two numbers for one thing would be one too many.
    [Fact]
    public void TheBoxes_CountAsTheFiltersDo()
    {
        Fixture.Write(@"Robot\V1\04.txt", "A robot waves to us.");
        Fixture.Write(@"Robot\V1\05.txt", "A robot waves to us.");
        var cut = Page();

        var filters = cut.FindAll(".ck-filters button").Select(b => b.TextContent.Trim()).ToList();

        filters[1].Should().Be($"Studio can do {cut.FindAll(".ck-fix-n")[0].TextContent.Trim()}").And.Be("Studio can do 3");
        filters[2].Should().Be($"Only you {cut.FindAll(".ck-fix-n")[1].TextContent.Trim()}");
        Studio(cut).Should().Contain("Writes 4 captions");
    }

    // All files are others than the check had seen, e.g. of a folder that was copied.
    [Fact]
    public void WithNothingLookedAt_ItDoesNotSayThatAllIsWell()
    {
        var cut = Page();
        foreach (var file in Directory.GetFiles(Folder, "*.png")) File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-3));

        Do(cut, () => Services.GetRequiredService<DiffusionNexus.Studio.Electron.Services.WindowFocus>().RaiseReturned());

        cut.WaitForAssertion(() => Studio(cut).Should().Be("0: Nobody knows yet: check first. [Fix all]"), PatientWaits.Guard);
        You(cut).Should().Be("0: Nobody knows yet: check first. []");
    }

    // ---------- what the first review found ----------

    // What is about the whole set is only about the pictures the check has seen.
    [Theory]
    [InlineData("")]
    [InlineData("A robot waves to us.")]
    public void PicturesNobodyHasChecked_KeepTheirCaptions(string onAll)
    {
        for (var i = 0; i < 12; i++) Fixture.Write($@"Robot\V1\{i:00}.txt", onAll);
        for (var i = 20; i < 23; i++)
        {
            Fixture.Picture($@"Robot\V1\{i}.png");
            Fixture.Write($@"Robot\V1\{i}.txt", $"My own careful text number {i}.");
        }

        var cut = Page(isMeasured: n => string.CompareOrdinal(n, "12") < 0);

        Studio(cut).Should().StartWith("1: Writes 12 captions");
        Begin(cut).Targets.Should().HaveCount(12).And.OnlyContain(t => t.Text == onAll);
    }

    [Fact]
    public void ACaptionThatIsTypedAfterTheClick_IsNotReplaced()
    {
        var asked = new TaskCompletionSource<CardIsFull?>();
        Writer.TooFull = () => asked.Task;
        var cut = Page();
        Press(cut, "Fix all");
        cut.WaitForAssertion(() => Writer.Calls.Should().Contain("too full"), PatientWaits.Guard);

        Do(cut, () => cut.FindAll(".ck-row").First(r => r.TextContent.Contains("02.png")).QuerySelector("textarea")!.Change("A red robot I described myself."));
        cut.WaitForAssertion(() => Studio(cut).Should().StartWith("1:"), PatientWaits.Guard);
        Do(cut, () => asked.SetResult(null));

        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle(), PatientWaits.Guard);
        Writer.Orders[0].Targets.Select(t => t.Media.Name).Should().Equal("01.png");
    }

    // The buttons change by themselves when a run ends.
    [Fact]
    public void AClickOnStopThatComesTooLate_TakesNothingBack()
    {
        var cut = Page();
        Begin(cut);
        cut.WaitForAssertion(() => Studio(cut).Should().EndWith("[Stop]"), PatientWaits.Guard);
        _clock.Advance(TimeSpan.FromMinutes(5));
        Write(cut, "A robot waves from a hill.", "A robot sits by the sea.");
        cut.WaitForAssertion(() => Studio(cut).Should().EndWith("[Undo all]"), PatientWaits.Guard);

        _clock.Advance(TimeSpan.FromMilliseconds(50));
        Do(cut, () => cut.Find(".ck-fix-acts button").Click());

        Writer.Calls.Should().NotContain("take fixes back");
    }

    [Fact]
    public void WhoComesBackLater_StillSeesTheResult_AndCanUndoIt()
    {
        Fixture.Write(@"Robot\V1\01.txt", "A robot waves from a hill.");
        var order = new CaptionOrder("Robot", Fixture.Read("Robot").Versions.Single(v => v.Number == 1), [new CaptionTarget(Fixture.Content("Robot", 1).Items.Single(i => i.Media.Name == "02.png").Media, "x")], new CaptionWish("x", "", null, "")) { IsFix = true };
        Writer.Current = EngineStates.Run(order, CaptionRunEnd.Done, (CaptionStep.Written, Refused));

        var cut = Page();

        Studio(cut).Should().Be("0: 1 caption written. 1 is still doubted: see “Only you”. [Undo all]");
        Do(cut, () => GoTo("captions"));
        cut.WaitForAssertion(() => cut.Find(".cw-run").TextContent.Should().Contain("Take it back"), PatientWaits.Guard);
    }

    [Fact]
    public void WhatAnotherStepHasWritten_IsNoResultOfFixAll()
    {
        var order = new CaptionOrder("Robot", Fixture.Read("Robot").Versions.Single(v => v.Number == 1), [new CaptionTarget(Fixture.Content("Robot", 1).Items.Single(i => i.Media.Name == "02.png").Media, "x")], new CaptionWish("x", "", null, ""));
        Writer.Current = EngineStates.Run(order, CaptionRunEnd.Done, (CaptionStep.Written, Refused));

        Studio(Page()).Should().StartWith("1: Writes 1 caption").And.EndWith("[Fix all]", "the refusal is the engine's own, and only picture 1 is left");
    }

    // "Show" scrolls, and then a row is under the mouse.
    [Fact]
    public void TheSecondClickOnShow_IsNoAnswerToARow()
    {
        var cut = Page();
        Press(cut, "Show");

        _clock.Advance(TimeSpan.FromMilliseconds(100));
        Do(cut, () => cut.FindAll(".ck-row button").First(b => b.TextContent.Contains("Trash")).Click());

        cut.FindAll(".ck-row .ck-trash.on").Should().BeEmpty();
        JSInterop.Invocations.Should().Contain(i => i.Identifier == "dnShell.scrollToTop");
    }

    [Fact]
    public void AnotherPictureUnderTheName_IsNotWhatStudioWroteFor()
    {
        var cut = Page();
        Begin(cut);
        Write(cut, "A robot waves from a hill.", Refused);
        cut.WaitForAssertion(() => You(cut).Should().StartWith("2:"), PatientWaits.Guard);

        File.SetLastWriteTimeUtc(Path.Combine(Folder, "02.png"), DateTime.UtcNow.AddDays(-3));
        CheckFile.Change(Folder, r => r with { Pictures = Fixture.Content("Robot", 1).Items.ToDictionary(i => i.Media.Name, i => r.Pictures[i.Media.Name] with { LastWriteUtc = i.Media.LastWriteUtc }, StringComparer.OrdinalIgnoreCase) });
        Do(cut, () => Services.GetRequiredService<DiffusionNexus.Studio.Electron.Services.WindowFocus>().RaiseReturned());

        cut.WaitForAssertion(() => cut.FindAll(".ck-filters button")[1].TextContent.Trim().Should().Be("Studio can do 1"), PatientWaits.Guard);
    }

    // The line would change its length, and push what is below it.
    [Fact]
    public void WhatARowSaysOfItsSolution_StaysWhenItIsSettled()
    {
        var cut = Page();
        Begin(cut);
        Write(cut, "A robot waves from a hill.", Refused);
        cut.WaitForAssertion(() => You(cut).Should().StartWith("2:"), PatientWaits.Guard);
        string Line() => Row(cut, "02.png").QuerySelector(".ck-solve")!.TextContent;
        Line().Should().StartWith("You: Studio has written it");

        _clock.Advance(TimeSpan.FromSeconds(1));
        Do(cut, () => Row(cut, "02.png").QuerySelectorAll("button").Single(b => b.TextContent.Trim() == "It's fine").Click());
        cut.WaitForAssertion(() => Row(cut, "02.png").TextContent.Should().Contain("Ignored"), PatientWaits.Guard);
        Line().Should().StartWith("You: Studio has written it");

        Do(cut, () => Row(cut, "02.png").QuerySelector("textarea")!.Change("A red robot I described myself."));
        cut.WaitForAssertion(() => Row(cut, "02.png").TextContent.Should().Contain("In order now"), PatientWaits.Guard);
        Line().Should().StartWith("You: Studio has written it");
    }

    // Of this run, not of the one before it.
    [Fact]
    public void TheResult_IsThatOfThisRunAlone()
    {
        var cut = Page();
        Begin(cut);
        Write(cut, "A robot waves from a hill.", Refused);
        cut.WaitForAssertion(() => Studio(cut).Should().Contain("1 is still doubted"), PatientWaits.Guard);

        Do(cut, () => cut.FindAll(".ck-filters button").First().Click());
        File.Delete(Path.Combine(Folder, "05.txt"));
        Do(cut, () => Services.GetRequiredService<DiffusionNexus.Studio.Electron.Services.WindowFocus>().RaiseReturned());
        cut.WaitForAssertion(() => Studio(cut).Should().StartWith("1:"), PatientWaits.Guard);
        Begin(cut).Targets.Select(t => t.Media.Name).Should().Equal("05.png");
        Write(cut, "A robot with a lamp.");

        cut.WaitForAssertion(() => Studio(cut).Should().Be("0: 1 caption written. [Undo all]"), PatientWaits.Guard);
    }

    [Fact]
    public void WhatCouldNotBeTakenBack_IsWhatIsStillWritten()
    {
        var cut = Page();
        Begin(cut);
        Write(cut, "A robot waves from a hill.", "A robot sits by the sea.");
        cut.WaitForAssertion(() => Studio(cut).Should().StartWith("0: 2 captions written."), PatientWaits.Guard);
        Writer.Held.Add("02.txt");

        Press(cut, "Undo all");

        cut.WaitForAssertion(() => Studio(cut).Should().Be("1: 1 caption written. “Fix all” writes 1 caption as whole sentences. [Undo all, Fix all]"), PatientWaits.Guard);
    }

    [Fact]
    public void PicturesThatShareACaption_AreOneToWrite()
    {
        Fixture.Picture(@"Robot\V1\01.webp");

        var cut = Page();

        Studio(cut).Should().Contain("Writes 2 captions");
        Begin(cut).Targets.Should().HaveCount(2);
    }

    // The caption window may have been left another way meanwhile.
    [Fact]
    public void HowItWrites_IsReadAgainWhenTheStepIsOpened()
    {
        var cut = Page("captions");
        Settings.Settings = Settings.Settings with { CaptionDialog = new CaptionDialogSetting(new CaptionAsk(CaptionSubject.Style, CaptionForm.Tags, CaptionAsk.UsuallyNamed).Instruction, 50, "") };
        Do(cut, () => GoTo("check"));
        cut.WaitForAssertion(() => Studio(cut).Should().Contain("as tags"), PatientWaits.Guard);

        Do(cut, () => GoTo("captions"));
        Settings.Settings = Settings.Settings with { CaptionDialog = CaptionDialogSetting.Default };
        Do(cut, () => GoTo("check"));

        cut.WaitForAssertion(() => Studio(cut).Should().Contain("as whole sentences"), PatientWaits.Guard);
    }

    // ---------- what the second review found ----------

    // Nobody sees the trigger word before the captions are written, so it comes from those that stay.
    [Theory]
    [InlineData("Sorry, I can't help with that.", "")]
    [InlineData("1girl, solo, smile, standing", "")]
    public void TheTriggerWord_IsNeverOneOfTheCaptionsThatGo(string onAll, string expected)
    {
        for (var i = 0; i < 12; i++) Fixture.Write($@"Robot\V1\{i:00}.txt", onAll);

        Begin(Page(trigger: null)).Wish.Trigger.Should().Be(expected);
    }

    [Fact]
    public void TheTriggerWord_IsThatOfTheCaptionsThatStay_AndTheBoxNamesIt()
    {
        for (var i = 3; i < 12; i++) Fixture.Write($@"Robot\V1\{i:00}.txt", $"ohwx, a robot at place number {i}.");
        Fixture.Write(@"Robot\V1\00.txt", "ohwx, a robot waves.");
        var cut = Page(trigger: null);

        Studio(cut).Should().Contain("beginning with “ohwx”.");
        Begin(cut).Wish.Trigger.Should().Be("ohwx");
    }

    [Fact]
    public void UndoAll_BringsBackWhatSeveralRunsHaveWritten()
    {
        var cut = Page();
        Begin(cut);
        Fixture.Write(@"Robot\V1\01.txt", "A robot waves from a hill.");
        Do(cut, () => Writer.Current = Writer.Current! with { End = CaptionRunEnd.Stopped, Entries = [Writer.Current.Entries[0] with { Step = CaptionStep.Written, Text = "A robot waves from a hill." }, Writer.Current.Entries[1]] });
        cut.WaitForAssertion(() => Studio(cut).Should().StartWith("1: Stopped. 1 caption written. “Fix all” writes 1 caption"), PatientWaits.Guard);
        Begin(cut).Targets.Select(t => t.Media.Name).Should().Equal("02.png");
        Write(cut, "A robot sits by the sea.");
        cut.WaitForAssertion(() => Studio(cut).Should().StartWith("0: 1 caption written."), PatientWaits.Guard);

        Press(cut, "Undo all");

        cut.WaitForAssertion(() => Studio(cut).Should().StartWith("2: Writes 2 captions"), PatientWaits.Guard);
        File.ReadAllText(Path.Combine(Folder, "01.txt")).Should().BeEmpty();
        File.ReadAllText(Path.Combine(Folder, "02.txt")).Should().Be(Refused);
    }

    // One written in the Captions step, or its bar closed there, is no reason to keep the others.
    [Fact]
    public void UndoAll_StaysWhenTheRunIsForgotten()
    {
        var cut = Page();
        Begin(cut);
        Write(cut, "A robot waves from a hill.", "A robot sits by the sea.");
        cut.WaitForAssertion(() => Studio(cut).Should().EndWith("[Undo all]"), PatientWaits.Guard);

        Do(cut, Writer.Dismiss);

        cut.WaitForAssertion(() => Studio(cut).Should().Be("0: Nothing at the moment. [Undo all, Fix all]"), PatientWaits.Guard);
    }

    [Fact]
    public void WhatIsCalledFine_OrTrash_WhileItWrites_IsLeftAlone()
    {
        var cut = Page();
        Begin(cut);
        cut.WaitForAssertion(() => Studio(cut).Should().EndWith("[Stop]"), PatientWaits.Guard);

        _clock.Advance(TimeSpan.FromSeconds(1));
        Do(cut, () => Row(cut, "02.png").QuerySelectorAll("button").Single(b => b.TextContent.Trim() == "It's fine").Click());
        cut.WaitForAssertion(() => Writer.LeftAlone.Should().Equal("02.png"), PatientWaits.Guard);

        _clock.Advance(TimeSpan.FromSeconds(1));
        Do(cut, () => Row(cut, "01.png").QuerySelector(".ck-trash")!.Click());
        cut.WaitForAssertion(() => Writer.LeftAlone.Should().Contain("01.png"), PatientWaits.Guard);
    }

    private static AngleSharp.Dom.IElement Row(IRenderedComponent<IComponent> cut, string picture) => cut.FindAll(".ck-row").Single(r => r.QuerySelector(".cap-name span")?.TextContent == picture);

    [Fact]
    public void WhatTheUserWritesAfterStudio_IsNotWrittenAnew()
    {
        var cut = Page();
        Begin(cut);
        Write(cut, "A robot waves from a hill.", Refused);
        cut.WaitForAssertion(() => You(cut).Should().StartWith("2:"), PatientWaits.Guard);

        Do(cut, () => Row(cut, "02.png").QuerySelector("textarea")!.Change("I cannot describe this image."));

        cut.WaitForAssertion(() => File.ReadAllText(Path.Combine(Folder, "02.txt")).Should().Contain("cannot"), PatientWaits.Guard);
        cut.WaitForAssertion(() => Row(cut, "02.png").QuerySelector(".ck-solve")!.TextContent.Should().Be("You: have a look at it, and say when it is fine."), PatientWaits.Guard);
        Studio(cut).Should().StartWith("0:");
    }

    // The link and the button stand in one place, and the engine gets ready by itself.
    [Fact]
    public void AClickOnGetItReadyThatComesTooLate_BeginsNothing()
    {
        TheEngine.Current = new EngineState(EngineStage.NotLooked, EnginePower.Off, null, null, null, null, null);
        var cut = Page();
        cut.WaitForAssertion(() => Studio(cut).Should().EndWith("[Get it ready]"), PatientWaits.Guard);
        _clock.Advance(TimeSpan.FromMinutes(1));
        Do(cut, () => TheEngine.Current = EngineStates.Ready(EnginePower.On));
        cut.WaitForAssertion(() => Studio(cut).Should().EndWith("[Fix all]"), PatientWaits.Guard);

        _clock.Advance(TimeSpan.FromMilliseconds(50));
        Do(cut, () => cut.Find(".ck-fix-acts button").Click());
        Writer.Calls.Should().NotContain("too full");

        Begin(cut);
    }

    // The button beside it would jump to its place.
    [Fact]
    public void WhileItWrites_TheButtonsOfARowStay()
    {
        var cut = Page();
        string[] Buttons() => [.. Row(cut, "02.png").QuerySelectorAll(".ck-acts button").Select(b => b.TextContent.Trim())];
        var before = Buttons();
        before[0].Should().Be("Write a better caption");

        Begin(cut);

        cut.WaitForAssertion(() => Studio(cut).Should().EndWith("[Stop]"), PatientWaits.Guard);
        Buttons().Should().Equal(before);
        Row(cut, "02.png").QuerySelector(".ck-acts button")!.HasAttribute("disabled").Should().BeTrue();
        JSInterop.Invocations["dnShell.holdPlace"].Should().ContainSingle();
    }

    [Fact]
    public void WhatDidNotWork_IsSaid_AndWhereTheReasonIs()
    {
        var cut = Page();
        Begin(cut);

        Do(cut, () => Writer.Current = Writer.Current! with
        {
            End = CaptionRunEnd.Failed, Problem = "The engine ended by itself twice. The Console says why.",
            Entries = [Writer.Current.Entries[0] with { Step = CaptionStep.Failed, Why = "No." }, Writer.Current.Entries[1] with { Step = CaptionStep.Skipped, Why = "Left." }]
        });

        cut.WaitForAssertion(() => Studio(cut).Should().StartWith("2: The engine ended by itself twice. The Console says why. No caption was written. 1 did not work: the Captions step says why. 1 was left as it is."), PatientWaits.Guard);
    }
}
