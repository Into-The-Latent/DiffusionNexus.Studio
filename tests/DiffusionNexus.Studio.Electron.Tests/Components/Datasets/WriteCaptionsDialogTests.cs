using AngleSharp.Dom;
using Bunit;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Electron.Components.Pages.Datasets;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Training;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Engine;
using DiffusionNexus.Studio.Engine.Captions;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Datasets;

/// <summary>"Write captions…" (#117): which pictures, how, and a try on one of them.</summary>
public class WriteCaptionsDialogTests : DatasetPagesContext
{
    private readonly List<CaptionChoice> _written = [];
    private int _closed;

    /// <param name="pictures">A name, and its caption or null.</param>
    private List<DatasetPictureItem> Items(params (string Name, string? Caption)[] pictures)
    {
        foreach (var (name, caption) in pictures)
        {
            if (name.EndsWith(".mp4", StringComparison.Ordinal)) Fixture.Write($@"Robot\V1\{name}");
            else Fixture.Picture($@"Robot\V1\{name}");
            if (caption is not null) Fixture.Write($@"Robot\V1\{Path.ChangeExtension(name, ".txt")}", caption);
        }

        var (keys, previews) = (Services.GetRequiredService<DatasetMediaKeys>(), Services.GetRequiredService<DatasetPreviews>());
        return [.. Fixture.Content("Robot", 1).Items.Select(i => new DatasetPictureItem(i, keys, previews))];
    }

    private IRenderedComponent<WriteCaptionsDialog> Open(
        IReadOnlyList<DatasetPictureItem> items, IReadOnlyCollection<DatasetPictureItem>? selected = null, CaptionDialogSetting? setting = null) =>
        Render<WriteCaptionsDialog>(p => p
            .Add(d => d.Items, items).Add(d => d.Selected, selected ?? []).Add(d => d.Setting, setting ?? CaptionDialogSetting.Default).Add(d => d.Presets, Settings.Settings.CaptionPresets)
            .Add(d => d.OnWrite, choice => _written.Add(choice)).Add(d => d.OnClose, () => _closed++));

    private static IReadOnlyList<string> Picks(IRenderedComponent<WriteCaptionsDialog> cut) =>
        [.. cut.FindAll(".dlg-check").Select(l => string.Join(' ', l.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))];

    private static void Pick(IRenderedComponent<WriteCaptionsDialog> cut, int which) => Do(cut, () => cut.FindAll(".dlg-check input")[which].Change(true));

    private static IElement Go(IRenderedComponent<WriteCaptionsDialog> cut) => cut.Find(".dlg-go");

    private static void Press(IRenderedComponent<WriteCaptionsDialog> cut, string text) =>
        Do(cut, () => cut.FindAll("button").Single(b => b.TextContent.Trim() == text).Click());

    private static string Instruction(IRenderedComponent<WriteCaptionsDialog> cut) => cut.Find(".cw-instruction").GetAttribute("value")!;

    private static string Style(IRenderedComponent<WriteCaptionsDialog> cut) => cut.FindAll(".cw-style option").Single(o => o.GetAttribute("value") == cut.Find(".cw-style").GetAttribute("value")).TextContent;

    private static string Most(IRenderedComponent<WriteCaptionsDialog> cut) => cut.Find(".cw-most").GetAttribute("value") ?? "";

