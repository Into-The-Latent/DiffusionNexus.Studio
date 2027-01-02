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
    private IRenderedComponent<IComponent> Page(string step = "check")
    {
        var pictures = Fixture.Content("Robot", 1).Items.Where(i => !i.Media.IsVideo).ToDictionary(i => i.Media.Name, i =>
            new PictureMeasure(i.Media.Length, i.Media.LastWriteUtc, MeasureState.Measured, i.Media.Name == "03.png" ? 300 : 1024, i.Media.Name == "03.png" ? 300 : 1024, 1, 1, null, 0, 0, false), StringComparer.OrdinalIgnoreCase);
        CheckFile.Change(Folder, _ => CheckRecord.Empty with
        {
            Settings = CheckSettings.Default with { Trigger = "sks" }, Pictures = pictures, IsComplete = true, History = [new CheckedOnce(DateTime.UtcNow, 100, 0, 0, 0)]
        });
        Services.GetRequiredService<NavigationManager>().NavigateTo($"datasets/Robot?v=1&step={step}");
        var cut = RenderWithHeader<PageForAddress>();
        cut.WaitForAssertion(() => cut.FindAll(step == "check" ? ".ck-fix" : ".cap-row").Should().NotBeEmpty(), PatientWaits.Guard);
        return cut;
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

        Studio(cut).Should().Be("2: Writes 2 captions as whole sentences. “Undo all” brings the old ones back. [Fix all]");
        You(cut).Should().Be("1: Studio says at each what would help. [Show]");
    }

    [Fact]
    public void FixAll_WritesJustThese_AsTheCaptionWindowWasLeft()
    {
        var tags = new CaptionAsk(CaptionSubject.Style, CaptionForm.Tags, CaptionAsk.UsuallyNamed).Instruction;
        Settings.Settings = Settings.Settings with { CaptionDialog = new CaptionDialogSetting(tags, 50, "blurry") };
        var cut = Page();
        Studio(cut).Should().Contain("Writes 2 captions as tags.");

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
        Press(cut, "Fix all");
        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle(), PatientWaits.Guard);
        Write(cut, "A robot waves from a hill.", "A robot sits by the sea.");
        cut.WaitForAssertion(() => Studio(cut).Should().StartWith("0:"), PatientWaits.Guard);

        Writer.TakenBack = new TakenBack(2, 0, 0);
        Writer.TakingBack = run =>
        {
            File.Delete(Path.Combine(Folder, "01.txt"));
            Fixture.Write(@"Robot\V1\02.txt", Refused);
            return run with { Entries = [.. run.Entries.Select(e => e with { IsTakenBack = true })] };
        };
        Press(cut, "Undo all");

        cut.WaitForAssertion(() => Studio(cut).Should().StartWith("2: Writes 2 captions").And.EndWith("[Fix all]"), PatientWaits.Guard);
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
}
