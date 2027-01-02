using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Core.Installations;
using AngleSharp.Dom;
using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Electron.Components.Console;
using DiffusionNexus.Studio.Electron.Services.Console;
using DiffusionNexus.Studio.Electron.Services.Installs;
using DiffusionNexus.Studio.Electron.Tests.Components.InstallerManager;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Console;

/// <summary>What the user's programs write, in the console (#170).</summary>
public sealed class ConsoleProgramTests : InstallationsContext
{
    private IRenderedComponent<ConsoleDrawer> Drawer(string? program = null)
    {
        Sut.LookAsync().GetAwaiter().GetResult();
        if (program is not null) Panel.OpenProgram(program);
        return Render<ConsoleDrawer>();
    }

    private void Write(string id, string text) => File.AppendAllText(Sut.OutputFileOf(id)!, text);

    // The console draws itself a few times a second at most.
    private void Drawn(Action assertion, IRenderedComponent<ConsoleDrawer> cut)
    {
        Clock.Advance(RedrawLimit.Interval);
        cut.WaitForAssertion(assertion, PatientWaits.Guard);
    }

    private static string Text(IRenderedComponent<ConsoleDrawer> cut) => cut.Find(".con-output").TextContent;

    private static string State(IRenderedComponent<ConsoleDrawer> cut) => cut.Find(".con-state").TextContent.Trim();

    private async Task Ticks(Func<bool> until, string what) => await Wait.Until(() =>
    {
        Clock.Advance(ProgramView.Every);
        return until();
    }, what);

    [Fact]
    public async Task EachInstallation_HasATile_AndStudiosOwnLogIsTheFirst()
    {
        await AddToolkit();
        await AddComfy();
        StudioLines.Add(Clock.GetUtcNow(), LineLevel.Info, "x", "a line of Studio's", null);

        var cut = Drawer();

        cut.FindAll(".con-pick").Select(b => b.TextContent.Trim()).Should().Equal("Studio", "Trainer", "Comfy");
        cut.Find(".con-pick[aria-pressed=true]").TextContent.Trim().Should().Be("Studio");
        cut.Markup.Should().Contain("a line of Studio's");
        cut.FindAll(".con-levels").Should().ContainSingle();
    }

    [Fact]
    public void WithoutInstallations_ItIsAsItWas() => Drawer().FindAll(".con-tiles").Should().BeEmpty();

    [Fact]
    public async Task AClickOnATile_ShowsWhatItWrites_ASecondOneStudiosLog()
    {
        var id = await AddComfy();
        Programs.Writes = "one\n";
        await Sut.StartAsync(id);
        StudioLines.Add(Clock.GetUtcNow(), LineLevel.Info, "x", "a line of Studio's", null);
        var cut = Drawer();

        await Click(cut, "Comfy");
        cut.WaitForAssertion(() => Text(cut).Should().Be("one"), PatientWaits.Guard);
        cut.Markup.Should().NotContain("a line of Studio's");
        cut.FindAll(".con-levels, .con-export").Should().BeEmpty("they are of Studio's log");

        await Click(cut, "Comfy");
        cut.Markup.Should().Contain("a line of Studio's");
        cut.FindAll(".con-output").Should().BeEmpty();
    }

    [Fact]
    public async Task ItGoesOn_WhileTheProgramRuns_AndKeepsTheLastLinesAfterItsEnd()
    {
        var id = await AddComfy();
        Programs.Writes = "one\n";
        await Sut.StartAsync(id);
        var cut = Drawer(id);
        cut.WaitForAssertion(() => Text(cut).Should().Be("one"), PatientWaits.Guard);
        State(cut).Should().Be("Starting");

        Write(id, "two\n");
        await Ticks(() => Text(cut).Contains("two"), "the new line");

        Write(id, "Traceback: no such file\n");
        Programs.Running.Clear();
        await Ticks(() => State(cut) == "Failed", "its end");
        cut.WaitForAssertion(() => Text(cut).Should().EndWith("no such file"), PatientWaits.Guard);
        cut.Find(".con-more-state").TextContent.Should().Contain("It ended before its page was there.");
    }

