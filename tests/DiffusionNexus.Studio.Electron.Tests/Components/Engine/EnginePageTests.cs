using Bunit;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Electron.Components.Engine;
using DiffusionNexus.Studio.Electron.Components.Pages.Engine;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Engine;
using DiffusionNexus.Studio.Engine.Captions;
using DiffusionNexus.Studio.Engine.Running;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Engine;

/// <summary>The Engine page (#117) in every state the engine can be in.</summary>
public class EnginePageTests : EngineContext
{
    private IRenderedComponent<EnginePage> Page(EngineState state)
    {
        TheEngine.Current = state;
        return Render<EnginePage>();
    }

    private static string State(IRenderedComponent<EnginePage> cut) => cut.Find(".eng-head .state").TextContent.Trim();

    [Fact]
    public void NoEngine_SaysWhatItIsFor_AndOffersToSetItUp()
    {
        TheEngine.Offer = _ => new TaskCompletionSource<EngineOffer>().Task;
        var cut = Page(EngineStates.None);

        State(cut).Should().Be("Not installed");
        cut.Markup.Should().Contain("Your own ComfyUI installs are not touched.");
        cut.FindComponents<SetUpEngineDialog>().Should().BeEmpty();

        Click(cut, "Set up the engine…");

        cut.FindComponents<SetUpEngineDialog>().Should().ContainSingle();
    }

    [Fact]
    public void ClosingTheSetUp_TakesTheDialogAway()
    {
        TheEngine.Offer = _ => new TaskCompletionSource<EngineOffer>().Task;
        var cut = Page(EngineStates.None);
        Click(cut, "Set up the engine…");

        Click(cut, "Cancel");

        cut.FindComponents<SetUpEngineDialog>().Should().BeEmpty();
    }

    // Studio may have looked when the settings could not be read, or before the drive was there.
    [Fact]
    public void OpeningThePage_LooksAgain_WhenNoEngineIsKnown()
    {
        Page(EngineStates.None);
        TheEngine.Calls.Should().Equal("look");

        TheEngine.Calls.Clear();
        Page(EngineStates.Gone);
        TheEngine.Calls.Should().Equal("look");

        TheEngine.Calls.Clear();
        Page(EngineStates.Ready(EnginePower.On));
        Page(EngineStates.Installing(4));
        Page(EngineStates.Stopped(4, "It stopped."));
        TheEngine.Calls.Should().BeEmpty();
    }

    [Fact]
    public void BeforeStudioHasLooked_ThePageSaysThatItLooks()
    {
        var cut = Page(EngineStates.NotLooked);

        cut.Find(".lv-waiting").TextContent.Should().StartWith("Looking for the engine");
        cut.FindAll("button").Should().BeEmpty();
    }

    [Fact]
    public void ACardThatCannotDoIt_IsSaidWithTheReason_AndNothingCanBeSetUp()
    {
        var cut = Page(EngineStates.CannotRun);

        State(cut).Should().Be("Not possible on this PC");
        cut.Markup.Should().Contain("The NVIDIA GeForce RTX 4080 has 6 GB of memory. The engine needs 8 GB.");
        cut.Markup.Should().Contain("type your captions as before");
        Buttons(cut).Should().Equal("Look again");

        TheEngine.Calls.Clear();
        Click(cut, "Look again");
        TheEngine.Calls.Should().Equal("look");
    }

    [Fact]
    public void WhileItIsInstalled_TheSevenStepsAreThere_WithTheirState()
    {
        var cut = Page(EngineStates.Installing(4, Clock.GetUtcNow() - TimeSpan.FromSeconds(75), took: [2, 40, 30]));

        State(cut).Should().Be("Is being installed");
        var steps = cut.FindAll(".eng-steps li");
        steps.Select(s => s.QuerySelector("b")!.TextContent).Should().Equal(
            "This PC is checked", "ComfyUI", "Python", "PyTorch for your graphics card", "The parts that write captions", "Caption model", "A test caption");
        steps.Select(s => s.ClassName).Should().Equal("done", "done", "done", "now", "", "", "");
        steps.Take(4).Select(s => s.QuerySelector(".took")!.TextContent).Should().Equal("2.0 s", "40 s", "30 s", "1 min 15 s");
        steps[3].GetAttribute("aria-current").Should().Be("step");
    }

    // A step can take minutes without a word: the page must not look as if it hung.
    [Fact]
    public void TheStepUnderWay_CountsOn()
    {
        var cut = Page(EngineStates.Installing(4, Clock.GetUtcNow()));

        Clock.Advance(TimeSpan.FromSeconds(1));
        cut.WaitForAssertion(() => cut.Find(".eng-steps li.now .took").TextContent.Should().Be("1 s"));
        Clock.Advance(TimeSpan.FromSeconds(1));
        cut.WaitForAssertion(() => cut.Find(".eng-steps li.now .took").TextContent.Should().Be("2 s"));
    }

