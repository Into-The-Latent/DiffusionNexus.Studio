using DiffusionNexus.Studio.Electron.Services.Training;
using System.Text.Json.Nodes;
using AngleSharp.Dom;
using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Engine.Captions;
using DiffusionNexus.Studio.Engine.Running;
using DiffusionNexus.Studio.Engine.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Datasets;

/// <summary>"Train with AI-Toolkit…" and the trainings of a version (#147), on the page, with a made-up AI-Toolkit.</summary>
public class TrainStepTests : DatasetPagesContext
{
    private const string Address = "datasets/Robot?v=1&step=train";
    private static readonly ToolkitException Gone = new(ToolkitProblem.NotThere, "AI-Toolkit is not running.");

    private readonly ManualClock _clock = new(DateTimeOffset.UtcNow);

    protected override TimeProvider Clock => _clock;

    // Three pictures: a with a caption and "Ready", b without, c is Trash.
    public TrainStepTests()
    {
        foreach (var name in new[] { "a", "b", "c" }) Fixture.Picture($@"Robot\V1\{name}.png");
        Fixture.Write(@"Robot\V1\a.txt", "sks, a robot");
        Fixture.Write(@"Robot\V1\.ratings.json", """{ "version": 1, "ratings": { "a.png": "Approved", "c.png": "Rejected" } }""");
        CheckFile.Change(Folder, r => r with { Settings = r.Settings with { Trigger = "sks" } });
    }

    private string Folder => Fixture.PathOf("Robot", "V1");

    private IReadOnlyList<StartedTraining> Kept => TrainingFile.Read(Folder).Trainings;