    [Fact]
    public async Task ItSaysHowLongItStarts_AndThatNothingIsNew_AndWhenItsPageIsThere()
    {
        var id = await AddToolkit();
        await Sut.StartAsync(id);
        var cut = Drawer(id);
        cut.WaitForAssertion(() => cut.Find(".con-empty").TextContent.Should().Be("It has not written anything yet."), PatientWaits.Guard);

        for (var i = 0; i < 70; i++) await Later(1);
        Drawn(() => cut.Find(".con-more-state").TextContent.Should().Be("for 1 min 10 s · nothing new for 1 min 10 s"), cut);

        Pages.Answering.Add(ToolkitPage);
        await Later(1);
        Drawn(() => (State(cut), cut.Find(".con-more-state").TextContent).Should().Be(("Running", ToolkitPage)), cut);
    }

    // It may name anything: a prompt, a file, a training.
    [Fact]
    public async Task InSfwMode_ItIsClosed_AndSaysThatItWrites_UntilAsked_AndAgainAfterASwitch()
    {
        var id = await AddComfy();
        Programs.Writes = "a very naughty prompt";
        await Sut.StartAsync(id);
        Mode.Mode = ContentMode.Sfw;
        var cut = Drawer(id);
        cut.WaitForAssertion(() => cut.Find(".con-closed").TextContent.Should().Contain("Closed in SFW mode").And.Contain("It has written 21 B so far, the last of it 0 s ago."), PatientWaits.Guard);
        cut.Markup.Should().NotContain("naughty");
        cut.FindAll(".con-copy, .con-file").Should().BeEmpty();

        await Click(cut, "Show it");
        cut.WaitForAssertion(() => Text(cut).Should().Contain("naughty"), PatientWaits.Guard);
        await cut.InvokeAsync(() => Mode.SetModeAsync(ContentMode.Nsfw));
        cut.Markup.Should().Contain("naughty");
        await cut.InvokeAsync(() => Mode.SetModeAsync(ContentMode.Sfw));
        cut.Markup.Should().NotContain("naughty");
    }

    [Fact]
    public async Task AProgramsOutput_CanBeCopied_AndOpenedWhole()
    {
        var id = await AddComfy();
        Programs.Writes = "one\ntwo\n";
        await Sut.StartAsync(id);
        var cut = Drawer(id);
        cut.WaitForAssertion(() => Text(cut).Should().Contain("two"), PatientWaits.Guard);
        await Click(cut, "Open the whole file");
        Desktop.OpenedTexts.Should().Equal(Sut.OutputFileOf(id));
        await Click(cut, "Copy");
        Clipboard.Copied.Single().Should().EndWith("two");
    }

    [Fact]
    public async Task ATile_StartsOpensAndStopsItsProgram()
    {
        var id = await AddToolkit();
        var cut = Drawer();
        string[] Signs() => [.. cut.FindAll($".con-tile[data-id='{id}'] .con-sign").Select(b => b.GetAttribute("aria-label")!)];
        Task Sign(string label)
        {
            Clock.Advance(TimeSpan.FromMilliseconds(500));
            return cut.InvokeAsync(() => cut.Find($"[aria-label='{label}']").ClickAsync(new()));
        }

        Signs().Should().Equal("Launch Trainer");
        await Sign("Launch Trainer");
        Drawn(() => Signs().Should().Equal("Stop Trainer", "Restart Trainer"), cut);
        Panel.Program.Should().Be(id, "the user wants to see what comes of it");

        Pages.Answering.Add(ToolkitPage);
        await Later(1);
        Drawn(() => Signs().Should().Equal("Stop Trainer", "Restart Trainer", "Open Web UI of Trainer"), cut);
        await Sign("Open Web UI of Trainer");
        Desktop.OpenedLocalPages.Should().Equal(ToolkitPage);

        Toolkit.Jobs.Add(FakeAiToolkit.Job("r", "x", DiffusionNexus.Studio.Core.Training.ToolkitStatus.Running));
        await Sign("Stop Trainer");
        Question.WaitForAssertion(() => Question.Find(".dlg").TextContent.Should().Contain("A training is running in it"), PatientWaits.Guard);
        await Click(Question, "Stop it", ".dlg");
        await Sut.Settled;
        Drawn(() => Signs().Should().Equal("Launch Trainer"), cut);
    }