    [Fact]
    public void TheModelStep_ShowsHowMuchIsThere()
    {
        var cut = Page(EngineStates.Installing(6, Clock.GetUtcNow(), done: 3 * EngineStates.GB, all: 6 * EngineStates.GB));

        cut.Find(".eng-steps li.now .took").TextContent.Should().Be("3.0 GB of 6.0 GB");
        cut.Find(".eng-steps li.now .eng-bar i").GetAttribute("style").Should().Be("width:50%");
        cut.Find(".eng-steps li.now small").TextContent.Should().Contain("Downloads list");
    }

    [Fact]
    public void AnInstallationThatWaits_SaysForWhat()
    {
        var installing = EngineStates.Installing(1, Clock.GetUtcNow());
        var cut = Page(installing with { Install = installing.Install! with { WaitsFor = "My Trainer" } });

        cut.Find(".eng-steps li.now small").TextContent.Should().Be("Waits until My Trainer is installed");
    }

    // The user can wait, close another program, or stop.
    [Fact]
    public void ATestCaptionOnAFullCard_SaysThatItCanTakeMinutes()
    {
        var installing = EngineStates.Installing(7, Clock.GetUtcNow());
        var cut = Page(installing with { Install = installing.Install! with { CardIsFull = true } });

        cut.Find(".eng-steps li.now small").TextContent.Should().Be("The graphics card is nearly full, so this can take minutes");

        Becomes(EngineStates.Installing(7, Clock.GetUtcNow()));
        cut.WaitForAssertion(() => cut.Find(".eng-steps li.now small").TextContent.Should().Be("So you know that it works"));
    }

