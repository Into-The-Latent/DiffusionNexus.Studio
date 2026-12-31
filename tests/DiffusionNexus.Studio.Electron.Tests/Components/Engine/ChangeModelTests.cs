using Bunit;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Electron.Components.Engine;
using DiffusionNexus.Studio.Electron.Components.Pages.Engine;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Engine;
using DiffusionNexus.Studio.Engine.Captions;
using DiffusionNexus.Studio.Engine.Catalog;
using DiffusionNexus.Studio.Engine.Running;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Engine;

/// <summary>Another vision model for the engine (#144), on the Engine page.</summary>
public class ChangeModelTests : EngineContext
{
    private static readonly string[] Pair = [@"X:\Mine\Newer.Q8.gguf", @"X:\Mine\Newer.mmproj.gguf"];

    private static readonly ModelFiles Own = new(Pair[0], Pair[1]) { Handler = ModelKind.Qwen35 };

    private static EngineState WithOwn(bool isThere = true) => EngineStates.Ready(modelIsThere: isThere) with
    {
        Installed = EngineStates.Ready().Installed! with { Model = Own, ModelName = Own.Name, IsOwnModel = true, ModelIsThere = isThere },
    };

    private static EngineState Changing(ModelChange change) => EngineStates.Ready() with { ModelChange = change };

    private IRenderedComponent<EnginePage> Page(EngineState state)
    {
        TheEngine.Current = state;
        return Render<EnginePage>();
    }

    private static bool IsOff<T>(IRenderedComponent<T> cut, string button) where T : Microsoft.AspNetCore.Components.IComponent =>
        cut.FindAll("button").Single(b => b.TextContent.Trim() == button).HasAttribute("disabled");

    // Whatever starts it, starts it beside the training (#151).
    [Fact]
    public void WhileATrainingRuns_ThePageAndItsDialogsSaySo()
    {
        var cut = Page(EngineStates.Ready());
        cut.FindAll(".tr-runs").Should().BeEmpty();

        Watch.Set(new([new(@"X:\other", new("1", "secret", DateTime.UnixEpoch, "", ""), FakeAiToolkit.Job("1", "secret", DiffusionNexus.Studio.Core.Training.ToolkitStatus.Running))], [], false));

        cut.WaitForAssertion(() => cut.Find(".tr-runs").TextContent.Should().Contain("A training runs on this PC"), PatientWaits.Guard);
        Click(cut, "Change…");
        cut.WaitForAssertion(() => cut.FindAll(".dlg .tr-runs").Should().ContainSingle(), PatientWaits.Guard);
        Render<SetUpEngineDialog>().FindAll(".tr-runs").Should().ContainSingle();
        Page(EngineStates.Stopped(5, "why")).FindAll(".tr-runs").Should().ContainSingle("\"Try again\" ends with a test caption");
        Render<CaptionEngineBlock>().FindAll(".tr-runs").Should().ContainSingle();
    }

    // ---------- the page ----------

    [Fact]
    public void TheModel_IsNamedWithItsKindAndItsPlace()
    {
        Page(EngineStates.Ready()).Find(".eng-model").TextContent.Should().Contain("Qwen3-VL-8B-Caption.Q6_K").And.Contain("Qwen3-VL ·").And.Contain(@"X:\Fixture\Models");
        Page(WithOwn()).Find(".eng-model").TextContent.Should().Contain("Newer.Q8").And.Contain("Qwen3.5 · your own files").And.Contain(@"X:\Mine");
    }

    // Studio does not know where it came from.
    [Fact]
    public void TheUsersModelThatIsGone_IsNotFetched_ButAnotherOneChosen()
    {
        var cut = Page(WithOwn(isThere: false));

        cut.Find(".eng-feature").TextContent.Should().Contain("Its model is missing");
        Buttons(cut).Should().NotContain("Fetch it");
        Click(cut, "Change…");
        cut.FindComponents<ChangeModelDialog>().Should().ContainSingle();
    }

