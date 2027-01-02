using AngleSharp.Dom;
using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Electron.Services.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Engine;
using DiffusionNexus.Studio.Engine.Captions;
using DiffusionNexus.Studio.Engine.Running;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Datasets;

/// <summary>The Check step of a dataset (#139), on real files, with a check the test plays.</summary>
public class CheckStepTests : DatasetPagesContext
{
    private const string Address = "datasets/Robot?v=1&step=check";

    private readonly ManualClock _clock = new(DateTimeOffset.UtcNow);

    protected override TimeProvider Clock => _clock;

    public CheckStepTests()
    {
        for (var i = 0; i < 12; i++)
        {
            Fixture.Picture($@"Robot\V1\{Name(i)}");
            Fixture.Write($@"Robot\V1\{Path.ChangeExtension(Name(i), ".txt")}", $"sks, robot number {i}");
        }
    }

    private static string Name(int i) => $"{i:00}.png";

    private string Folder => Fixture.PathOf("Robot", "V1");

    private CheckRecord Kept => CheckFile.Read(Folder).Record;

    private IRenderedComponent<IComponent> Page(string address = Address)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(address);
        var cut = RenderWithHeader<PageForAddress>();
        cut.WaitForAssertion(() => cut.FindAll(".ds-stage").Should().NotBeEmpty(), PatientWaits.Guard);
        return cut;
    }

    private void GoTo(IRenderedComponent<IComponent> cut, string address) => Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo(address));

    /// <summary>What a check of these files leaves: good pictures, but for what the test says.</summary>
    private CheckRecord Result(Func<string, PictureMeasure, PictureMeasure?>? measure = null, SamePair[]? pairs = null, CheckSettings? settings = null)
    {
        var pictures = Fixture.Content("Robot", 1).Items.Where(i => !i.Media.IsVideo)
            .Select(i => (i.Media.Name, Good: new PictureMeasure(i.Media.Length, i.Media.LastWriteUtc, MeasureState.Measured, 1024, 1024, 1, 1, null, 0, 0, false)))
            .Select(p => (p.Name, Measure: measure is null ? p.Good : measure(p.Name, p.Good))).Where(p => p.Measure is not null);
        return CheckRecord.Empty with
        {
            Settings = settings ?? CheckSettings.Default with { Trigger = "sks" }, Pictures = pictures.ToDictionary(p => p.Name, p => p.Measure!, StringComparer.OrdinalIgnoreCase),
            Pairs = pairs ?? [], IsComplete = true, History = [new CheckedOnce(DateTime.UtcNow, 100, 0, 0, 0)]
        };
    }

    private void WasChecked(Func<string, PictureMeasure, PictureMeasure?>? measure = null, SamePair[]? pairs = null, CheckSettings? settings = null)
    {
        var record = Result(measure, pairs, settings);
        CheckFile.Change(Folder, _ => record);
    }

    private static PictureMeasure? Small(string name, PictureMeasure good) => name == "03.png" ? good with { Width = 300, Height = 300 } : good;

    private static string Verdict(IRenderedComponent<IComponent> cut) => cut.Find(".ck-verdict h2").TextContent.Trim();

    private static string Rating(IRenderedComponent<IComponent> cut) => cut.Find(".ck-word").TextContent.Trim();

    private static IReadOnlyList<IElement> Rows(IRenderedComponent<IComponent> cut) => cut.FindAll(".ck-row");

    private static string Titles(IElement row) => string.Join(" / ", row.QuerySelectorAll(".ck-finding b").Select(b => b.TextContent.Trim()));

    private static string State(IElement row) => row.QuerySelector(".ck-state")?.TextContent.Trim() ?? "";

    private static string Filters(IRenderedComponent<IComponent> cut) => string.Join(", ", cut.FindAll(".ck-filters button").Select(b => b.TextContent.Trim()));

    /// <summary>A click some time after the one before: two at once are one that was meant.</summary>
    private void Press(IRenderedComponent<IComponent> cut, string text, int row = -1)
    {
        _clock.Advance(TimeSpan.FromSeconds(1));
        Do(cut, () => (row < 0 ? cut.FindAll("button") : Rows(cut)[row].QuerySelectorAll("button")).Single(b => b.TextContent.Trim() == text).Click());
    }

    /// <summary>"Check", until it runs: the page asks the disk for the tagger first.</summary>
    private void Begin(IRenderedComponent<IComponent> cut)
    {
        var before = Checks.Started.Count;
        _clock.Advance(TimeSpan.FromSeconds(1));
        Do(cut, () => cut.Find(".ck-top .go").Click());
        cut.WaitForAssertion(() => Checks.Started.Should().HaveCount(before + 1), PatientWaits.Guard);
    }

    private void Pick(IRenderedComponent<IComponent> cut, string filter) => Do(cut, () => cut.FindAll(".ck-filters button").Single(b => b.TextContent.Trim().StartsWith(filter)).Click());

    private void Wait(IRenderedComponent<IComponent> cut, Action assertion) => cut.WaitForAssertion(() =>
    {
        // What the check tells is drawn by a timer.
        _clock.Advance(TimeSpan.FromSeconds(1));
        assertion();
    }, PatientWaits.Guard);

    // ---------- the check ----------

    [Fact]
    public void NeverChecked_AsksForACheck_AndStartsNone()
    {
        var cut = Page();

        Rating(cut).Should().Be("Not checked yet");
        cut.FindAll(".ck-filters, .ck-row").Should().BeEmpty();
        Checks.Started.Should().BeEmpty();
        cut.FindAll(".side").Should().BeEmpty();

        Begin(cut);

        Wait(cut, () => cut.Find(".ck-run").TextContent.Should().Contain("Looking at the pictures, 0 of 12"));
        Checks.Started.Should().Equal((Folder, LoraKind.Character));
        cut.FindAll("button").Should().Contain(b => b.TextContent.Trim() == "Stop");
    }

    [Fact]
    public void ACheckThatEnds_ShowsWhatItFound_Everywhere()
    {
        var cut = Page();
        Begin(cut);
        Checks.Current = Checks.Current! with { Phase = CheckPhase.Comparing, Done = 4 };
        Wait(cut, () => cut.Find(".ck-run").TextContent.Should().Contain("Comparing them with each other, 4 of 12"));
        Press(cut, "Stop");
        Checks.Stops.Should().Be(1);

        WasChecked(Small);
        Checks.End(Kept);

        Wait(cut, () => (Verdict(cut), Rating(cut)).Should().Be(("Look at this picture first", "Fair")));
        cut.Find(".ck-verdict p").TextContent.Should().StartWith("11 of 12 pictures are in order · checked today at ");
        Rows(cut).Select(Titles).Should().Equal("The picture is small for this model");
        cut.FindAll("button").Should().Contain(b => b.TextContent.Trim() == "Check again");
        cut.Find(".ck-left").TextContent.Should().Contain("12 captions were not compared with their pictures.");

        GoTo(cut, "datasets/Robot?v=1&step=train");
        cut.WaitForAssertion(() => cut.Find("[data-train='check']").TextContent.Should().Contain("Fair").And.Contain("Held back by: picture quality."));
        cut.Find("[data-train='check'] a").GetAttribute("href").Should().Be(Address);
    }

    [Fact]
    public void TheTrainStep_SaysThatNothingWasChecked_AndExportsAllTheSame()
    {
        var cut = Page("datasets/Robot?v=1&step=train");

        cut.Find("[data-train='check']").TextContent.Should().Contain("Not checked yet");
        cut.Find(".train-export").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void ACheckOfAnotherDataset_IsSaid_AndHoldsTheButton()
    {
        Checks.Current = new CheckRun(4, Fixture.PathOf("Else", "V1"), CheckPhase.Looking, 12, 37, CheckEnd.None, null, null);

        var cut = Page();

        cut.Find(".ck-run").TextContent.Should().Contain("Another dataset is being checked, 12 of 37").And.NotContain("Else");
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Check").HasAttribute("disabled").Should().BeTrue();
        cut.FindAll("button").Should().NotContain(b => b.TextContent.Trim() == "Stop");
    }

    [Fact]
    public void AFailedCheck_AndOneThatCouldNotBeSaved_AreSaid()
    {
        var cut = Page();
        Begin(cut);
        Checks.End(null, CheckEnd.Failed, "The check ended: no memory.");
        Wait(cut, () => cut.Find(".ck-problem").TextContent.Should().Contain("The check ended: no memory."));
        Rating(cut).Should().Be("Not checked yet");

        // The folder cannot be written: what was found shows all the same.
        Begin(cut);
        Checks.End(Result(Small), problem: "The check could not be saved: the disk is full.");
        Wait(cut, () => (Verdict(cut), cut.Find(".ck-problem").TextContent.Trim()).Should().Be(("Look at this picture first", "The check could not be saved: the disk is full.")));
    }

    // A caption that is surely a fault.
    private const string Refusal = "I'm sorry, I can't help with that.";

    // Leaving the box and "Check" are one click: a check before the save would be one of the old text.
    [Fact]
    public void ACheck_WaitsForTheCaptionThatIsBeingSaved()
    {
        File.WriteAllText(Path.Combine(Folder, "00.txt"), Refusal);
        WasChecked();
        var cut = Page();

        Do(cut, () => Rows(cut)[0].QuerySelector("textarea")!.Change("sks, a robot"));
        Press(cut, "Check again");

        cut.WaitForAssertion(() => Checks.Started.Should().ContainSingle(), PatientWaits.Guard);
        File.ReadAllText(Path.Combine(Folder, "00.txt")).Should().Be("sks, a robot");
    }

    // ---------- the settings ----------

    [Fact]
    public void TheSettings_CountAtOnce_AndAreKept()
    {
        Settings.Settings = Fixture.StudioSettings("Characters", "Art styles");
        Fixture.Settings("Robot", """{ "CategoryOrder": 1 }""");
        WasChecked();
        File.WriteAllText(Path.Combine(Folder, "05.txt"), "a robot");
        var cut = Page();
        Chosen(cut, ".ck-kind").Should().Be("a style", "the category says so");
        Filters(cut).Should().Contain("Notes 1", "1 caption does not hold “sks”");

        Do(cut, () => cut.Find(".ck-kind").Change("Character"));
        Chosen(cut, ".ck-kind").Should().Be("a character");
        Do(cut, () => cut.Find(".ck-model").Change("Sd15"));
        Do(cut, () => cut.Find(".ck-trigger").Change("  robot "));

        cut.WaitForAssertion(() => Kept.Settings.Should().Be(new CheckSettings(LoraKind.Character, TrainingModel.Sd15, "robot")), PatientWaits.Guard);
        Filters(cut).Should().Contain("Notes 0");
        Checks.Started.Should().BeEmpty();
    }

    private static string Chosen(IRenderedComponent<IComponent> cut, string select)
    {
        var element = cut.Find(select);
        return element.QuerySelectorAll("option").Single(o => o.GetAttribute("value") == element.GetAttribute("value")).TextContent.Trim();
    }

    [Theory]
    [InlineData("Use it", "sks", "1 caption does not hold “sks”")]
    [InlineData("There is none", "", null)]
    public void AProposedTriggerWord_CountsOnlyWhenTheUserSaysSo(string answer, string trigger, string? said)
    {
        WasChecked(settings: CheckSettings.Default);
        File.WriteAllText(Path.Combine(Folder, "05.txt"), "a robot");
        var cut = Page();
        Verdict(cut).Should().Be("Ready, as far as it was checked");
        cut.Find(".ck-propose").TextContent.Should().Contain("“sks”");

        Press(cut, answer);

        // The training adds it by itself (#201).
        Verdict(cut).Should().Be("Ready, as far as it was checked");
        Pick(cut, "Notes");
        if (said is null) Rows(cut).Should().BeEmpty();
        else Rows(cut).Should().ContainSingle().Which.TextContent.Should().Contain(said).And.Contain("AI-Toolkit puts the trigger word in front by itself");
        cut.FindAll(".ck-propose").Should().BeEmpty();
        cut.WaitForAssertion(() => Kept.Settings.Trigger.Should().Be(trigger), PatientWaits.Guard);
    }

    [Fact]
    public void SettingsThatCannotBeSaved_CountOnThePage()
    {
        var newer = """{ "version": 99 }""";
        Fixture.Write($@"Robot\V1\{CheckFile.FileName}", newer);
        var cut = Page();
        cut.Find(".ck-problem").TextContent.Should().Contain("a newer Studio");

        Begin(cut);
        Checks.End(Result(settings: CheckSettings.Default), problem: "It was saved by a newer Studio.");
        Wait(cut, () => Verdict(cut).Should().Be("Ready, as far as it was checked"));
        Do(cut, () => cut.Find(".ck-trigger").Change("zzz"));

        Filters(cut).Should().Contain("Notes 1");
        Pick(cut, "Notes");
        Rows(cut).Should().ContainSingle().Which.TextContent.Should().Contain("12 captions do not hold “zzz”");
        cut.WaitForAssertion(() => cut.Find(".ck-problem").TextContent.Should().Contain("a newer Studio"), PatientWaits.Guard);
        File.ReadAllText(Path.Combine(Folder, CheckFile.FileName)).Should().Be(newer);
    }

    // A virus scanner or a backup holds the file for a moment: what the user has said is not to be taken for never said.
    [Fact]
    public void AFileInUse_IsNoFileThatIsEmpty()
    {
        WasChecked(Small, settings: new CheckSettings(LoraKind.Character, TrainingModel.Sdxl, "sks"));
        var cut = Page();
        Press(cut, "It's fine", row: 0);
        cut.WaitForAssertion(() => Kept.Fine.Should().ContainSingle(), PatientWaits.Guard);

        using (File.Open(Path.Combine(Folder, CheckFile.FileName), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Do(cut, () => Services.GetRequiredService<DiffusionNexus.Studio.Electron.Services.WindowFocus>().RaiseReturned());
            cut.WaitForAssertion(() => cut.Find(".ck-problem").TextContent.Should().Contain("cannot be read"), PatientWaits.Guard);
            (Verdict(cut), Rating(cut)).Should().Be(("Ready, as far as it was checked", "Not rated yet"));
        }

        Do(cut, () => cut.Find(".ck-model").Change("Sd15"));

        cut.WaitForAssertion(() => Kept.Settings.Should().Be(new CheckSettings(LoraKind.Character, TrainingModel.Sd15, "sks")), PatientWaits.Guard);
        Kept.Fine.Should().ContainSingle();

        // The file is there a moment before the page knows it.
        cut.WaitForAssertion(() => cut.FindAll(".ck-problem").Should().BeEmpty(), PatientWaits.Guard);
    }

    [Fact]
    public void AFileInUse_AtTheFirstLook_KeepsAllButWhatTheUserChanges()
    {
        WasChecked(Small, settings: new CheckSettings(LoraKind.Style, TrainingModel.Sdxl, "sks"));
        CheckFile.Change(Folder, r => r with { Fine = new HashSet<string> { "0123456789abcdef" } });
        IRenderedComponent<IComponent> cut;
        using (File.Open(Path.Combine(Folder, CheckFile.FileName), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            cut = Page();
            cut.WaitForAssertion(() => cut.Find(".ck-problem").TextContent.Should().Contain("cannot be read"), PatientWaits.Guard);
        }

        Do(cut, () => cut.Find(".ck-trigger").Change("zzz"));

        cut.WaitForAssertion(() => Kept.Settings.Should().Be(new CheckSettings(LoraKind.Style, TrainingModel.Sdxl, "zzz")), PatientWaits.Guard);
        Kept.Fine.Should().Equal("0123456789abcdef");
        Kept.Pictures.Should().HaveCount(12);
        cut.WaitForAssertion(() => Verdict(cut).Should().NotBe("Not checked yet"), PatientWaits.Guard);
    }

    // The answer was clicked while another program held the file. Nothing else is clicked: it has to get there by itself.
    [Fact]
    public void AnAnswerThatCouldNotBeSaved_IsSavedWithTheNextLook()
    {
        WasChecked(Small);
        var cut = Page();
        using (File.Open(Path.Combine(Folder, CheckFile.FileName), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Press(cut, "It's fine", row: 0);
            cut.WaitForAssertion(() => cut.Find(".ck-problem").TextContent.Should().StartWith("What you changed here is not saved yet."), PatientWaits.Guard);
        }

        Do(cut, () => Services.GetRequiredService<DiffusionNexus.Studio.Electron.Services.WindowFocus>().RaiseReturned());

        cut.WaitForAssertion(() => Kept.Fine.Should().ContainSingle(), PatientWaits.Guard);
        cut.WaitForAssertion(() => cut.FindAll(".ck-problem").Should().BeEmpty(), PatientWaits.Guard);
    }

    [Fact]
    public void AnAnswerThatCouldNotBeSaved_IsSavedBeforeTheNextCheck()
    {
        WasChecked(Small);
        var cut = Page();
        using (File.Open(Path.Combine(Folder, CheckFile.FileName), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Press(cut, "It's fine", row: 0);
            cut.WaitForAssertion(() => cut.FindAll(".ck-problem").Should().ContainSingle(), PatientWaits.Guard);

            // Still held: the check runs, and the page goes on saying that the answer is not saved.
            Press(cut, "Check again");
            Wait(cut, () => Checks.Started.Should().ContainSingle());
            cut.Find(".ck-problem").TextContent.Should().StartWith("What you changed here is not saved yet.");
        }

        Checks.End(Result(Small));
        Wait(cut, () => Kept.Fine.Should().ContainSingle());
        Wait(cut, () => cut.FindAll(".ck-problem").Should().BeEmpty());
    }

    // The run is still the last one of the app when the page is opened again.
    [Fact]
    public void AResultThatWasSavedLater_IsNotTakenAgain()
    {
        var cut = Page();
        Begin(cut);
        Checks.End(Result(Small), problem: "The check could not be saved: the disk is full.");
        Wait(cut, () => cut.Find(".ck-problem").TextContent.Should().Contain("the disk is full"));
        Do(cut, () => cut.Find(".ck-model").Change("Sd15"));
        cut.WaitForAssertion(() => (Kept.Pictures.Count, Kept.Settings.Model).Should().Be((12, TrainingModel.Sd15)), PatientWaits.Guard);

        GoTo(cut, "datasets");
        GoTo(cut, Address);

        cut.WaitForAssertion(() => Chosen(cut, ".ck-model").Should().Be(CheckWords.Model(TrainingModel.Sd15)), PatientWaits.Guard);
        cut.WaitForAssertion(() => cut.FindAll(".ck-problem").Should().BeEmpty(), PatientWaits.Guard);
        Press(cut, "It's fine", row: 0);
        cut.WaitForAssertion(() => Kept.Fine.Should().ContainSingle(), PatientWaits.Guard);
        Kept.Settings.Model.Should().Be(TrainingModel.Sd15);
        Kept.History.Should().ContainSingle();
    }

    // ---------- the findings ----------

    [Fact]
    public void TheFilters_ShowTheirRows_WithTheirNumbers()
    {
        WasChecked((name, good) => name == "07.png" ? good with { Width = 4000 } : Small(name, good), [new("01.png", "02.png", SameHow.Mirrored)]);
        File.WriteAllText(Path.Combine(Folder, "03.txt"), "");
        var cut = Page();

        Filters(cut).Should().Be("All 2, Studio can do 1, Only you 2, Variety 0, Belongs 0, Captions 1, Pictures 1, Twice 1, Notes 1, Ignored 0");
        Rows(cut).Select(Titles).Should().Equal("There is no caption / The picture is small for this model", "The same picture twice");
        Rows(cut)[1].QuerySelectorAll(".ck-one").Select(p => p.QuerySelector(".cap-name")!.TextContent).Should().Equal("01.png", "02.png");
        Rows(cut)[1].TextContent.Should().Contain("sks, robot number 2");

        Pick(cut, "Notes");
        Rows(cut).Select(Titles).Should().Equal("The picture is very long");
        Pick(cut, "Ignored");
        Rows(cut).Should().BeEmpty();
        cut.Find(".ck-none").TextContent.Should().NotBeEmpty();
    }

    // Review Focus 1.
    [Fact]
    public void AFixInTheBox_CountsAtOnce_AndTheRowStaysWithUndo()
    {
        File.WriteAllText(Path.Combine(Folder, "03.txt"), Refusal);
        File.WriteAllText(Path.Combine(Folder, "05.txt"), Refusal);
        WasChecked();
        var cut = Page();
        (Verdict(cut), Rating(cut), Rows(cut).Count).Should().Be(("Not ready: 2 things to fix", "Weak", 2));

        Do(cut, () => Rows(cut)[0].QuerySelector("textarea")!.Change("sks, a robot"));

        cut.WaitForAssertion(() => (Verdict(cut), Rows(cut).Count, State(Rows(cut)[0])).Should().Be(("Not ready: 1 thing to fix", 2, "In order now")), PatientWaits.Guard);
        Rows(cut)[0].ClassList.Should().Contain("done");
        Filters(cut).Should().StartWith("All 1");
        File.ReadAllText(Path.Combine(Folder, "03.txt")).Should().Be("sks, a robot");

        Do(cut, () => Rows(cut)[0].QuerySelector(".cap-undo")!.Click());
        cut.WaitForAssertion(() => (Verdict(cut), State(Rows(cut)[0])).Should().Be(("Not ready: 2 things to fix", "")), PatientWaits.Guard);

        Do(cut, () => Rows(cut)[0].QuerySelector("textarea")!.Change("sks, a robot"));
        cut.WaitForAssertion(() => State(Rows(cut)[0]).Should().Be("In order now"), PatientWaits.Guard);
        Pick(cut, "Captions");
        Rows(cut).Should().ContainSingle();
    }

    // What is below it must not move up under the mouse.
    [Fact]
    public void AFindingThatIsSettled_StaysInItsRow()
    {
        WasChecked(Small);
        File.WriteAllText(Path.Combine(Folder, "03.txt"), "");
        var cut = Page();
        Titles(Rows(cut)[0]).Should().Be("There is no caption / The picture is small for this model");

        Do(cut, () => Rows(cut)[0].QuerySelector("textarea")!.Change("sks, a robot"));

        cut.WaitForAssertion(() => States().Should().Equal("In order now", ""), PatientWaits.Guard);
        Titles(Rows(cut)[0]).Should().Be("There is no caption / The picture is small for this model");
        Rows(cut)[0].ClassList.Should().NotContain("done");

        Press(cut, "It's fine", row: 0);
        States().Should().Equal("In order now", "Ignored");
        Rows(cut)[0].ClassList.Should().Contain("done");

        Press(cut, "Take it back", row: 0);
        States().Should().Equal("In order now", "");

        string[] States() => [.. Rows(cut)[0].QuerySelectorAll(".ck-finding").Select(f => f.QuerySelector(".ck-state")?.TextContent.Trim() ?? "")];
    }

    [Fact]
    public void WhatBecameOfAFindingAboutSeveral_TakesNoLineOfItsOwn()
    {
        WasChecked(pairs: [new("01.png", "02.png", SameHow.File)]);
        var cut = Page();
        var before = Rows(cut)[0].QuerySelector(".cap-text")!.Children.Length;

        Press(cut, "It's fine", row: 0);

        Rows(cut)[0].QuerySelector(".ck-finding .ck-state")!.TextContent.Trim().Should().Be("Ignored");
        Rows(cut)[0].QuerySelector(".cap-text")!.Children.Length.Should().Be(before);
    }

    // A box that goes takes along what was typed into it and not saved yet.
    [Fact]
    public void ACheckThatEnds_LeavesTheBoxOfSomebodyWhoIsTyping()
    {
        File.WriteAllText(Path.Combine(Folder, "03.txt"), Refusal);
        WasChecked();
        var cut = Page();
        Press(cut, "Check again");
        cut.WaitForAssertion(() => Checks.Started.Should().ContainSingle(), PatientWaits.Guard);
        Do(cut, () => Rows(cut)[0].QuerySelector("textarea")!.FocusIn());

        // Another program has mended the caption meanwhile.
        File.WriteAllText(Path.Combine(Folder, "03.txt"), "sks, a robot");
        Checks.End(Result());

        Wait(cut, () => (Verdict(cut), Rows(cut).Count, State(Rows(cut)[0])).Should().Be(("Ready, as far as it was checked", 1, "In order now")));
        Rows(cut)[0].QuerySelectorAll("textarea").Should().ContainSingle();
    }

    // The mouse was on its way to a button of the row that was there.
    [Theory]
    [InlineData("👎 Trash"), InlineData("It's fine")]
    public void ACheckThatEndsUnderTheMouse_TakesNoAnswerForAnotherPicture(string button)
    {
        WasChecked(Small);
        var cut = Page();
        Press(cut, "Check again");
        cut.WaitForAssertion(() => Checks.Started.Should().ContainSingle(), PatientWaits.Guard);
        var result = Result((name, good) => name is "01.png" or "03.png" ? good with { Width = 300, Height = 300 } : good);
        CheckFile.Change(Folder, _ => result);
        Checks.End(result);
        _clock.Advance(TimeSpan.FromSeconds(1));
        cut.WaitForAssertion(() => Rows(cut).Should().HaveCount(2), PatientWaits.Guard);

        Do(cut, () => Rows(cut)[0].QuerySelectorAll("button").Single(b => b.TextContent.Trim() == button).Click());
        State(Rows(cut)[0]).Should().Be("");

        Press(cut, button, row: 0);
        State(Rows(cut)[0]).Should().NotBe("");
    }

    // Review Focus 5.
    [Fact]
    public void ACaptionThatCannotBeRead_IsNoMissingOne()
    {
        WasChecked();
        IRenderedComponent<IComponent> cut;
        using (File.Open(Path.Combine(Folder, "03.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            cut = Page();
            Verdict(cut).Should().Be("Ready, as far as it was checked");
            cut.Find(".ck-left").TextContent.Should().Contain("1 caption cannot be read right now");
        }

        Do(cut, () => Services.GetRequiredService<DiffusionNexus.Studio.Electron.Services.WindowFocus>().RaiseReturned());
        cut.WaitForAssertion(() => cut.Find(".ck-left").TextContent.Should().NotContain("cannot be read"), PatientWaits.Guard);
    }

    [Fact]
    public void ItsFine_IsRemembered_AndCanBeTakenBack()
    {
        WasChecked(Small);
        var cut = Page();

        Press(cut, "It's fine", row: 0);
        (Verdict(cut), Rating(cut), State(Rows(cut)[0])).Should().Be(("Ready, as far as it was checked", "Not rated yet", "Ignored"));
        cut.WaitForAssertion(() => Kept.Fine.Should().ContainSingle(), PatientWaits.Guard);

        // The page is opened again.
        GoTo(cut, "datasets/Robot?v=1&step=images");
        GoTo(cut, Address);
        cut.WaitForAssertion(() => Filters(cut).Should().Be("All 0, Studio can do 0, Only you 0, Variety 0, Belongs 0, Captions 0, Pictures 0, Twice 0, Notes 0, Ignored 1"), PatientWaits.Guard);
        Pick(cut, "Ignored");
        Press(cut, "Take it back", row: 0);

        (Verdict(cut), State(Rows(cut)[0])).Should().Be(("Look at this picture first", "It counts again"));
        cut.WaitForAssertion(() => Kept.Fine.Should().BeEmpty(), PatientWaits.Guard);
    }

    // The button that was clicked is another one by the second click of a double-click.
    [Fact]
    public void ADoubleClick_IsOneAnswer()
    {
        WasChecked(Small);
        var cut = Page();

        Press(cut, "It's fine", row: 0);
        Do(cut, () => Rows(cut)[0].QuerySelectorAll("button").Single(b => b.TextContent.Trim() == "Take it back").Click());

        State(Rows(cut)[0]).Should().Be("Ignored");
    }

    [Fact]
    public void ADoubleClickOnCheck_StopsNothing()
    {
        var cut = Page();

        Begin(cut);
        Do(cut, () => cut.FindAll("button").Single(b => b.TextContent.Trim() == "Stop").Click());
        Checks.Stops.Should().Be(0);

        Press(cut, "Stop");
        Checks.Stops.Should().Be(1);
        Checks.End(Result(), CheckEnd.Stopped);
        Wait(cut, () => cut.FindAll("button").Should().Contain(b => b.TextContent.Trim() == "Check again"));
    }

    [Fact]
    public void Trash_IsARatingLikeAnyOther()
    {
        WasChecked(Small);
        var cut = Page();

        Press(cut, "👎 Trash", row: 0);

        cut.WaitForAssertion(() => Fixture.Content("Robot", 1).Items[3].Rating.Should().Be(ImageRating.Trash), PatientWaits.Guard);
        (Verdict(cut), State(Rows(cut)[0])).Should().Be(("No single picture needs work", "Rated Trash"));
        cut.Find(".ck-verdict p").TextContent.Should().StartWith("11 of 11 pictures are in order, 1 rated Trash is left out · checked today at ");
        cut.FindAll(".ck-left li").Should().ContainSingle("a line more would push the rows down under the mouse");

        Press(cut, "👎 Trash", row: 0);
        cut.WaitForAssertion(() => Fixture.Content("Robot", 1).Items[3].Rating.Should().Be(ImageRating.None), PatientWaits.Guard);
        State(Rows(cut)[0]).Should().Be("");
    }

    [Fact]
    public void TrashTakenBack_IsTheRatingFromBefore()
    {
        WasChecked(Small);
        Fixture.Write(@"Robot\V1\.ratings.json", """{ "version": 1, "ratings": { "03.png": "Approved" } }""");
        var cut = Page();

        Press(cut, "👎 Trash", row: 0);
        cut.WaitForAssertion(() => Fixture.Content("Robot", 1).Items[3].Rating.Should().Be(ImageRating.Trash), PatientWaits.Guard);
        Press(cut, "👎 Trash", row: 0);

        cut.WaitForAssertion(() => Fixture.Content("Robot", 1).Items[3].Rating.Should().Be(ImageRating.Ready), PatientWaits.Guard);
    }

    [Fact]
    public void AReplacedPicture_LeavesTheNumber_UntilTheNextCheck()
    {
        WasChecked(Small);
        var cut = Page();

        Fixture.Picture(@"Robot\V1\03.png", 40, 40);
        Do(cut, () => Services.GetRequiredService<DiffusionNexus.Studio.Electron.Services.WindowFocus>().RaiseReturned());

        cut.WaitForAssertion(() => (Verdict(cut), State(Rows(cut)[0])).Should().Be(("Ready, as far as it was checked", "Changed since the check")), PatientWaits.Guard);
        cut.Find(".ck-left").TextContent.Should().Contain("1 picture was not looked at");
        cut.Find(".ck-verdict p").TextContent.Should().StartWith("11 of 11 pictures");
    }

    [Fact]
    public void ARow_OpensTheViewer_AndTheMenu()
    {
        WasChecked(Small);
        var cut = Page();

        Do(cut, () => Rows(cut)[0].QuerySelector(".cap-pic")!.Click());
        Services.GetRequiredService<DiffusionNexus.Studio.Electron.Services.Viewer.DockedViewerHost>().Session!.Current!.Key.Should().Be("03.png");

        Do(cut, () => Rows(cut)[0].QuerySelector(".ck-more")!.Click());
        cut.FindAll("[role=menuitem]").Select(m => m.TextContent.Trim()).Should().Contain("Replace picture…");
    }

    [Fact]
    public void ManyRows_ComeInParts()
    {
        for (var i = 12; i < 230; i++) Fixture.Picture($@"Robot\V1\{i:000}.png");
        WasChecked();
        var cut = Page();

        (Rows(cut).Count, Filters(cut)[..7]).Should().Be((200, "All 218"));
        Press(cut, "Show more");
        Rows(cut).Should().HaveCount(218);
        cut.FindAll("button").Should().NotContain(b => b.TextContent.Trim() == "Show more");
    }

    // ---------- captions against pictures (#141) ----------

    /// <summary>Captions of the made words, so that each fits its own picture; two are on each other's.</summary>
    private void Swapped()
    {
        for (var i = 0; i < 12; i++) File.WriteAllText(Path.Combine(Folder, $"{i:00}.txt"), MadeScores.CaptionOf(i switch { 0 => 1, 1 => 0, _ => i }));
    }

    /// <summary>The tagger looks at the pictures as they are.</summary>
    private WordScores Look(params string[] writing)
    {
        var words = MadeScores.Words(12, "watermark");
        var pictures = Fixture.Content("Robot", 1).Items.Select(i => i.Media).ToList();
        for (var i = 0; i < pictures.Count; i++) Scores.Save(pictures[i], words, MadeScores.Of(i, words, writing.Contains(pictures[i].Name) ? ["watermark"] : []));
        return Scores.Read(pictures);
    }

    private static readonly CheckSettings NoTrigger = new(LoraKind.Character, TrainingModel.Sdxl, "");

    [Fact]
    public void AWrongCaption_IsFound_AndJudgedAgainAfterAnEdit()
    {
        Swapped();
        Look();
        WasChecked(settings: NoTrigger);
        var cut = Page();

        Verdict(cut).Should().Be("Look at these 2 pictures first");
        Rows(cut).Select(Titles).Should().Equal(Enumerable.Repeat("The caption does not seem to be about this picture", 2));
        Rows(cut)[0].QuerySelector(".ck-what p")!.TextContent.Should().StartWith("It says: ").And.Contain("The tagger sees: ");
        cut.FindAll("button").Should().NotContain(b => b.TextContent.Trim() == "Compare them…");

        for (var i = 0; i < 2; i++)
        {
            var row = i;
            Do(cut, () => Rows(cut)[row].QuerySelector("textarea")!.Change(MadeScores.CaptionOf(row)));
            cut.WaitForAssertion(() => State(Rows(cut)[row]).Should().Be("In order now"), PatientWaits.Guard);
        }

        Verdict(cut).Should().Be("Ready");
        Checks.Started.Should().BeEmpty();
        GoTo(cut, "datasets/Robot?v=1&step=train");
        cut.WaitForAssertion(() => cut.Find("[data-train='check']").TextContent.Should().Contain("Not rated yet"), PatientWaits.Guard);
    }

    // The scores are read when a step needs them. Until then nothing is said that they would change.
    [Fact]
    public void FromAnotherStep_TheScoresAreReadFirst()
    {
        Swapped();
        Look();
        WasChecked(settings: NoTrigger);
        var cut = Page("datasets/Robot?v=1&step=images");

        GoTo(cut, Address);

        cut.WaitForAssertion(() => cut.FindAll(".ck-verdict, .ds-loading").Should().NotBeEmpty(), PatientWaits.Guard);
        cut.WaitForAssertion(() => Verdict(cut).Should().Be("Look at these 2 pictures first"), PatientWaits.Guard);
    }

    // Back from Explorer with a click on "Check": the window's focus begins a look that the step before did not need the scores for.
    [Fact]
    public void ALookThatBeganInAnotherStep_DoesNotLeaveThePageLoading()
    {
        Swapped();
        Look();
        WasChecked(settings: NoTrigger);
        var cut = Page();
        cut.WaitForAssertion(() => Rows(cut).Should().HaveCount(2), PatientWaits.Guard);
        GoTo(cut, "datasets/Robot?v=1&step=images");
        cut.WaitForAssertion(() => cut.FindAll(".sgrid").Should().NotBeEmpty(), PatientWaits.Guard);

        // What the look finds, so that its end can be waited for.
        Fixture.Picture(@"Robot\V1\new.png");

        // Held, the file is asked for again and again: the look is under way for as long as that takes.
        using (File.Open(Path.Combine(Folder, CheckFile.FileName), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Do(cut, () => Services.GetRequiredService<DiffusionNexus.Studio.Electron.Services.WindowFocus>().RaiseReturned());
            GoTo(cut, Address);
        }

        cut.WaitForAssertion(() => cut.Find(".ck-left").TextContent.Should().Contain("1 picture was not looked at"), PatientWaits.Guard);
        Rows(cut).Should().HaveCount(2);
    }

    [Fact]
    public void WithRatingsThatCannotBeRead_TheScoresAreReadAllTheSame()
    {
        Swapped();
        Look();
        WasChecked(settings: NoTrigger);
        Fixture.Write(@"Robot\V1\.ratings.json", "{}");
        using var held = new FileStream(Fixture.PathOf("Robot", "V1", ".ratings.json"), FileMode.Open, FileAccess.Read, FileShare.None);
        var cut = Page("datasets/Robot?v=1&step=images");
        cut.WaitForAssertion(() => cut.FindAll(".sgrid").Should().NotBeEmpty(), PatientWaits.Guard);

        GoTo(cut, Address);

        cut.WaitForAssertion(() => cut.FindAll(".ck-left").Should().NotBeEmpty(), PatientWaits.Guard);
        cut.Find(".ck-left").TextContent.Should().Contain("The captions were compared");
    }

    [Fact]
    public void WithoutTheTagger_TheUserIsAsked_AndTheDownloadIsHisToStart()
    {
        Checks.Bytes = 380_000_000;
        var cut = Page();

        Press(cut, "Check");

        cut.WaitForAssertion(() => cut.Find("[role=dialog]").TextContent.Should().Contain("Look at what is in the pictures too?").And.Contain(SizeText.Of(380_000_000)), PatientWaits.Guard);
        Checks.Started.Should().BeEmpty();
        Press(cut, "Download and check");

        cut.WaitForAssertion(() => Checks.WithTagger.Should().Equal(true), PatientWaits.Guard);
        cut.FindAll("[role=dialog]").Should().BeEmpty();
    }

    [Fact]
    public void NotNow_ChecksTheRest_AndIsNotAskedAgain_ButForTheButton()
    {
        Checks.Bytes = 380_000_000;
        var cut = Page();
        Press(cut, "Check");
        cut.WaitForAssertion(() => cut.FindAll("[role=dialog]").Should().ContainSingle(), PatientWaits.Guard);

        Press(cut, "Not now");
        cut.WaitForAssertion(() => Checks.WithTagger.Should().Equal(false), PatientWaits.Guard);
        WasChecked();
        Checks.End(Kept);
        Wait(cut, () => cut.FindAll("button").Should().Contain(b => b.TextContent.Trim() == "Check again"));

        Press(cut, "Check again");
        cut.WaitForAssertion(() => Checks.WithTagger.Should().Equal(false, false), PatientWaits.Guard);
        Wait(cut, () => cut.FindAll("button").Should().Contain(b => b.TextContent.Trim() == "Stop"));
        WasChecked();
        Checks.End(Kept);
        Wait(cut, () => cut.FindAll("button").Should().Contain(b => b.TextContent.Trim() == "Compare them…"));

        Press(cut, "Compare them…");
        cut.WaitForAssertion(() => cut.FindAll("[role=dialog]").Should().ContainSingle(), PatientWaits.Guard);
        Press(cut, "Not now");
        cut.WaitForAssertion(() => cut.FindAll("[role=dialog]").Should().BeEmpty(), PatientWaits.Guard);
        Checks.Started.Should().HaveCount(2, "all but the comparison is known already");

        Press(cut, "Compare them…");
        cut.WaitForAssertion(() => cut.FindAll("[role=dialog]").Should().ContainSingle(), PatientWaits.Guard);
        Press(cut, "Download and check");
        cut.WaitForAssertion(() => (Checks.WithTagger.Count, Checks.WithTagger[^1], Checks.IsTaggerDeclined).Should().Be((3, true, false)), PatientWaits.Guard);
    }

    [Fact]
    public void WithTheTaggerThere_NobodyIsAsked()
    {
        var cut = Page();

        Press(cut, "Check");

        cut.WaitForAssertion(() => Checks.WithTagger.Should().Equal(true), PatientWaits.Guard);
        cut.FindAll("[role=dialog]").Should().BeEmpty();
    }

    // Nothing would be compared after 380 MB.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WithNothingToCompare_NobodyIsAsked(bool hasCaptions)
    {
        Checks.Bytes = 380_000_000;
        for (var i = 9; i < 12; i++) File.Delete(Path.Combine(Folder, Name(i)));
        for (var i = hasCaptions ? 9 : 0; i < 12; i++) File.Delete(Path.Combine(Folder, $"{i:00}.txt"));
        var cut = Page();

        Press(cut, "Check");

        cut.WaitForAssertion(() => Checks.WithTagger.Should().Equal(false), PatientWaits.Guard);
        WasChecked();
        Checks.End(Kept);
        Wait(cut, () => cut.FindAll("button").Should().Contain(b => b.TextContent.Trim() == "Check again"));
        cut.FindAll("button").Should().NotContain(b => b.TextContent.Trim() == "Compare them…" || b.TextContent.Trim() == "Look at them…");
    }

    // What repeats in the pictures is seen without a caption (#199), and without that there is no rating.
    [Fact]
    public void WithoutACaption_TheTaggerIsAskedForAllTheSame()
    {
        Checks.Bytes = 380_000_000;
        for (var i = 0; i < 12; i++) File.Delete(Path.Combine(Folder, $"{i:00}.txt"));
        var cut = Page();

        Press(cut, "Check");

        cut.WaitForAssertion(() => cut.Find("[role=dialog]").TextContent.Should().Contain("Without it no dataset is rated Good."), PatientWaits.Guard);
    }

    // Minutes may pass: the user works on the rows meanwhile.
    [Fact]
    public void TheQuickRows_AreThereWhileTheTaggerWorks_AndStayInTheirPlaces()
    {
        Swapped();
        CheckFile.Change(Folder, r => r with { Settings = NoTrigger });
        var cut = Page();
        Begin(cut);
        var quick = Result(Small, settings: NoTrigger);
        CheckFile.Change(Folder, _ => quick);

        Checks.Quick(quick);

        Wait(cut, () => Rows(cut).Select(Titles).Should().Equal("The picture is small for this model"));
        cut.Find(".ck-run").TextContent.Should().Contain("The tagger looks at the pictures");
        cut.Find(".ck-left").TextContent.Should().Contain("The captions are being compared with their pictures.");
        cut.FindAll("button").Should().Contain(b => b.TextContent.Trim() == "Stop").And.NotContain(b => b.TextContent.Trim() == "Compare them…");
        Press(cut, "It's fine", row: 0);
        cut.WaitForAssertion(() => Kept.Fine.Should().ContainSingle(), PatientWaits.Guard);

        var scores = Look();
        var line = quick.Last! with { Number = 83, Looks = 3 };
        var end = CheckFile.Change(Folder, r => r.WithLine(line));
        Checks.End(end, scores: scores);

        Wait(cut, () => Rows(cut).Should().HaveCount(3));
        Titles(Rows(cut)[0]).Should().Be("The picture is small for this model");
        State(Rows(cut)[0]).Should().Be("Ignored");
        Kept.Fine.Should().ContainSingle();
        (cut.FindAll(".ck-run").Count, cut.FindAll(".ck-left li").Count).Should().Be((1, 1), "the rows would move under the mouse if a line went");
        cut.Find(".ck-run").TextContent.Should().Contain("The tagger has looked at the pictures");

        GoTo(cut, "datasets/Robot?v=1&step=train");
        GoTo(cut, Address);
        cut.WaitForAssertion(() => (Rows(cut).Count, cut.FindAll(".ck-run").Count).Should().Be((2, 0)), PatientWaits.Guard);
    }

    // Picture 0 has a row already, and a wrong caption that only the tagger finds.
    [Fact]
    public void WhatTheTaggerFinds_DoesNotGrowARowThatIsThere()
    {
        Swapped();
        CheckFile.Change(Folder, r => r with { Settings = NoTrigger });
        TheEngine.Current = EngineStates.Ready(EnginePower.On);
        var cut = Page();
        Begin(cut);
        var quick = Result((name, good) => name == "00.png" ? good with { Width = 300, Height = 300 } : good, settings: NoTrigger);
        CheckFile.Change(Folder, _ => quick);
        Checks.Quick(quick);
        Wait(cut, () => Rows(cut).Should().ContainSingle());

        Checks.End(quick, scores: Look());

        Wait(cut, () => Rows(cut).Select(Titles).Should().Equal(
            "The picture is small for this model", "The caption does not seem to be about this picture", "The caption does not seem to be about this picture"));
        Rows(cut)[0].QuerySelectorAll("textarea").Should().BeEmpty();
        Press(cut, "Write a better caption", row: 1);
        cut.WaitForAssertion(() => Rows(cut).Count(r => r.QuerySelector(".ck-better") is not null).Should().Be(1), PatientWaits.Guard);
    }

    [Fact]
    public void WhyTheTaggerDidNotLook_IsSaid_AndTheRestStands()
    {
        var cut = Page();
        Begin(cut);
        Checks.Quick(Result(Small), CheckPhase.Loading);
        Wait(cut, () => cut.Find(".ck-run").TextContent.Should().Contain("Starting the picture tagger"));

        Checks.End(Result(Small), notCompared: "The picture tagger could not be started. The console says why.");

        Wait(cut, () => cut.Find(".ck-left").TextContent.Should().Contain("12 captions were not compared with their pictures. The picture tagger could not be started. The console says why."));
        Wait(cut, () => Verdict(cut).Should().Be("Look at this picture first"));
        cut.FindAll("button").Should().Contain(b => b.TextContent.Trim() == "Compare them…");
    }

    [Fact]
    public void WithTheCacheGone_NothingIsClaimed()
    {
        Swapped();
        WasChecked(settings: NoTrigger);
        var cut = Page();

        Verdict(cut).Should().Be("Ready, as far as it was checked");
        cut.Find(".ck-left").TextContent.Should().Contain("12 captions were not compared with their pictures.");
    }

    [Fact]
    public void SfwMode_TakesTheQuestionAway_AndNothingStarts()
    {
        Fixture.Settings("Robot", """{ "VersionNsfwFlags": { "1": true } }""");
        Checks.Bytes = 380_000_000;
        var cut = Page();
        Press(cut, "Check");
        cut.WaitForAssertion(() => cut.FindAll("[role=dialog]").Should().ContainSingle(), PatientWaits.Guard);

        Do(cut, () => Mode.SetModeAsync(ContentMode.Sfw).GetAwaiter().GetResult());

        cut.WaitForAssertion(() => cut.FindAll("[role=dialog]").Should().BeEmpty(), PatientWaits.Guard);
        Checks.Started.Should().BeEmpty();
        Checks.IsTaggerDeclined.Should().BeFalse();
    }

    // The page of a version that SFW mode hides goes; the check does not.
    [Fact]
    public void SfwMode_TakesThePageAway_AndLeavesTheCheckAlone()
    {
        Fixture.Settings("Robot", """{ "VersionNsfwFlags": { "1": true } }""");
        var cut = Page();
        Begin(cut);

        Do(cut, () => Mode.SetModeAsync(ContentMode.Sfw).GetAwaiter().GetResult());

        cut.WaitForAssertion(() => cut.FindAll(".ck-main").Should().BeEmpty(), PatientWaits.Guard);
        Checks.Stops.Should().Be(0);
        Checks.End(Result());
    }

    // ---------- after a caption run ----------

    [Fact]
    public void AfterACaptionRun_TheNextStepIsOffered()
    {
        TheEngine.Current = EngineStates.Ready(EnginePower.On);
        var version = Fixture.Read("Robot").Versions.Single();
        var target = new CaptionTarget(Fixture.Content("Robot", 1).Items[0].Media, "");
        var order = new CaptionOrder("Robot", version, [target, target with { Media = Fixture.Content("Robot", 1).Items[1].Media }], new CaptionWish("Say it", "", null, ""));
        Writer.Current = EngineStates.Run(order, CaptionRunEnd.Done, (CaptionStep.Written, "a"), (CaptionStep.Written, "b"));

        var cut = Page("datasets/Robot?v=1&step=captions");

        cut.FindAll(".cw-run a").Single(a => a.TextContent.Trim() == "Check them").GetAttribute("href").Should().Be(Address);
    }

    // ---------- the help with the trigger word (#201) ----------

    [Fact]
    public void TheHelp_BringsItsWordIntoTheCheck()
    {
        WasChecked(settings: new CheckSettings(LoraKind.Style, TrainingModel.Sdxl, ""));
        var cut = Page();

        Press(cut, "Do I need one?");
        cut.Find(".dlg .tw-opt input[value=None]").HasAttribute("checked").Should().BeTrue("a style can do without");
        Do(cut, () => cut.Find(".dlg .tw-opt input[value=Word]").Change("Word"));
        Do(cut, () => cut.Find(".dlg .tw-word").Input("inkharbour"));
        Do(cut, () => cut.Find(".dlg .dlg-go").Click());

        cut.FindAll(".dlg").Should().BeEmpty();
        cut.Find(".ck-trigger").GetAttribute("value").Should().Be("inkharbour");
        cut.WaitForAssertion(() => Kept.Settings.Trigger.Should().Be("inkharbour"), PatientWaits.Guard);
    }

    [Fact]
    public void AnEverydayWord_IsDoubtedBesideTheBox()
    {
        WasChecked(settings: new CheckSettings(LoraKind.Character, TrainingModel.Sdxl, "woman"));
        var cut = Page();

        cut.Find(".ck-set .tw-link.doubt").TextContent.Should().Be("An everyday word");
        cut.Find(".ck-set .tw-link").GetAttribute("title").Should().StartWith("“woman” is a word the model knows already.");
    }

    // Of a character an empty word alone would open at "A name": nobody may have said anything.
    [Fact]
    public void TheHelp_KnowsThatThereIsNoWord()
    {
        WasChecked(settings: new CheckSettings(LoraKind.Character, TrainingModel.Sdxl, ""));
        var cut = Page();

        Press(cut, "Do I need one?");

        cut.Find(".dlg .tw-opt input[value=None]").HasAttribute("checked").Should().BeTrue();
    }
}