    [Fact]
    public void Stop_EndsTheInstallation_AndIsOffUntilItHasEnded()
    {
        var cut = Page(EngineStates.Installing(4, Clock.GetUtcNow()));

        Click(cut, "Stop");
        TheEngine.Calls.Should().Equal("stop installing");

        Becomes(EngineStates.Installing(4, Clock.GetUtcNow(), isStopping: true));
        cut.WaitForAssertion(() => cut.FindAll("button").Single().TextContent.Trim().Should().Be("Stopping…"));
        cut.Find("button").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void AnInstallationThatStopped_SaysWhyAndWhere_AndOffersThreeWays()
    {
        var cut = Page(EngineStates.Stopped(4, "PyTorch could not be downloaded.", took: [2, 40, 30]));

        State(cut).Should().Be("The installation stopped");
        cut.Find("[role=alert]").TextContent.Should().Contain("PyTorch could not be downloaded.");
        cut.FindAll(".eng-steps li").Select(s => s.ClassName).Should().Equal("done", "done", "done", "bad", "", "", "");
        Buttons(cut).Should().Equal("Try again", "Show in the Console", "Remove what is there…");

        Click(cut, "Try again");
        TheEngine.Calls.Should().Equal("again");
    }

    [Fact]
    public void ShowInTheConsole_OpensItAtTheErrors()
    {
        var cut = Page(EngineStates.Stopped(4, "It failed."));

        Click(cut, "Show in the Console");

        Console.IsOpen.Should().BeTrue();
        Console.Shows(LineLevel.Error).Should().BeTrue();
        Console.Shows(LineLevel.Warning).Should().BeFalse();
    }

    [Fact]
    public void RemovingWhatIsThere_AsksFirst_InItsOwnWords()
    {
        TheEngine.Contents = new EngineContents(EngineStates.Folder, [("ComfyUI, Python and PyTorch", 3 * EngineStates.GB)], 0, 0);
        var cut = Page(EngineStates.Stopped(4, "It failed."));

        Click(cut, "Remove what is there…");

        cut.Find(".dlg h3").TextContent.Should().Be("Remove what is there?");
        TheEngine.Calls.Should().BeEmpty();
        cut.WaitForAssertion(() => cut.Find(".dlg-go").HasAttribute("disabled").Should().BeFalse());
        Click(cut, "Remove");
        cut.WaitForAssertion(() => TheEngine.Calls.Should().Equal("remove"));
    }

    [Fact]
    public void AReadyEngine_ShowsWhatItCanDo_AndWhatIsOnThisPC()
    {
        var cut = Page(EngineStates.Ready());

        State(cut).Should().Be("Off");
        cut.Markup.Should().Contain("stops 10 minutes after the last work");
        cut.Find(".eng-feature").TextContent.Should().Contain("Write captions").And.Contain("Ready")
            .And.Contain("Qwen3-VL-8B-Caption.Q6_K").And.Contain(@"X:\Fixture\Models");
        cut.FindAll(".eng-facts dd").Select(d => d.TextContent.Trim()).Should().Equal(
            EngineStates.Folder, "14.0 GB", "0.42.0", "NVIDIA GeForce RTX 4080, 16 GB");

        Click(cut, "Open folder");
        Shell.OpenedFolders.Should().Equal(EngineStates.Folder);
    }

    [Fact]
    public void StartAndStop_AreOneButton_ByWhatTheEngineDoes()
    {
        var cut = Page(EngineStates.Ready());
        Click(cut, "Start");
        TheEngine.Calls.Should().Equal("on");

        Becomes(EngineStates.Ready(EnginePower.Starting));
        cut.WaitForAssertion(() => State(cut).Should().Be("Starts…"));
        Click(cut, "Stop");
        TheEngine.Calls.Should().Equal("on", "off");

        Becomes(EngineStates.Ready(EnginePower.Stopping));
        cut.WaitForAssertion(() => cut.Find(".eng-head button").TextContent.Trim().Should().Be("Stopping…"));
        cut.Find(".eng-head button").HasAttribute("disabled").Should().BeTrue();

        Becomes(EngineStates.Ready(EnginePower.On));
        cut.WaitForAssertion(() => State(cut).Should().Be("On"));
        Click(cut, "Stop");
        TheEngine.Calls.Should().Equal("on", "off", "off");
    }

    [Fact]
    public void AnEngineThatDidNotStart_SaysWhy()
    {
        var cut = Page(EngineStates.Ready(problem: "The engine did not answer."));

        cut.Find("[role=alert]").TextContent.Should().Contain("The engine did not answer.");
        Click(cut, "Show in the Console");
        Console.IsOpen.Should().BeTrue();
    }

    [Fact]
    public void WhileCaptionsAreWritten_ThePageSaysHowFar_ButNotOfWhat()
    {
        Writer.Current = EngineStates.Run(done: 2, count: 14);
        var cut = Page(EngineStates.Ready(EnginePower.On));

        State(cut).Should().Be("Writing captions: 3 of 14");
        cut.Markup.Should().NotContain("Secret");

        Writer.Current = EngineStates.Run(done: 3, count: 14);
        Clock.Advance(TimeSpan.FromSeconds(1));
        cut.WaitForAssertion(() => State(cut).Should().Be("Writing captions: 4 of 14"));
    }

    [Fact]
    public void AModelThatIsGone_IsNamed_AndCanBeFetched()
    {
        var cut = Page(EngineStates.Ready(modelIsThere: false));

        cut.Find(".eng-feature").TextContent.Should().Contain("Write captions").And.NotContain("Ready");
        cut.Markup.Should().Contain("Qwen3-VL-8B-Caption.Q6_K").And.Contain("not there any more");

        Click(cut, "Fetch it");
        TheEngine.Calls.Should().Equal("fetch model");
    }

    [Fact]
    public void AFolderThatIsGone_CanBeLookedForAgain_OrGivenUp()
    {
        TheEngine.Offer = _ => new TaskCompletionSource<EngineOffer>().Task;
        var cut = Page(EngineStates.Gone);
        TheEngine.Calls.Clear();

        cut.Find("[role=alert]").TextContent.Should().Contain("The engine's folder cannot be found.");
        cut.Markup.Should().Contain(EngineStates.Folder);
        Click(cut, "Look again");
        TheEngine.Calls.Should().Equal("look");

        Click(cut, "Set up a new one…");
        cut.FindComponents<SetUpEngineDialog>().Should().ContainSingle();
    }

    [Fact]
    public void Uninstalling_NamesWhatGoes_AndWhatIsNotFromStudio()
    {
        TheEngine.Contents = new EngineContents(EngineStates.Folder,
            [("ComfyUI, Python and PyTorch", 5 * EngineStates.GB), ("Caption model Qwen3-VL 8B", 7 * EngineStates.GB)], 3, 2 * EngineStates.GB);
        var cut = Page(EngineStates.Ready());

        Click(cut, "Uninstall…");

        cut.WaitForAssertion(() => cut.Find(".dlg").TextContent.Should().Contain("3 other files").And.Contain("2.0 GB"));
        var text = cut.Find(".dlg").TextContent;
        text.Should().Contain(EngineStates.Folder).And.Contain("ComfyUI, Python and PyTorch").And.Contain("5.0 GB")
            .And.Contain("Caption model Qwen3-VL 8B").And.Contain("7.0 GB").And.Contain("Your captions, your datasets");
        cut.Find(".dlg-sum").TextContent.Should().Be("14.0 GB get free");
    }

    [Fact]
    public void WhatWindowsKeptOfTheEngine_IsSaidOnThePage()
    {
        var removing = new TaskCompletionSource<string?>();
        TheEngine.Removing = () => removing.Task;
        TheEngine.Contents = new EngineContents(EngineStates.Folder, [("ComfyUI, Python and PyTorch", 5 * EngineStates.GB)], 0, 0);
        var cut = Page(EngineStates.Ready());
        Click(cut, "Uninstall…");
        cut.WaitForAssertion(() => cut.Find(".dlg-go").HasAttribute("disabled").Should().BeFalse());
        Click(cut, "Uninstall");

        cut.WaitForAssertion(() => State(cut).Should().Be("Is being removed…"));
        cut.FindAll(".dlg").Should().BeEmpty();
        cut.FindAll("button").Should().OnlyContain(b => b.HasAttribute("disabled"));

        cut.InvokeAsync(() => removing.SetResult("Windows kept two files of it."));
        Clock.Advance(TimeSpan.FromSeconds(1));
        cut.WaitForAssertion(() => cut.Find("[role=alert]").TextContent.Should().Contain("Windows kept two files of it."));
        State(cut).Should().Be("Off");
    }

    // The user went to another page while it was removed, or has a second window.
    [Fact]
    public void ARemovalThatAnotherPageBegan_IsShownHereAsWell()
    {
        var cut = Page(EngineStates.Ready() with { IsRemoving = true });

        State(cut).Should().Be("Is being removed…");
        cut.FindAll("button").Should().NotBeEmpty().And.OnlyContain(b => b.HasAttribute("disabled"));

        Becomes(EngineStates.None with { RemovalProblem = "Windows kept a part of its folder." });
        cut.WaitForAssertion(() => cut.Find("[role=alert]").TextContent.Should().Be("Windows kept a part of its folder."));
        State(cut).Should().Be("Not installed");
    }

    [Fact]
    public void AnEngineWhoseCardDoesNotAnswer_SaysSo_AndIsLookedForAgain()
    {
        var cut = Page(EngineStates.NoCard);

        cut.Find("[role=alert]").TextContent.Should().Contain("its driver does not answer");
        TheEngine.Calls.Should().Contain("look");
        Buttons(cut).Should().Contain("Start").And.NotContain("Show in the Console", "it is no error, and the page says all there is");
    }

    // The driver may take many seconds to say nothing.
    [Fact]
    public void StartAndLookAgain_ShowThatTheyAreAtWork()
    {
        var on = new TaskCompletionSource();
        var cut = Page(EngineStates.NoCard);
        TheEngine.TurningOn = () => on.Task;
        Click(cut, "Start");
        cut.WaitForAssertion(() => cut.Find(".eng-head button").TextContent.Trim().Should().Be("Starting…"));
        cut.Find(".eng-head button").HasAttribute("disabled").Should().BeTrue();
        on.SetResult();
        cut.WaitForAssertion(() => cut.Find(".eng-head button").TextContent.Trim().Should().Be("Start"));

        var look = new TaskCompletionSource();
        cut = Page(EngineStates.CannotRun);
        TheEngine.Looking = _ => look.Task;
        Click(cut, "Look again");
        cut.WaitForAssertion(() => cut.Find(".eng-head button").TextContent.Trim().Should().Be("Looking…"));
        cut.Find(".eng-head button").HasAttribute("disabled").Should().BeTrue();
        look.SetResult();
        cut.WaitForAssertion(() => cut.Find(".eng-head button").TextContent.Trim().Should().Be("Look again"));
    }

    [Fact]
    public void DuringARun_TheEngineCannotBeUninstalled()
    {
        Writer.Current = EngineStates.Run(done: 2, count: 14);
        var cut = Page(EngineStates.Ready(EnginePower.On));

        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Uninstall…").HasAttribute("disabled").Should().BeTrue();
        cut.Markup.Should().Contain("once the captions are written");

        Writer.Current = EngineStates.Run(done: 14, count: 14, CaptionRunEnd.Done);
        Clock.Advance(TimeSpan.FromSeconds(1));
        cut.WaitForAssertion(() => cut.FindAll("button").Single(b => b.TextContent.Trim() == "Uninstall…").HasAttribute("disabled").Should().BeFalse());
    }

    // From the Captions step in another window, say.
    [Fact]
    public void ADialogThatIsOpen_GoesWhenTheEngineIsInstalledElsewhere()
    {
        TheEngine.Offer = _ => new TaskCompletionSource<EngineOffer>().Task;
        var cut = Page(EngineStates.None);
        Click(cut, "Set up the engine…");

        Becomes(EngineStates.Installing(1, Clock.GetUtcNow()));

        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().BeEmpty());
    }
}