    [Fact]
    public void WhileItIsFetched_ThePageSaysHowFarItIs_AndItCanBeStopped()
    {
        var cut = Page(Changing(new ModelChange("Qwen3-VL-8B", true, 3 * EngineStates.GB, 6 * EngineStates.GB)));

        cut.Find(".eng-change").TextContent.Should().Contain("Fetching Qwen3-VL-8B").And.Contain("3.0 GB of 6.0 GB");
        cut.Find(".eng-change .eng-bar i").GetAttribute("style").Should().Be("width:50%");
        (IsOff(cut, "Change…"), IsOff(cut, "Uninstall…")).Should().Be((true, true));
        On(cut, () => cut.Find(".eng-change button").Click());
        TheEngine.Calls.Should().Equal("stop changing model");

        Becomes(Changing(new ModelChange("Qwen3-VL-8B", false, 0, 0) { IsStopping = true }));
        cut.WaitForAssertion(() => cut.Find(".eng-change button").TextContent.Trim().Should().Be("Stopping…"));
        cut.Find(".eng-change button").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void WhileItIsTried_ThePageSaysThatTheOldOneStaysUntilItHasWorked()
    {
        var cut = Page(Changing(new ModelChange("Newer.Q8", false, 0, 0)));

        cut.Find(".eng-change").TextContent.Should().Contain("Trying Newer.Q8").And.Contain("keeps the model it has");
        cut.FindAll(".eng-change .eng-bar").Should().BeEmpty();
        cut.Find(".eng-head .state").TextContent.Should().Be("Trying another model");
    }

    [Theory]
    [InlineData("It did not work. Nothing was changed; the Console says why.", true), InlineData("Stopped. The engine keeps the model it had.", false)]
    public void HowItEnded_IsSaidUntilItWasRead(string problem, bool hasMoreInTheConsole)
    {
        var cut = Page(Changing(new ModelChange("Newer.Q8", false, 0, 0) { IsOver = true, Problem = problem }));

        cut.Find(".eng-change [role=alert]").TextContent.Should().Contain("Newer.Q8").And.Contain(problem);
        Buttons(cut).Contains("Show in the Console").Should().Be(hasMoreInTheConsole);
        if (hasMoreInTheConsole)
        {
            Click(cut, "Show in the Console");
            (Console.IsOpen, Console.Shows(LineLevel.Error)).Should().Be((true, true));
        }

        Click(cut, "OK");
        TheEngine.Calls.Should().Equal("dismiss change");
        Clock.Advance(TimeSpan.FromSeconds(1));
        cut.WaitForAssertion(() => cut.FindAll(".eng-change").Should().BeEmpty());
    }

    // A model that does not see writes something all the same. Only a person can tell.
    [Fact]
    public void AModelThatWorks_ShowsWhatItWrote_BesideWhatIsInThePicture()
    {
        var cut = Page(WithOwn() with { ModelChange = new ModelChange("Newer.Q8", false, 0, 0) { IsOver = true, Caption = "A red house under a <sun>." } });

        cut.Find(".eng-change").TextContent.Should().Contain("The engine writes with Newer.Q8 now").And.Contain("A red house under a <sun>.")
            .And.Contain("a red house, a green tree and a yellow sun");
        cut.FindAll("[role=alert]").Should().BeEmpty();
    }

    [Fact]
    public void AModelThatIsNotUsedAnyMore_CanBeDeleted()
    {
        TheEngine.Unused = new UnusedModel("Qwen3-VL-8B", 7 * EngineStates.GB);
        var cut = Page(WithOwn());
        cut.WaitForAssertion(() => cut.Find(".eng-unused").TextContent.Should().Contain("Qwen3-VL-8B").And.Contain("7.0 GB"));

        Click(cut, "Delete…");
        cut.Find(".dlg").TextContent.Should().Contain("Qwen3-VL-8B").And.Contain("for good").And.Contain("fetch it again");
        TheEngine.UnusedStays = "Another program uses a file of the old model.";
        Click(cut, "Delete");
        cut.WaitForAssertion(() => cut.Find(".dlg [role=alert]").TextContent.Should().Be("Another program uses a file of the old model."));

        TheEngine.UnusedStays = null;
        Click(cut, "Try again");
        cut.WaitForAssertion(() => cut.FindAll(".dlg, .eng-unused").Should().BeEmpty());
        TheEngine.Calls.Should().Equal("remove unused model", "remove unused model");
    }

    // After a change, by itself: the page is open.
    [Fact]
    public void TheOldModel_IsLookedForWhenTheEngineHasAnotherOne()
    {
        var cut = Page(EngineStates.Ready());
        cut.FindAll(".eng-unused").Should().BeEmpty();
        TheEngine.Unused = new UnusedModel("Qwen3-VL-8B", 7 * EngineStates.GB);

        Becomes(WithOwn());

        cut.WaitForAssertion(() => cut.FindAll(".eng-unused").Should().ContainSingle());
    }

    // The way back has fetched gigabytes, and then it did not work: the engine has the model it had, and the page is open all the time.
    [Fact]
    public void WhatAFailedChangeLeft_IsLookedForToo()
    {
        var cut = Page(WithOwn());
        Becomes(WithOwn() with { ModelChange = new ModelChange("Qwen3-VL-8B", true, 1, 7) });
        TheEngine.Unused = new UnusedModel("Qwen3-VL-8B", 7 * EngineStates.GB);

        Becomes(WithOwn() with { ModelChange = new ModelChange("Qwen3-VL-8B", false, 0, 0) { IsOver = true, Problem = "It did not work." } });

        cut.WaitForAssertion(() => cut.FindAll(".eng-unused").Should().ContainSingle());
    }

    [Fact]
    public void DuringARun_TheModelCannotBeChanged_AndAnOpenDialogGoes()
    {
        var cut = Page(EngineStates.Ready());
        Click(cut, "Change…");
        cut.FindComponents<ChangeModelDialog>().Should().ContainSingle();

        Writer.Current = EngineStates.Run(done: 2, count: 14);
        Clock.Advance(TimeSpan.FromSeconds(1));

        cut.WaitForAssertion(() => cut.FindComponents<ChangeModelDialog>().Should().BeEmpty());
        IsOff(cut, "Change…").Should().BeTrue();
        cut.Markup.Should().Contain("once the captions are written");
    }

    // ---------- the dialog ----------

    private int _closed;

    private IRenderedComponent<ChangeModelDialog> Dialog(EngineState state)
    {
        TheEngine.Current = state;
        return Render<ChangeModelDialog>(p => p.Add(d => d.OnClose, () => _closed++));
    }

    private static void Pick(IRenderedComponent<ChangeModelDialog> cut, string option) => On(cut, () => cut.Find($"input[data-opt={option}]").Change(true));

    private void Choose(IRenderedComponent<ChangeModelDialog> cut, int row, params string[] files)
    {
        Shell.PickedFiles = files;
        On(cut, () => cut.FindAll(".eng-path button")[row].Click());
    }

    // Found and used in one go: the page may draw itself in between.
    private static void On<T>(IRenderedComponent<T> cut, Action act) where T : Microsoft.AspNetCore.Components.IComponent => cut.InvokeAsync(act).GetAwaiter().GetResult();

    [Fact]
    public void Dialog_TwoFilesAtOnce_AreLookedAt_AndTried()
    {
        TheEngine.LookAtModel = (_, _) => Task.FromResult(new OwnModel(Own, 9 * EngineStates.GB, null));
        var cut = Dialog(EngineStates.Ready());
        IsOff(cut, "Try it").Should().BeTrue();

        // The other way round: what the look says is what is shown.
        Choose(cut, 0, Pair[1], Pair[0]);

        cut.WaitForAssertion(() => IsOff(cut, "Try it").Should().BeFalse());
        cut.FindAll(".eng-path input").Select(i => i.GetAttribute("title")).Should().Equal(Pair);
        cut.Find("select").GetAttribute("value").Should().Be(ModelKind.Qwen35);
        cut.Find(".dlg-sum").TextContent.Should().Be("9.0 GB");

        On(cut, () => cut.Find("select").Change(ModelKind.Generic));
        Click(cut, "Try it");

        TheEngine.ChangedTo.Should().Equal(Own with { Handler = ModelKind.Generic });
        _closed.Should().Be(1);
    }

    // A long path would show its beginning only, which is the same for both.
    [Fact]
    public void Dialog_TheBoxesNameTheFiles_AndSayWhereTheyAre()
    {
        TheEngine.LookAtModel = (_, _) => Task.FromResult(new OwnModel(Own, 1, null));

        var boxes = Dialog(WithOwn()).FindAll(".eng-path input");

        boxes.Select(b => b.GetAttribute("value")).Should().Equal("Newer.Q8.gguf", "Newer.mmproj.gguf");
        boxes.Select(b => b.GetAttribute("title")).Should().Equal(Pair);
    }

    [Fact]
    public void Dialog_OneFile_WaitsForTheOther()
    {
        var looks = 0;
        TheEngine.LookAtModel = (_, _) =>
        {
            looks++;
            return Task.FromResult(new OwnModel(null, 0, "Both are the same file."));
        };
        var cut = Dialog(EngineStates.Ready());

        Choose(cut, 1, Pair[1]);
        looks.Should().Be(0);
        Choose(cut, 0);
        looks.Should().Be(0, "it was cancelled");
        Choose(cut, 0, Pair[0]);

        cut.WaitForAssertion(() => cut.Find("[role=alert]").TextContent.Should().Be("Both are the same file."));
        (IsOff(cut, "Try it"), cut.FindAll("select").Count).Should().Be((true, 0));
        cut.FindAll(".eng-path input").Select(i => i.GetAttribute("title")).Should().Equal(Pair);
    }

    [Fact]
    public void Dialog_AModelLargerThanTheCard_IsAWarning_AndNoRefusal()
    {
        TheEngine.LookAtModel = (_, _) => Task.FromResult(new OwnModel(Own, 40 * EngineStates.GB, null) { IsLargerThanTheCard = true });
        var cut = Dialog(EngineStates.Ready());

        Choose(cut, 0, Pair);

        cut.WaitForAssertion(() => cut.Find(".eng-also").TextContent.Should().Contain("more memory than your graphics card has"));
        IsOff(cut, "Try it").Should().BeFalse();
    }

    [Fact]
    public void Dialog_TheLastChoiceCounts_HoweverLongTheOneBeforeTakes()
    {
        var slow = new TaskCompletionSource<OwnModel>();
        TheEngine.LookAtModel = (model, projector) => model == Pair[0] ? slow.Task : Task.FromResult(new OwnModel(new ModelFiles(model, projector), 1, null));
        var cut = Dialog(EngineStates.Ready());
        Choose(cut, 0, Pair);
        IsOff(cut, "Try it").Should().BeTrue();
        Choose(cut, 0, @"X:\Other\model.gguf");
        cut.WaitForAssertion(() => IsOff(cut, "Try it").Should().BeFalse());

        slow.SetResult(new OwnModel(null, 0, "It is damaged."));
        cut.Render();

        cut.FindAll("[role=alert]").Should().BeEmpty();
        cut.Find(".eng-path input").GetAttribute("title").Should().Be(@"X:\Other\model.gguf");
    }

    [Theory]
    [InlineData(0L, "Nothing to download"), InlineData(8L << 30, "8.0 GB to download")]
    public void Dialog_BackToStudiosModel_SaysWhatIsToDownload(long bytes, string words)
    {
        TheEngine.ModelOffer = () => Task.FromResult(new ModelOffer("Qwen3-VL-8B-Caption.Q6_K", bytes, null, null));
        var cut = Dialog(WithOwn());

        cut.WaitForAssertion(() => cut.Find(".dlg").TextContent.Should().Contain("Qwen3-VL-8B-Caption.Q6_K").And.Contain(words));
        Pick(cut, "studio");
        Click(cut, "Try it");

        TheEngine.ChangedTo.Should().Equal((ModelFiles?)null);
    }

    [Fact]
    public void Dialog_StudiosModelThatIsInUse_NeedsNoChange()
    {
        TheEngine.ModelOffer = () => Task.FromResult(new ModelOffer("Qwen3-VL-8B-Caption.Q6_K", 0, null, null) { IsInUse = true });
        var cut = Dialog(EngineStates.Ready());
        cut.WaitForAssertion(() => cut.Find(".dlg").TextContent.Should().Contain("The engine writes with it now"));

        Pick(cut, "studio");

        IsOff(cut, "Try it").Should().BeTrue();
    }

    [Fact]
    public void Dialog_StudiosModelThatCannotBeHad_SaysWhy()
    {
        TheEngine.ModelOffer = () => Task.FromResult(new ModelOffer("", 0, null, "Hugging Face does not answer."));
        var cut = Dialog(WithOwn());
        Pick(cut, "studio");

        cut.WaitForAssertion(() => cut.Find("[role=alert]").TextContent.Should().Be("Hugging Face does not answer."));
        IsOff(cut, "Try it").Should().BeTrue();
    }

    // To choose another kind, or to see why it does not work any more.
    [Fact]
    public void Dialog_WithTheUsersModelInUse_ItsFilesAreThere()
    {
        TheEngine.LookAtModel = (_, _) => Task.FromResult(new OwnModel(null, 0, "Newer.Q8.gguf is not there."));
        var cut = Dialog(WithOwn(isThere: false));

        cut.WaitForAssertion(() => cut.Find("[role=alert]").TextContent.Should().Be("Newer.Q8.gguf is not there."));
        cut.FindAll(".eng-path input").Select(i => i.GetAttribute("title")).Should().Equal(Pair);
    }

    // ---------- the Captions step ----------

    [Fact]
    public void TheCaptionsStep_LeadsToThePage_WhenTheUsersModelIsGone_OrAnotherOneIsTried()
    {
        TheEngine.Current = WithOwn(isThere: false);
        var cut = Render<CaptionEngineBlock>();
        cut.Markup.Should().Contain("The caption model is not there any more.");
        cut.FindAll("button").Should().BeEmpty();
        cut.Find("a[href=engine]").TextContent.Should().Be("Choose one");

        Becomes(Changing(new ModelChange("Newer.Q8", false, 0, 0)));
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Another model is being tried out for the engine."));
        cut.FindAll("button").Should().BeEmpty();
    }
}