    [Fact]
    public async Task OneThatIsBeingInstalled_SaysItsStep_AndCanOnlyBeStopped()
    {
        var id = await Sut.InstallAsync(new InstallDraft(Guid.NewGuid(), InstallationKind.ComfyUi, "New one", Path.Combine(Root, "new")));
        await Wait.Until(() => Sut.Current.Rows[0].Installing?.Step is not null, "its first step");
        var cut = Drawer(id);
        string[] Signs() => [.. cut.FindAll($".con-tile[data-id='{id}'] .con-sign").Select(b => b.GetAttribute("aria-label")!)];

        cut.WaitForAssertion(() => State(cut).Should().Be("Installing"), PatientWaits.Guard);
        cut.Find(".con-more-state").TextContent.Should().Contain("Getting the program · step 1 of 8");
        Signs().Should().Equal("Stop New one");

        Clock.Advance(TimeSpan.FromMilliseconds(500));
        await cut.InvokeAsync(() => cut.Find("[aria-label='Stop New one']").ClickAsync(new()));
        Drawn(() => State(cut).Should().Be("Not finished"), cut);
        Signs().Should().BeEmpty("it cannot be started, and trying again is asked on its card");
    }

    // Review round 1 (#170): the tile and the card did not know of each other, and the older "Stop it" ended the fresh start.
    [Fact]
    public async Task WhileItIsAsked_NobodyElseCanAsk_AndTheQuestionComesAlsoWhenTheConsoleIsClosed()
    {
        var id = await AddToolkit();
        Programs.Running.Add(id);
        Pages.Answering.Add(ToolkitPage);
        Toolkit.Jobs.Add(FakeAiToolkit.Job("r", "x", DiffusionNexus.Studio.Core.Training.ToolkitStatus.Running));
        var answer = new TaskCompletionSource();
        Toolkit.Until = answer.Task;
        var cut = Drawer();
        Drawn(() => cut.Find("[aria-label='Stop Trainer']").HasAttribute("disabled").Should().BeFalse(), cut);
        Clock.Advance(TimeSpan.FromMilliseconds(500));
        var stop = cut.InvokeAsync(() => cut.Find("[aria-label='Stop Trainer']").ClickAsync(new()));
        cut.WaitForAssertion(() => cut.Find("[aria-label='Restart Trainer']").HasAttribute("disabled").Should().BeTrue(), PatientWaits.Guard);

        var ending = Services.GetRequiredService<ProgramEnding>();
        await cut.InvokeAsync(() => ending.EndAsync(Sut.Current.Rows.Single(), isRestart: true, this));
        cut.Instance.Dispose();
        await cut.InvokeAsync(answer.SetResult);
        await stop;

        Question.FindAll(".dlg h3").Should().ContainSingle().Which.TextContent.Should().Be("Stop Trainer?");
        await Click(Question, "Cancel", ".dlg");
        Question.FindAll(".dlg").Should().BeEmpty();
        ending.IsAsking(id).Should().BeFalse();
        Programs.Running.Should().Contain(id);
    }

    // The signs take each other's place.
    [Fact]
    public async Task ADoubleClickOnATile_StopsNothing()
    {
        var id = await AddComfy();
        var cut = Drawer();
        Clock.Advance(TimeSpan.FromSeconds(1));
        await cut.InvokeAsync(() => cut.Find("[aria-label='Launch Comfy']").ClickAsync(new()));
        cut.WaitForAssertion(() => cut.FindAll("[aria-label='Stop Comfy']").Should().ContainSingle(), PatientWaits.Guard);
        await cut.InvokeAsync(() => cut.Find("[aria-label='Stop Comfy']").ClickAsync(new()));
        Programs.Running.Should().Contain(id);
    }