    private IRenderedComponent<IComponent> Page()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(Address);
        var cut = RenderWithHeader<PageForAddress>();
        cut.WaitForAssertion(() => cut.FindAll(".train").Should().NotBeEmpty(), PatientWaits.Guard);
        return cut;
    }

    private IRenderedComponent<IComponent> OpenDialog()
    {
        var cut = Page();
        Press(cut, "Train with AI-Toolkit…");
        cut.WaitForAssertion(() => cut.FindAll(".dlg .tr-asking").Should().BeEmpty(), PatientWaits.Guard);

        cut.FindAll(".dlg").Should().ContainSingle("it is open");
        return cut;
    }

    private static void Press(IRenderedComponent<IComponent> cut, string text) => Do(cut, () => cut.FindAll("button").Single(b => b.TextContent.Trim() == text).Click());

    private static string Value(IRenderedComponent<IComponent> cut, string css) => cut.Find(css).GetAttribute("value") ?? "";

    private static string Text(IElement element) => string.Join(' ', element.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string[] Notes(IRenderedComponent<IComponent> cut) => [.. cut.FindAll(".dlg .tr-note").Select(Text)];

    private static IElement Go(IRenderedComponent<IComponent> cut) => cut.Find(".dlg-go");

    private static string Error(IRenderedComponent<IComponent> cut) => string.Join(" ", cut.FindAll(".dlg .dlg-error").Select(Text)).Trim();

    private static string[] Rows(IRenderedComponent<IComponent> cut) => [.. cut.FindAll(".tr-row .tr-state").Select(Text)];

    private void Started(string id = "new", string name = "Robot_V1") =>
        TrainingFile.Add(Folder, new StartedTraining(id, name, DateTime.UtcNow, "old", Path.Combine(Toolkit.Folders.Output, name)));

    // ---------- the dialog ----------

    [Fact]
    public void TheDialog_ProposesEverything()
    {
        var cut = OpenDialog();

        cut.Find(".dlg h3").TextContent.Should().Be("Train Robot, V1");
        Text(cut.Find(".tr-like option")).Should().Be("old · flux · 2,000 steps · 2026-12-30");
        (Value(cut, ".tr-name"), Value(cut, ".tr-trigger"), Value(cut, ".tr-steps"), Value(cut, ".tr-prompts")).Should().Be(("Robot_V1", "sks", "2000", "sks in a cafe"));
        cut.Find(".dlg-sum").TextContent.Should().Be("2 pictures, 1 caption");
        Notes(cut).Should().Equal("1 picture has no caption.");
        Go(cut).HasAttribute("disabled").Should().BeFalse();
        Toolkit.Calls.Should().NotContain(c => c.StartsWith("create"));
    }

    [Fact]
    public void Start_TrainsWhatWasChosen_AndTheStepShowsIt()
    {
        var cut = OpenDialog();
        Do(cut, () => cut.Find(".tr-name").Input("my robot"));
        Do(cut, () => cut.Find(".tr-steps").Input("1500"));
        Do(cut, () => cut.Find(".tr-trigger").Input("zzz"));
        Value(cut, ".tr-prompts").Should().Be("zzz in a cafe");
        Do(cut, () => cut.Find(".tr-prompts").Input("zzz at the sea\n\n  zzz asleep  \n"));
        Do(cut, () => cut.Find(".tr-trigger").Input("yyy"));
        Value(cut, ".tr-prompts").Should().Be("zzz at the sea\n\n  zzz asleep  \n", "it is the user's now");

        Press(cut, "Start");

        cut.WaitForAssertion(() => Rows(cut).Should().Equal("Getting ready"), PatientWaits.Guard);
        cut.FindAll(".dlg, .ds-problem").Should().BeEmpty();
        cut.Find(".toast").TextContent.Should().Be("The training my robot was started in AI-Toolkit.");
        TrainingTemplate.FactsOf(Toolkit.Jobs[0].Config!).Should().BeEquivalentTo(new TemplateFacts("flux", 1500, "yyy", ["zzz at the sea", "zzz asleep"]));
        Directory.GetFiles(Path.Combine(Toolkit.Folders.Datasets, "my robot")).Select(Path.GetFileName).Should().BeEquivalentTo("a.png", "a.txt", "b.png");
        Kept.Single().Name.Should().Be("my robot");
    }

    [Theory]
    [InlineData(".tr-name", "", "name")]
    [InlineData(".tr-name", "old", "AI-Toolkit has something with this name already")]
    [InlineData(".tr-steps", "0", "steps")]
    [InlineData(".tr-steps", "many", "steps")]
    [InlineData(".tr-steps", "2000000", "steps")]
    public void WhatCannotBe_IsSaid_AndDoesNotStart(string box, string value, string says)
    {
        var cut = OpenDialog();

        Do(cut, () => cut.Find(box).Input(value));

        Error(cut).Should().Contain(says);
        Go(cut).HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void WithoutPictures_NothingStarts()
    {
        var cut = OpenDialog();

        foreach (var which in new[] { "ready", "unrated" }) Do(cut, () => cut.Find($".dlg input[data-opt={which}]").Change(false));

        cut.Find(".dlg-sum").TextContent.Should().Be("No pictures");
        Go(cut).HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void AnotherTemplate_BringsItsOwnSteps_AndAJobThatIsNone_IsListedWithItsReason()
    {
        Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("s", "sampler", config: new JsonObject()));
        Toolkit.Jobs.Add(FakeAiToolkit.Job("u", "older", config: FakeAiToolkit.Config("older", "elder", 800)));
        var cut = OpenDialog();

        cut.FindAll(".tr-like option").Select(o => (Text(o), o.HasAttribute("disabled"))).Should().Equal(
            ("sampler: It is no training of a LoRA that Studio knows.", true), ("old · flux · 2,000 steps · 2026-12-30", false), ("older · flux · 800 steps · 2026-12-30", false));
        Value(cut, ".tr-steps").Should().Be("2000");

        Do(cut, () => cut.Find(".tr-steps").Input("5"));
        Do(cut, () => cut.Find(".tr-like").Change("u"));

        (Value(cut, ".tr-steps"), Value(cut, ".tr-prompts")).Should().Be(("800", "sks in a cafe"));
        Press(cut, "Start");
        cut.WaitForAssertion(() => Kept.Should().ContainSingle().Which.Template.Should().Be("older"), PatientWaits.Guard);
    }

    [Fact]
    public void AnAiToolkitWithoutAnyTraining_SaysWhatToDo_AndIsLookedAtAgain()
    {
        Toolkit.Jobs.Clear();
        var cut = OpenDialog();
        cut.Find(".tr-none").TextContent.Should().Contain("Make one there once");
        cut.FindAll(".tr-like").Should().BeEmpty();
        Go(cut).HasAttribute("disabled").Should().BeTrue();

        Toolkit.Jobs.Add(FakeAiToolkit.Job("t", "old"));
        Do(cut, () => Services.GetRequiredService<WindowFocus>().RaiseReturned());

        cut.WaitForAssertion(() => Go(cut).HasAttribute("disabled").Should().BeFalse(), PatientWaits.Guard);
    }

    [Fact]
    public void AnAiToolkitThatIsNotRunning_IsSaid_AndTriedAgain()
    {
        Toolkit.Before = _ => throw Gone;
        var cut = OpenDialog();
        Error(cut).Should().Be("AI-Toolkit is not running.");
        cut.WaitForAssertion(() => Text(cut.Find(".ts")).Should().Contain("Studio can start it for you when it knows where it is."), PatientWaits.Guard);
        Go(cut).HasAttribute("disabled").Should().BeTrue();

        Toolkit.Before = null;
        Press(cut, "Try again");

        cut.WaitForAssertion(() => Go(cut).HasAttribute("disabled").Should().BeFalse(), PatientWaits.Guard);
        Error(cut).Should().BeEmpty();
    }

    private void BackInTheWindow(IRenderedComponent<IComponent> cut) => Do(cut, () => Services.GetRequiredService<WindowFocus>().RaiseReturned());

    // The user goes to AI-Toolkit to look something up: what stands in the boxes is still there then, and what is said of AI-Toolkit is true.
    [Fact]
    public void ComingBackToTheWindow_LeavesTheBoxesAlone_AndLooksAgain()
    {
        var cut = OpenDialog();
        foreach (var (box, text) in new[] { (".tr-name", "mine"), (".tr-trigger", "zzz"), (".tr-steps", "7"), (".tr-prompts", "a\nb") }) Do(cut, () => cut.Find(box).Input(text));
        Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("r", "running", ToolkitStatus.Running));

        BackInTheWindow(cut);

        cut.WaitForAssertion(() => Notes(cut).Should().Contain(n => n.StartsWith("AI-Toolkit is training on this card")), PatientWaits.Guard);
        (Value(cut, ".tr-name"), Value(cut, ".tr-trigger"), Value(cut, ".tr-steps"), Value(cut, ".tr-prompts"), Value(cut, ".tr-like")).Should().Be(("mine", "zzz", "7", "a\nb", "t"));

        // One that is gone by then says nothing until it is needed.
        Toolkit.Before = _ => throw Gone;
        BackInTheWindow(cut);
        Error(cut).Should().BeEmpty();
        Go(cut).HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void AJobThatIsGoneByNow_IsNotOfferedAgain()
    {
        var cut = OpenDialog();
        Toolkit.Jobs.Clear();
        Toolkit.Jobs.Add(FakeAiToolkit.Job("u", "another"));

        Press(cut, "Start");

        cut.WaitForAssertion(() => Error(cut).Should().StartWith("The job to train like is not in AI-Toolkit any more."), PatientWaits.Guard);
        cut.WaitForAssertion(() => cut.FindAll(".tr-like option").Should().ContainSingle().Which.TextContent.Should().StartWith("another"), PatientWaits.Guard);
        Go(cut).HasAttribute("disabled").Should().BeFalse();
    }

    // Why it cannot start now, not why it did not a minute ago.
    [Fact]
    public void AnOldError_DoesNotHideWhatIsWrongNow()
    {
        var cut = OpenDialog();
        Toolkit.Before = _ => throw Gone;
        Press(cut, "Start");
        cut.WaitForAssertion(() => Error(cut).Should().Be("AI-Toolkit is not running."), PatientWaits.Guard);

        Do(cut, () => cut.Find(".tr-name").Input("old"));

        Error(cut).Should().StartWith("AI-Toolkit has something with this name already");
    }

    // Whatever a job holds, the window outlives it.
    [Fact]
    public void AnAnswerNobodyExpects_IsSaid()
    {
        Toolkit.Before = _ => throw new InvalidOperationException("secret");

        var cut = OpenDialog();

        Error(cut).Should().Be("What AI-Toolkit answered cannot be read. The Console says why.");
        Go(cut).HasAttribute("disabled").Should().BeTrue();
    }

    private void Template(Action<JsonNode> change)
    {
        var config = FakeAiToolkit.Config();
        change(config["config"]!["process"]![0]!);
        Toolkit.Jobs[0] = FakeAiToolkit.Job("t", "old", config: config);
    }

    // "3,000 steps" was right for the pictures of the other one.
    [Fact]
    public void StepsForAnotherNumberOfPictures_AreProposed_AndTakenOnAClick()
    {
        Template(p => p["datasets"]![0]!["folder_path"] = Pictures("old pictures", 4));
        var cut = OpenDialog();

        cut.WaitForAssertion(() => Text(cut.Find(".tr-fit")).Should().Be("The job has 2,000 steps, and 4 pictures in its folder. With the 2 here, 1,000 steps show each about as often. Take 1,000"), PatientWaits.Guard);
        Value(cut, ".tr-steps").Should().Be("2000", "nothing is changed unasked");

        Press(cut, "Take 1,000");

        Value(cut, ".tr-steps").Should().Be("1000");
        cut.FindAll(".tr-fit").Should().BeEmpty();
        JSInterop.VerifyFocusAsyncInvoke().Arguments[0].Should().BeOfType<ElementReference>("the button had the focus and is gone, and without it Esc does not close the dialog");
    }

    // "Which pictures" stands below the steps, so the number is often taken first.
    [Fact]
    public void ANumberThatWasTaken_IsDoubtedAgain_WhenThePicturesChange()
    {
        for (var i = 0; i < 4; i++) Fixture.Picture($@"Robot\V1\more{i}.png");
        Fixture.Write(@"Robot\V1\.ratings.json", """{ "version": 1, "ratings": { "a.png": "Approved", "c.png": "Rejected", "more0.png": "Approved", "more1.png": "Approved" } }""");
        Template(p => p["datasets"]![0]!["folder_path"] = Pictures("old pictures", 3));
        var cut = OpenDialog();
        cut.WaitForAssertion(() => Fit(cut).Should().EndWith("Take 4,000"), PatientWaits.Guard);
        Press(cut, "Take 4,000");
        Fit(cut).Should().BeEmpty();

        Do(cut, () => cut.Find(".dlg input[data-opt=unrated]").Change(false));
        Value(cut, ".tr-steps").Should().Be("4000", "nothing is changed unasked");
        Fit(cut).Should().Be("The job itself has 2,000 steps, which is about right for the 3 here. Take 2,000");
        Press(cut, "Take 2,000");
        (Value(cut, ".tr-steps"), Fit(cut)).Should().Be(("2000", ""));

        Do(cut, () => cut.Find(".dlg input[data-opt=unrated]").Change(true));
        Fit(cut).Should().EndWith("Take 4,000");
        Do(cut, () => cut.Find(".tr-steps").Input("4000"));
        Do(cut, () => cut.Find(".dlg input[data-opt=unrated]").Change(false));
        Fit(cut).Should().BeEmpty("that number was typed");
    }

    // The rule ends below 500 steps. That is no reason to advise the job's number, which is for far more pictures.
    [Fact]
    public void WhereTheRuleEnds_NothingIsAdvised_AlsoAfterANumberWasTaken()
    {
        for (var i = 0; i < 4; i++) Fixture.Picture($@"Robot\V1\more{i}.png");
        Fixture.Write(@"Robot\V1\.ratings.json", """{ "version": 1, "ratings": { "a.png": "Approved", "c.png": "Rejected", "more0.png": "Approved", "more1.png": "Approved" } }""");
        Template(p => p["datasets"]![0]!["folder_path"] = Pictures("old pictures", 20));
        var cut = OpenDialog();
        cut.WaitForAssertion(() => Fit(cut).Should().EndWith("Take 600"), PatientWaits.Guard);
        Press(cut, "Take 600");

        Do(cut, () => cut.Find(".dlg input[data-opt=unrated]").Change(false));
        Fit(cut).Should().BeEmpty();

        Do(cut, () => cut.Find(".dlg input[data-opt=ready]").Change(false));
        Fit(cut).Should().BeEmpty("there is no picture at all");
    }

    private string Pictures(string name, int count)
    {
        var folder = Directory.CreateDirectory(Path.Combine(Fixture.Other, name)).FullName;
        for (var i = 0; i < count; i++) File.WriteAllText(Path.Combine(folder, $"{i}.png"), "x");
        return folder;
    }

    private static string Fit(IRenderedComponent<IComponent> cut) => string.Concat(cut.FindAll(".tr-fit").Select(Text));

    // The user changed the job in AI-Toolkit while the dialog was open.
    [Fact]
    public void TheSameJobWithOtherPictures_IsCountedAgain()
    {
        Template(p => p["datasets"]![0]!["folder_path"] = Pictures("old pictures", 4));
        var cut = OpenDialog();
        cut.WaitForAssertion(() => Fit(cut).Should().Contain("and 4 pictures"), PatientWaits.Guard);

        Template(p =>
        {
            p["datasets"]![0]!["folder_path"] = Pictures("more pictures", 20);
            p["train"]!["steps"] = 9000;
        });
        BackInTheWindow(cut);

        cut.WaitForAssertion(() => Fit(cut).Should().Contain("9,000 steps, and 20 pictures").And.Contain("Take 900"), PatientWaits.Guard);
    }

    [Fact]
    public void AnotherJob_IsCountedForItself_AndVideosHereAreNot()
    {
        Fixture.Write(@"Robot\V1\film.mp4", "x");
        Template(p => p["datasets"]![0]!["folder_path"] = Pictures("old pictures", 4));
        var other = FakeAiToolkit.Config();
        other["config"]!["process"]![0]!["datasets"]![0]!["folder_path"] = Pictures("more pictures", 8);
        var none = FakeAiToolkit.Config();
        none["config"]!["process"]![0]!["datasets"]![0]!["folder_path"] = Path.Combine(Fixture.Other, "gone");
        Toolkit.Jobs.Add(FakeAiToolkit.Job("u", "other", config: other));
        Toolkit.Jobs.Add(FakeAiToolkit.Job("v", "third", config: none));
        var cut = OpenDialog();
        Do(cut, () => cut.Find(".tr-like").Change("t"));
        cut.WaitForAssertion(() => Fit(cut).Should().Contain("and 4 pictures").And.Contain("the 2 here"), PatientWaits.Guard);

        Do(cut, () => cut.Find(".tr-like").Change("u"));
        cut.WaitForAssertion(() => Fit(cut).Should().Contain("and 8 pictures").And.Contain("Take 500"), PatientWaits.Guard);

        Do(cut, () => cut.Find(".tr-like").Change("v"));
        Fit(cut).Should().BeEmpty("what is said of one job is not true of the next");
    }

    // Whoever has typed a number knows what he wants.
    [Fact]
    public void StepsOfTheUser_AreNotDoubted()
    {
        Template(p => p["datasets"]![0]!["folder_path"] = Pictures("old pictures", 4));
        var cut = OpenDialog();
        cut.WaitForAssertion(() => cut.FindAll(".tr-fit").Should().ContainSingle(), PatientWaits.Guard);

        Do(cut, () => cut.Find(".tr-steps").Input("1900"));

        cut.FindAll(".tr-fit").Should().BeEmpty();
    }

    // What the copy does otherwise than its template, and what it takes along though nobody would think of it.
    [Fact]
    public void WhatTheUserWouldNotGuessOfTheTemplate_IsSaid()
    {
        Template(p =>
        {
            p["save"] = new JsonObject { ["push_to_hub"] = true, ["hf_repo_id"] = "me/old" };
            p["network"]!["pretrained_lora_path"] = "D:\\a.safetensors";
            p["datasets"]![0]!["default_caption"] = "a photo of oldie";
            p["datasets"]!.AsArray().Add(new JsonObject { ["folder_path"] = "D:\\old\\b" });
            p["logging"] = new JsonObject { ["use_wandb"] = true };
            p["model"]!["lora_path"] = "D:\\b.safetensors";
            p["sample"]!["samples"]![0]!["ctrl_img"] = "D:\\her.png";
        });

        Notes(OpenDialog()).Should().Equal(
            "1 picture has no caption. The job has one for such pictures: “a photo of sks”.",
            "The job learns from 2 folders of pictures. This one learns from the pictures here alone.",
            "The job does not begin anew, it goes on from another LoRA. So does this one.",
            "The job's model has another LoRA merged into it. So has this one's.",
            "The job's test pictures are made from pictures of its own. So are this one's: change them in AI-Toolkit if they do not fit.",
            "The job puts its LoRA on Hugging Face at the end. This one does not.",
            "The job reports to Weights & Biases, with its test pictures. This one does not.");
    }

    // Review round 2. AI-Toolkit stops at once without a trigger word, and "woman" is wrong for a man.
    [Fact]
    public void AJobThatProtectsAClass_AsksForIt_AndForATriggerWord()
    {
        Template(p => (p["train"]!["diff_output_preservation"], p["train"]!["diff_output_preservation_class"]) = (true, "woman"));
        var cut = OpenDialog();
        Value(cut, ".tr-class").Should().Be("woman");

        Do(cut, () => cut.Find(".tr-trigger").Input(" "));
        Error(cut).Should().Contain("trigger word");
        Go(cut).HasAttribute("disabled").Should().BeTrue();

        Do(cut, () => cut.Find(".tr-trigger").Input("sks"));
        Do(cut, () => cut.Find(".tr-class").Input(" man "));
        Press(cut, "Start");
        cut.WaitForAssertion(() => Rows(cut).Should().ContainSingle(), PatientWaits.Guard);
        TrainingTemplate.FactsOf(Toolkit.Jobs[0].Config!).ProtectedClass.Should().Be("man");
    }

    [Fact]
    public void AJobThatProtectsNothing_HasNoBoxForIt() => OpenDialog().FindAll(".tr-class").Should().BeEmpty();

    [Fact]
    public void WhatAiToolkitWouldStopAt_IsSaidBeforeTheStart()
    {
        var cut = OpenDialog();

        Do(cut, () => cut.Find(".tr-prompts").Input("sks for ${5}"));

        Error(cut).Should().Contain("${");
        Go(cut).HasAttribute("disabled").Should().BeTrue();
    }

    [Theory]
    [InlineData(false, "The job learns from pictures and from videos, and AI-Toolkit stops when one kind is missing. There is no video here.")]
    [InlineData(true, null)]
    public void AJobForBoth_NeedsBoth(bool withVideo, string? says)
    {
        if (withVideo) Fixture.Write(@"Robot\V1\e.mp4");
        Template(p =>
        {
            var again = p["datasets"]![0]!.DeepClone();
            again["num_frames"] = 41;
            p["datasets"]!.AsArray().Add(again);
        });

        var notes = Notes(OpenDialog());

        notes.Should().NotContain(n => n.Contains("folders") || n.Contains("Only a model for videos") || n.Contains("a job for videos"));
        if (says is null) notes.Should().NotContain(n => n.Contains("one kind"));
        else notes.Should().Contain(says);
    }

    [Fact]
    public void TheOldTriggerWord_InAPrompt_IsSaid()
    {
        var cut = OpenDialog();
        const string says = "The test prompts still have “oldie” in them, the trigger word of the job.";
        Notes(cut).Should().NotContain(says);

        Do(cut, () => cut.Find(".tr-trigger").Input(""));
        Value(cut, ".tr-prompts").Should().Be("oldie in a cafe");
        Notes(cut).Should().Contain(says);

        Do(cut, () => cut.Find(".tr-prompts").Input("in a cafe"));
        Notes(cut).Should().NotContain(says);
    }

    // The user is told to look in AI-Toolkit. When he comes back, the name is taken, by the very job he looked for.
    [Fact]
    public void WhereToLookForALostStart_StillStandsThere_WhenTheUserComesBack()
    {
        var cut = OpenDialog();
        var isGone = false;
        Toolkit.Before = _ => { if (isGone) throw Gone; };
        Toolkit.After = call => { if (call.StartsWith("create")) { isGone = true; throw Gone; } };
        Press(cut, "Start");
        cut.WaitForAssertion(() => Error(cut).Should().Contain("Studio cannot tell"), PatientWaits.Guard);

        isGone = false;
        BackInTheWindow(cut);

        cut.WaitForAssertion(() => Error(cut).Should().Contain("Studio cannot tell").And.Contain("AI-Toolkit has something with this name already"), PatientWaits.Guard);
    }

    // ---------- review round 3 ----------

    [Fact]
    public void ThatAiToolkitIsNotRunning_IsNotSaidAnyMore_WhenItRunsAgain()
    {
        var cut = OpenDialog();
        Toolkit.Before = _ => throw Gone;
        Press(cut, "Start");
        cut.WaitForAssertion(() => Error(cut).Should().Be(Gone.Message), PatientWaits.Guard);

        Toolkit.Before = null;
        BackInTheWindow(cut);

        cut.WaitForAssertion(() => Error(cut).Should().BeEmpty(), PatientWaits.Guard);
        Go(cut).HasAttribute("disabled").Should().BeFalse();
    }

    // The job was refused just then, so there is nothing to cancel, and the dialog stays. It has to go on working.
    [Fact]
    public void AfterACancelThatCameTooLate_TheNextStartWorks()
    {
        var cut = OpenDialog();
        Toolkit.Before = call =>
        {
            if (!call.StartsWith("create")) return;
            cut.InvokeAsync(() => cut.FindComponent<DiffusionNexus.Studio.Electron.Components.Shared.Dialog>().Instance.OnCancel.InvokeAsync());
            throw new ToolkitException(ToolkitProblem.NameTaken, "taken");
        };
        Press(cut, "Start");
        cut.WaitForAssertion(() => Error(cut).Should().Contain("taken"), PatientWaits.Guard);

        Toolkit.Before = null;
        Press(cut, "Start");

        cut.WaitForAssertion(() => Rows(cut).Should().ContainSingle(), PatientWaits.Guard);
    }

    [Fact]
    public void WithVideosAlone_AJobForPictures_IsSaidToFail()
    {
        foreach (var name in new[] { "a.png", "b.png", "c.png" }) File.Delete(Fixture.PathOf("Robot", "V1", name));
        Fixture.Write(@"Robot\V1\e.mp4");

        Notes(OpenDialog()).Should().Contain("There is only 1 video here, and the job learns from pictures: AI-Toolkit stops without one.");
    }

    [Fact]
    public void AnotherTemplate_BringsItsOwnClass()
    {
        Template(p => (p["train"]!["diff_output_preservation"], p["train"]!["diff_output_preservation_class"]) = (true, "woman"));
        var second = FakeAiToolkit.Config("second");
        (second["config"]!["process"]![0]!["train"]!["diff_output_preservation"], second["config"]!["process"]![0]!["train"]!["diff_output_preservation_class"]) = (true, "dog");
        Toolkit.Jobs.Add(FakeAiToolkit.Job("s", "second", config: second));
        var cut = OpenDialog();
        Do(cut, () => cut.Find(".tr-class").Input("man"));

        Do(cut, () => cut.Find(".tr-like").Change("s"));

        Value(cut, ".tr-class").Should().Be("dog");
    }

    [Fact]
    public void InSfwMode_AJobThatComparesWithAnNsfwVersion_IsNotNamed()
    {
        Hidden("""{"version":1,"trainings":[]}""");
        var config = FakeAiToolkit.Config("words");
        config["config"]!["process"]![0]!["datasets"]!.AsArray().Add(new JsonObject { ["folder_path"] = Fixture.PathOf("Hidden", "V1"), ["is_reg"] = true });
        Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("c", "words", config: config));

        OpenDialog().Markup.Should().NotContain("words");
    }

    // The proposed name of a dataset AI-Toolkit's log cannot write is another one than the dataset's.
    [Fact]
    public void InSfwMode_AJobWithTheProposedNameOfAnNsfwVersion_IsNotNamed()
    {
        Fixture.Picture("a{b}\\V1\\x.png");
        Fixture.Settings("a{b}", """{ "VersionNsfwFlags": { "1": true } }""");
        Mode.Mode = ContentMode.Sfw;
        Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("c", "a(b)_V1"));

        OpenDialog().Markup.Should().NotContain("a(b)");
    }

    // Started from another window, or the file was in use when the step was opened.
    [Fact]
    public void ATrainingThatWasNotedMeanwhile_IsThere_WhenTheUserComesBack()
    {
        var cut = Page();
        Rows(cut).Should().BeEmpty();
        Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("new", "Robot_V1", ToolkitStatus.Queued));
        Started();

        BackInTheWindow(cut);

        cut.WaitForAssertion(() => Rows(cut).Should().Equal("Waits in AI-Toolkit's queue"), PatientWaits.Guard);
    }

    // Once more round 1's own rules, which no test held.
    [Fact]
    public void ATemplateThatIsHiddenMeanwhile_TakesItsStepsAlong()
    {
        Fixture.Picture(@"Hidden\V1\x.png");
        Fixture.Settings("Hidden", """{ "VersionNsfwFlags": { "1": true } }""");
        Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("h", "Hidden_V1", config: FakeAiToolkit.Config("Hidden_V1", steps: 700)));
        var cut = OpenDialog();
        Value(cut, ".tr-like").Should().Be("h");
        Do(cut, () => cut.Find(".tr-steps").Input("55"));

        Do(cut, () => _ = Mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() => Value(cut, ".tr-like").Should().Be("t"), PatientWaits.Guard);
        Value(cut, ".tr-steps").Should().Be("2000");
        cut.Markup.Should().NotContain("Hidden");
    }

    [Fact]
    public void WhenOnlyHiddenJobsAreThere_TheUserIsNotToldThatThereIsNone()
    {
        Fixture.Picture(@"Hidden\V1\x.png");
        Fixture.Settings("Hidden", """{ "VersionNsfwFlags": { "1": true } }""");
        Toolkit.Jobs[0] = FakeAiToolkit.Job("h", "Hidden_V1");
        Mode.Mode = ContentMode.Sfw;

        var cut = OpenDialog();

        Text(cut.Find(".tr-none")).Should().Be("SFW mode hides every job that Studio could copy. Switch to NSFW mode, or make another one in AI-Toolkit.");
    }

    // Turning the queue on starts that one, which sees its mark and is put back, again and again.
    [Fact]
    public void AJobThatWasPutBack_HasToBeStartedInAiToolkitFirst()
    {
        Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("q", "waits", ToolkitStatus.Queued) with { IsPutBack = true });

        Notes(OpenDialog()).Should().Contain("A job was put back when this card's queue was stopped, and AI-Toolkit does not get past it. Start that one in AI-Toolkit first, or this one never begins.");
    }

    [Theory]
    [InlineData(false, "This is a job for videos: AI-Toolkit then leaves pictures out, and a training without a video fails.")]
    [InlineData(true, "This is a job for videos: AI-Toolkit then leaves pictures out.")]
    public void AJobForVideos_IsSaid(bool withVideo, string says)
    {
        if (withVideo) Fixture.Write(@"Robot\V1\e.mp4");
        Template(p => p["datasets"]![0]!["num_frames"] = 41);

        // On GitHub it once had no note at all (2027-01-02), and nobody knows yet what was there instead.
        var cut = OpenDialog();
        Notes(cut).Should().Contain(says, "the window says: {0}", Text(cut.Find(".dlg"))).And.NotContain(n => n.Contains("Only a model for videos"));
    }

    [Fact]
    public void AJobThatMakesNoTestPictures_TakesNoPrompts()
    {
        Template(p => p.AsObject().Remove("sample"));
        var cut = OpenDialog();

        cut.FindAll(".tr-prompts").Should().BeEmpty();
        Text(cut.Find(".tr-no-prompts")).Should().Be("The job does not say how test pictures are made, so none are.");
        Press(cut, "Start");
        cut.WaitForAssertion(() => Kept.Should().ContainSingle(), PatientWaits.Guard);
    }

    // Each text of cards has its own queue there.
    [Theory]
    [InlineData("0,1")]
    [InlineData("1, 0")]
    public void ATrainingThatHoldsTheCardFromAnotherQueue_IsNotWaitedFor(string cards)
    {
        Toolkit.Jobs.Add(FakeAiToolkit.Job("r", "both", ToolkitStatus.Running, card: cards));

        Notes(OpenDialog()).Should().Contain("AI-Toolkit is training on one of the same cards right now, from another queue. This one does not wait for that: both would share the card.");
    }

    [Fact]
    public void WhatTheCardIsDoing_IsSaidBefore()
    {
        TheEngine.Current = EngineStates.Ready(EnginePower.On);
        Toolkit.Jobs.InsertRange(0, [FakeAiToolkit.Job("r", "secret", ToolkitStatus.Running), FakeAiToolkit.Job("q", "next", ToolkitStatus.Queued)]);

        Notes(OpenDialog()).Should().Equal("1 picture has no caption.", "AI-Toolkit is training on this card right now. This one waits until that is done, or marked as stopped there.",
            "The queue of this card is stopped, and 1 job waits in it. It starts too, before this one.", "Studio's engine is stopped first: a training needs the graphics card for itself.");
    }

    [Fact]
    public void WhoWaitsInAQueueThatIsOn_IsCounted()
    {
        Toolkit.CardsOn.Add("0");
        Toolkit.Jobs.InsertRange(0, [FakeAiToolkit.Job("p", "x", ToolkitStatus.Queued), FakeAiToolkit.Job("q", "y", ToolkitStatus.Queued), FakeAiToolkit.Job("z", "z", ToolkitStatus.Queued, card: "1")]);

        Notes(OpenDialog()).Should().Contain("2 jobs wait for this card before it.").And.NotContain(n => n.Contains("stopped"));
    }

    [Fact]
    public void WhatHappensToThePictures_IsSaid()
    {
        Fixture.Write(@"Robot\V1\b.txt", "SKS on a chair");
        Fixture.Picture(@"Robot\V1\d.bmp");
        Fixture.Write(@"Robot\V1\d.txt", "sks sleeps");
        Fixture.Write(@"Robot\V1\e.mp4");
        Fixture.Write(@"Robot\V1\e.txt", "sks runs");

        Notes(OpenDialog()).Should().Equal("1 caption has the trigger word in other letters (“SKS”): AI-Toolkit puts “sks” in front of it as well.",
            "1 BMP or GIF picture becomes a PNG file, because trainers do not read it.", "1 video goes along. Only a model for videos learns from it.");
    }

    [Fact]
    public void WithoutATriggerWord_AndWithoutPrompts_ItIsSaidWhatThatMeans()
    {
        var cut = OpenDialog();
        Do(cut, () => cut.Find(".tr-trigger").Input(" "));
        Do(cut, () => cut.Find(".tr-prompts").Input("  \n"));

        Text(cut.Find(".tr-no-prompts")).Should().Be("No test pictures are made.");
        Press(cut, "Start");
        cut.WaitForAssertion(() => Kept.Should().ContainSingle(), PatientWaits.Guard);
        TrainingTemplate.FactsOf(Toolkit.Jobs[0].Config!).Should().BeEquivalentTo(new TemplateFacts("flux", 2000, "", []));
    }

    // It is asked once more at the click.
    [Fact]
    public void AStartThatFails_KeepsTheDialogAndItsBoxes()
    {
        var cut = OpenDialog();
        Do(cut, () => cut.Find(".tr-name").Input("mine"));
        Writer.Current = EngineStates.Run(1, 3);

        Press(cut, "Start");

        cut.WaitForAssertion(() => Error(cut).Should().StartWith("Studio's engine is writing captions right now"), PatientWaits.Guard);
        (Value(cut, ".tr-name"), Kept.Count, Toolkit.Jobs.Count).Should().Be(("mine", 0, 1));
    }

    [Fact]
    public void AJobThatCouldNotBeStarted_IsInTheList_AndThePageSaysWhy()
    {
        Toolkit.Before = call => { if (call.StartsWith("enqueue")) throw Gone; };
        var cut = OpenDialog();

        Press(cut, "Start");

        cut.WaitForAssertion(() => cut.Find(".ds-problem").TextContent.Should().Contain("is in AI-Toolkit, but Studio could not start it"), PatientWaits.Guard);
        cut.FindAll(".dlg, .toast").Should().BeEmpty();
        cut.WaitForAssertion(() => Rows(cut).Should().Equal("Not started"), PatientWaits.Guard);
    }

    [Fact]
    public void CancelWhileItStarts_LeavesNothing()
    {
        var cut = OpenDialog();
        Toolkit.Before = call => { if (call == "folders") cut.Find(".dlg-cancel").Click(); };

        Press(cut, "Start");

        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().BeEmpty(), PatientWaits.Guard);
        (Kept.Count, Toolkit.Jobs.Count, Directory.Exists(Path.Combine(Toolkit.Folders.Datasets, "Robot_V1"))).Should().Be((0, 1, false));
        cut.FindAll(".toast, .ds-problem").Should().BeEmpty();
    }

    // Other jobs have names of other datasets.
    [Fact]
    public void InSfwMode_JobsOfAnNsfwVersion_AreNotNamed()
    {
        Fixture.Picture(@"Hidden\V1\x.png");
        Fixture.Settings("Hidden", """{ "VersionNsfwFlags": { "1": true } }""");
        TrainingFile.Add(Fixture.PathOf("Hidden", "V1"), new StartedTraining("k", "secret", DateTime.UtcNow, "old", ""));
        Toolkit.Jobs.InsertRange(0, [FakeAiToolkit.Job("k", "secret"), FakeAiToolkit.Job("h", "Hidden_V1"), FakeAiToolkit.Job("i", "hidden_v1_2"), FakeAiToolkit.Job("j", "Hidden_V12")]);
        Mode.Mode = ContentMode.Sfw;
        var cut = OpenDialog();

        cut.FindAll(".tr-like option").Select(Text).Should().Equal("Hidden_V12 · flux · 2,000 steps · 2026-12-30", "old · flux · 2,000 steps · 2026-12-30");
        Text(cut.Find(".tr-hidden")).Should().Be("3 jobs hidden by SFW mode");

        Do(cut, () => _ = Mode.SetModeAsync(ContentMode.Nsfw));
        cut.WaitForAssertion(() => cut.FindAll(".tr-like option").Should().HaveCount(5), PatientWaits.Guard);
    }

    // Review round 1: a job of the user's own that learns from the version's folder itself.
    [Theory]
    [InlineData("", true)]
    [InlineData("sub", true)]
    [InlineData(@"..\V12", false)]
    public void InSfwMode_AJobThatLearnsFromAnNsfwVersionsFolder_IsNotNamed(string below, bool isHidden)
    {
        Fixture.Picture(@"Hidden\V1\x.png");
        Fixture.Settings("Hidden", """{ "VersionNsfwFlags": { "1": true } }""");
        var config = FakeAiToolkit.Config("words");
        config["config"]!["process"]![0]!["datasets"]![0]!["folder_path"] = Path.GetFullPath(Path.Combine(Fixture.PathOf("Hidden", "V1"), below)).Replace('\\', '/').ToUpperInvariant();
        Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("k", "words", config: config));
        Mode.Mode = ContentMode.Sfw;

        var cut = OpenDialog();

        cut.FindAll(".tr-like option").Should().HaveCount(isHidden ? 1 : 2);
    }

    [Fact]
    public void InSfwMode_AJobThatLearnsFromAnExportOfAnNsfwVersion_IsNotNamed()
    {
        Fixture.Picture(@"Hidden\V1\x.png");
        Fixture.Settings("Hidden", """{ "VersionNsfwFlags": { "1": true } }""");
        var config = FakeAiToolkit.Config("words");
        config["config"]!["process"]![0]!["datasets"]![0]!["folder_path"] = @"D:\elsewhere\hidden_v1\";
        Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("k", "words", config: config));
        Mode.Mode = ContentMode.Sfw;

        OpenDialog().FindAll(".tr-like option").Should().ContainSingle();
    }

    private void Hidden(string trainings)
    {
        Fixture.Picture(@"Hidden\V1\x.png");
        Fixture.Settings("Hidden", """{ "VersionNsfwFlags": { "1": true } }""");
        Fixture.Write(@"Hidden\V1\.studio-trainings.json", trainings);
        Mode.Mode = ContentMode.Sfw;
    }

    // Review round 2. "Clone" in AI-Toolkit keeps the pictures and gives the job another name.
    [Fact]
    public void InSfwMode_ACloneOfAnNsfwVersionsTraining_IsNotNamed()
    {
        Hidden("""{"version":1,"trainings":[{"id":"k","name":"my words","started":"2026-12-30T00:00:00Z","template":"old","folder":""}]}""");
        var config = FakeAiToolkit.Config("my words_copy");
        config["config"]!["process"]![0]!["datasets"]![0]!["folder_path"] = @"D:\tk\datasets\my words";
        Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("c", "my words_copy", config: config));

        OpenDialog().Markup.Should().NotContain("my words");
    }

    // Two processes: no template, but it is in the list with its name.
    [Fact]
    public void InSfwMode_AJobOfTwoProcesses_IsJudgedByAllItsPictures()
    {
        Hidden("""{"version":1,"trainings":[]}""");
        var config = FakeAiToolkit.Config("words");
        var second = config["config"]!["process"]![0]!.DeepClone();
        second["datasets"]![0]!["folder_path"] = Fixture.PathOf("Hidden", "V1");
        config["config"]!["process"]!.AsArray().Add(second);
        Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("c", "words", config: config));

        OpenDialog().Markup.Should().NotContain("words");
    }

    // Which jobs are of that version cannot be told: then only those are named that are known to be of another.
    [Theory]
    [InlineData("""{"version":99}""")]
    [InlineData("damaged")]
    public void InSfwMode_WhenAnNsfwVersionsTrainingsCannotBeRead_OnlySafeJobsAreNamed(string file)
    {
        Hidden(file);
        Started("mine", "Robot_V1");
        Toolkit.Jobs.InsertRange(0, [FakeAiToolkit.Job("k", "words"), FakeAiToolkit.Job("mine", "Robot_V1")]);

        var cut = OpenDialog();

        cut.FindAll(".tr-like option").Select(o => o.GetAttribute("value")).Should().Equal("mine");
        Text(cut.Find(".tr-hidden")).Should().Be("2 jobs hidden by SFW mode. What was trained from an NSFW version cannot be read right now, so every job Studio is not sure of is among them.");
    }

    // It was made from a job of a version that is hidden now.
    [Fact]
    public void InSfwMode_TheJobATrainingWasMadeFrom_IsNotNamed()
    {
        Started();
        var cut = Page();
        cut.WaitForAssertion(() => cut.Find(".tr-when").TextContent.Should().EndWith(" · like old"), PatientWaits.Guard);

        Do(cut, () => _ = Mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() => cut.Find(".tr-when").TextContent.Should().NotContain("old"), PatientWaits.Guard);
    }

    // The job is there already when the mode is switched, so it is started all the same.
    [Theory]
    [InlineData(false, "The training was started in AI-Toolkit.")]
    [InlineData(true, "A training is in AI-Toolkit, but not everything went well after that. The Console says what.")]
    public void ATrainingThatStarts_WhileItsVersionIsHidden_IsNotNamed(bool fails, string says)
    {
        Fixture.Settings("Robot", """{ "VersionNsfwFlags": { "1": true } }""");
        var cut = OpenDialog();
        Toolkit.Before = call =>
        {
            if (!call.StartsWith("enqueue")) return;
            _ = Mode.SetModeAsync(ContentMode.Sfw);
            cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().BeEmpty(), PatientWaits.Guard);
            if (fails) throw Gone;
        };

        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Start").Click();

        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Be(says), PatientWaits.Guard);
        cut.Markup.Should().NotContain("Robot_V1");
    }

    // ---------- the trainings ----------

    [Theory]
    [InlineData(ToolkitStatus.Queued, 0, "", "Waits in AI-Toolkit's queue", "Stop…")]
    [InlineData(ToolkitStatus.Running, 0, "Loading model", "Getting ready", "Stop…")]
    [InlineData(ToolkitStatus.Running, 1250, "Training", "Training · 1,250 of 3,000", "Stop…")]
    [InlineData(ToolkitStatus.Stopping, 1250, "", "Stopping", "")]
    [InlineData(ToolkitStatus.Stopped, 1250, "", "Stopped at 1,250 of 3,000", "")]
    [InlineData(ToolkitStatus.Stopped, 0, "", "Not started", "")]
    [InlineData(ToolkitStatus.Completed, 3000, "", "Finished · 3,000 steps", "")]
    [InlineData(ToolkitStatus.Error, 12, "CUDA out of memory", "Failed: CUDA out of memory", "")]
    [InlineData(ToolkitStatus.Unknown, 12, "", "In a state this Studio does not know", "")]
    public void ATraining_IsShownAsItIs(ToolkitStatus status, int step, string info, string state, string button)
    {
        Started();
        Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("new", "Robot_V1", status, config: FakeAiToolkit.Config("Robot_V1", "sks", 3000), step: step, info: info));

        var cut = Page();

        cut.WaitForAssertion(() => Rows(cut).Should().Equal(state), PatientWaits.Guard);
        cut.Find(".tr-row .tr-title").TextContent.Should().Be("Robot_V1");
        cut.FindAll(".tr-row button").Select(Text).Where(t => t is not ("Open folder" or "Add to my LoRAs…" or "Test pictures")).Should().Equal(button.Length > 0 ? [button] : []);
    }

    [Fact]
    public void ATraining_IsLookedAtAgainAndAgain_UntilItIsDone()
    {
        Started();
        void Is(ToolkitStatus status, int step) => Toolkit.Jobs[0] = FakeAiToolkit.Job("new", "Robot_V1", status, config: FakeAiToolkit.Config("Robot_V1", "sks", 3000), step: step);
        Toolkit.Jobs.Insert(0, null!);
        Is(ToolkitStatus.Running, 10);
        var cut = Page();
        cut.WaitForAssertion(() => Rows(cut).Should().Equal("Training · 10 of 3,000"), PatientWaits.Guard);

        Is(ToolkitStatus.Running, 20);
        _clock.Advance(TimeSpan.FromSeconds(5));
        cut.WaitForAssertion(() => Rows(cut).Should().Equal("Training · 20 of 3,000"), PatientWaits.Guard);

        Is(ToolkitStatus.Completed, 3000);
        _clock.Advance(TimeSpan.FromSeconds(5));
        cut.WaitForAssertion(() => Rows(cut).Should().Equal("Finished · 3,000 steps"), PatientWaits.Guard);

        var asked = Toolkit.Calls.Count;
        for (var i = 0; i < 5; i++) _clock.Advance(TimeSpan.FromSeconds(5));
        Do(cut, () => { });
        Toolkit.Calls.Should().HaveCount(asked);
    }

    // The footer says it on every other page, and has nothing more to say once it was read here (#151).
    [Theory]
    [InlineData(ToolkitStatus.Completed, "Finished")]
    [InlineData(ToolkitStatus.Error, "Failed")]
    public void AnEndThatIsShown_IsSeen_WhoeverHearsOfItFirst(ToolkitStatus status, string state)
    {
        Started();
        Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("new", "Robot_V1", ToolkitStatus.Running, step: 0));
        var ended = new WatchState([], [new Watched(Folder, Kept.Single(), null), new Watched(@"X:\other", Kept.Single() with { Id = "other" }, null)], false);
        Watch.Set(ended);
        var cut = Page();
        cut.WaitForAssertion(() => Rows(cut).Should().Equal("Getting ready"), PatientWaits.Guard);
        Watch.Calls.Should().NotContain(c => c.StartsWith("seen"), "the page does not show the end yet");

        Toolkit.Jobs[0] = Toolkit.Jobs[0] with { Status = status };
        cut.InvokeAsync(() => _clock.Advance(TimeSpan.FromSeconds(5)));

        cut.WaitForAssertion(() => Rows(cut).Should().Equal(state), PatientWaits.Guard);
        Do(cut, () => Watch.Calls.Count(c => c == "seen " + Folder).Should().Be(1));
        Do(cut, () => Watch.Set(ended));
        Do(cut, () => Watch.Calls.Count(c => c == "seen " + Folder).Should().Be(2));
        Watch.Calls.Should().NotContain(@"seen X:\other");
    }

    // More steps were given to it in AI-Toolkit, or it was started before Studio was.
    [Fact]
    public void WhatIsNotOver_IsFollowedByTheFooter()
    {
        foreach (var id in new[] { "waits", "runs", "stopped", "done", "gone" }) Started(id, id);
        Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("waits", "waits", ToolkitStatus.Queued));
        Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("runs", "runs", ToolkitStatus.Running));
        Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("stopped", "stopped", ToolkitStatus.Stopped));
        Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("done", "done"));

        var cut = Page();

        cut.WaitForAssertion(() => Rows(cut).Should().HaveCount(5).And.NotContain("Not known right now"), PatientWaits.Guard);
        Watch.Calls.Distinct().Should().BeEquivalentTo("tell waits Queued", "tell runs Running", "tell stopped Stopped", "tell done Completed", "tell gone gone");
    }

    private (TrainingWatch Watch, IRenderedComponent<IComponent> Cut) WithTheRealWatch()
    {
        TrainingWatch? watch = null;
        WatchInstead = sp => watch = new TrainingWatch(sp.GetRequiredService<ITrainings>(), sp.GetRequiredService<IDatasetList>(), _clock, DialogLog.For<TrainingWatch>());
        Started();
        Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("new", "Robot_V1", ToolkitStatus.Running, step: 100));
        var cut = Page();
        cut.WaitForAssertion(() => Rows(cut).Should().Equal("Training · 100 of 2,000"), PatientWaits.Guard);
        return (watch!, cut);
    }

    // The two told each other what each knew, and asked AI-Toolkit again each time, some 60 times a second.
    [Fact]
    public async Task AnEndTheFooterHearsOfFirst_IsShownHere_AndNobodyIsAskedForIt()
    {
        var (watch, cut) = WithTheRealWatch();
        await Wait.Until(() => watch.Current.Open is [{ Job: not null }], "the footer to follow it");
        await watch.Settled;
        var asked = Toolkit.Calls.Count;
        Toolkit.Jobs[0] = Toolkit.Jobs[0] with { Status = ToolkitStatus.Completed, Step = 2000 };

        watch.LookAgain();

        cut.WaitForAssertion(() => Rows(cut).Should().Equal("Finished · 2,000 steps"), PatientWaits.Guard);
        await Wait.Until(() => watch.Current.Ended.Count == 0, "the end to be seen");
        await watch.Settled;
        Toolkit.Calls.Count.Should().BeLessThan(asked + 5);
        DialogLog.Messages.Count(m => m == "A training has finished").Should().Be(1);
        Kept.Single().EndWasSeen.Should().BeTrue();
        watch.Dispose();
    }

    // The footer beside it said "step 100" for up to 15 seconds more, and then "finished" on the next page.
    [Fact]
    public async Task AnEndThatIsShownHereFirst_IsNotSaidByTheFooterLater()
    {
        var (watch, cut) = WithTheRealWatch();
        await Wait.Until(() => watch.Current.Open is [{ Job: not null }], "the footer to follow it");
        Toolkit.Jobs[0] = Toolkit.Jobs[0] with { Status = ToolkitStatus.Completed, Step = 2000 };

        _clock.Advance(TimeSpan.FromSeconds(5));

        cut.WaitForAssertion(() => Rows(cut).Should().Equal("Finished · 2,000 steps"), PatientWaits.Guard);
        await Wait.Until(() => watch.Current is { Open: [], Ended: [] }, "the footer to have nothing to say");
        Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo("datasets/Robot?v=1&step=images"));
        _clock.Advance(TimeSpan.FromSeconds(15));
        await watch.Settled;
        watch.Current.Ended.Should().BeEmpty();
        watch.Dispose();
    }

    // The footer says "finished", and he has given it more steps before the click.
    [Fact]
    public async Task AFinishedOneThatGoesOn_IsAskedForWhenTheStepOpens()
    {
        var (watch, cut) = WithTheRealWatch();
        await Wait.Until(() => watch.Current.Open is [{ Job: not null }], "the footer to follow it");
        Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo("datasets/Robot?v=1&step=images"));
        Toolkit.Jobs[0] = Toolkit.Jobs[0] with { Status = ToolkitStatus.Completed, Step = 2000 };
        watch.LookAgain();
        await Wait.Until(() => watch.Current.Ended.Count == 1, "the end");
        Toolkit.Jobs[0] = Toolkit.Jobs[0] with { Status = ToolkitStatus.Running, Step = 2100 };

        Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo("datasets/Robot?v=1&step=train"));

        cut.WaitForAssertion(() => Rows(cut).Should().ContainSingle().Which.Should().StartWith("Training · 2,100"), PatientWaits.Guard);
        await Wait.Until(() => watch.Current.Open.Count == 1, "the footer to follow it again");
        watch.Dispose();
    }

    // Or the footer would forget every training as soon as AI-Toolkit is turned off with this step open.
    [Fact]
    public void WhenAiToolkitDoesNotAnswer_NothingIsTold()
    {
        Started();
        Toolkit.Before = _ => throw Gone;

        var cut = Page();

        cut.WaitForAssertion(() => cut.FindAll(".tr-problem").Should().NotBeEmpty(), PatientWaits.Guard);
        Do(cut, () => Watch.Calls.Should().NotContain(c => c.StartsWith("tell")));
    }

    // It was taken off the list, or its notes are damaged: nothing here can show it. While the file is in use nobody can say that.
    [Theory]
    [InlineData("""{ "version": 1, "trainings": [] }""", false, true)]
    [InlineData("damaged", false, true)]
    [InlineData("""{ "version": 1, "trainings": [] }""", true, false)]
    public void AnEndThisListDoesNotHave_IsTakenFromTheFooter_WhenTheListIsKnown(string notes, bool isInUse, bool isSeen)
    {
        Watch.Set(new WatchState([], [new Watched(Folder, new StartedTraining("x", "Robot_V1", DateTime.UtcNow, "old", ""), FakeAiToolkit.Job("x", "Robot_V1"))], false));
        var file = Path.Combine(Folder, TrainingFile.FileName);
        File.WriteAllText(file, notes);
        using var held = isInUse ? new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None) : null;

        var cut = Page();

        cut.WaitForAssertion(() => cut.FindAll(".tr-problem").Should().HaveCount(isInUse || notes == "damaged" ? 1 : 0), PatientWaits.Guard);
        cut.WaitForAssertion(() => Watch.Calls.Contains("seen " + Folder).Should().Be(isSeen), PatientWaits.Guard);
    }

    // The morning after: Studio knows how it ended, and AI-Toolkit is off by now.
    [Fact]
    public void AnEndTheFooterKnows_IsShown_WhenAiToolkitIsGone()
    {
        Started();
        Toolkit.Before = _ => throw Gone;
        Watch.Set(new WatchState([], [new Watched(Folder, Kept.Single(), FakeAiToolkit.Job("new", "Robot_V1", ToolkitStatus.Error, step: 700, info: "out of memory"))], false));

        var cut = Page();

        cut.WaitForAssertion(() => Rows(cut).Should().ContainSingle().Which.Should().Be("Failed: out of memory"), PatientWaits.Guard);
        cut.WaitForAssertion(() => cut.Find(".tr-problem").TextContent.Should().Contain("This is how it was when Studio last asked."), PatientWaits.Guard);
        Do(cut, () => Watch.Calls.Should().Contain("seen " + Folder));
    }

    // AI-Toolkit goes on with a finished one when it gets more steps.
    [Fact]
    public void AFinishedTraining_IsLookedAtAgain_WhenTheUserComesBack()
    {
        Started();
        Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("new", "Robot_V1", ToolkitStatus.Completed, step: 2000));
        var cut = Page();
        cut.WaitForAssertion(() => Rows(cut).Should().Equal("Finished · 2,000 steps"), PatientWaits.Guard);

        Toolkit.Jobs[0] = Toolkit.Jobs[0] with { Status = ToolkitStatus.Running, Step = 2100 };
        BackInTheWindow(cut);

        cut.WaitForAssertion(() => Rows(cut).Should().Equal("Training · 2,100 of 2,000"), PatientWaits.Guard);
    }

    [Fact]
    public void NobodyIsAsked_WhenThereIsNoTraining_OrTheStepIsLeft()
    {
        var cut = Page();
        _clock.Advance(TimeSpan.FromSeconds(30));
        Toolkit.Calls.Should().BeEmpty();
        cut.FindAll(".tr-list").Should().BeEmpty();
        cut.FindAll("[data-train='runs']").Should().BeEmpty("no run of the old app is here, and \"0 runs\" beside a training would be wrong");

        Started();
        Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("new", "Robot_V1", ToolkitStatus.Running));
        Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo("datasets/Robot?v=1&step=images"));
        Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo(Address));
        cut.WaitForAssertion(() => Rows(cut).Should().ContainSingle().Which.Should().Be("Getting ready"), PatientWaits.Guard);

        Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo("datasets/Robot?v=1&step=images"));
        var asked = Toolkit.Calls.Count;
        _clock.Advance(TimeSpan.FromSeconds(30));
        Toolkit.Calls.Should().HaveCount(asked);
    }

    [Fact]
    public void WhenAiToolkitIsGone_TheLastKnownStays_AndItIsSaidOnce()
    {
        Started("one", "Robot_V1");
        Started("new", "Robot_V1_2");
        Toolkit.Jobs.InsertRange(0, [FakeAiToolkit.Job("new", "Robot_V1_2", ToolkitStatus.Running), FakeAiToolkit.Job("one", "Robot_V1", ToolkitStatus.Stopped)]);
        var cut = Page();
        cut.WaitForAssertion(() => Rows(cut).Should().Equal("Getting ready", "Not started"), PatientWaits.Guard);

        Toolkit.Before = _ => throw Gone;
        _clock.Advance(TimeSpan.FromSeconds(5));

        cut.WaitForAssertion(() => cut.FindAll(".tr-problem").Select(Text).Should().Equal("AI-Toolkit is not running. This is how it was when Studio last asked."), PatientWaits.Guard);
        Rows(cut).Should().Equal("Getting ready", "Not started");

        Toolkit.Before = null;
        _clock.Advance(TimeSpan.FromSeconds(5));
        cut.WaitForAssertion(() => cut.FindAll(".tr-problem").Should().BeEmpty(), PatientWaits.Guard);
    }

    // Review round 2: nothing is open, so nobody would ask again until the user goes away and comes back once more.
    [Fact]
    public void WhenAllAreFinished_ALookThatFailed_IsMadeAgain()
    {
        Started();
        Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("new", "Robot_V1", ToolkitStatus.Completed, step: 2000));
        var cut = Page();
        cut.WaitForAssertion(() => Rows(cut).Should().Equal("Finished · 2,000 steps"), PatientWaits.Guard);
        Toolkit.Before = _ => throw Gone;
        BackInTheWindow(cut);
        cut.WaitForAssertion(() => cut.FindAll(".tr-problem").Should().ContainSingle(), PatientWaits.Guard);

        Toolkit.Before = null;
        _clock.Advance(TimeSpan.FromSeconds(5));
        cut.WaitForAssertion(() => cut.FindAll(".tr-problem").Should().BeEmpty(), PatientWaits.Guard);

        // And then no more: it is finished.
        var asked = Toolkit.Calls.Count;
        _clock.Advance(TimeSpan.FromSeconds(30));
        Do(cut, () => { });
        Toolkit.Calls.Should().HaveCount(asked);
    }

    [Fact]
    public void WhenTheLastOneIsRemoved_NothingIsSaidOfAiToolkitAnyMore()
    {
        Started();
        var cut = Page();
        cut.WaitForAssertion(() => Rows(cut).Should().Equal("Not in AI-Toolkit any more"), PatientWaits.Guard);
        Toolkit.Before = _ => throw Gone;
        BackInTheWindow(cut);
        cut.WaitForAssertion(() => cut.FindAll(".tr-problem").Should().ContainSingle(), PatientWaits.Guard);

        Press(cut, "Remove from this list");

        cut.WaitForAssertion(() => cut.FindAll(".tr-row, .tr-problem").Should().BeEmpty(), PatientWaits.Guard);
    }

    [Fact]
    public void WhenAiToolkitWasNeverReached_NothingIsClaimed()
    {
        Started();
        Toolkit.Before = _ => throw Gone;

        var cut = Page();

        cut.WaitForAssertion(() => cut.FindAll(".tr-problem").Select(Text).Should().Equal("AI-Toolkit is not running."), PatientWaits.Guard);
        Rows(cut).Should().Equal("Not known right now");
        cut.FindAll(".tr-row button").Select(Text).Should().Equal("Add to my LoRAs…", "Test pictures", "Open folder");
    }

    [Fact]
    public void Stop_AsksFirst_AndWhatWasSavedStays()
    {
        Started();
        Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("new", "Robot_V1", ToolkitStatus.Running, step: 5));
        var cut = Page();
        cut.WaitForAssertion(() => cut.FindAll(".tr-row").Should().ContainSingle(), PatientWaits.Guard);
        cut.WaitForAssertion(() => Rows(cut).Single().Should().StartWith("Training"), PatientWaits.Guard);

        Press(cut, "Stop…");
        cut.Find(".dlg-body").TextContent.Should().Contain("What it has saved until now stays");
        Toolkit.Calls.Should().NotContain("stop new");
        Do(cut, () => Go(cut).Click());

        cut.WaitForAssertion(() => Rows(cut).Should().Equal("Stopping"), PatientWaits.Guard);
        cut.FindAll(".dlg").Should().BeEmpty();
        Toolkit.Calls.Should().ContainSingle(c => c == "stop new");
    }

    [Fact]
    public void AStopThatFails_SaysWhy()
    {
        Started();
        Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("new", "Robot_V1", ToolkitStatus.Queued));
        var cut = Page();
        cut.WaitForAssertion(() => Rows(cut).Single().Should().StartWith("Waits"), PatientWaits.Guard);
        Press(cut, "Stop…");
        cut.Find(".dlg-body").TextContent.Should().Contain("It has not begun");
        Toolkit.Before = call => { if (call.StartsWith("take out")) throw new ToolkitException(ToolkitProblem.Refused, "AI-Toolkit refused: it answered with the error 500."); };

        Do(cut, () => Go(cut).Click());

        cut.WaitForAssertion(() => cut.FindAll(".tr-problem").Select(Text).Should().Equal("It could not be stopped. AI-Toolkit refused: it answered with the error 500."), PatientWaits.Guard);
    }

    [Fact]
    public void ATrainingThatIsGoneFromAiToolkit_CanBeForgotten()
    {
        Started();
        var cut = Page();
        cut.WaitForAssertion(() => Rows(cut).Should().Equal("Not in AI-Toolkit any more"), PatientWaits.Guard);

        Press(cut, "Remove from this list");

        cut.WaitForAssertion(() => cut.FindAll(".tr-list").Should().BeEmpty(), PatientWaits.Guard);
        Kept.Should().BeEmpty();
    }

    // Explorer opens some other folder for one that is not there.
    [Fact]
    public void OpenFolder_OpensOnlyWhatIsThere()
    {
        Started();
        Toolkit.Jobs.Insert(0, FakeAiToolkit.Job("new", "Robot_V1", ToolkitStatus.Queued));
        var cut = Page();
        cut.WaitForAssertion(() => Rows(cut).Should().ContainSingle(), PatientWaits.Guard);

        Press(cut, "Open folder");
        cut.WaitForAssertion(() => cut.FindAll(".tr-problem").Select(Text).Should().Equal("There is no folder of it: AI-Toolkit has saved nothing yet, or it was deleted."), PatientWaits.Guard);
        Shell.OpenedFolders.Should().BeEmpty();

        var folder = Directory.CreateDirectory(Path.Combine(Toolkit.Folders.Output, "Robot_V1")).FullName;
        Press(cut, "Open folder");
        cut.WaitForAssertion(() => Shell.OpenedFolders.Should().Equal(folder), PatientWaits.Guard);
        cut.FindAll(".tr-problem").Should().BeEmpty();
    }

    [Fact]
    public void AFileThatCannotBeUsed_IsSaid()
    {
        File.WriteAllText(Path.Combine(Folder, TrainingFile.FileName), "{ broken");

        var cut = Page();

        cut.WaitForAssertion(() => Text(cut.Find(".tr-problem")).Should().Contain("is damaged"), PatientWaits.Guard);
    }

    // Both windows hear keys: Esc must close the upper one alone (#201).
    [Fact]
    public void TheHelpWithTheTriggerWord_LiesOverTheWindow()
    {
        var cut = OpenDialog();

        Press(cut, "Do I need one?");
        cut.FindAll(".dlg").Should().HaveCount(2);
        cut.FindAll(".dlg .dlg").Should().BeEmpty("the keys of the inner one would reach both");
        Do(cut, () => cut.FindAll(".dlg")[1].KeyDown("Escape"));
        cut.FindAll(".dlg").Should().ContainSingle();

        Press(cut, "Do I need one?");
        Do(cut, () => cut.Find(".tw-word").Input("lenavaro"));
        Do(cut, () => cut.FindAll(".dlg-go")[^1].Click());

        cut.FindAll(".dlg").Should().ContainSingle();
        cut.Find(".tr-trigger").GetAttribute("value").Should().Be("lenavaro");
    }

    // The help opens as it was left, and speaks of what this LoRA learns (#201).
    [Fact]
    public void TheHelp_KnowsThatThereIsNoWord_AndWhatTheLoraLearns()
    {
        CheckFile.Change(Folder, r => r with { Settings = r.Settings with { Kind = LoraKind.Concept, Trigger = "" } });
        var cut = OpenDialog();

        Do(cut, () => cut.Find(".tw-link").Click());
        cut.Find(".tw-three").TextContent.Should().Contain("It may turn up in pictures that do not ask for it.", "it is a concept");
        cut.Find(".tw-opt input[value=None]").HasAttribute("checked").Should().BeTrue("the check knows it");
        Do(cut, () => cut.Find(".tw-opt input[value=None]").Change("None"));
        Do(cut, () => cut.FindAll(".dlg-go")[^1].Click());
        Do(cut, () => cut.Find(".tw-link").Click());

        cut.Find(".tw-opt input[value=None]").HasAttribute("checked").Should().BeTrue();
    }
}
