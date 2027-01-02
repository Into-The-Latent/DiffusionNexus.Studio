using System.Text.RegularExpressions;
using AngleSharp.Dom;
using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Electron.Components.Pages.Datasets;
using DiffusionNexus.Studio.Electron.Components.Viewer;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Training;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Engine;
using DiffusionNexus.Studio.Engine.Captions;
using DiffusionNexus.Studio.Engine.Running;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Datasets;

/// <summary>The engine writes the captions of the open version (#117): the page around a run, on real files, with a writer the test plays.</summary>
public class DatasetCaptionsTests : DatasetPagesContext
{
    public DatasetCaptionsTests()
    {
        TheEngine.Current = EngineStates.Ready(EnginePower.On);
        Fixture.Picture(@"Robot\V1\old.png");
        Fixture.Picture(@"Robot\V2\a.png");
        Fixture.Write(@"Robot\V2\a.txt", "caption a");
        Fixture.Picture(@"Robot\V2\b.png");
        Fixture.Picture(@"Robot\V2\c.png");
        Fixture.Write(@"Robot\V2\clip.mp4");
    }

    private IRenderedComponent<IComponent> Page(string address = "datasets/Robot?step=captions")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(address);
        var cut = RenderWithHeader<PageForAddress>();
        cut.WaitForAssertion(() => cut.FindAll(".cap-row, .sgrid-tile").Should().NotBeEmpty());
        return cut;
    }

    private void GoTo(IRenderedComponent<IComponent> cut, string address) =>
        Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo(address));

    private static IElement Row(IRenderedComponent<IComponent> cut, string name) =>
        cut.FindAll(".cap-row").Single(r => r.QuerySelector(".cap-name")!.TextContent == name);

    private static string Box(IRenderedComponent<IComponent> cut, string name) => Row(cut, name).QuerySelector("textarea")!.GetAttribute("value") ?? "";

    private static string? Note(IRenderedComponent<IComponent> cut, string name) => Row(cut, name).QuerySelector(".cap-note")?.TextContent.Trim();

    private static void Press(IRenderedComponent<IComponent> cut, string text) =>
        Do(cut, () => cut.FindAll("button").Single(b => b.TextContent.Trim() == text).Click());

    private string OnDisk(string name) => Fixture.Content("Robot", 2).Items.Single(i => i.Media.Name == name).Caption;

    /// <summary>Asks for the captions of b and c, as a user does.</summary>
    private CaptionOrder Write(IRenderedComponent<IComponent> cut)
    {
        Press(cut, "Write captions…");
        cut.WaitForAssertion(() => cut.FindComponents<WriteCaptionsDialog>().Should().ContainSingle());
        Press(cut, "Write 2 captions");
        cut.WaitForAssertion(() => Writer.Orders.Should().NotBeEmpty());
        return Writer.Orders[^1];
    }

    /// <summary>The writer has saved a text and tells of it.</summary>
    private void Wrote(CaptionOrder order, CaptionRunEnd end, params (CaptionStep Step, string? Say)[] entries)
    {
        for (var i = 0; i < entries.Length; i++)
        {
            if (entries[i].Step == CaptionStep.Written) File.WriteAllText(Path.ChangeExtension(order.Targets[i].Media.Path, ".txt"), entries[i].Say);
        }

        Writer.Current = EngineStates.Run(order, end, entries) with { Id = Writer.Orders.Count };
    }

    [Fact]
    public void Write_HandsOverThePictures_WithWhatTheirFilesHold()
    {
        var cut = Page();

        var order = Write(cut);

        (order.Dataset, order.Version.Number).Should().Be(("Robot", 2));
        order.Targets.Select(t => (t.Media.Name, t.Text)).Should().Equal(("b.png", ""), ("c.png", ""));
        cut.FindAll(".dlg").Should().BeEmpty();
        Writer.Calls.Should().Equal("too full", "start");
    }

    // Leaving the box and pressing the button are one click: until the text is on the disk, the dialog would count without that picture.
    [Fact]
    public void WhatTheUserTypedLast_IsSavedBeforeTheDialogCounts()
    {
        var cut = Page();
        Do(cut, () =>
        {
            Row(cut, "a.png").QuerySelector("textarea")!.Change("typed just now");
            cut.FindAll("button").Single(b => b.TextContent.Trim() == "Write captions…").Click();
            cut.FindAll(".dlg").Should().BeEmpty("the save has only begun");
        });
        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().ContainSingle());
        Do(cut, () => cut.FindAll(".dlg-check input")[2].Change(true));
        Press(cut, "Write 3 captions");

        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle());
        Writer.Orders[0].Targets.Single(t => t.Media.Name == "a.png").Text.Should().Be("typed just now");
        OnDisk("a.png").Should().Be("typed just now");
    }

    [Fact]
    public void WhatTheUserTypedInTheBox_IsSavedBeforeItIsWrittenAgain()
    {
        var cut = Page();

        Do(cut, () =>
        {
            Row(cut, "a.png").QuerySelector("textarea")!.Change("typed just now");
            Row(cut, "a.png").QuerySelector(".cap-write")!.Click();
        });

        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle());
        Writer.Orders[0].Targets.Select(t => t.Text).Should().Equal("typed just now");
        OnDisk("a.png").Should().Be("typed just now");
    }

    [Fact]
    public void WhileItWrites_ThePageShowsWhichPictureIsNext()
    {
        var cut = Page();
        var order = Write(cut);

        Wrote(order, CaptionRunEnd.None, (CaptionStep.Writing, null));

        cut.WaitForAssertion(() => cut.Find(".cw-run .txt").TextContent.Trim().Should().Be("Writing 1 of 2"));
        Note(cut, "b.png").Should().Be("Writing…");
        Row(cut, "b.png").QuerySelector("textarea")!.HasAttribute("readonly").Should().BeTrue();
        Row(cut, "b.png").ClassList.Should().Contain("now");
        Note(cut, "c.png").Should().Be("Waits its turn");
        Row(cut, "c.png").QuerySelector("textarea")!.HasAttribute("readonly").Should().BeFalse();
        Note(cut, "a.png").Should().BeNull();
        cut.FindAll(".cap-write").Should().BeEmpty("one run at a time");
        cut.Find(".cw-block button").TextContent.Trim().Should().Be("Writing…");

        Press(cut, "Stop");
        Writer.Calls.Should().EndWith("stop");
    }

    [Fact]
    public void ThePictureTheModelIsLoadedFor_SaysWhyItTakesLonger()
    {
        var cut = Page();

        Wrote(Write(cut), CaptionRunEnd.None, (CaptionStep.Writing, "The model is loaded first."));

        cut.WaitForAssertion(() => Note(cut, "b.png").Should().Be("Writing… The model is loaded first."));
    }

    [Fact]
    public void APictureThatSharesTheCaptionFile_IsWrittenAlong()
    {
        Fixture.Picture(@"Robot\V2\b.webp");
        var cut = Page();
        var order = Write(cut);
        order.Targets.Select(t => t.Media.Name).Should().Equal("b.png", "c.png");

        Wrote(order, CaptionRunEnd.None, (CaptionStep.Writing, null));
        cut.WaitForAssertion(() => Note(cut, "b.webp").Should().Be("Writing…"));
        Row(cut, "b.webp").QuerySelector("textarea")!.HasAttribute("readonly").Should().BeTrue("it is the same file");

        Wrote(order, CaptionRunEnd.None, (CaptionStep.Written, "a red robot"));
        cut.WaitForAssertion(() => Box(cut, "b.webp").Should().Be("a red robot"));
        Note(cut, "b.webp").Should().Be("New · saved");
    }

    [Fact]
    public void ANewText_ShowsAtOnce_AndIsOneUndoStep()
    {
        var cut = Page();
        cut.WaitForAssertion(() => cut.Find("[data-side='no-caption'] .n").TextContent.Should().Be("3"));
        var order = Write(cut);

        Wrote(order, CaptionRunEnd.None, (CaptionStep.Written, "a red robot"), (CaptionStep.Writing, null));

        cut.WaitForAssertion(() => Box(cut, "b.png").Should().Be("a red robot"));
        Note(cut, "b.png").Should().Be("New · saved");
        cut.Find("[data-side='no-caption'] .n").TextContent.Should().Be("2");

        Do(cut, () => Row(cut, "b.png").QuerySelector(".cap-undo")!.Click());
        cut.WaitForAssertion(() => OnDisk("b.png").Should().BeEmpty());
        Row(cut, "b.png").QuerySelector(".cap-undo")!.HasAttribute("disabled").Should().BeTrue("it was one step");

        // The page is drawn again a moment after the file is written.
        cut.WaitForAssertion(() => Note(cut, "b.png").Should().BeNull("it is not the new text any more"));
    }

    // The user's own text that could not be saved stays on the screen, whatever the engine wrote into the file.
    [Fact]
    public void ANewText_DoesNotTakeWhatTheUserTyped()
    {
        var cut = Page();
        var order = Write(cut);
        using (File.Create(Fixture.PathOf("Robot", "V2", "b.txt")))
        {
            Do(cut, () => Row(cut, "b.png").QuerySelector("textarea")!.Change("mine"));
            cut.WaitForAssertion(() => Note(cut, "b.png").Should().Contain("could not be saved"));
        }

        Wrote(order, CaptionRunEnd.Done, (CaptionStep.Written, "a red robot"), (CaptionStep.Written, "a blue one"));

        cut.WaitForAssertion(() => Box(cut, "c.png").Should().Be("a blue one"));
        Box(cut, "b.png").Should().Be("mine");
    }

    [Fact]
    public void AfterTheRun_ShowLeadsToWhatFailed_AndItCanBeTriedAgain()
    {
        var cut = Page();
        var order = Write(cut);
        Wrote(order, CaptionRunEnd.Done, (CaptionStep.Written, "a red robot"), (CaptionStep.Failed, "The engine gave no text for this picture."));
        cut.WaitForAssertion(() => cut.Find(".cw-run .bad").TextContent.Trim().Should().Be("1 did not work"));
        Note(cut, "c.png").Should().Be("The engine gave no text for this picture.");

        Press(cut, "Show");
        JSInterop.VerifyFocusAsyncInvoke();

        Do(cut, () => Row(cut, "c.png").QuerySelector(".cap-write")!.Click());
        cut.WaitForAssertion(() => Writer.Orders.Should().HaveCount(2));
        Writer.Orders[1].Targets.Single().Media.Name.Should().Be("c.png");
        Writer.Orders[1].Wish.Should().Be(order.Wish);
    }

    [Fact]
    public void TakeThemAllBack_BringsTheTextsFromBefore()
    {
        var cut = Page();
        var order = Write(cut);
        Wrote(order, CaptionRunEnd.Done, (CaptionStep.Written, "a red robot"), (CaptionStep.Written, "a blue one"));
        cut.WaitForAssertion(() => Box(cut, "c.png").Should().Be("a blue one"));
        Writer.TakenBack = new TakenBack(1, 1, 0);
        Writer.TakingBack = run =>
        {
            File.WriteAllText(Fixture.PathOf("Robot", "V2", "b.txt"), "");
            return run with { Entries = [run.Entries[0] with { IsTakenBack = true }, run.Entries[1]] };
        };

        Press(cut, "Take them all back");

        cut.WaitForAssertion(() => cut.FindAll(".cw-run").Should().BeEmpty());
        Box(cut, "b.png").Should().BeEmpty();
        Box(cut, "c.png").Should().Be("a blue one");
        cut.Find(".toast").TextContent.Should().Contain("1 caption taken back").And.Contain("1 was changed since and stays");
        Writer.Calls.Should().EndWith("dismiss");
    }

    [Fact]
    public void ACaptionThatCouldNotBeTakenBack_CanBeTriedAgain()
    {
        var cut = Page();
        var order = Write(cut);
        Wrote(order, CaptionRunEnd.Done, (CaptionStep.Written, "a red robot"), (CaptionStep.Written, "a blue one"));
        cut.WaitForAssertion(() => Box(cut, "c.png").Should().Be("a blue one"));
        Writer.TakenBack = new TakenBack(1, 0, 1);
        Writer.TakingBack = run => run with { Entries = [run.Entries[0] with { IsTakenBack = true }, run.Entries[1]] };

        Press(cut, "Take them all back");

        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should()
            .Contain("1 caption taken back").And.Contain("1 could not be taken back. The Console says why."));
        Writer.Calls.Should().NotContain("dismiss");
        cut.FindAll(".cw-run button").Select(b => b.TextContent.Trim()).Should().Contain("Take them all back");
    }

    [Fact]
    public void AnotherVersionsRun_ShowsNoBar_AndTheButtonSaysWhy()
    {
        Writer.Current = EngineStates.Run(done: 2, count: 14);

        var cut = Page();

        cut.FindAll(".cw-run").Should().BeEmpty();
        cut.Find(".cw-block button").HasAttribute("disabled").Should().BeTrue();
        cut.Markup.Should().Contain("for another dataset").And.NotContain("Secret");
        cut.FindAll(".cap-write").Should().BeEmpty();
    }

    // The run is over, the user has changed the text since, and opens the page once more.
    [Fact]
    public void ComingBackToThePage_ShowsWhatIsInTheFiles_NotWhatWasWrittenOnce()
    {
        var cut = Page();
        var order = Write(cut);
        Wrote(order, CaptionRunEnd.Done, (CaptionStep.Written, "a red robot"), (CaptionStep.Written, "a blue one"));
        File.WriteAllText(Fixture.PathOf("Robot", "V2", "b.txt"), "mine since");

        GoTo(cut, "datasets/Robot?v=1&step=captions");
        cut.WaitForAssertion(() => Row(cut, "old.png").Should().NotBeNull());
        cut.FindAll(".cw-run").Should().BeEmpty("it is the other version's");
        GoTo(cut, "datasets/Robot?v=2&step=captions");

        cut.WaitForAssertion(() => Box(cut, "b.png").Should().Be("mine since"));
        Note(cut, "b.png").Should().BeNull();
        Note(cut, "c.png").Should().Be("New · saved");
        cut.FindAll(".cw-run").Should().ContainSingle("it can still be taken back");
    }

    // ---------- one box ----------

    [Fact]
    public void WriteOnABox_WritesThatCaption_AsTheDialogWasLeft()
    {
        Settings.Settings = Settings.Settings with { CaptionDialog = new CaptionDialogSetting("Say it.", 40, "blurry") };
        Fixture.Write(@"Robot\V2\c.txt", "sks, blue");
        Fixture.Write(@"Robot\V2\a.txt", "sks, red");
        var cut = Page();
        Row(cut, "a.png").QuerySelector(".cap-write")!.TextContent.Trim().Should().Be("Recaption");
        Row(cut, "b.png").QuerySelector(".cap-write")!.TextContent.Trim().Should().Be("Write");
        Row(cut, "clip.mp4").QuerySelector(".cap-write").Should().BeNull("the engine looks at pictures");

        Do(cut, () => Row(cut, "a.png").QuerySelector(".cap-write")!.Click());

        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle());
        var order = Writer.Orders[0];
        order.Targets.Select(t => (t.Media.Name, t.Text)).Should().Equal(("a.png", "sks, red"));
        order.Wish.Should().Be(new CaptionWish("Say it.", "sks", 40, "blurry"));
        Settings.SavedCaptionDialogs.Should().BeEmpty();
    }

    // One click would start the engine beside it (#151).
    [Fact]
    public void WhileATrainingRuns_TheWriteButtonAsksFirst()
    {
        TheEngine.Current = EngineStates.Ready();
        Watch.Set(new WatchState([new Watched(@"X:\other", new StartedTraining("1", "secret", DateTime.UtcNow, "", ""), FakeAiToolkit.Job("1", "secret", ToolkitStatus.Running))], [], false));
        var cut = Page();

        Do(cut, () => Row(cut, "a.png").QuerySelector(".cap-write")!.Click());
        cut.WaitForAssertion(() => cut.Find(".dlg").TextContent.Should().Contain("A training runs on this PC. Captions need the graphics card too, and may end it."), PatientWaits.Guard);
        Writer.Calls.Should().BeEmpty();
        Do(cut, () => cut.FindAll(".dlg button").Single(b => b.TextContent.Trim() == "Cancel").Click());
        cut.FindAll(".dlg").Should().BeEmpty();
        Writer.Orders.Should().BeEmpty();

        Do(cut, () => Row(cut, "a.png").QuerySelector(".cap-write")!.Click());
        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().ContainSingle(), PatientWaits.Guard);
        Do(cut, () => cut.FindAll(".dlg button").Single(b => b.TextContent.Trim() == "Write anyway").Click());

        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle(), PatientWaits.Guard);
        cut.FindAll(".dlg").Should().BeEmpty();
    }

    [Fact]
    public void OnePictureThatIsDone_NeedsNoBar()
    {
        var cut = Page();
        Do(cut, () => Row(cut, "b.png").QuerySelector(".cap-write")!.Click());
        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle());

        Wrote(Writer.Orders[0], CaptionRunEnd.Done, (CaptionStep.Written, "a red robot"));

        cut.WaitForAssertion(() => Note(cut, "b.png").Should().Be("New · saved"));
        cut.FindAll(".cw-run").Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WithoutAnEngineThatCan_NoBoxOffersIt(bool isInstalled)
    {
        TheEngine.Current = isInstalled ? EngineStates.Ready(modelIsThere: false) : EngineStates.None;

        Page().FindAll(".cap-write").Should().BeEmpty();
    }

    [Fact]
    public void WhenTheEngineIsReady_TheBoxesOfferIt()
    {
        TheEngine.Current = EngineStates.Installing(7);
        var cut = Page();
        cut.FindAll(".cap-write").Should().BeEmpty();

        TheEngine.Current = EngineStates.Ready(EnginePower.On);

        cut.WaitForAssertion(() => cut.FindAll(".cap-write").Should().HaveCount(3));

        TheEngine.Current = EngineStates.Ready() with { IsRemoving = true };

        cut.WaitForAssertion(() => cut.FindAll(".cap-write").Should().BeEmpty());
    }

    // Its try has the engine for itself (#144).
    [Fact]
    public void WhileAnotherModelIsTried_NoBoxOffersIt()
    {
        TheEngine.Current = EngineStates.Ready() with { ModelChange = new ModelChange("Newer", false, 0, 0) };
        var cut = Page();
        cut.FindAll(".cap-write").Should().BeEmpty();

        TheEngine.Current = EngineStates.Ready();

        cut.WaitForAssertion(() => cut.FindAll(".cap-write").Should().HaveCount(3));
    }

    // ---------- the cursor ----------

    [Fact]
    public void TheCursorInABox_IsToldToTheWriter_UntilItsTextIsSaved()
    {
        var cut = Page();
        Do(cut, () => Row(cut, "a.png").QuerySelector("textarea")!.Focus());
        Writer.TypingIn.Should().Equal(Fixture.PathOf("Robot", "V2", "a.png"));

        Do(cut, () =>
        {
            Row(cut, "a.png").QuerySelector("textarea")!.Change("typed");
            Row(cut, "a.png").QuerySelector("textarea")!.Blur();
        });

        cut.WaitForAssertion(() => Writer.TypingIn.Should().BeEmpty());
        OnDisk("a.png").Should().Be("typed");
    }

    [Fact]
    public void TheViewersBox_TellsOfItsCursorToo_AndDoesNotWrite()
    {
        var cut = Page("datasets/Robot?step=images");
        Do(cut, () => cut.FindAll(".sgrid-tile").Single(t => t.GetAttribute("aria-label") == "b.png").DoubleClick());
        var viewer = Render<ImageViewer>(p => p.Add(v => v.Session, Services.GetRequiredService<DockedViewerHost>().Session!));

        viewer.FindAll(".cap-write").Should().BeEmpty();
        Do(viewer, () => viewer.Find("textarea").Focus());

        Writer.TypingIn.Should().Equal(Fixture.PathOf("Robot", "V2", "b.png"));
    }

    // ---------- the card ----------

    [Fact]
    public void AModelLargerThanTheCard_IsAskedAbout_WithoutAdviceThatCannotHelp()
    {
        Writer.TooFull = () => Task.FromResult<CardIsFull?>(new CardIsFull(41 * EngineStates.GB,
            new CardMemory(30 * EngineStates.GB, [new MemoryUser("Game.exe", 1 * EngineStates.GB)])) { TooSmallCardBytes = 32 * EngineStates.GB });
        var cut = Page();
        Press(cut, "Write captions…");
        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().ContainSingle());
        Press(cut, "Write 2 captions");

        cut.WaitForAssertion(() => cut.Find(".dlg h3").TextContent.Should().Be("The model is larger than the graphics card"));
        cut.Find(".dlg").TextContent.Should().Contain("about 41.0 GB").And.Contain("the card has 32.0 GB").And.NotContain("Close what").And.NotContain("Game.exe");
        Press(cut, "Write anyway");
        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle());
    }

    [Fact]
    public void ACardThatIsNearlyFull_IsAskedAbout_WithWhatHoldsIt()
    {
        Writer.TooFull = () => Task.FromResult<CardIsFull?>(new CardIsFull(11 * EngineStates.GB,
            new CardMemory(3 * EngineStates.GB, [new MemoryUser("Game.exe", 14 * EngineStates.GB)])));
        var cut = Page();
        Press(cut, "Write captions…");
        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().ContainSingle());
        Press(cut, "Write 2 captions");

        cut.WaitForAssertion(() => cut.Find(".dlg h3").TextContent.Should().Be("The graphics card is nearly full"));
        cut.Find(".dlg").TextContent.Should().Contain("about 11.0 GB").And.Contain("3.0 GB are free").And.Contain("Game.exe").And.Contain("about 14.0 GB");
        Writer.Orders.Should().BeEmpty();

        Press(cut, "Write anyway");
        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle());
        Writer.Orders[0].Targets.Should().HaveCount(2);
        Writer.Calls.Should().Equal("too full", "anyway", "start");
        cut.FindAll(".dlg").Should().BeEmpty();
    }

    [Fact]
    public void ACardThatIsNearlyFull_CanBeLeftAlone()
    {
        Writer.TooFull = () => Task.FromResult<CardIsFull?>(new CardIsFull(11 * EngineStates.GB, new CardMemory(3 * EngineStates.GB, [])));
        var cut = Page();
        Do(cut, () => Row(cut, "b.png").QuerySelector(".cap-write")!.Click());
        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().ContainSingle());

        Press(cut, "Cancel");

        cut.FindAll(".dlg").Should().BeEmpty();
        Writer.Orders.Should().BeEmpty();
    }

    // ---------- elsewhere ----------

    // ---------- the list while captions arrive (#163) ----------

    // The place is held by the script (HoldPlaceTests), once for each list that is on the page.
    [Fact]
    public void TheRows_AreHeldInPlace_WhenTheStepIsShown()
    {
        var cut = Page("datasets/Robot?step=images");
        JSInterop.Invocations["dnShell.holdPlace"].Should().BeEmpty();

        GoTo(cut, "datasets/Robot?step=captions");
        cut.WaitForAssertion(() => JSInterop.Invocations["dnShell.holdPlace"].Should().ContainSingle().Which.Arguments.Single().Should().BeOfType<ElementReference>());
        Wrote(Write(cut), CaptionRunEnd.None, (CaptionStep.Written, "a boat"));
        cut.WaitForAssertion(() => Box(cut, "b.png").Should().Be("a boat"));

        JSInterop.Invocations["dnShell.holdPlace"].Should().ContainSingle();
    }

    // Whatever is a guess about the height of a row that is not drawn, somebody's captions are longer: then End stops short of the last one.
    [Fact]
    public void TheHeightOfARow_IsNeverAGuess()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "DiffusionNexus.Studio.slnx"))) root = Path.GetDirectoryName(root)!;
        var css = Regex.Replace(File.ReadAllText(Path.Combine(root, "src", "DiffusionNexus.Studio.Electron", "wwwroot", "app.css")), @"/\*.*?\*/", "", RegexOptions.Singleline);

        var rules = Regex.Matches(css, @"(?:^|\})\s*\.cap-row\s*\{([^}]*)\}");

        rules.Should().ContainSingle().Which.Groups[1].Value.Should().NotContain("content-visibility").And.NotContain("contain-intrinsic");
    }

    [Fact]
    public void TheBlock_BelongsToTheCaptionsStep()
    {
        var cut = Page("datasets/Robot?step=images");
        cut.FindAll(".cw-block").Should().BeEmpty();

        GoTo(cut, "datasets/Robot?step=captions");

        cut.WaitForAssertion(() => cut.FindAll(".cw-block").Should().ContainSingle());
    }

    [Fact]
    public async Task InSfwMode_NothingOfAnNsfwVersionsRunIsLeft()
    {
        Fixture.Settings("Robot", """{ "VersionNsfwFlags": { "2": true } }""");
        var cut = Page("datasets/Robot?v=2&step=captions");
        var order = Write(cut);
        Wrote(order, CaptionRunEnd.None, (CaptionStep.Written, "a red robot"), (CaptionStep.Writing, null));
        cut.WaitForAssertion(() => cut.FindAll(".cw-run").Should().ContainSingle());

        await cut.InvokeAsync(() => Mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() => cut.Markup.Should().NotContain("a red robot"));
        cut.FindAll(".cw-run").Should().BeEmpty();
        cut.Markup.Should().NotContain("b.png");
    }

    // ---------- what the check knows of the character (#215) ----------

    private static readonly CaptionAsk Usual = new(CaptionSubject.Character, CaptionForm.Sentences, CaptionAsk.UsuallyNamed);

    private CheckSettings Checked => CheckFile.Read(Fixture.PathOf("Robot", "V2")).Record.Settings;

    private void Knows(Belonging? belongs, ClothingAnswer? clothing, LoraKind? kind = null) =>
        CheckFile.Change(Fixture.PathOf("Robot", "V2"), r => r with { Settings = r.Settings with { Belongs = belongs, Clothing = clothing, Kind = kind } });

    private static bool IsNamed(IRenderedComponent<IComponent> cut, string trait) => cut.FindAll(".ca-trait").Single(l => l.TextContent.Trim() == trait).QuerySelector("input")!.HasAttribute("checked");

    [Fact]
    public void WhatAlwaysBelongsToIt_IsLeftOut_AndAChangeGoesBackToTheCheck()
    {
        Settings.Settings = Settings.Settings with { CaptionDialog = new CaptionDialogSetting(Usual.Instruction, 200, "") };
        Knows(new Belonging(LoraKind.Character, SetTraits.Accessories | SetTraits.Hair, MayChange: SetTraits.Eyes), new ClothingAnswer(true, "red_jacket"));
        var cut = Page();

        Press(cut, "Write captions…");
        cut.WaitForAssertion(() => cut.FindComponents<WriteCaptionsDialog>().Should().ContainSingle());
        (IsNamed(cut, "Accessories"), IsNamed(cut, "Hair"), IsNamed(cut, "Clothing"), IsNamed(cut, "Eyes")).Should().Be((false, false, false, true));
        Do(cut, () => cut.FindAll(".ca-trait").Single(l => l.TextContent.Trim() == "Hair").QuerySelector("input")!.Change(true));
        Press(cut, "Write 2 captions");

        cut.WaitForAssertion(() => Checked.Should().Be(CheckSettings.Default with { Belongs = new Belonging(LoraKind.Character, SetTraits.Accessories | SetTraits.Skin | SetTraits.Body, MayChange: SetTraits.Hair | SetTraits.Eyes), Clothing = new ClothingAnswer(true, "red_jacket") }), PatientWaits.Guard);
        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle(), PatientWaits.Guard);
        CaptionAsk.Of(Writer.Orders[^1].Wish.Instruction)!.Named.Should().NotHaveFlag(CharacterTraits.Accessories).And.HaveFlag(CharacterTraits.Hair);
    }

    [Theory]
    [InlineData(LoraKind.Style, false)]
    [InlineData(LoraKind.Character, true)]
    public void AStyle_LearnsNothingFromACharactersCaptions(LoraKind kind, bool isOwn)
    {
        Settings.Settings = Settings.Settings with { CaptionDialog = new CaptionDialogSetting(isOwn ? "My own words." : Usual.Instruction, 200, "") };
        var style = new Belonging(LoraKind.Style, SetTraits.Colours);
        Knows(style, null, kind);
        var cut = Page();

        Write(cut);

        Checked.Belongs.Should().Be(style);
    }

    // One box's "Write" is told the same as all.
    [Fact]
    public void OnePicture_IsWrittenLikeTheVersion()
    {
        Settings.Settings = Settings.Settings with { CaptionDialog = new CaptionDialogSetting(Usual.Instruction, 200, "") };
        Knows(new Belonging(LoraKind.Character, SetTraits.Accessories), null);
        var cut = Page();

        Do(cut, () => Row(cut, "b.png").QuerySelectorAll("button").Single(b => b.TextContent.Trim() is "Write" or "Recaption").Click());

        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle(), PatientWaits.Guard);
        CaptionAsk.Of(Writer.Orders[^1].Wish.Instruction)!.Named.Should().NotHaveFlag(CharacterTraits.Accessories);
    }

    // A text he has chosen by its name says what he wants.
    [Fact]
    public void APresetOfTheUsers_StaysAsItIs()
    {
        var preset = new CaptionPreset("Mine", Usual.Instruction, 200, "");
        var setting = new CaptionDialogSetting(preset.Instruction, 200, "") { Preset = "Mine" };
        var version = CheckSettings.Default with { Belongs = new Belonging(LoraKind.Character, SetTraits.Accessories) };

        CaptionChoice.For(version, setting, [preset]).Should().BeSameAs(setting);
        CaptionChoice.For(version, setting with { Preset = null }, []).Instruction.Should().NotBe(Usual.Instruction);
    }

    // ---------- what the first review found ----------

    private void OpenDialog(IRenderedComponent<IComponent> cut)
    {
        Press(cut, "Write captions…");
        cut.WaitForAssertion(() => cut.FindComponents<WriteCaptionsDialog>().Should().ContainSingle());
    }

    private void WriteThem(IRenderedComponent<IComponent> cut)
    {
        Press(cut, "Write 2 captions");
        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle(), PatientWaits.Guard);
    }

    private static readonly Belonging HatAndHair = new(LoraKind.Character, SetTraits.Accessories | SetTraits.Hair, MayChange: SetTraits.Eyes);

    // It was made for another character, perhaps.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APreset_SaysNothingOfTheAnswer(bool isThere)
    {
        Settings.Settings = Settings.Settings with { CaptionDialog = new CaptionDialogSetting(Usual.Instruction, 200, "") { Preset = "Mine" }, CaptionPresets = isThere ? [new CaptionPreset("Mine", Usual.Instruction, 200, "")] : [] };
        Knows(HatAndHair, new ClothingAnswer(true, "red_jacket"));
        var before = Checked;
        var cut = Page();

        OpenDialog(cut);
        WriteThem(cut);

        if (isThere) Checked.Should().Be(before);

        // Nobody can choose a deleted one again: its text is as good as "chosen here", and then the check's answer counts.
        else (Checked.Belongs!.Always & before.Belongs!.Always, Checked.Belongs.MayChange.HasFlag(SetTraits.Eyes), Checked.Clothing).Should().Be((before.Belongs.Always, true, before.Clothing));
    }

    [Theory]
    [InlineData("everything")]
    [InlineData("style")]
    [InlineData("own")]
    public void ACharacterThatIsChosenInTheDialog_IsTheOneTheCheckKnows(string last)
    {
        var instruction = last switch { "everything" => CaptionAsk.Default.Instruction, "style" => (Usual with { Subject = CaptionSubject.Style }).Instruction, _ => "My own words." };
        Settings.Settings = Settings.Settings with { CaptionDialog = new CaptionDialogSetting(instruction, 200, "") };
        Knows(HatAndHair, new ClothingAnswer(true, "red_jacket"));
        var cut = Page();

        OpenDialog(cut);
        Do(cut, () => cut.Find(".ca-subject").Change("Character"));

        (IsNamed(cut, "Accessories"), IsNamed(cut, "Hair"), IsNamed(cut, "Clothing"), IsNamed(cut, "Eyes"), IsNamed(cut, "Skin")).Should().Be((false, false, false, true, false));
        WriteThem(cut);
        (Checked.Belongs!.Always, Checked.Clothing).Should().Be((SetTraits.Accessories | SetTraits.Hair | SetTraits.Skin | SetTraits.Body, new ClothingAnswer(true, "red_jacket")));
    }

    // A look at a style, and back.
    [Fact]
    public void WhatWasTickedInTheDialog_ComesBackWithTheCharacter()
    {
        Settings.Settings = Settings.Settings with { CaptionDialog = new CaptionDialogSetting(Usual.Instruction, 200, "") };
        Knows(HatAndHair, null);
        var cut = Page();

        OpenDialog(cut);
        Do(cut, () => cut.FindAll(".ca-trait").Single(l => l.TextContent.Trim() == "Hair").QuerySelector("input")!.Change(true));
        Do(cut, () => cut.Find(".ca-subject").Change("Style"));
        Do(cut, () => cut.Find(".ca-subject").Change("Character"));

        (IsNamed(cut, "Hair"), IsNamed(cut, "Accessories")).Should().Be((true, false));
    }

    [Fact]
    public void WhatThisCharacterHas_IsNotKeptForTheNextDataset()
    {
        Settings.Settings = Settings.Settings with { CaptionDialog = new CaptionDialogSetting(Usual.Instruction, 200, "") };
        Knows(HatAndHair, new ClothingAnswer(true, "red_jacket"));
        var cut = Page();

        OpenDialog(cut);
        WriteThem(cut);

        CaptionAsk.Of(Writer.Orders[0].Wish.Instruction)!.Named.Should().HaveFlag(CharacterTraits.Eyes).And.NotHaveFlag(CharacterTraits.Clothing);
        Settings.Settings.CaptionDialog.Instruction.Should().Be(Usual.Instruction);
    }

    // ---------- the trigger word the check knows (#201) ----------

    private void WordIs(string? word) => CheckFile.Change(Fixture.PathOf("Robot", "V2"), r => r with { Settings = r.Settings with { Trigger = word } });

    [Theory]
    [InlineData("Lena Varo", false)]
    [InlineData("", true)]
    public void TheWordOfTheCheck_IsInTheDialog(string word, bool isNone)
    {
        WordIs(word);
        var cut = Page();

        Press(cut, "Write captions…");
        cut.WaitForAssertion(() => cut.FindComponents<WriteCaptionsDialog>().Should().ContainSingle());

        (cut.Find(".cw-trigger").GetAttribute("value") ?? "").Should().Be(word);
        Do(cut, () => cut.Find(".dlg .tw-link").Click());
        cut.Find(".tw-opt input[value=None]").HasAttribute("checked").Should().Be(isNone);
    }

    [Fact]
    public void OnePicture_GetsTheWordOfTheCheck()
    {
        WordIs("Lena Varo");
        var cut = Page();

        Do(cut, () => Row(cut, "b.png").QuerySelectorAll("button").Single(b => b.TextContent.Trim() is "Write" or "Recaption").Click());

        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle(), PatientWaits.Guard);
        Writer.Orders[0].Wish.Trigger.Should().Be("Lena Varo");
    }

    // One word: else the check misses the old one in every caption, and the dialog brings it back. Of a version nobody has named one for the check finds it in the captions.
    [Theory]
    [InlineData("lenavaro", "Lena Varo")]
    [InlineData(null, null)]
    public void AnotherWordInTheDialog_IsTheWordOfTheCheck(string? before, string? after)
    {
        WordIs(before);
        var cut = Page();

        Press(cut, "Write captions…");
        cut.WaitForAssertion(() => cut.FindComponents<WriteCaptionsDialog>().Should().ContainSingle());
        Do(cut, () => cut.Find(".cw-trigger").Change("Lena Varo"));
        Press(cut, "Write 2 captions");

        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle(), PatientWaits.Guard);
        Writer.Orders[0].Wish.Trigger.Should().Be("Lena Varo");
        CheckFile.Read(Fixture.PathOf("Robot", "V2")).Record.Settings.Trigger.Should().Be(after);
    }
}