    [Fact]
    public async Task TheKeyboard_StaysOnItsTile_AndATileOutOfSightIsShown()
    {
        var id = await AddComfy();
        var cut = Drawer();
        Clock.Advance(TimeSpan.FromSeconds(1));
        await cut.InvokeAsync(() => cut.Find("[aria-label='Launch Comfy']").ClickAsync(new()));
        JSInterop.Invocations["dnShell.focusIfNone"].Should().ContainSingle();
        JSInterop.Invocations["dnShell.scrollIntoView"].Should().ContainSingle();
    }

    [Fact]
    public async Task ItsLines_AreFollowed_AndStudiosAgainAfterThem()
    {
        var id = await AddComfy();
        Programs.Writes = "one\n";
        await Sut.StartAsync(id);
        var cut = Drawer();
        int Follows() => JSInterop.Invocations["dnShell.followEnd"].Count;
        Follows().Should().Be(1);
        await Click(cut, "Comfy");
        cut.WaitForAssertion(() => Follows().Should().Be(2), PatientWaits.Guard);
        await Click(cut, "Comfy");
        cut.WaitForAssertion(() => Follows().Should().Be(3), PatientWaits.Guard);
    }

    // It begins and ends between two draws: the row looks the same before and after.
    [Fact]
    public async Task OneThatEndsAtOnce_ShowsWhatItWroteThisTime()
    {
        var id = await AddComfy();
        Programs.Writes = "the first time\n";
        await Sut.StartAsync(id);
        Programs.Running.Clear();
        await Sut.LookAsync();
        var cut = Drawer(id);
        cut.WaitForAssertion(() => Text(cut).Should().Be("the first time"), PatientWaits.Guard);

        Programs.Writes = "the second time\n";
        await Sut.StartAsync(id);
        Programs.Running.Clear();
        await Sut.LookAsync();
        Drawn(() => Text(cut).Should().Be("the second time"), cut);
    }

    [Fact]
    public async Task OfOneStartedOutsideStudio_TheOldLinesAreSaidToBeOld()
    {
        var id = await AddComfy();
        Programs.Writes = "long ago\n";
        await Sut.StartAsync(id);
        Programs.Running.Clear();
        await Sut.LookAsync();
        Programs.Elsewhere.Add(Sut.Current.Rows.Single().Installation.Folder);
        var cut = Drawer(id);
        cut.WaitForAssertion(() => cut.Find(".con-more-state").TextContent.Should().Be("It was started outside Studio, so what it writes is there too. This is from the last time Studio started it."), PatientWaits.Guard);
    }

    // For one that is over the seconds would stand still.
    [Fact]
    public async Task InSfwMode_OneThatIsOver_HasNoTime()
    {
        var id = await AddComfy();
        Programs.Writes = "one\n";
        await Sut.StartAsync(id);
        Programs.Running.Clear();
        await Sut.LookAsync();
        Mode.Mode = ContentMode.Sfw;
        var cut = Drawer(id);
        cut.WaitForAssertion(() => cut.Find(".con-closed").TextContent.Should().Contain("It has written 4 B."), PatientWaits.Guard);
    }

    [Fact]
    public async Task AFileInUse_IsNoEmptyOne_AndIsSaidOnce()
    {
        var id = await AddComfy();
        Programs.Writes = "one\n";
        await Sut.StartAsync(id);
        var cut = Drawer(id);
        cut.WaitForAssertion(() => Text(cut).Should().Be("one"), PatientWaits.Guard);

        // The console may be reading it at this very moment.
        FileStream? held = null;
        await Wait.Until(() =>
        {
            try { held = File.Open(Sut.OutputFileOf(id)!, FileMode.Open, FileAccess.Read, FileShare.None); }
            catch (IOException) { }
            return held is not null;
        }, "the file to be free");
        using (held)
        {
            for (var i = 0; i < 5; i++) (await Sut.ReadOutputAsync(id)).Should().BeNull();
            await Later(1);
        }

        Text(cut).Should().Be("one");
        Log.Log.Lines.Count(l => l.Message == "What a program writes could not be read.").Should().Be(1);
    }