    // Both want the whole card (#151). It is said and forbids nothing: there may be two cards.
    [Theory]
    [InlineData(ToolkitStatus.Running, false, "A training runs on this PC. Captions need the graphics card too, and may end it.")]
    [InlineData(ToolkitStatus.Stopping, false, "A training runs on this PC. Captions need the graphics card too, and may end it.")]
    [InlineData(ToolkitStatus.Running, true, "A training ran on this PC when AI-Toolkit last answered. Captions need the graphics card too, and may end it.")]
    [InlineData(ToolkitStatus.Queued, false, null)]
    public void WhileATrainingRuns_ItIsSaid(ToolkitStatus status, bool isSilent, string? says)
    {
        var cut = Open(Items(("a.png", null)));
        cut.FindAll(".tr-runs").Should().BeEmpty();

        Watch.Set(new WatchState([new Watched(@"X:\other", new StartedTraining("1", "secret", DateTime.UtcNow, "", ""), FakeAiToolkit.Job("1", "secret", status))], [], isSilent));

        if (says is null) cut.FindAll(".tr-runs").Should().BeEmpty();
        else cut.WaitForAssertion(() => cut.Find(".tr-runs").TextContent.Trim().Should().Be(says), PatientWaits.Guard);
        Go(cut).HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void ThePicturesWithoutACaption_ArePreset()
    {
        var items = Items(("a.png", "a robot"), ("b.png", null), ("c.png", null), ("d.png", "another"));

        var cut = Open(items, [items[0]]);

        Picks(cut).Should().Equal("Without a caption 2", "Selected in the Images step 1", "All pictures 4");
        cut.FindAll(".dlg-check input")[0].HasAttribute("checked").Should().BeTrue();
        Go(cut).TextContent.Trim().Should().Be("Write 2 captions");
        cut.FindAll(".cw-warn").Should().BeEmpty();

        Press(cut, "Write 2 captions");
        _written.Single().Items.Select(i => i.Key).Should().Equal("b.png", "c.png");
    }

    [Fact]
    public void CaptionsThatGetReplaced_AreCounted()
    {
        var items = Items(("a.png", "a robot"), ("b.png", null), ("d.png", "another"));
        var cut = Open(items, [items[0]]);

        Pick(cut, 1);
        cut.Find(".cw-warn").TextContent.Trim().Should().Be("Replaces 1 caption");
        Go(cut).TextContent.Trim().Should().Be("Write 1 caption");

        Pick(cut, 2);
        cut.Find(".cw-warn").TextContent.Trim().Should().Be("Replaces 2 captions");
        Press(cut, "Write 3 captions");
        _written.Single().Items.Should().HaveCount(3);
    }

    [Fact]
    public void Videos_AreLeftOut_AndSaid()
    {
        var cut = Open(Items(("a.png", null), ("clip.mp4", null), ("clip2.mp4", null)));

        Picks(cut)[0].Should().Be("Without a caption 1");
        cut.Find(".cw-videos").TextContent.Should().Contain("2 videos are left out");
    }

    [Fact]
    public void TwoPicturesWithOneCaptionFile_AreOneCaption()
    {
        var cut = Open(Items(("a.png", null), ("a.webp", null), ("b.png", null)));

        Press(cut, "Write 2 captions");

        _written.Single().Items.Select(i => i.Key).Should().Equal("a.png", "b.png");
    }

    [Fact]
    public void NothingToWrite_TurnsTheButtonOff()
    {
        var cut = Open(Items(("a.png", "a robot")));

        Go(cut).HasAttribute("disabled").Should().BeTrue();
        cut.Find(".dlg-sum").TextContent.Should().StartWith("Every picture has a caption.");
        cut.FindAll(".dlg-check input")[1].HasAttribute("disabled").Should().BeTrue("none is selected");
    }

    [Fact]
    public void ACaptionTypedAndNotSaved_IsNotWrittenOver()
    {
        var items = Items(("a.png", null), ("b.png", null));
        items[0].Caption.Commit("mine");

        var cut = Open(items);

        Press(cut, "Write 1 caption");
        _written.Single().Items.Single().Key.Should().Be("b.png");
    }

    // Neither "every picture has one" nor "there is no picture" would be true.
    [Fact]
    public void WhenOnlyUnsavedCaptionsAreLeft_TheDialogSaysSo()
    {
        var items = Items(("a.png", null), ("b.png", "a robot"));
        items[0].Caption.Commit("mine");
        var cut = Open(items);
        cut.Find(".dlg-sum.warn").TextContent.Should().Be("What you typed for 1 picture is not saved yet. Its box in the Captions step says why.");
        Go(cut).HasAttribute("disabled").Should().BeTrue();

        items[1].Caption.Commit("mine too");
        Open(items).Find(".dlg-sum.warn").TextContent.Should().Be("What you typed for 2 pictures is not saved yet. Their boxes in the Captions step say why.");
    }

    // The unsaved one is not why the button is off: saving it would change nothing.
    [Fact]
    public void AnUnsavedCaptionElsewhere_IsNotTheReason()
    {
        var items = Items(("a.png", "a robot"), ("b.png", "a robot"));
        items[0].Caption.Commit("mine");

        Open(items).Find(".dlg-sum.warn").TextContent.Should().StartWith("Every picture has a caption.");
    }

    // A screen reader reads what changes in a line that was there before.
    [Fact]
    public void TheLineOfTheWarning_IsAlwaysAStatus()
    {
        var cut = Open(Items(("a.png", null)));

        cut.FindAll(".dlg-sum.warn").Should().BeEmpty();
        cut.Find(".dlg-sum").GetAttribute("role").Should().Be("status");
    }

    [Fact]
    public void AStyle_BringsItsText_AndAChangedTextIsAnOwnInstruction()
    {
        var cut = Open(Items(("a.png", null)));
        Style(cut).Should().Be("Made from these choices");
        cut.FindAll(".cw-style option").Should().HaveCount(8);

        Do(cut, () => cut.Find(".cw-style").Change("1"));
        Instruction(cut).Should().Be(CaptionStyles.All[1].Instruction);

        Do(cut, () => cut.Find(".cw-instruction").Input("Say what you see."));
        Style(cut).Should().Be("Own instruction");

        // Looking at another style does not throw the own text away.
        Do(cut, () => cut.Find(".cw-style").Change("2"));
        Instruction(cut).Should().Be(CaptionStyles.All[2].Instruction);
        Do(cut, () => cut.Find(".cw-style").Change("own"));
        Instruction(cut).Should().Be("Say what you see.");
    }

    // ---------- the choices (#161) ----------

    [Fact]
    public void TheChoices_MakeTheInstruction_AndBringTheirWords()
    {
        var cut = Open(Items(("a.png", null)));
        cut.Find(".cw-most").GetAttribute("value").Should().Be("200");
        cut.FindAll(".ca-trait").Should().BeEmpty("only a character has traits");

        Do(cut, () => cut.Find(".ca-subject").Change("Character"));
        Do(cut, () => cut.Find(".ca-form").Change("Tags"));
        Trait(cut, "Hair").HasAttribute("checked").Should().BeFalse();
        Do(cut, () => Trait(cut, "Hair").Change(true));
        Do(cut, () => Trait(cut, "Clothing").Change(false));

        var ask = new CaptionAsk(CaptionSubject.Character, CaptionForm.Tags, (CaptionAsk.UsuallyNamed | CharacterTraits.Hair) & ~CharacterTraits.Clothing);
        Instruction(cut).Should().Be(ask.Instruction);
        Press(cut, "Write 1 caption");
        _written.Single().Wish.Should().Be(new CaptionWish(ask.Instruction, "", 50, ""));
        Settings.SavedCaptionDialogs.Should().Equal(new CaptionDialogSetting(ask.Instruction, 50, ""));
    }

    [Fact]
    public void TheChoices_AreAsTheyWereLeft()
    {
        var ask = new CaptionAsk(CaptionSubject.Character, CaptionForm.Tags, CharacterTraits.Eyes);

        var cut = Open(Items(("a.png", null)), setting: new CaptionDialogSetting(ask.Instruction, null, ""));

        cut.Find(".ca-subject").GetAttribute("value").Should().Be("Character");
        cut.Find(".ca-form").GetAttribute("value").Should().Be("Tags");
        cut.FindAll(".ca-trait input").Count(i => i.HasAttribute("checked")).Should().Be(1);
        (cut.Find(".cw-most").GetAttribute("value") ?? "").Should().BeEmpty("no limit was what the user wanted");
    }

    [Fact]
    public void AChoice_TakesTheInstructionOver_AndTheOwnTextStaysToBePicked()
    {
        var cut = Open(Items(("a.png", null)), setting: new CaptionDialogSetting("Say it.", 40, ""));
        Style(cut).Should().Be("Own instruction");

        Do(cut, () => cut.Find(".ca-subject").Change("Style"));
        Style(cut).Should().Be("Made from these choices");
        Instruction(cut).Should().Be(new CaptionAsk(CaptionSubject.Style, CaptionForm.Sentences, CaptionAsk.UsuallyNamed).Instruction);
        cut.Find(".cw-most").GetAttribute("value").Should().Be("40", "the user typed it");

        Do(cut, () => cut.Find(".cw-style").Change("own"));
        Instruction(cut).Should().Be("Say it.");
        cut.Find(".cw-most").GetAttribute("value").Should().Be("40");
    }

    // "Use 300 words" and "at most 200" do not go together.
    [Fact]
    public void AStyle_DoesNotKeepTheWordsNobodyTyped()
    {
        var cut = Open(Items(("a.png", null)));

        Do(cut, () => cut.Find(".cw-style").Change("4"));
        (cut.Find(".cw-most").GetAttribute("value") ?? "").Should().BeEmpty();

        Do(cut, () => cut.Find(".cw-style").Change("made"));
        cut.Find(".cw-most").GetAttribute("value").Should().Be("200");
        Instruction(cut).Should().Be(CaptionAsk.Default.Instruction);
    }

    // The button is off then, and nobody could see why (#164).
    [Fact]
    public void WhenThereIsNothingToWrite_TheDialogWarnsAndSaysWhatToDo()
    {
        var cut = Open(Items(("a.png", "a cat")));
        cut.Find(".dlg-go").HasAttribute("disabled").Should().BeTrue();
        cut.Find(".dlg-sum.warn").TextContent.Should().Be("Every picture has a caption. To write new ones, choose “All pictures” at the top.");

        Do(cut, () => cut.FindAll(".dlg-check input[type=radio]")[2].Change(true));

        cut.FindAll(".dlg-sum.warn").Should().BeEmpty();
        cut.Find(".dlg-go").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void WithoutAnInstruction_TheDialogWarnsToo()
    {
        var cut = Open(Items(("a.png", null)));

        Do(cut, () => cut.Find(".cw-instruction").Input(" "));

        cut.Find(".dlg-sum.warn").TextContent.Should().Be("The engine is told nothing: write an instruction, or choose one.");
    }

    // The box holds what can be changed; the rest of the prompt stands below it (#164).
    [Fact]
    public void WhatStudioAddsToTheInstruction_IsSaid()
    {
        var cut = Open(Items(("a.png", null)));
        cut.Find(".cw-added").TextContent.Should().Be("Studio adds: “Use at most 200 words.”");

        Do(cut, () => cut.Find(".cw-most").Input(""));

        cut.FindAll(".cw-added").Should().BeEmpty();
    }

    [Fact]
    public void EveryChoice_SaysWhatItIs()
    {
        var cut = Open(Items(("a.png", null)));
        Do(cut, () => cut.Find(".ca-subject").Change("Character"));

        cut.FindAll(".dlg-field, .dlg-check, .ca-trait").Should().HaveCountGreaterThan(18).And.OnlyContain(l => !string.IsNullOrWhiteSpace(l.GetAttribute("title")));
    }

    // Review round 1: a number nobody has typed went from one text to the next.
    [Fact]
    public void ALimitNobodyTyped_GoesWithItsText()
    {
        var cut = Open(Items(("a.png", null)), setting: new CaptionDialogSetting("Say it.", null, ""));
        Do(cut, () => cut.Find(".ca-subject").Change("Style"));
        Most(cut).Should().Be("200");
        Do(cut, () => cut.Find(".cw-style").Change("own"));
        Most(cut).Should().BeEmpty("the own text had no limit");

        // A changed text keeps its number, but the style after it does not get it.
        Do(cut, () => cut.Find(".ca-form").Change("Tags"));
        Do(cut, () => cut.Find(".cw-instruction").Input(Instruction(cut) + " In German."));
        Most(cut).Should().Be("50");
        Do(cut, () => cut.Find(".cw-style").Change("4"));
        Most(cut).Should().BeEmpty();
        Do(cut, () => cut.Find(".ca-form").Change("Sentences"));
        Most(cut).Should().Be("200");
        Do(cut, () => cut.Find(".cw-style").Change("other"));
        Most(cut).Should().Be("50");
    }

    [Fact]
    public void AnEmptiedLimit_StaysEmpty()
    {
        var cut = Open(Items(("a.png", null)));
        Do(cut, () => cut.Find(".cw-most").Input(""));

        Do(cut, () => cut.Find(".cw-style").Change("2"));
        Do(cut, () => cut.Find(".cw-style").Change("made"));

        Most(cut).Should().BeEmpty();
    }

    // The choices are not in force then, and must not look as if they were.
    [Fact]
    public void BesideAnotherText_TheChoicesSayTheyAreNotUsed()
    {
        var cut = Open(Items(("a.png", null)), setting: new CaptionDialogSetting(CaptionStyles.All[1].Instruction, null, ""));
        foreach (var select in cut.FindAll(".ca-subject, .ca-form"))
        {
            select.GetAttribute("value").Should().BeNullOrEmpty();
            select.QuerySelector("option")!.TextContent.Should().Be("Not used");
        }

        Do(cut, () => cut.Find(".ca-subject").Change("Character"));
        cut.FindAll(".ca-subject option").Should().HaveCount(4);
        Do(cut, () => cut.Find(".cw-instruction").Input("Say what you see."));
        cut.FindAll(".ca-trait input").Should().HaveCount(12, "nothing moves under the hands of somebody who types").And.OnlyContain(i => i.HasAttribute("disabled"));
    }

    [Fact]
    public void AnOwnText_IsKept_WhateverIsWrittenWith()
    {
        var setting = CaptionDialogSetting.Default with { Own = "Say it.", OwnMostWords = 40 };
        var cut = Open(Items(("a.png", null)), setting: setting);
        Do(cut, () => cut.Find(".cw-style").Change("own"));
        Instruction(cut).Should().Be("Say it.");
        Most(cut).Should().Be("40");
        Do(cut, () => cut.Find(".cw-most").Input("200"));
        Do(cut, () => cut.Find(".cw-most").Input("40"));
        Do(cut, () => cut.Find(".cw-style").Change("made"));

        Press(cut, "Write 1 caption");

        Settings.SavedCaptionDialogs.Should().Equal(setting with { MostWords = 40, OwnLeaveOut = "" });
    }

    // Review round 2: one key too many in the box, and the text from before was gone.
    [Theory]
    [InlineData("x", null)]
    [InlineData("", "Style")]
    public void ASlipInTheBox_DoesNotCostTheOwnText(string typed, string? subject)
    {
        var setting = CaptionDialogSetting.Default with { Own = "Say it.", OwnMostWords = 40 };
        var cut = Open(Items(("a.png", null)), setting: setting);

        Do(cut, () => cut.Find(".cw-instruction").Input(typed.Length == 0 ? "" : setting.Instruction + typed));
        Style(cut).Should().Be("Made from these choices, changed");
        if (subject is null) Do(cut, () => cut.Find(".cw-instruction").Input(setting.Instruction));
        else Do(cut, () => cut.Find(".ca-subject").Change(subject));
        Press(cut, "Write 1 caption");

        Settings.SavedCaptionDialogs.Should().ContainSingle().Which.Should().Match<CaptionDialogSetting>(s => s.Own == "Say it." && s.OwnMostWords == 40);
    }

    [Fact]
    public void WithoutATick_TheDialogSaysThatNothingIsLeftToDescribe()
    {
        var cut = Open(Items(("a.png", null)), setting: new CaptionDialogSetting(new CaptionAsk(CaptionSubject.Character, CaptionForm.Tags, CharacterTraits.Pose).Instruction, 50, ""));
        cut.Find(".ca-hint").TextContent.Should().StartWith("What is not ticked is left out");

        Do(cut, () => Trait(cut, "Pose and action").Change(false));

        cut.Find(".ca-hint").TextContent.Should().Be("Nothing is ticked: the captions will only say what kind of character it is.");
    }

    // What the file holds is not known then, and what is shown are defaults.
    [Fact]
    public void SettingsThatCouldNotBeRead_AreNotWrittenOver()
    {
        var cut = Render<WriteCaptionsDialog>(p => p.Add(d => d.Items, Items(("a.png", null))).Add(d => d.Selected, []).Add(d => d.Setting, CaptionDialogSetting.Default)
            .Add(d => d.IsUnread, true).Add(d => d.OnWrite, choice => _written.Add(choice)).Add(d => d.OnClose, () => _closed++));

        Press(cut, "Write 1 caption");

        _written.Should().ContainSingle();
        Settings.SavedCaptionDialogs.Should().BeEmpty();
    }

    private static IElement Trait(IRenderedComponent<WriteCaptionsDialog> cut, string name) =>
        cut.FindAll(".ca-trait").Single(l => l.TextContent.Trim() == name).QuerySelector("input")!;

    [Fact]
    public void WithoutAnInstruction_NothingIsWritten()
    {
        var cut = Open(Items(("a.png", null)));
        cut.Find(".cw-instruction").GetAttribute("maxlength").Should().Be("4000");

        Do(cut, () => cut.Find(".cw-instruction").Input("  "));

        Go(cut).HasAttribute("disabled").Should().BeTrue();
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Try it on this one").HasAttribute("disabled").Should().BeTrue();
    }

    [Theory]
    [InlineData("sks_robot, red", "sks_robot, blue", "sks_robot")]
    [InlineData("sks_robot, red", "a blue robot", "")]
    public void TheTriggerWord_IsTheOneTheCaptionsBeginWith(string first, string second, string trigger)
    {
        var cut = Open(Items(("a.png", first), ("b.png", second), ("c.png", null)));

        (cut.Find(".cw-trigger").GetAttribute("value") ?? "").Should().Be(trigger);
    }

    [Fact]
    public void Write_HandsOverHowTheyAreToBe_AndKeepsItForTheNextTime()
    {
        var cut = Open(Items(("a.png", null)), setting: new CaptionDialogSetting("Say it.", 40, "blurry"));
        cut.Find(".cw-most").GetAttribute("value").Should().Be("40");
        cut.Find(".cw-out").GetAttribute("value").Should().Be("blurry");
        Do(cut, () => cut.Find(".cw-trigger").Change(" sks "));
        Do(cut, () => cut.Find(".cw-most").Input("60"));
        Do(cut, () => cut.Find(".cw-out").Input("text, watermark"));

        Press(cut, "Write 1 caption");

        _written.Single().Wish.Should().Be(new CaptionWish("Say it.", "sks", 60, "text, watermark"));
        Settings.SavedCaptionDialogs.Should().Equal(new CaptionDialogSetting("Say it.", 60, "text, watermark") { Own = "Say it.", OwnMostWords = 60, OwnLeaveOut = "text, watermark" });
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-3")]
    [InlineData("many")]
    public void NoUsableNumberOfWords_IsNoLimit(string typed)
    {
        var cut = Open(Items(("a.png", null)), setting: new CaptionDialogSetting("Say it.", 40, ""));

        Do(cut, () => cut.Find(".cw-most").Input(typed));
        Press(cut, "Write 1 caption");

        _written.Single().Wish.MostWords.Should().BeNull();
    }

    [Fact]
    public void SettingsThatCannotBeSaved_DoNotStopTheWriting()
    {
        Settings.SaveError = new IOException("read-only");
        var cut = Open(Items(("a.png", null)));

        Press(cut, "Write 1 caption");

        _written.Should().ContainSingle();
    }

    // ---------- a try ----------

    [Fact]
    public void ATry_ShowsTheText_AndSavesNoCaption()
    {
        Writer.Try = (media, wish, _) => Task.FromResult($"{media.Name}: {wish.Instruction}");
        var cut = Open(Items(("a.png", "old"), ("b.png", null), ("c.png", null)), setting: new CaptionDialogSetting("Say it.", null, ""));
        cut.Find(".cw-out-text").TextContent.Should().Contain("It is not saved");

        Press(cut, "Try it on this one");

        cut.WaitForAssertion(() => cut.Find(".cw-out-text").TextContent.Trim().Should().Be("b.png: Say it."));
        Fixture.Content("Robot", 1).Items.Select(i => i.Caption).Should().Equal("old", "", "");
        Settings.SavedCaptionDialogs.Should().ContainSingle();

        Press(cut, "Another picture");
        cut.Find(".cw-out-text").TextContent.Should().Contain("It is not saved", "that text was about the picture before");
        Press(cut, "Try it on this one");
        cut.WaitForAssertion(() => cut.Find(".cw-out-text").TextContent.Trim().Should().Be("c.png: Say it."));
    }

    // A button that is turned off loses the keyboard focus to the page behind, and Esc closes nothing any more.
    [Fact]
    public void WhileATryRuns_ItsButtonKeepsTheFocus_AndStartsNoSecondOne()
    {
        var tries = 0;
        Writer.Try = (_, _, _) => { tries++; return new TaskCompletionSource<string>().Task; };
        var cut = Open(Items(("a.png", null)));
        Press(cut, "Try it on this one");
        cut.WaitForAssertion(() => tries.Should().Be(1), PatientWaits.Guard);

        var button = cut.FindAll(".cw-try button").Single(b => b.TextContent.Trim() == "Writing…");
        (button.HasAttribute("disabled"), button.GetAttribute("aria-disabled")).Should().Be((false, "true"));
        Press(cut, "Writing…");
        tries.Should().Be(1);
    }

    [Fact]
    public void ATryThatDoesNotWork_SaysWhy()
    {
        Writer.Try = (_, _, _) => Task.FromException<string>(new CaptionException("The engine did not answer."));
        var cut = Open(Items(("a.png", null)));

        Press(cut, "Try it on this one");

        cut.WaitForAssertion(() => cut.Find(".cw-try [role=alert]").TextContent.Should().Contain("The engine did not answer."));
    }

    [Fact]
    public async Task ClosingTheDialog_EndsTheTry_AndFreesTheCard()
    {
        CancellationToken asked = default;
        Writer.Try = (_, _, ct) =>
        {
            asked = ct;
            return new TaskCompletionSource<string>().Task.WaitAsync(ct);
        };
        var cut = Open(Items(("a.png", null)));
        Press(cut, "Try it on this one");
        cut.WaitForAssertion(() => Writer.Calls.Should().Contain("try"));
        cut.FindAll(".cw-try button")[0].TextContent.Trim().Should().Be("Writing…");

        Press(cut, "Cancel");
        await DisposeComponentsAsync();

        _closed.Should().Be(1);
        asked.IsCancellationRequested.Should().BeTrue();
        Writer.Calls.Should().EndWith("done trying");
    }

    // The run needs the model right away.
    [Fact]
    public async Task WritingAfterATry_LeavesTheModelLoaded()
    {
        var cut = Open(Items(("a.png", null)));
        Press(cut, "Try it on this one");
        cut.WaitForAssertion(() => cut.Find(".cw-out-text").TextContent.Should().Contain("a sample text"));

        Press(cut, "Write 1 caption");
        await DisposeComponentsAsync();

        Writer.Calls.Should().NotContain("done trying");
    }

    [Fact]
    public async Task WithoutATry_NothingHasToBeFreed()
    {
        var cut = Open(Items(("a.png", null)));

        Press(cut, "Cancel");
        await DisposeComponentsAsync();

        Writer.Calls.Should().BeEmpty();
    }

    [Fact]
    public void AModelLargerThanTheCard_IsSaidBeforeTheTry()
    {
        Writer.TooFull = () => Task.FromResult<CardIsFull?>(new CardIsFull(41 * EngineStates.GB, new CardMemory(30 * EngineStates.GB, [])) { TooSmallCardBytes = 32 * EngineStates.GB });
        var cut = Open(Items(("a.png", null)));

        Press(cut, "Try it on this one");

        cut.WaitForAssertion(() => cut.Find(".cw-try").TextContent.Should().Contain("41.0 GB").And.Contain("the card has 32.0 GB").And.NotContain("nearly full"));
    }

    [Fact]
    public void ACardThatIsNearlyFull_IsSaidBeforeTheTry()
    {
        Writer.TooFull = () => Task.FromResult<CardIsFull?>(new CardIsFull(11 * EngineStates.GB, new CardMemory(3 * EngineStates.GB, [])));
        var cut = Open(Items(("a.png", null)));

        Press(cut, "Try it on this one");
        cut.WaitForAssertion(() => cut.Find(".cw-try").TextContent.Should().Contain("3.0 GB").And.Contain("11.0 GB"));
        Writer.Calls.Should().NotContain("try");

        Press(cut, "Try it anyway");
        cut.WaitForAssertion(() => cut.Find(".cw-out-text").TextContent.Should().Contain("a sample text"));
        Writer.Calls.Should().Equal("too full", "anyway", "try");
    }

    // ---------- the user's own presets (#173) ----------

    private static readonly CaptionPreset Portraits = new("Portraits", "Describe the face.", 40, "hat"), Places = new("Places", "Say where it is.", null, "");

    // The guard against a second click counts from here.
    private readonly HandClock _clock = new();

    protected override TimeProvider Clock => _clock;

    private sealed class HandClock : TimeProvider
    {
        private long _now = 1;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _now;
        public void Advance(TimeSpan by) => _now += by.Ticks;
    }

    private IRenderedComponent<WriteCaptionsDialog> OpenWith(IReadOnlyList<CaptionPreset> presets, CaptionDialogSetting? setting = null)
    {
        Settings.Settings = Settings.Settings with { CaptionPresets = presets };
        return Open(Items(("a.png", null)), setting: setting);
    }

    private static CaptionDialogSetting As(CaptionPreset preset) => new(preset.Instruction, preset.MostWords, preset.LeaveOut) { Preset = preset.Name };

    private static void PickOne(IRenderedComponent<WriteCaptionsDialog> cut, string name) => Do(cut, () =>
        cut.Find(".cw-style").Change(cut.FindAll(".cw-style option").Single(o => o.TextContent == name).GetAttribute("value")));

    private static string LeaveOut(IRenderedComponent<WriteCaptionsDialog> cut) => cut.Find(".cw-out").GetAttribute("value") ?? "";

    private static string Said(IRenderedComponent<WriteCaptionsDialog> cut) => cut.Find(".cw-preset-said").TextContent;

    private static bool IsOff(IRenderedComponent<WriteCaptionsDialog> cut, string button) => cut.FindAll(".cw-presets button").Single(b => b.TextContent == button).HasAttribute("disabled");

    private IRenderedComponent<WriteCaptionsDialog> OpenAgain() => Open(Items(("a.png", null)), setting: Settings.Settings.CaptionDialog);

    private void LeftAt(CaptionDialogSetting setting) => Settings.Settings = Settings.Settings with { CaptionDialog = setting };

    private static void Name(IRenderedComponent<WriteCaptionsDialog> cut, string name) => Do(cut, () => cut.Find(".cw-name").Input(name));

    [Fact]
    public void ThePresets_StandAboveStudios_AndBringAllOfTheirs()
    {
        var cut = OpenWith([Portraits, Places]);
        cut.FindAll(".cw-style option").Select(o => o.TextContent).Take(4).Should().Equal("Made from these choices", "Portraits", "Places", CaptionStyles.All[0].Name);

        PickOne(cut, "Portraits");
        (Style(cut), Instruction(cut), Most(cut), LeaveOut(cut)).Should().Be(("Portraits", "Describe the face.", "40", "hat"));

        Press(cut, "Write 1 caption");
        _written.Single().Wish.Should().Be(new CaptionWish("Describe the face.", "", 40, "hat"));
        Settings.SavedCaptionDialogs.Should().Equal(As(Portraits) with { PlainMostWords = 200, PlainIsTyped = false, PlainLeaveOut = "" });
    }

    // Its number and its words belong to it.
    [Fact]
    public void WhoLeavesAPreset_GetsBackWhatStoodThereBefore()
    {
        var cut = OpenWith([Portraits, Places], CaptionDialogSetting.Default with { LeaveOut = "blurry" });
        PickOne(cut, "Portraits");
        PickOne(cut, "Places");
        (Most(cut), LeaveOut(cut)).Should().Be(("", ""));

        PickOne(cut, "Made from these choices");
        (Most(cut), LeaveOut(cut)).Should().Be(("200", "blurry"));
    }

    [Fact]
    public void AChangedPreset_SaysSo_AndIsKeptWhileOthersAreLookedAt()
    {
        var left = As(Portraits) with { PlainMostWords = 200, PlainIsTyped = false, PlainLeaveOut = "text" };
        var cut = OpenWith([Portraits], left);
        Style(cut).Should().Be("Portraits");
        IsOff(cut, "Save").Should().BeTrue("nothing is changed");

        Do(cut, () => cut.Find(".cw-instruction").Input("Describe the nose."));
        Style(cut).Should().Be("Portraits, changed");
        PickOne(cut, "Portraits");
        Instruction(cut).Should().Be("Describe the face.");
        PickOne(cut, "Portraits, changed");
        (Instruction(cut), Most(cut), LeaveOut(cut)).Should().Be(("Describe the nose.", "40", "hat"));

        PickOne(cut, "Portraits");
        Press(cut, "Write 1 caption");
        Settings.SavedCaptionDialogs.Should().Equal(left with { Own = "Describe the nose.", OwnMostWords = 40, OwnLeaveOut = "hat", OwnPreset = "Portraits" });
    }

    [Fact]
    public void Save_PutsTheChangeIntoThePreset()
    {
        var cut = OpenWith([Portraits, Places], As(Portraits));
        Do(cut, () => cut.Find(".cw-instruction").Input("Describe the nose."));

        Press(cut, "Save");

        Settings.Settings.CaptionPresets.Should().Equal(Portraits with { Instruction = "Describe the nose." }, Places);
        (Style(cut), Said(cut)).Should().Be(("Portraits", "“Portraits” is saved."));
        cut.FindAll(".cw-style option").Select(o => o.TextContent).Should().NotContain("Portraits, changed");
        IsOff(cut, "Save").Should().BeTrue();
    }

    [Fact]
    public void SaveAs_AsksForAName_AndSaysWhyItCannotBe()
    {
        var cut = OpenWith([Portraits]);
        (IsOff(cut, "Save"), IsOff(cut, "Rename…"), IsOff(cut, "Delete…")).Should().Be((true, true, true), "Studio's own stay as they are");
        PickOne(cut, CaptionStyles.All[1].Name);
        Do(cut, () => cut.Find(".cw-instruction").Input("Say what you see."));

        Press(cut, "Save as…");
        Press(cut, "Save");
        Said(cut).Should().Be("Give it a name.");
        Name(cut, "PORTRAITS");
        Press(cut, "Save");
        Said(cut).Should().Be("There is a preset of that name already. Choose another one.");
        cut.Find(".cw-name").GetAttribute("aria-invalid").Should().Be("true");
        Settings.Settings.CaptionPresets.Should().Equal(Portraits);

        Name(cut, " What I see ");
        Do(cut, () => cut.Find(".cw-name").KeyDown("Enter"));

        Settings.Settings.CaptionPresets.Should().Equal(Portraits, new CaptionPreset("What I see", "Say what you see.", null, ""));
        (Style(cut), Said(cut)).Should().Be(("What I see", "“What I see” is saved."));
        cut.FindAll(".cw-style option").Select(o => o.TextContent).Should().NotContain("Own instruction", "it has a name now");
        _written.Should().BeEmpty();
    }

    [Fact]
    public void Rename_KeepsItsPlaceAndItsText()
    {
        var cut = OpenWith([Portraits, Places], As(Portraits));
        Press(cut, "Rename…");
        cut.Find(".cw-name").GetAttribute("value").Should().Be("Portraits");
        Name(cut, "Faces");

        Press(cut, "Rename");

        Settings.Settings.CaptionPresets.Should().Equal(Portraits with { Name = "Faces" }, Places);
        Style(cut).Should().Be("Faces");
    }

    [Fact]
    public void Delete_AsksFirst_AndLeavesTheText()
    {
        var cut = OpenWith([Portraits, Places], As(Portraits));
        Press(cut, "Delete…");
        cut.Find(".cw-ask").TextContent.Should().Be("Delete “Portraits”?");

        Press(cut, "Delete");
        Settings.Settings.CaptionPresets.Should().HaveCount(2, "that was the second click of a double-click");

        _clock.Advance(TimeSpan.FromSeconds(1));
        Press(cut, "Delete");

        Settings.Settings.CaptionPresets.Should().Equal(Places);
        (Style(cut), Instruction(cut), Said(cut)).Should().Be(("Own instruction", "Describe the face.", "“Portraits” is deleted. Its text is still in the box."));
    }

    // The question was about the one that was there.
    [Fact]
    public void AnotherPreset_EndsTheQuestion()
    {
        var cut = OpenWith([Portraits, Places], As(Portraits));
        Press(cut, "Delete…");
        PickOne(cut, "Places");

        cut.FindAll(".cw-ask").Should().BeEmpty();
        Settings.Settings.CaptionPresets.Should().HaveCount(2);
    }

    [Fact]
    public void Esc_EndsTheQuestionAlone()
    {
        var cut = OpenWith([Portraits], As(Portraits));
        Press(cut, "Save as…");

        Do(cut, () => cut.Find(".cw-name").KeyDown("Escape"));

        cut.FindAll(".cw-name").Should().BeEmpty();
        _closed.Should().Be(0);
    }

    // Another window has done it meanwhile.
    [Fact]
    public void APresetThatIsGone_IsSaid_AndNothingIsLost()
    {
        var cut = OpenWith([Portraits], As(Portraits));
        Do(cut, () => cut.Find(".cw-instruction").Input("Describe the nose."));
        Settings.Settings = Settings.Settings with { CaptionPresets = [Places] };

        Press(cut, "Save");

        Settings.Settings.CaptionPresets.Should().Equal(Places);
        Said(cut).Should().Be("“Portraits” is not there any more. Use “Save as…” to keep this text.");
        Instruction(cut).Should().Be("Describe the nose.");
    }

    [Fact]
    public void WhatCannotBeSaved_IsSaid_AndStays()
    {
        var cut = OpenWith([Portraits], As(Portraits));
        Press(cut, "Save as…");
        Name(cut, "Mine");
        Settings.SaveError = new IOException("read-only");

        Press(cut, "Save");

        Said(cut).Should().Be("It could not be saved: read-only");
        cut.Find(".cw-name").GetAttribute("value").Should().Be("Mine");
    }

    // A text that was made from the choices goes on following them.
    [Fact]
    public void AChoice_ChangesAPresetThatWasMadeFromThem()
    {
        var knight = new CaptionPreset("Knight", CaptionAsk.Default.Instruction, 60, "");
        var cut = OpenWith([knight, Portraits], As(knight));
        Do(cut, () => cut.Find(".ca-form").Change("Tags"));
        (Style(cut), Most(cut)).Should().Be(("Knight, changed", "60"));

        PickOne(cut, "Portraits");
        Do(cut, () => cut.Find(".ca-form").Change("Sentences"));
        Style(cut).Should().Be("Made from these choices", "nothing of its text is left");
    }

    [Fact]
    public void EveryPresetButton_SaysWhatItDoes()
    {
        var cut = OpenWith([Portraits], As(Portraits));
        cut.FindAll(".cw-presets button").Should().HaveCount(4).And.OnlyContain(b => !string.IsNullOrWhiteSpace(b.GetAttribute("title")));
        foreach (var question in new[] { "Rename…", "Save as…", "Delete…" })
        {
            Press(cut, question);
            cut.FindAll(".cw-presets button, .cw-name").Should().OnlyContain(e => !string.IsNullOrWhiteSpace(e.GetAttribute("title")));
            Do(cut, () => cut.FindAll(".cw-presets button").Single(b => b.TextContent == "Cancel").Click());
        }
    }

    // ---------- what review round 1 of #173 found ----------

    [Fact]
    public void WhatWasSaved_IsThere_WhenTheWindowIsOpenedAgain()
    {
        LeftAt(As(Portraits) with { Own = "My long own text." });
        var cut = OpenWith([Portraits, Places], Settings.Settings.CaptionDialog);
        Do(cut, () => cut.Find(".cw-instruction").Input("Describe the nose."));
        Press(cut, "Save");

        var again = OpenAgain();
        (Style(again), Instruction(again), IsOff(again, "Save")).Should().Be(("Portraits", "Describe the nose.", true));

        Press(again, "Rename…");
        Name(again, "Faces");
        Press(again, "Rename");
        Style(OpenAgain()).Should().Be("Faces");
        Settings.Settings.CaptionDialog.Own.Should().Be("My long own text.");
    }

    // Also when Studio's own choices have made its text.
    [Fact]
    public void AChangedOne_IsFoundUnderItsNewName()
    {
        var knight = new CaptionPreset("Knight", CaptionAsk.Default.Instruction, 60, "");
        LeftAt(As(knight));
        var cut = OpenWith([knight], As(knight));
        Do(cut, () => cut.Find(".cw-most").Input("70"));
        Press(cut, "Rename…");
        Name(cut, "Rider");
        Press(cut, "Rename");
        Style(cut).Should().Be("Rider, changed");
        Style(OpenAgain()).Should().Be("Rider");
    }

    [Fact]
    public void TheGeneralWordsToLeaveOut_AreThere_AfterARunWithAPreset()
    {
        var cut = OpenWith([Places], CaptionDialogSetting.Default with { MostWords = 120, LeaveOut = "text, watermark" });
        PickOne(cut, "Places");
        Press(cut, "Write 1 caption");

        var again = OpenAgain();
        (Style(again), LeaveOut(again)).Should().Be(("Places", ""));
        PickOne(again, "Made from these choices");
        (Most(again), LeaveOut(again)).Should().Be(("120", "text, watermark"));
    }

    [Fact]
    public void WhoOnlyLooksAtHisOwnText_KeepsTheGeneralWordsToLeaveOut()
    {
        var cut = OpenWith([], CaptionDialogSetting.Default with { LeaveOut = "text, watermark", Own = "Mine.", OwnMostWords = 30, OwnLeaveOut = "" });
        PickOne(cut, "Own instruction");
        (Most(cut), LeaveOut(cut)).Should().Be(("30", ""));
        PickOne(cut, "Made from these choices");
        (Most(cut), LeaveOut(cut)).Should().Be(("200", "text, watermark"));
    }

    private IRenderedComponent<WriteCaptionsDialog> DeleteFirst(CaptionPreset preset, CaptionDialogSetting setting)
    {
        LeftAt(setting);
        var cut = OpenWith([preset, Places], setting);
        if (setting.Preset is null) PickOne(cut, preset.Name);
        Press(cut, "Delete…");
        _clock.Advance(TimeSpan.FromSeconds(1));
        Press(cut, "Delete");
        return cut;
    }

    [Fact]
    public void AfterADelete_TheGeneralOnesComeBack_AndTheOwnTextIsKept()
    {
        var cut = DeleteFirst(Portraits, CaptionDialogSetting.Default with { LeaveOut = "text, watermark", Own = "My long own text." });
        PickOne(cut, "Made from these choices");
        (Most(cut), LeaveOut(cut)).Should().Be(("200", "text, watermark"));
        PickOne(cut, "Own instruction");
        Instruction(cut).Should().Be("My long own text.");
    }

    [Fact]
    public void ADeletedOne_TakesNobodysPlace_AtTheNextOpeningEither()
    {
        DeleteFirst(Portraits, As(Portraits) with { Own = "My long own text.", PlainLeaveOut = "text", PlainMostWords = 200 });
        var cut = OpenAgain();
        PickOne(cut, "Places");
        PickOne(cut, "Own instruction");
        Instruction(cut).Should().Be("My long own text.");
    }

    [Fact]
    public void ADeletedOne_ThatIsWrittenOnIn_IsTheUsersOwn()
    {
        var cut = DeleteFirst(Portraits, As(Portraits) with { Own = "My long own text." });
        Do(cut, () => cut.Find(".cw-instruction").Input("Describe the face and the hands."));
        PickOne(cut, "Places");
        PickOne(cut, "Another own instruction");
        Instruction(cut).Should().Be("Describe the face and the hands.");
        PickOne(cut, "Own instruction");
        Instruction(cut).Should().Be("My long own text.");
    }

    // What is left of it is what the choices make, and the list says so at once: nothing could be picked to bring the others back.
    [Fact]
    public void ADeletedOneMadeFromTheChoices_LeavesNothingOfItsOwn()
    {
        var cut = DeleteFirst(new CaptionPreset("Knight", CaptionAsk.Default.Instruction, 60, "hat"), CaptionDialogSetting.Default with { LeaveOut = "text" });
        (Style(cut), Most(cut), LeaveOut(cut)).Should().Be(("Made from these choices", "200", "text"));
    }

    [Fact]
    public void AnotherNumber_DoesNotTakeTheOwnTextsPlace()
    {
        var cut = OpenWith([Portraits, Places], As(Portraits) with { Own = "My long own text." });
        Do(cut, () => cut.Find(".cw-most").Input("50"));
        Style(cut).Should().Be("Portraits, changed");
        PickOne(cut, "Places");
        PickOne(cut, "Own instruction");
        Instruction(cut).Should().Be("My long own text.");
    }

    // Another window has deleted it.
    [Fact]
    public void ARenameOfOneThatIsGone_EndsTheQuestion_AndTheListIsRight()
    {
        var cut = OpenWith([Portraits], As(Portraits));
        Press(cut, "Rename…");
        Name(cut, "Faces");
        Settings.Settings = Settings.Settings with { CaptionPresets = [Places] };
        Press(cut, "Rename");
        cut.FindAll(".cw-name").Should().BeEmpty();
        (Style(cut), Said(cut)).Should().Be(("Own instruction", "“Portraits” is not there any more. Use “Save as…” to keep this text."));
    }

    // Another window has changed it.
    [Fact]
    public void ARefusedName_StillBringsWhatTheListIsNow()
    {
        var cut = OpenWith([Portraits, Places], As(Portraits));
        Settings.Settings = Settings.Settings with { CaptionPresets = [Portraits with { Instruction = "Other." }, Places] };
        Press(cut, "Save as…");
        Name(cut, "Places");
        Press(cut, "Save");
        (Style(cut), cut.FindAll(".cw-name").Count).Should().Be(("Portraits, changed", 1));
    }

    // "Save" must not be off while the change stands there.
    [Fact]
    public void WhatIsTyped_CountsAtOnce_AndEndsWhatWasSaid()
    {
        var cut = OpenWith([Portraits], As(Portraits));
        Do(cut, () => cut.Find(".cw-out").Input("hat "));
        LeaveOut(cut).Should().Be("hat ", "a blank may be followed by a word");
        IsOff(cut, "Save").Should().BeTrue();
        Do(cut, () => cut.Find(".cw-out").Input("hat, text"));
        Press(cut, "Save");
        Settings.Settings.CaptionPresets.Single().LeaveOut.Should().Be("hat, text");
        Said(cut).Should().NotBeEmpty();
        Do(cut, () => cut.Find(".cw-most").Input("50"));
        (Said(cut), IsOff(cut, "Save")).Should().Be(("", false));
    }

    [Fact]
    public void TicksInAPreset_DoNotCostTheUsersOwnText()
    {
        var knight = new CaptionPreset("Knight", new CaptionAsk(CaptionSubject.Character, CaptionForm.Sentences, CaptionAsk.UsuallyNamed).Instruction, 200, "");
        var cut = OpenWith([knight, Places], CaptionDialogSetting.Default with { Own = "My long own text." });
        PickOne(cut, "Knight");
        Do(cut, () => cut.FindAll(".ca-trait input")[0].Change(true));
        Press(cut, "Write 1 caption");
        Settings.Settings.CaptionDialog.Own.Should().Be("My long own text.");
    }

    [Theory]
    [InlineData("200")]
    [InlineData("50")]
    public void ATypedNumberBesideAStyle_IsThereAgain(string typed)
    {
        var cut = OpenWith([]);
        PickOne(cut, "Detailed description");
        Do(cut, () => cut.Find(".cw-most").Input(typed));
        Press(cut, "Write 1 caption");
        Settings.Settings.CaptionDialog.MostWords.Should().Be(int.Parse(typed));
        Most(OpenAgain()).Should().Be(typed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("50")]
    [InlineData("120")]
    public void TheGeneralTypedNumber_OutlivesAPresetAndAnOpening(string typed)
    {
        var cut = OpenWith([Portraits]);
        Do(cut, () => cut.Find(".cw-most").Input(typed));
        PickOne(cut, "Portraits");
        Press(cut, "Write 1 caption");
        var again = OpenAgain();
        PickOne(again, "Made from these choices");
        Most(again).Should().Be(typed);
    }

    [Fact]
    public void SavedAsAndClosed_ThenChanged_TheGeneralOnesAreStillThere()
    {
        LeftAt(new CaptionDialogSetting("My text.", 300, "x"));
        var cut = OpenWith([], Settings.Settings.CaptionDialog);
        Press(cut, "Save as…"); Name(cut, "Mine"); Press(cut, "Save");
        var two = OpenAgain();
        Style(two).Should().Be("Mine");
        Do(two, () => two.Find(".cw-out").Input("y"));
        Press(two, "Save");
        PickOne(two, "Made from these choices");
        (Most(two), LeaveOut(two)).Should().Be(("300", "x"));
    }

    [Fact]
    public void ANewPresetWithADeletedOnesName_DoesNotInheritItsText()
    {
        var cut = DeleteFirst(Portraits, As(Portraits));
        Do(cut, () => cut.Find(".cw-instruction").Input("Something else."));
        Press(cut, "Save as…"); Name(cut, "Portraits"); Press(cut, "Save");
        var again = OpenAgain();
        (Style(again), Instruction(again)).Should().Be((CaptionStyles.Own, Portraits.Instruction));
        IsOff(again, "Save").Should().BeTrue();
        CaptionPresets.Find(Settings.Settings.CaptionPresets, "Portraits")!.Instruction.Should().Be("Something else.");
    }

    [Fact]
    public void ATextThatWasChangedAfterItWasSaved_IsKeptBesideThePreset()
    {
        var cut = OpenWith([]);
        Do(cut, () => cut.Find(".cw-instruction").Input("Mine, long."));
        PickOne(cut, "Made from these choices");
        PickOne(cut, "Own instruction");
        Press(cut, "Save as…"); Name(cut, "P"); Press(cut, "Save");
        Do(cut, () => cut.Find(".cw-instruction").Input("Mine, longer."));
        PickOne(cut, "P");
        PickOne(cut, "P, changed");
        Instruction(cut).Should().Be("Mine, longer.");
    }

    // ---------- the own text and number outlive what happens to presets ----------

    private static readonly CaptionDialogSetting WithMine = CaptionDialogSetting.Default with { Own = "My long own text.", OwnMostWords = 33, OwnLeaveOut = "o" };

    private static void TypeBehind(IRenderedComponent<WriteCaptionsDialog> cut, string typed) => Do(cut, () => cut.Find(".cw-instruction").Input(Instruction(cut) + typed));

    private static IEnumerable<string> Kept(IRenderedComponent<WriteCaptionsDialog> cut) => cut.FindAll(".cw-style option").Skip(1 + cut.FindAll(".cw-style option").Count(o => o.GetAttribute("value")!.StartsWith("preset:", StringComparison.Ordinal)) + CaptionStyles.All.Count).Select(o => o.TextContent);

    // #163: one letter typed into the choices' text, "Made from these choices" picked to put it right, written. The own text was gone.
    [Fact]
    public void ASlip_PutRightWithTheList_DoesNotCostTheOwnText()
    {
        LeftAt(WithMine);
        var cut = OpenAgain();
        TypeBehind(cut, "x");
        Kept(cut).Should().Equal("Own instruction", "Made from these choices, changed");
        PickOne(cut, "Made from these choices");
        Press(cut, "Write 1 caption");

        var again = OpenAgain();
        PickOne(again, "Own instruction");
        (Instruction(again), Most(again), LeaveOut(again)).Should().Be(("My long own text.", "33", "o"));
    }

    // The same again and again, and also out of the slip itself.
    [Fact]
    public void TheNextSlips_DoNotCostItEither()
    {
        LeftAt(WithMine);
        var cut = OpenAgain();
        foreach (var name in new[] { "Made from these choices", "Detailed description", "Made from these choices" })
        {
            PickOne(cut, name);
            TypeBehind(cut, "x");
        }

        PickOne(cut, "Own instruction");
        Instruction(cut).Should().Be("My long own text.");
        Kept(cut).Should().Equal("Own instruction", "Made from these choices, changed");
    }

    // Somebody changes the made text on purpose, looks at a style, and wants it back: that must not be lost either.
    [Fact]
    public void AMadeTextChangedOnPurpose_ComesBackToo()
    {
        LeftAt(WithMine);
        var cut = OpenAgain();
        TypeBehind(cut, " Name the hat.");
        Do(cut, () => cut.Find(".cw-most").Input("70"));
        var mine = Instruction(cut);
        PickOne(cut, "Detailed description");
        PickOne(cut, "Made from these choices, changed");
        (Style(cut), Instruction(cut), Most(cut)).Should().Be(("Made from these choices, changed", mine, "70"));
        Press(cut, "Try it on this one");

        var again = OpenAgain();
        (Style(again), Instruction(again)).Should().Be(("Made from these choices, changed", mine));
        PickOne(again, "Detailed description");
        PickOne(again, "Made from these choices, changed");
        (Instruction(again), Most(again)).Should().Be((mine, "70"));
    }

    // Each of the two goes on being what it is when it is written on.
    [Fact]
    public void WhatIsPickedAndWrittenOn_StaysInItsPlace()
    {
        LeftAt(WithMine with { Other = new KeptCaption("Describe the nose.", 40, "", "Detailed description") });
        var cut = OpenAgain();
        PickOne(cut, "Detailed description, changed");
        TypeBehind(cut, " And the ear.");
        PickOne(cut, "Own instruction");
        TypeBehind(cut, " Longer.");
        PickOne(cut, "Detailed description, changed");
        Instruction(cut).Should().Be("Describe the nose. And the ear.");
        PickOne(cut, "Own instruction");
        Instruction(cut).Should().Be("My long own text. Longer.");
    }

    // What the captions were written with last is the user's own from then on: the next slip costs the one before it, never this one.
    [Fact]
    public void TheTextCaptionsWereWrittenWith_IsTheUsersOwn()
    {
        LeftAt(WithMine);
        var cut = OpenAgain();
        PickOne(cut, "Detailed description");
        TypeBehind(cut, " Name the hat.");
        var mine = Instruction(cut);
        Press(cut, "Write 1 caption");

        var again = OpenAgain();
        (Style(again), Instruction(again)).Should().Be(("Own instruction", mine));
        Kept(again).Should().Equal("Own instruction", "Another own instruction");
        PickOne(again, "Another own instruction");
        Instruction(again).Should().Be("My long own text.");
        PickOne(again, "Made from these choices");
        TypeBehind(again, "x");
        PickOne(again, "Own instruction");
        Instruction(again).Should().Be(mine);
    }

    // Review round 1. The own text gets a name, and the other one is the only one that is left: it is the user's own then, or the next two slips cost it.
    [Fact]
    public void WhenTheOwnTextGetsAName_TheOtherOneIsTheOwn()
    {
        LeftAt(WithMine with { Other = new KeptCaption("Describe the nose.", 40, "", "Detailed description") });
        var cut = OpenAgain();
        PickOne(cut, "Own instruction");
        Press(cut, "Save as…"); Name(cut, "Mine"); Press(cut, "Save");
        Kept(cut).Should().Equal("Own instruction");
        PickOne(cut, "Own instruction");
        Press(cut, "Write 1 caption");

        var again = OpenAgain();
        foreach (var typed in new[] { "x", "y" })
        {
            PickOne(again, "Made from these choices");
            TypeBehind(again, typed);
        }

        PickOne(again, "Own instruction");
        (Instruction(again), Most(again)).Should().Be(("Describe the nose.", "40"));
    }

    // Review round 2: one tick after the other made two texts nobody asked to keep, and a text that was written later stood behind them, where the next slip costs it.
    [Fact]
    public void Ticks_AreOneText_AndGiveWayToAWrittenOne()
    {
        var knight = new CaptionPreset("Knight", new CaptionAsk(CaptionSubject.Character, CaptionForm.Sentences, CaptionAsk.UsuallyNamed).Instruction, 200, "");
        var cut = OpenWith([knight]);
        PickOne(cut, "Knight");
        foreach (var i in new[] { 0, 1, 2 })
        {
            Do(cut, () => cut.FindAll(".ca-trait input")[i].Change(true));
            (Style(cut), Kept(cut).Count()).Should().Be(("Knight, changed", 1));
        }

        PickOne(cut, "Detailed description");
        Do(cut, () => cut.Find(".cw-instruction").Input("I have written this."));
        PickOne(cut, "Detailed description");
        TypeBehind(cut, "x");
        PickOne(cut, "Made from these choices");
        PickOne(cut, "Own instruction");
        Instruction(cut).Should().Be("I have written this.");
    }

    // Review round 3: the next choice has to change the text that was picked, and not the one before it.
    [Fact]
    public void AKeptTextMadeFromTheChoices_BringsItsChoices()
    {
        var knight = new CaptionPreset("Knight", new CaptionAsk(CaptionSubject.Character, CaptionForm.Sentences, CaptionAsk.UsuallyNamed).Instruction, 200, "");
        var style = new CaptionPreset("Brush", new CaptionAsk(CaptionSubject.Style, CaptionForm.Sentences, CaptionAsk.UsuallyNamed).Instruction, 200, "");
        var cut = OpenWith([knight, style]);
        PickOne(cut, "Knight");
        Do(cut, () => cut.FindAll(".ca-trait input")[0].Change(true));
        PickOne(cut, "Brush");
        PickOne(cut, "Knight, changed");
        cut.Find(".ca-subject").GetAttribute("value").Should().Be("Character");
        cut.FindAll(".ca-trait input")[0].HasAttribute("checked").Should().BeTrue();
    }

    // The preset was deleted in another window, and this one had written its name back.
    [Fact]
    public void ANameThatIsNobodysAnyMore_IsNotTakenFromTheFile()
    {
        var left = WithMine with { OwnPreset = "Faces", Other = new KeptCaption("Describe the nose.", 40, "", "Portraits") };
        LeftAt(left);
        var cut = OpenWith([Places], left);
        foreach (var name in new[] { "Portraits", "Faces" })
        {
            PickOne(cut, "Places");
            Press(cut, "Save as…"); Name(cut, name); Press(cut, "Save");
        }

        Kept(cut).Should().Equal("Own instruction", "Another own instruction");
    }

    // The deleted one had the very text of one of Studio's.
    [Fact]
    public void AfterADelete_AChangedText_IsCalledByStudiosName()
    {
        var cut = DeleteFirst(new CaptionPreset("Long", CaptionStyles.All[3].Instruction, 60, ""), WithMine);
        Style(cut).Should().Be("Detailed description");
        TypeBehind(cut, "x");
        Style(cut).Should().Be("Detailed description, changed");
    }

    // The text was in the box while its preset was deleted, and it had the dead name again when it was left.
    [Fact]
    public void AfterADelete_TheOtherTextInTheBox_WasMadeFromNone()
    {
        var left = As(Portraits) with { Instruction = "Describe the nose.", Own = "My long own text.", OwnLeaveOut = "", Other = new KeptCaption("Describe the nose.", 40, "hat", "Portraits") };
        var cut = DeleteFirst(Portraits, left);
        PickOne(cut, "Places");
        Press(cut, "Save as…"); Name(cut, "Portraits"); Press(cut, "Save");
        Kept(cut).Should().Equal("Own instruction", "Another own instruction");
        PickOne(cut, "Another own instruction");
        (Instruction(cut), IsOff(cut, "Save")).Should().Be(("Describe the nose.", true), "it has nothing to do with the new preset");
    }

    // Saved with the preset's name in another case. The name is nobody's any more once that preset is gone.
    [Fact]
    public void AfterADelete_TheOtherText_WasMadeFromNone()
    {
        var cut = DeleteFirst(Portraits, As(Portraits) with { Own = "My long own text.", Other = new KeptCaption("Describe the nose.", 40, "", "portraits") });
        Kept(cut).Should().Equal("Own instruction", "Another own instruction");
        PickOne(cut, "Places");
        Press(cut, "Save as…"); Name(cut, "Portraits"); Press(cut, "Save");
        Kept(cut).Should().Equal("Own instruction", "Another own instruction");
    }

    // A preset that was changed is the other text, too, and follows its preset.
    [Fact]
    public void AChangedPreset_IsKeptBesideTheOwnText_UnderItsNewName()
    {
        LeftAt(WithMine);
        var cut = OpenWith([Portraits, Places], WithMine);
        PickOne(cut, "Portraits");
        TypeBehind(cut, " And the hands.");
        PickOne(cut, "Portraits");
        Kept(cut).Should().Equal("Own instruction", "Portraits, changed");
        Press(cut, "Rename…"); Name(cut, "Faces"); Press(cut, "Rename");
        Kept(cut).Should().Equal("Own instruction", "Faces, changed");
        PickOne(cut, "Faces, changed");
        (Style(cut), Instruction(cut)).Should().Be(("Faces, changed", "Describe the face. And the hands."));
        Press(cut, "Save");
        Kept(cut).Should().Equal(["Own instruction"], "it has a name now");
        PickOne(cut, "Own instruction");
        Instruction(cut).Should().Be("My long own text.");
    }

    // number changed in a preset, preset deleted, something else picked
    [Fact]
    public void DeletingAPresetWithAnotherNumber_KeepsTheOwnText()
    {
        var cut = DeleteFirstAfter(Portraits, WithMine, c => Do(c, () => c.Find(".cw-most").Input("41")));
        PickOne(cut, "Made from these choices");
        PickOne(cut, "Own instruction");
        Instruction(cut).Should().Be("My long own text.");
    }

    private IRenderedComponent<WriteCaptionsDialog> DeleteFirstAfter(CaptionPreset preset, CaptionDialogSetting setting, Action<IRenderedComponent<WriteCaptionsDialog>> change)
    {
        LeftAt(setting);
        var cut = OpenWith([preset, Places], setting);
        PickOne(cut, preset.Name);
        change(cut);
        Press(cut, "Delete…");
        _clock.Advance(TimeSpan.FromSeconds(1));
        Press(cut, "Delete");
        return cut;
    }

    // written with P, P deleted, a new P made, closed; opened again, the new P picked and written
    [Fact]
    public void ANewPresetWithADeletedOnesName_DoesNotCostTheOwnText()
    {
        var left = As(Portraits) with { Own = "My long own text.", OwnMostWords = 33, OwnLeaveOut = "o", PlainLeaveOut = "", PlainMostWords = 200, PlainIsTyped = false };
        var cut = DeleteFirst(Portraits, left);
        Do(cut, () => cut.Find(".cw-instruction").Input("Something else."));
        Press(cut, "Save as…"); Name(cut, "Portraits"); Press(cut, "Save");
        Settings.Settings.CaptionDialog.Own.Should().Be("My long own text.");
        var again = OpenAgain();
        PickOne(again, "Portraits");
        Press(again, "Write 1 caption");
        Settings.Settings.CaptionDialog.Own.Should().Be("My long own text.");
    }

    // the same with another name for the new one
    [Fact]
    public void ANewPresetWithAnotherName_DoesNotCostTheOwnText()
    {
        var left = As(Portraits) with { Own = "My long own text.", OwnMostWords = 33, OwnLeaveOut = "o", PlainLeaveOut = "", PlainMostWords = 200, PlainIsTyped = false };
        var cut = DeleteFirst(Portraits, left);
        Do(cut, () => cut.Find(".cw-instruction").Input("Something else."));
        Press(cut, "Save as…"); Name(cut, "Faces"); Press(cut, "Save");
        var again = OpenAgain();
        PickOne(again, "Faces");
        Press(again, "Write 1 caption");
        Settings.Settings.CaptionDialog.Own.Should().Be("My long own text.");
    }

    // the kept one is a preset with another number; that number is changed once more
    [Fact]
    public void TheNumberOfTheKeptOne_CanBeChangedAgain()
    {
        var cut = OpenWith([Portraits, Places]);
        PickOne(cut, "Portraits");
        Do(cut, () => cut.Find(".cw-most").Input("30"));
        PickOne(cut, "Places");
        PickOne(cut, "Portraits, changed");
        Most(cut).Should().Be("30");
        Do(cut, () => cut.Find(".cw-most").Input("25"));
        PickOne(cut, "Places");
        PickOne(cut, "Portraits, changed");
        Most(cut).Should().Be("25");
    }

    // tried or written with a changed preset, then Save as, closed, opened again
    [Fact]
    public void SavedAsFromAChangedPreset_ComesBackUnderItsName()
    {
        var left = As(Portraits) with { Instruction = "Describe the nose.", PlainLeaveOut = "", PlainMostWords = 200, PlainIsTyped = false, Own = "Describe the nose.", OwnMostWords = 40, OwnLeaveOut = "hat", OwnPreset = "Portraits" };
        LeftAt(left);
        var cut = OpenWith([Portraits], left);
        Press(cut, "Save as…"); Name(cut, "Noses"); Press(cut, "Save");
        Style(cut).Should().Be("Noses");
        Style(OpenAgain()).Should().Be("Noses");
    }

    // 200 typed beside a style, an opening, a run with a preset, an opening, the style again
    [Fact]
    public void ATypedNumberBesideAStyle_OutlivesAPreset()
    {
        var cut = OpenWith([Portraits]);
        PickOne(cut, "Detailed description");
        Do(cut, () => cut.Find(".cw-most").Input("200"));
        Press(cut, "Write 1 caption");
        var two = OpenAgain();
        PickOne(two, "Portraits");
        Press(two, "Write 1 caption");
        var three = OpenAgain();
        PickOne(three, "Detailed description");
        Most(three).Should().Be("200");
    }

    // the same in one opening
    [Fact]
    public void ATypedNumberBesideAStyle_OutlivesAPreset_InOneOpening()
    {
        var cut = OpenWith([Portraits]);
        PickOne(cut, "Detailed description");
        Do(cut, () => cut.Find(".cw-most").Input("200"));
        PickOne(cut, "Portraits");
        Press(cut, "Write 1 caption");
        var three = OpenAgain();
        PickOne(three, "Detailed description");
        Most(three).Should().Be("200");
    }

    // another window deleted it, only the number was changed here
    [Fact]
    public void AnotherWindowDeletedThePreset_KeepsTheOwnText()
    {
        LeftAt(WithMine);
        var cut = OpenWith([Portraits, Places], WithMine);
        PickOne(cut, "Portraits");
        Do(cut, () => cut.Find(".cw-most").Input("41"));
        Settings.Settings = Settings.Settings with { CaptionPresets = [Places] };
        Press(cut, "Save");
        PickOne(cut, "Places");
        PickOne(cut, "Own instruction");
        Instruction(cut).Should().Be("My long own text.");
    }

    // another case of the name
    [Fact]
    public void OnlyTheCase_IsRenamed()
    {
        var left = As(Portraits) with { Instruction = "Describe the nose.", PlainLeaveOut = "", PlainMostWords = 200, PlainIsTyped = false, Own = "Describe the nose.", OwnMostWords = 40, OwnLeaveOut = "hat", OwnPreset = "Portraits" };
        LeftAt(left);
        var cut = OpenWith([Portraits, Places], left);
        Press(cut, "Rename…"); Name(cut, "PORTRAITS"); Press(cut, "Rename");
        Settings.Settings.CaptionPresets[0].Should().Be(Portraits with { Name = "PORTRAITS" });
        var again = OpenAgain();
        Style(again).Should().Be("PORTRAITS, changed");
        PickOne(again, "Places");
        PickOne(again, "PORTRAITS, changed");
        Instruction(again).Should().Be("Describe the nose.");
    }

    // Both windows hear keys: Esc must close the upper one alone (#201).
    [Fact]
    public void TheHelpWithTheTriggerWord_LiesOverTheWindow()
    {
        var cut = Open(Items(("a.png", null)));

        Press(cut, "Do I need one?");
        cut.FindAll(".dlg").Should().HaveCount(2);
        cut.FindAll(".dlg .dlg").Should().BeEmpty("the keys of the inner one would reach both");
        Do(cut, () => cut.FindAll(".dlg")[1].KeyDown("Escape"));
        cut.FindAll(".dlg").Should().ContainSingle();

        Press(cut, "Do I need one?");
        Do(cut, () => cut.Find(".tw-word").Input("lenavaro"));
        Do(cut, () => cut.FindAll(".dlg-go")[^1].Click());

        cut.FindAll(".dlg").Should().ContainSingle();
        cut.Find(".cw-trigger").GetAttribute("value").Should().Be("lenavaro");
    }

    // The help opens as it was left, and speaks of what this LoRA learns (#201).
    [Fact]
    public void TheHelp_KnowsThatThereIsNoWord_AndWhatTheLoraLearns()
    {
        var cut = Open(Items(("a.png", null)));
        Do(cut, () => cut.Find(".ca-subject").Change("Concept"));

        Do(cut, () => cut.Find(".tw-link").Click());
        cut.Find(".tw-three").TextContent.Should().Contain("It may turn up in pictures that do not ask for it.", "it is a concept");
        Do(cut, () => cut.Find(".tw-opt input[value=None]").Change("None"));
        Do(cut, () => cut.FindAll(".dlg-go")[^1].Click());
        Do(cut, () => cut.Find(".tw-link").Click());

        cut.Find(".tw-opt input[value=None]").HasAttribute("checked").Should().BeTrue();
    }

    // ---------- what the check knows of the character (#215) ----------

    private static readonly CaptionAsk UsualCharacter = new(CaptionSubject.Character, CaptionForm.Sentences, CaptionAsk.UsuallyNamed);

    private static readonly CaptionPreset Knight = new("Knight", (UsualCharacter with { Named = CharacterTraits.Hair | CharacterTraits.Pose }).Instruction, 200, "");

    private CheckSettings _known = CheckSettings.Default with { Belongs = new Belonging(LoraKind.Character, SetTraits.Hair | SetTraits.Accessories, MayChange: SetTraits.Eyes) };

    private IRenderedComponent<WriteCaptionsDialog> OpenKnown(CaptionDialogSetting? setting = null, bool isCheckRead = true) =>
        Render<WriteCaptionsDialog>(p => p
            .Add(d => d.Items, Items(("a.png", null))).Add(d => d.Selected, []).Add(d => d.Setting, setting ?? new CaptionDialogSetting(UsualCharacter.Instruction, 200, "")).Add(d => d.Presets, Settings.Settings.CaptionPresets)
            .Add(d => d.Known, _known).Add(d => d.IsCheckRead, isCheckRead).Add(d => d.OnAnswer, said => _known = Belonging.Answer(_known, said.Ask, said.Which))
            .Add(d => d.OnWrite, choice => _written.Add(choice)).Add(d => d.OnClose, () => _closed++));

    private static void Box(IRenderedComponent<WriteCaptionsDialog> cut, string trait, bool isNamed) => Do(cut, () => cut.FindAll(".ca-trait").Single(l => l.TextContent.Trim() == trait).QuerySelector("input")!.Change(isNamed));

    private static CharacterTraits NamedIn(string instruction) => CaptionAsk.Of(instruction)!.Named;

    [Fact]
    public void APresetThatIsDeletedHere_StillSaysNothingOfThisCharacter()
    {
        Settings.Settings = Settings.Settings with { CaptionPresets = [Knight] };
        var before = _known;
        var cut = OpenKnown(As(Knight));

        Press(cut, "Delete…");
        _clock.Advance(TimeSpan.FromSeconds(1));
        Press(cut, "Delete");
        cut.WaitForAssertion(() => Said(cut).Should().Contain("is deleted"), PatientWaits.Guard);
        Press(cut, "Write 1 caption");

        _known.Should().Be(before);
    }

    [Theory]
    [InlineData("a preset")]
    [InlineData("a style")]
    public void ATick_IsKept_WhateverTextIsTakenAfterIt(string after)
    {
        var cut = OpenKnown();
        Box(cut, "Hair", isNamed: true);

        if (after == "a style") PickOne(cut, CaptionStyles.All[0].Name);
        else
        {
            Press(cut, "Save as…");
            Name(cut, "Mine");
            Do(cut, () => cut.Find(".cw-name").KeyDown("Enter"));
            cut.WaitForAssertion(() => Style(cut).Should().Be("Mine"), PatientWaits.Guard);
        }

        Press(cut, "Write 1 caption");

        _known.Belongs.Should().Be(new Belonging(LoraKind.Character, SetTraits.Accessories, MayChange: SetTraits.Hair | SetTraits.Eyes));
    }

    // Nothing is written, so the boxes beside it say nothing.
    [Fact]
    public void ATry_KeepsWhatWasTickedAlone()
    {
        _known = CheckSettings.Default with { Belongs = new Belonging(LoraKind.Character, SetTraits.Hair) };
        var cut = OpenKnown();

        Box(cut, "Expression", isNamed: false);
        Press(cut, "Try it on this one");
        cut.WaitForAssertion(() => Settings.SavedCaptionDialogs.Should().ContainSingle(), PatientWaits.Guard);
        _known.Belongs.Should().Be(new Belonging(LoraKind.Character, SetTraits.Hair));

        Box(cut, "Eyes", isNamed: true);
        Press(cut, "Try it on this one");
        cut.WaitForAssertion(() => _known.Belongs.Should().Be(new Belonging(LoraKind.Character, SetTraits.Hair, MayChange: SetTraits.Eyes)), PatientWaits.Guard);
    }

    // The answer is in a file nobody could read: what stands in its place is no answer.
    [Fact]
    public void WhenTheCheckCouldNotBeRead_OnlyWhatWasTickedIsSaid()
    {
        _known = CheckSettings.Default;
        var cut = OpenKnown(isCheckRead: false);

        Box(cut, "Eyes", isNamed: true);
        Press(cut, "Write 1 caption");

        _known.Should().Be(CheckSettings.Default with { Belongs = new Belonging(LoraKind.Character, SetTraits.None, MayChange: SetTraits.Eyes) });
    }

    [Fact]
    public void BackToTheChoices_BringsThisCharacter()
    {
        Settings.Settings = Settings.Settings with { CaptionPresets = [Knight] };
        var cut = OpenKnown(As(Knight));

        PickOne(cut, "Made from these choices");

        (NamedIn(Instruction(cut)) & Belonging.Asked).Should().Be(CharacterTraits.Eyes | CharacterTraits.Clothing, "of the clothes nobody has said anything, and the preset says nothing of them");
        Press(cut, "Write 1 caption");

        // And the next dataset gets neither this character nor the preset's.
        (NamedIn(Settings.Settings.CaptionDialog.Instruction) & Belonging.Asked).Should().Be(CharacterTraits.Clothing | CharacterTraits.Accessories);
    }

    [Fact]
    public void ATickInAPreset_IsAChangeOfThatOne()
    {
        Settings.Settings = Settings.Settings with { CaptionPresets = [Knight] };
        var before = _known;
        var cut = OpenKnown(As(Knight));

        Box(cut, "Eyes", isNamed: false);
        Box(cut, "Skin", isNamed: true);
        Press(cut, "Write 1 caption");

        NamedIn(_written.Single().Wish.Instruction).Should().Be(CharacterTraits.Hair | CharacterTraits.Pose | CharacterTraits.Skin);
        _known.Should().Be(before);
    }

    [Fact]
    public void WhatWasTickedForThisOne_IsNotKeptForTheNext()
    {
        _known = CheckSettings.Default;
        var cut = OpenKnown();

        Box(cut, "Eyes", isNamed: true);
        Box(cut, "Lighting", isNamed: false);
        Press(cut, "Write 1 caption");

        NamedIn(Settings.Settings.CaptionDialog.Instruction).Should().Be(CaptionAsk.UsuallyNamed & ~CharacterTraits.Lighting);
    }

    // ---------- what the third review found ----------

    // "Recaption" goes by it: another one of these pictures must not be written differently.
    [Fact]
    public void WhatWasWrittenWithADeletedPreset_IsWhatIsKept()
    {
        Settings.Settings = Settings.Settings with { CaptionPresets = [Knight] };
        var cut = OpenKnown(As(Knight));
        Press(cut, "Delete…");
        _clock.Advance(TimeSpan.FromSeconds(1));
        Press(cut, "Delete");
        cut.WaitForAssertion(() => Said(cut).Should().Contain("is deleted"), PatientWaits.Guard);

        Press(cut, "Write 1 caption");

        Settings.Settings.CaptionDialog.Instruction.Should().Be(_written.Single().Wish.Instruction);
    }

    [Fact]
    public void TheChoicesAfterAPreset_HaveNothingOfItsCharacter()
    {
        _known = CheckSettings.Default;
        Settings.Settings = Settings.Settings with { CaptionPresets = [Knight] };
        var cut = OpenKnown(As(Knight));
        Box(cut, "Skin", isNamed: true);

        PickOne(cut, "Made from these choices");
        Press(cut, "Write 1 caption");

        (NamedIn(_written.Single().Wish.Instruction) & Belonging.Asked).Should().Be(CaptionAsk.UsuallyNamed & Belonging.Asked);
        (NamedIn(Settings.Settings.CaptionDialog.Instruction) & Belonging.Asked).Should().Be(CaptionAsk.UsuallyNamed & Belonging.Asked);
    }

    [Fact]
    public void APresetThatIsPickedHere_SaysNothingOfThisCharacter()
    {
        Settings.Settings = Settings.Settings with { CaptionPresets = [Knight] };
        var before = _known;
        var cut = OpenKnown();
        PickOne(cut, "Knight");
        Press(cut, "Delete…");
        _clock.Advance(TimeSpan.FromSeconds(1));
        Press(cut, "Delete");
        cut.WaitForAssertion(() => Said(cut).Should().Contain("is deleted"), PatientWaits.Guard);

        Press(cut, "Write 1 caption");

        _known.Should().Be(before);
    }

    [Fact]
    public void WhatIsKeptForTheNext_LeavesTextsWithANameAlone()
    {
        var eyes = new CaptionDialogSetting((UsualCharacter with { Named = CharacterTraits.Eyes }).Instruction, 200, "");

        CaptionChoice.ForTheNext(eyes).Instruction.Should().Be((UsualCharacter with { Named = CharacterTraits.Clothing | CharacterTraits.Accessories }).Instruction);
        foreach (var named in new[] { eyes with { Preset = "Knight" }, eyes with { Own = eyes.Instruction }, eyes with { Other = new KeptCaption(eyes.Instruction, null, "", null) }, eyes with { Instruction = "My own words." } })
            CaptionChoice.ForTheNext(named).Should().Be(named);
    }
}