    [Fact]
    public async Task WhatWasCopied_IsSaid_AlsoWhenMoreIsWritten()
    {
        var id = await AddComfy();
        Programs.Writes = "one\n";
        await Sut.StartAsync(id);
        var cut = Drawer(id);
        cut.WaitForAssertion(() => Text(cut).Should().Be("one"), PatientWaits.Guard);
        await Click(cut, "Copy");
        Write(id, "two\n");
        Clock.Advance(ProgramView.Every);
        cut.WaitForAssertion(() => Text(cut).Should().Contain("two"), PatientWaits.Guard);
        cut.Find(".con-copy").TextContent.Should().Be("Copied");
    }

    [Theory]
    [InlineData("a b c", "a b c d", 0)]
    [InlineData("a b c", "b c d", 1)]
    [InlineData("a b c", "b cc d", 1)]
    [InlineData("a b c", "x y", 2)]
    [InlineData("a a a b", "a a b c", 1)]
    [InlineData("", "a", 0)]
    public void TheLinesThatAreGone_AreCounted(string old, string now, int gone) =>
        ProgramView.Gone(old.Split(' ', StringSplitOptions.RemoveEmptyEntries), now.Split(' ')).Should().Be(gone);

    [Fact]
    public async Task OneThatIsTakenOffTheList_GivesWayToStudiosLog()
    {
        var id = await AddComfy();
        await AddToolkit();
        var cut = Drawer(id);
        cut.FindAll(".con-levels").Should().BeEmpty();
        await Sut.RemoveAsync(id);
        Drawn(() => cut.FindAll(".con-levels").Should().ContainSingle(), cut);
    }

    [Fact]
    public async Task WhatAProgramWrites_IsNotAmongStudiosLines()
    {
        var id = await AddComfy();
        Programs.Writes = "a very naughty prompt";
        await Sut.StartAsync(id);
        var cut = Drawer(id);
        cut.WaitForAssertion(() => Text(cut).Should().Contain("naughty"), PatientWaits.Guard);
        Programs.Running.Clear();
        await Sut.LookAsync();
        Log.Log.Lines.Should().NotBeEmpty().And.NotContain(l => (l.Message + l.Detail).Contains("naughty"));
    }

    [Fact]
    public void AClickOnTheWarnings_LeadsToStudiosLog()
    {
        Panel.OpenProgram("x");
        Panel.OpenFrom(LineLevel.Warning);
        (Panel.IsOpen, Panel.Program).Should().Be((true, null));
    }

    [Fact]
    public async Task AnUpdate_IsShownLive_LikeAStart()
    {
        var id = await AddToolkit();
        var until = new TaskCompletionSource<string>();
        Updater.Run = (onStep, _) =>
        {
            onStep("Fetching the newest code");
            return until.Task;
        };
        var update = Sut.UpdateAsync(id);
        await Wait.Until(() => Updater.Updates.Count == 1, "the update");
        var cut = Drawer(id);
        cut.WaitForAssertion(() => Text(cut).Should().Contain("git says"), PatientWaits.Guard);
        (State(cut), cut.Find(".con-more-state").TextContent).Should().Be(("Updating", "0 s. Fetching the newest code…"));
        cut.FindAll(".con-sign").Select(b => b.GetAttribute("aria-label")).Should().Equal("Stop Trainer");

        Write(id, "Successfully installed everything\n");
        await Ticks(() => Text(cut).Contains("Successfully"), "what it writes");
        until.SetResult("Done.");
        await update;
        Drawn(() => (State(cut), cut.Find(".con-more-state").TextContent).Should().Be(("Not running", "Done.")), cut);
    }

    // ---------- review round 2 ----------

    // Nothing else asks for one that is not Studio's.
    [Fact]
    public async Task OneThatWasStartedOutside_IsLookedAtAgain_WhenTheUserComesBack()
    {
        var id = await AddComfy();
        Programs.Elsewhere.Add(Path.Combine(Root, "Comfy"));
        await Sut.LookAsync();
        var cut = Drawer(id);
        cut.WaitForAssertion(() => State(cut).Should().Be("Running"), PatientWaits.Guard);
        Programs.Elsewhere.Clear();
        Focus.RaiseReturned();
        await Wait.Until(() => Sut.Current.Rows[0].State == ProgramState.Off, "the look");
        Drawn(() => State(cut).Should().Be("Not running"), cut);
    }

    // The lines of the run before would look like the reason.
    [Fact]
    public async Task AStartThatComesToNothing_ShowsNoOldLines()
    {
        var id = await AddComfy();
        Programs.Writes = "old run\n";
        await Sut.StartAsync(id);
        await Sut.StopAsync(id);
        var cut = Drawer(id);
        cut.WaitForAssertion(() => Text(cut).Should().Contain("old run"), PatientWaits.Guard);

        Programs.StartError = new InstallationException("no");
        await Sut.StartAsync(id);
        Drawn(() => State(cut).Should().Be("Failed"), cut);
        cut.WaitForAssertion(() => cut.Find(".con-output").TextContent.Trim().Should().Be("It has not written anything yet."), PatientWaits.Guard);
    }

    [Theory]
    [InlineData("Cancel")]
    [InlineData("Stop it")]
    public async Task AfterTheQuestion_TheKeyboardIsOnTheTileThatAsked_WhateverTheAnswer(string answer)
    {
        var id = await AddToolkit();
        Programs.Running.Add(id);
        Pages.Answering.Add(ToolkitPage);
        Toolkit.Before = _ => throw new ToolkitException(ToolkitProblem.NotThere, "busy");
        var page = Render<DiffusionNexus.Studio.Electron.Components.Pages.InstallerManager.InstallationsPage>();
        var cut = Drawer();
        cut.WaitForAssertion(() => cut.FindAll("[aria-label='Stop Trainer']").Should().ContainSingle(), PatientWaits.Guard);
        await cut.InvokeAsync(() => cut.Find("[aria-label='Stop Trainer']").ClickAsync(new()));
        JSInterop.Invocations["dnShell.focusIfNone"].Should().BeEmpty();
        await Click(Question, answer, ".dlg");
        Drawn(() => JSInterop.Invocations["dnShell.focusIfNone"].Should().ContainSingle("the card did not ask"), cut);
        page.FindAll(".in-card").Should().ContainSingle();
    }

    [Fact]
    public async Task ShowIt_GivesTheKeyboardToTheLines()
    {
        var id = await AddComfy();
        await Sut.StartAsync(id);
        Mode.Mode = ContentMode.Sfw;
        var cut = Drawer(id);
        await Click(cut, "Show it");
        cut.WaitForAssertion(() => JSInterop.Invocations["dnShell.focusIfNone"].Should().ContainSingle(), PatientWaits.Guard);
    }

    [Fact]
    public async Task ADoubleClickOnAName_ShowsTheProgram()
    {
        await AddComfy();
        var cut = Drawer();
        IElement Name() => cut.FindAll(".con-pick").Single(b => b.TextContent.Trim() == "Comfy");
        await cut.InvokeAsync(() => Name().ClickAsync(new()));
        await cut.InvokeAsync(() => Name().ClickAsync(new()));
        cut.WaitForAssertion(() => cut.FindAll(".con-output").Should().ContainSingle(), PatientWaits.Guard);
        cut.Find(".con-more-state").HasAttribute("title").Should().BeTrue();
    }

    // ---------- review round 3 ----------

    // Its answer would do nothing, and the console would open for it.
    [Fact]
    public async Task TheQuestion_Goes_WhenTheProgramHasEndedByItself()
    {
        var id = await AddToolkit();
        Programs.Running.Add(id);
        Pages.Answering.Add(ToolkitPage);
        Toolkit.Before = _ => throw new ToolkitException(ToolkitProblem.NotThere, "busy");
        var cut = Drawer();
        cut.WaitForAssertion(() => cut.FindAll("[aria-label='Restart Trainer']").Should().ContainSingle(), PatientWaits.Guard);
        await cut.InvokeAsync(() => cut.Find("[aria-label='Restart Trainer']").ClickAsync(new()));
        Question.FindAll(".dlg").Should().ContainSingle();
        Programs.Running.Clear();
        Pages.Answering.Clear();
        await Sut.LookAsync();
        Question.WaitForAssertion(() => Question.FindAll(".dlg").Should().BeEmpty(), PatientWaits.Guard);
    }

    [Fact]
    public async Task AFileInUseAtTheFirstLook_IsNotCalledEmpty_AndIsReadAgain()
    {
        var id = await AddComfy();
        Programs.Writes = "its last words\n";
        await Sut.StartAsync(id);
        await Sut.StopAsync(id);
        IRenderedComponent<ConsoleDrawer> cut;
        await using (new FileStream(Sut.OutputFileOf(id)!, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            cut = Drawer(id);
            cut.WaitForAssertion(() => Text(cut).Should().Be("What it wrote cannot be read right now."), PatientWaits.Guard);
        }

        await Ticks(() => Text(cut).Contains("its last words"), "the file");
    }

    // The sign that was clicked would take the focus along with it a moment later.
    [Fact]
    public async Task TheFocus_WaitsForTheTilesNewSigns()
    {
        var id = await AddComfy();
        await Sut.StartAsync(id);
        var shown = Sut.Current.Rows;
        var cut = Render<ProgramTiles>(p => p.Add(t => t.Rows, shown));
        await cut.InvokeAsync(() => cut.Find("[aria-label='Stop Comfy']").ClickAsync(new()));
        await Wait.Until(() => Sut.Current.Rows[0].State == ProgramState.Off, "the stop");
        JSInterop.Invocations["dnShell.focusIfNone"].Should().BeEmpty();
        cut.Render(p => p.Add(t => t.Rows, Sut.Current.Rows));
        cut.WaitForAssertion(() => JSInterop.Invocations["dnShell.focusIfNone"].Should().ContainSingle(), PatientWaits.Guard);
    }

    // "■" has become "▶" under the mouse when an installation is finished.
    [Fact]
    public async Task A_sign_that_has_just_become_another_one_takes_no_click()
    {
        var id = await Sut.InstallAsync(new InstallDraft(FakeProgramCatalog.Comfy.Id, InstallationKind.ComfyUi, "New one", Path.Combine(Root, "new")));
        await Wait.Until(() => Sut.Current.Rows[0].Installing?.Step is not null, "its first step");
        IRenderedComponent<ProgramTiles> cut = null!;
        cut = Render<ProgramTiles>(p => p.Add(c => c.Rows, Sut.Current.Rows));
        cut.Find("[aria-label='Stop New one']").GetAttribute("title").Should().Be("Ends the installation. You can try it again.");
        Clock.Advance(TimeSpan.FromMinutes(1));
        Installing.Last.Finish();
        await Wait.Until(() => Sut.Current.Rows[0].State == ProgramState.Off, "its end");
        cut.Render(p => p.Add(c => c.Rows, Sut.Current.Rows));

        await cut.InvokeAsync(() => cut.Find("[aria-label='Launch New one']").ClickAsync(new()));
        Programs.Starts.Should().BeEmpty();
        Clock.Advance(TimeSpan.FromMilliseconds(500));
        await cut.InvokeAsync(() => cut.Find("[aria-label='Launch New one']").ClickAsync(new()));
        Programs.Starts.Should().ContainSingle();
    }
}
