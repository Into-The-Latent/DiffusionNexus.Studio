using AngleSharp.Dom;
using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Core.Training;
using DiffusionNexus.Studio.Electron.Components.Pages.Datasets;
using DiffusionNexus.Studio.Electron.Components.Shared;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Training;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Engine;
using DiffusionNexus.Studio.Engine.Captions;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Datasets;

/// <summary>Pictures dropped on the Datasets page (#157): one dialog, and then a dataset with captions that is checked.</summary>
public class DropToDatasetTests : DatasetPagesContext
{
    private readonly string _pictures;

    public DropToDatasetTests()
    {
        TheEngine.Current = EngineStates.Ready();
        Settings.Settings = Settings.Settings with { CaptionDialog = new CaptionDialogSetting("Say it.", 40, "blurry") };
        Fixture.Picture(@"Cat\V1\1.png");
        _pictures = Path.Combine(Fixture.Other, "Robot");
        Directory.CreateDirectory(_pictures);
        foreach (var name in new[] { "a.png", "b.png" }) File.Copy(Fixture.PathOf("Cat", "V1", "1.png"), Path.Combine(_pictures, name));
        File.WriteAllText(Path.Combine(_pictures, "a.txt"), "sks, by hand");
    }

    private string Folder => Fixture.PathOf("Robot", "V1");

    private string Address => Services.GetRequiredService<NavigationManager>().ToBaseRelativePath(Services.GetRequiredService<NavigationManager>().Uri);

    private IRenderedComponent<IComponent> Overview()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("datasets");
        var cut = RenderWithHeader<PageForAddress>();
        cut.WaitForAssertion(() => cut.FindAll(".ds-loading").Should().BeEmpty(), PatientWaits.Guard);
        return cut;
    }

    // Until it has looked at the files: before, nothing can be created.
    private static void DropOnly(IRenderedComponent<IComponent> cut, params string[] paths)
    {
        cut.InvokeAsync(() => cut.FindComponents<DropArea>()[0].Instance.Dropped(paths, last: true)).GetAwaiter().GetResult();
        cut.WaitForAssertion(() => cut.FindAll(".dlg .nd-dropped").Select(e => e.TextContent).Should().NotContain(t => t.Contains("Looking at")), PatientWaits.Guard);
    }

    // As most tests here want it: with captions, which the user has to ask for (#172).
    private static void Drop(IRenderedComponent<IComponent> cut, params string[] paths)
    {
        DropOnly(cut, paths);
        if (cut.FindAll(".dlg input[data-opt=captions]").Count > 0) Do(cut, () => cut.Find(".dlg input[data-opt=captions]").Change(true));
    }

    private static string Said(IRenderedComponent<IComponent> cut) => cut.Find(".nd-dropped").TextContent.Trim();

    private static IElement Button(IRenderedComponent<IComponent> cut, string text) => cut.FindAll(".dlg button").Single(b => b.TextContent.Trim() == text);

    // Whatever was begun in the background has had its turn on the page, many times over.
    // The page has read the folder, and what follows from it had its time.
    private static async Task SettledAsync(IRenderedComponent<IComponent> cut)
    {
        cut.WaitForAssertion(() => cut.FindAll(".ds-loading").Should().BeEmpty(), PatientWaits.Guard);
        for (var i = 0; i < 50; i++)
        {
            await Task.Delay(5);
            await cut.InvokeAsync(() => { });
        }
    }

    // The files wait until this is let go: the new dataset is in use.
    private async Task<TaskCompletionSource> HoldAsync()
    {
        var (held, letGo) = (new TaskCompletionSource(), new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        _ = Services.GetRequiredService<DatasetEditor>().LockedAsync(Fixture.PathOf("Robot"), async () => { held.SetResult(); await letGo.Task; return 0; }, "", CancellationToken.None);
        await held.Task;
        return letGo;
    }

    private static void Press(IRenderedComponent<IComponent> cut, string text) => Do(cut, () => cut.FindAll(".dlg button").Single(b => b.TextContent.Trim() == text).Click());

    private async Task<IRenderedComponent<IComponent>> CreateAsync(Action<IRenderedComponent<IComponent>>? before = null, bool withCaptions = true)
    {
        var cut = Overview();
        if (withCaptions) Drop(cut, _pictures);
        else DropOnly(cut, _pictures);
        before?.Invoke(cut);
        Press(cut, "Create");
        await Wait.Until(() => Address.StartsWith("datasets/", StringComparison.Ordinal), "the new dataset to be opened");
        return cut;
    }

    private static CaptionRun Ended(CaptionOrder order, CaptionRunEnd end) => EngineStates.Run(order, end) with { Id = 1 };

    // ---------- only when they are asked for (#172) ----------

    [Fact]
    public async Task NoCaptionIsWritten_UnlessTheUserAsksForIt()
    {
        var cut = await CreateAsync(c =>
        {
            c.Find(".dlg input[data-opt=captions]").HasAttribute("checked").Should().BeFalse();
            c.FindAll(".nd-more").Should().BeEmpty();
            c.FindAll(".dlg input[data-opt=check]").Should().BeEmpty("it would only list the missing captions");
            Do(c, () => c.Find(".nd-category").Change("0"));
        }, withCaptions: false);

        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Contain("2 added"), PatientWaits.Guard);
        await SettledAsync(cut);
        (Writer.Calls.Count, Checks.Started.Count).Should().Be((0, 0));
        Address.Should().EndWith("step=images");
        Settings.SavedCaptionDialogs.Should().BeEmpty("a category says how captions are to be, and none were asked for");
    }

    [Fact]
    public void TheTick_IsCalledWhatItDoes_AndIsOffAtEveryDrop()
    {
        var cut = Overview();
        string Label() => cut.Find(".dlg input[data-opt=captions]").ParentElement!.TextContent.Trim();

        Drop(cut, _pictures);
        Label().Should().Be("Also create captions for the 1 without one");
        Press(cut, "Cancel");
        File.Delete(Path.Combine(_pictures, "a.txt"));
        DropOnly(cut, _pictures);

        Label().Should().Be("Also create captions");
        cut.Find(".dlg input[data-opt=captions]").HasAttribute("checked").Should().BeFalse();
    }

    // He asked for them, and the engine went while he was still at it: the step that says why.
    [Fact]
    public async Task CaptionsThatWereAskedFor_AndCannotBeWrittenAnyMore_LeadToTheirStep()
    {
        await CreateAsync(c =>
        {
            TheEngine.Current = EngineStates.None;
            c.WaitForAssertion(() => c.FindAll(".nd-no-captions").Should().ContainSingle(), PatientWaits.Guard);
        });

        Address.Should().EndWith("step=captions");
        Writer.Orders.Should().BeEmpty();
    }

    // ---------- how the captions are to be (#161) ----------

    [Fact]
    public async Task TheCategory_SaysWhatItIs_AndTheCaptionsFollow()
    {
        Settings.Settings = Settings.Settings with { CaptionDialog = CaptionDialogSetting.Default };
        var ask = new CaptionAsk(CaptionSubject.Character, CaptionForm.Tags, CaptionAsk.UsuallyNamed | CharacterTraits.Eyes);

        var cut = await CreateAsync(c =>
        {
            c.Find(".ca-subject").GetAttribute("value").Should().Be("Everything");
            c.Find(".nd-most").GetAttribute("value").Should().Be("200");
            c.FindAll(".nd-source").Should().BeEmpty("there is nothing else to choose from");

            Do(c, () => c.Find(".nd-category").Change("0"));
            c.Find(".ca-subject").GetAttribute("value").Should().Be("Character");
            Do(c, () => c.Find(".ca-form").Change("Tags"));
            c.Find(".nd-most").GetAttribute("value").Should().Be("50");
            Do(c, () => c.FindAll(".ca-trait").Single(l => l.TextContent.Trim() == "Eyes").QuerySelector("input")!.Change(true));
            Do(c, () => c.Find(".nd-most").Change("30"));
        });

        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle().Which.Wish.Should().Be(new CaptionWish(ask.Instruction, "", 30, "")), PatientWaits.Guard);
        // The eyes are this character's (#215).
        Settings.SavedCaptionDialogs.Should().Equal(new CaptionDialogSetting((ask with { Named = CaptionAsk.UsuallyNamed }).Instruction, 30, ""));
    }

    [Fact]
    public void WhatTheUserSaidHimself_IsNotChangedByTheCategory()
    {
        Settings.Settings = Settings.Settings with { CaptionDialog = CaptionDialogSetting.Default };
        var cut = Overview();
        Drop(cut, _pictures);

        Do(cut, () => cut.Find(".ca-subject").Change("Style"));
        Do(cut, () => cut.Find(".nd-category").Change("0"));

        cut.Find(".ca-subject").GetAttribute("value").Should().Be("Style");
    }

    // The old text stays until something is chosen: a category counts as that.
    [Fact]
    public async Task AnInstructionFromLastTime_IsOffered_AndACategoryTakesItsPlace()
    {
        var cut = await CreateAsync(c =>
        {
            c.Find(".nd-source").GetAttribute("value").Should().Be("last");
            c.Find(".nd-source option").TextContent.Should().Be("As last time: your own instruction");
            c.FindAll(".ca-subject").Should().BeEmpty();

            Do(c, () => c.Find(".nd-category").Change("1"));
            c.Find(".ca-subject").GetAttribute("value").Should().Be("Style");
            c.Find(".nd-most").GetAttribute("value").Should().Be("200");
            c.Find(".nd-how").TextContent.Should().Contain("without: blurry");
        });

        var instruction = new CaptionAsk(CaptionSubject.Style, CaptionForm.Sentences, CaptionAsk.UsuallyNamed).Instruction;
        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle().Which.Wish.Should().Be(new CaptionWish(instruction, "", 200, "blurry")), PatientWaits.Guard);
        Settings.SavedCaptionDialogs.Should().Equal(new CaptionDialogSetting(instruction, 200, "blurry") { Own = "Say it.", OwnMostWords = 40, OwnLeaveOut = "blurry" });
    }

    // Review round 1: a category that was a slip left its instruction behind.
    [Fact]
    public async Task ACategoryThatIsTakenBack_TakesItsChoiceAlong()
    {
        var cut = await CreateAsync(c =>
        {
            Do(c, () => c.Find(".nd-category").Change("0"));
            Do(c, () => c.Find(".nd-category").Change(""));
            c.Find(".nd-source").GetAttribute("value").Should().Be("last");
        });

        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle().Which.Wish.Should().Be(new CaptionWish("Say it.", "", 40, "blurry")), PatientWaits.Guard);
        Settings.SavedCaptionDialogs.Should().BeEmpty();
    }

    // What he chose himself after it stays.
    [Fact]
    public void ACategoryThatIsTakenBack_LeavesWhatTheUserChose()
    {
        var cut = Overview();
        Drop(cut, _pictures);
        Do(cut, () => cut.Find(".nd-category").Change("0"));
        Do(cut, () => cut.Find(".ca-form").Change("Tags"));

        Do(cut, () => cut.Find(".nd-category").Change(""));

        cut.Find(".ca-form").GetAttribute("value").Should().Be("Tags");
        cut.Find(".ca-subject").GetAttribute("value").Should().Be("Everything", "only the category had said that it is a character");
    }

    [Fact]
    public void SettingsThatCouldNotBeRead_AreNotWrittenOver()
    {
        // Another program holds the file for the moment the dialog opens.
        var cut = Overview();
        Settings.IsUnread = true;
        Drop(cut, _pictures);
        Settings.IsUnread = false;
        Do(cut, () => cut.Find(".ca-subject").Change("Style"));
        Press(cut, "Create");

        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle().Which.Wish.Instruction.Should().Contain("artistic style"), PatientWaits.Guard);
        Settings.SavedCaptionDialogs.Should().BeEmpty();
    }

    [Fact]
    public async Task AsLastTime_PickedByTheUser_StaysWhateverTheCategoryIs()
    {
        var cut = await CreateAsync(c =>
        {
            Do(c, () => c.Find(".nd-source").Change("choices"));
            c.FindAll(".ca-subject").Should().ContainSingle();
            Do(c, () => c.Find(".nd-source").Change("last"));
            Do(c, () => c.Find(".nd-category").Change("0"));
        });

        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle().Which.Wish.Should().Be(new CaptionWish("Say it.", "", 40, "blurry")), PatientWaits.Guard);
        Settings.SavedCaptionDialogs.Should().BeEmpty("nothing has changed");
    }

    // #163: a text that captions were written with is the user's own, so no slip in "Write captions…" costs it.
    [Fact]
    public async Task AChangedTextFromLastTime_IsTheUsersOwn_OnceItIsWrittenWith()
    {
        var last = Settings.Settings.CaptionDialog with { Own = "Mine.", OwnMostWords = 33, OwnLeaveOut = "o", Other = new KeptCaption("Say it.", 40, "blurry", "Detailed description") };
        Settings.Settings = Settings.Settings with { CaptionDialog = last };

        await CreateAsync();

        Settings.SavedCaptionDialogs.Should().Equal(last with { Own = "Say it.", OwnMostWords = 40, OwnLeaveOut = "blurry", Other = new KeptCaption("Mine.", 33, "o", null) });
    }

    // The category is still true when the user comes back from the old text to the choices.
    [Fact]
    public void TheChoices_KnowTheCategory_AlsoWhenItWasPickedBefore()
    {
        var cut = Overview();
        Drop(cut, _pictures);
        Do(cut, () => cut.Find(".nd-source").Change("last"));
        Do(cut, () => cut.Find(".nd-category").Change("0"));
        cut.FindAll(".ca-subject").Should().BeEmpty();

        Do(cut, () => cut.Find(".nd-source").Change("choices"));

        cut.Find(".ca-subject").GetAttribute("value").Should().Be("Character");
    }

    // Not being able to keep it is no reason to write nothing.
    [Fact]
    public async Task AChoiceThatCannotBeKept_IsUsedAllTheSame()
    {
        var cut = await CreateAsync(c =>
        {
            Do(c, () => c.Find(".nd-category").Change("2"));
            Settings.SaveError = new IOException("read-only");
        });

        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle().Which.Wish.Instruction.Should().StartWith("This picture is one of a set that teaches an image model one concept."), PatientWaits.Guard);
    }

    [Fact]
    public async Task ADroppedFolder_BecomesADataset_WithCaptions_ThatIsChecked()
    {
        var cut = await CreateAsync(c =>
        {
            c.Find(".dlg input[type=text]").GetAttribute("value").Should().Be("Robot");
            Said(c).Should().Be("2 pictures, 1 with a caption, go into it. The originals stay where they are.");
            c.Find(".nd-how").TextContent.Should().StartWith("Written like last time, with your own instruction, at most 40 words, without: blurry.");
            c.Find(".nd-told").TextContent.Should().Be("Say it. Use at most 40 words.", "that is what the caption model gets");
            Do(c, () => c.Find(".nd-trigger").Input(" sks "));
        });

        Address.Should().Be("datasets/Robot?v=1&step=captions");
        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle(), PatientWaits.Guard);
        var order = Writer.Orders[0];
        order.Targets.Select(t => t.Media.Name).Should().Equal("b.png");
        order.Wish.Should().Be(new CaptionWish("Say it.", "sks", 40, "blurry"));
        File.ReadAllText(Path.Combine(Folder, "a.txt")).Should().Be("sks, by hand");
        Directory.GetFiles(_pictures).Should().HaveCount(3);
        await SettledAsync(cut);
        Checks.Started.Should().BeEmpty("the captions are not written yet");
        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Contain("2 added"), PatientWaits.Guard);

        Writer.Current = Ended(order, CaptionRunEnd.Done);

        cut.WaitForAssertion(() => Checks.Started.Should().ContainSingle().Which.Folder.Should().Be(Folder), PatientWaits.Guard);
        Checks.WithTagger.Should().Equal(true);
        Address.Should().EndWith("step=captions", "the user may be typing there");

        // A later run is the user's own.
        Checks.End(null);
        Writer.Current = Ended(order, CaptionRunEnd.Done) with { Id = 2 };
        await SettledAsync(cut);
        Checks.Started.Should().ContainSingle();
    }

    [Fact]
    public async Task TheTaggerIsNotDownloadedUnasked()
    {
        Checks.Bytes = 361_000_000;
        var cut = await CreateAsync();
        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle(), PatientWaits.Guard);

        Writer.Current = Ended(Writer.Orders[0], CaptionRunEnd.Done);

        cut.WaitForAssertion(() => Checks.WithTagger.Should().Equal(false), PatientWaits.Guard);
    }

    [Fact]
    public async Task WhenTheUserStopsTheCaptions_NothingIsChecked()
    {
        var cut = await CreateAsync();
        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle(), PatientWaits.Guard);

        Writer.Current = Ended(Writer.Orders[0], CaptionRunEnd.Stopped);

        await SettledAsync(cut);
        Checks.Started.Should().BeEmpty();
    }

    [Fact]
    public async Task WithACaptionForEachPicture_ItIsCheckedAtOnce()
    {
        File.WriteAllText(Path.Combine(_pictures, "b.txt"), "sks, too");
        TheEngine.Current = EngineStates.None;

        var cut = await CreateAsync(c =>
        {
            Said(c).Should().StartWith("2 pictures, 2 with a caption, go into it.");
            c.FindAll(".dlg input[data-opt=captions]").Should().BeEmpty("there is nothing to write");
            c.FindAll(".nd-no-captions").Should().BeEmpty();
        });

        cut.WaitForAssertion(() => Checks.Started.Should().ContainSingle(), PatientWaits.Guard);
        Writer.Calls.Should().BeEmpty();
        Address.Should().EndWith("step=check");
    }

    [Theory]
    [InlineData("captions", 0, 0, "images")]
    [InlineData("check", 1, 0, "captions")]
    public async Task WhatIsNotTicked_IsNotDone(string untick, int orders, int checks, string step)
    {
        var cut = await CreateAsync(c =>
        {
            Do(c, () => c.Find($".dlg input[data-opt={untick}]").Change(false));
            c.FindAll(".dlg input[data-opt=check]").Should().HaveCount(untick == "check" ? 1 : 0, "without captions there is nothing to wait for");
        });
        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Contain("2 added"), PatientWaits.Guard);
        cut.WaitForAssertion(() => Writer.Orders.Should().HaveCount(orders), PatientWaits.Guard);

        if (orders > 0) Writer.Current = Ended(Writer.Orders[0], CaptionRunEnd.Done);

        await SettledAsync(cut);
        Checks.Started.Should().HaveCount(checks);
        Address.Should().EndWith("step=" + step);
    }

    // A full card is asked about as ever, and a "no" there is no yes to the rest.
    [Fact]
    public async Task AFullCard_IsAQuestion_AndTheCheckWaitsForItsCaptions()
    {
        Writer.TooFull = () => Task.FromResult<CardIsFull?>(new CardIsFull(11 * EngineStates.GB, new CardMemory(3 * EngineStates.GB, [])));

        var cut = await CreateAsync();

        cut.WaitForAssertion(() => cut.FindComponents<Electron.Components.Engine.CardIsFullDialog>().Should().ContainSingle(), PatientWaits.Guard);
        Writer.Orders.Should().BeEmpty();
        await SettledAsync(cut);
        Checks.Started.Should().BeEmpty();

        Press(cut, "Write anyway");
        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle(), PatientWaits.Guard);
        Writer.Current = Ended(Writer.Orders[0], CaptionRunEnd.Done);
        cut.WaitForAssertion(() => Checks.Started.Should().ContainSingle(), PatientWaits.Guard);
    }

    [Theory]
    [InlineData(EngineStage.None, "The engine is not set up, so no captions are written. The Captions step leads on from there.")]
    [InlineData(EngineStage.Ready, "Studio is writing captions for another dataset, so none are written here now.")]
    public async Task WhenNothingCanBeWritten_TheDialogSaysWhy(EngineStage stage, string why)
    {
        if (stage == EngineStage.None) TheEngine.Current = EngineStates.None;
        else Writer.Current = EngineStates.Run(new CaptionOrder("Cat", Fixture.Read("Cat").Versions[0], [], new CaptionWish("x", "", null, "")), CaptionRunEnd.None);

        var cut = await CreateAsync(c =>
        {
            c.Find(".nd-no-captions").TextContent.Trim().Should().Be(why);
            c.FindAll(".dlg input[data-opt=captions]").Should().BeEmpty();
        });

        Address.Should().EndWith("step=images");
        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Contain("2 added"), PatientWaits.Guard);
        Writer.Orders.Should().BeEmpty();
        Checks.Started.Should().BeEmpty();
    }

    // Turned off, or busy with something else, while the files were on their way.
    [Fact]
    public async Task WhenTheEngineIsGoneByThen_ThatIsSaid()
    {
        Mode.Mode = ContentMode.Sfw;
        var cut = await CreateAsync(c => Do(c, () => c.Find(".dlg input[data-opt=nsfw]").Change(true)));
        cut.WaitForAssertion(() => cut.FindAll(".ds-surface-title").Should().NotBeEmpty(), PatientWaits.Guard);
        TheEngine.Current = EngineStates.None;

        Do(cut, () => Mode.SetModeAsync(ContentMode.Nsfw).GetAwaiter().GetResult());

        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Trim().Should().Be("2 added · no captions and no check: the engine cannot write right now"), PatientWaits.Guard);
        (Writer.Orders.Count, Checks.Started.Count).Should().Be((0, 0));
    }

    [Fact]
    public void ATrainingThatRuns_IsSaid()
    {
        Watch.Set(new WatchState([new Watched(@"X:\other", new StartedTraining("1", "secret", DateTime.UtcNow, "", ""), FakeAiToolkit.Job("1", "secret", ToolkitStatus.Running))], [], false));
        var cut = Overview();

        Drop(cut, _pictures);

        cut.FindAll(".dlg .tr-runs").Should().ContainSingle();
        Do(cut, () => cut.Find(".dlg input[data-opt=captions]").Change(false));
        cut.FindAll(".dlg .tr-runs").Should().BeEmpty();
    }

    [Fact]
    public void Cancel_LeavesNothing()
    {
        var cut = Overview();
        Drop(cut, _pictures);

        Press(cut, "Cancel");

        cut.FindAll(".dlg").Should().BeEmpty();
        Directory.Exists(Fixture.PathOf("Robot")).Should().BeFalse();
    }

    // An empty dataset is what nobody has asked for.
    [Fact]
    public void WhenThereIsNothingToAdd_NothingCanBeCreated()
    {
        foreach (var file in Directory.GetFiles(_pictures)) File.Delete(file);
        File.WriteAllText(Path.Combine(_pictures, "notes.md"), "x");
        Directory.CreateDirectory(Path.Combine(_pictures, "V1"));
        Directory.CreateDirectory(Path.Combine(_pictures, ".thumbnails"));
        var cut = Overview();

        Drop(cut, _pictures);

        Said(cut).Should().Be("There is no picture and no video in what you dropped. Studio does not look into the 1 sub-folder in it: drop the one you want.");
        Button(cut, "Create").HasAttribute("disabled").Should().BeTrue();
        cut.FindAll(".dlg input[type=checkbox]").Should().ContainSingle("there is nothing to write or to check");
    }

    [Fact]
    public void WhatIsLeftOut_IsSaid()
    {
        File.WriteAllText(Path.Combine(_pictures, "notes.md"), "x");
        File.WriteAllText(Path.Combine(_pictures, "alone.txt"), "x");
        File.WriteAllText(Path.Combine(_pictures, "b.txt"), " ");
        Directory.CreateDirectory(Path.Combine(_pictures, "more"));
        var cut = Overview();

        Drop(cut, _pictures, Path.Combine(_pictures, "gone.png"));

        Said(cut).Should().Be("2 pictures, 1 with a caption, go into it. The originals stay where they are. Left out: 1 sub-folder, 1 caption file without a picture, 1 other file. 1 could not be read.");
    }

    // The engine writes for pictures only.
    [Fact]
    public async Task AFolderOfVideos_IsAVideoDataset_WithoutCaptions()
    {
        foreach (var file in Directory.GetFiles(_pictures)) File.Delete(file);
        File.WriteAllText(Path.Combine(_pictures, "a.mp4"), "x");

        var cut = await CreateAsync(c =>
        {
            Said(c).Should().StartWith("1 video goes into it.");
            c.Find(".nd-type").GetAttribute("value").Should().Be("Video");
            c.FindAll(".dlg input[data-opt=captions], .dlg input[data-opt=check]").Should().BeEmpty("the check looks at pictures");
        });

        Address.Should().EndWith("step=images");
        Fixture.Read("Robot").Type.Should().Be(DatasetType.Video);
        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Contain("1 added"), PatientWaits.Guard);
    }

    // The list is read again on every focus of the window.
    [Fact]
    public async Task ANameThatIsTakenMeanwhile_IsProposedAnew_AndTheUsersOwnIsExplained()
    {
        var cut = Overview();
        Drop(cut, _pictures);
        Fixture.Picture(@"Robot\V1\1.png");

        await cut.InvokeAsync(() => Services.GetRequiredService<IDatasetList>().RefreshAsync());

        cut.WaitForAssertion(() => cut.Find(".dlg input[type=text]").GetAttribute("value").Should().Be("Robot 2"), PatientWaits.Guard);
        Do(cut, () => cut.Find(".dlg input[type=text]").Input("Cat"));
        cut.Find(".dlg-error").TextContent.Should().Be("There is already one with this name.");
    }

    // ---------- the window (#164) ----------

    private static List<string?> Pictures(IRenderedComponent<IComponent> cut) => [.. cut.FindAll(".nd-pic").Select(p => p.GetAttribute("title"))];

    [Fact]
    public void WhatWasDropped_IsShownBesideTheSettings()
    {
        File.WriteAllText(Path.Combine(_pictures, "notes.doc"), "no picture");
        var cut = Overview();

        Drop(cut, _pictures);

        Pictures(cut).Should().Equal("a.png", "b.png");
        cut.FindAll(".nd-pic img").Should().HaveCount(2).And.OnlyContain(i => i.GetAttribute("src")!.StartsWith("datasets-media/"));
        cut.Find(".nd-pics-head").TextContent.Trim().Should().Be("2 pictures");
        cut.FindAll(".nd-form .nd-pic").Should().BeEmpty();
    }

    // The place is there from the first moment, or the window would jump when the pictures come.
    [Fact]
    public void WithoutAPicture_ThePlaceForThemStays()
    {
        var cut = Overview();
        var empty = Directory.CreateDirectory(Path.Combine(Fixture.Other, "Empty")).FullName;

        Drop(cut, empty);

        Pictures(cut).Should().BeEmpty();
        cut.Find(".nd-cols .nd-pics").Should().NotBeNull();
    }

    // The set is shown like that a moment later as well. The mode may be switched while the window is open.
    [Fact]
    public void WhatGoesIntoAnNsfwSet_IsNotShownInSfwMode()
    {
        Mode.Mode = ContentMode.Sfw;
        var cut = Overview();
        Drop(cut, _pictures);
        Pictures(cut).Should().HaveCount(2);

        Do(cut, () => cut.Find(".dlg input[data-opt=nsfw]").Change(true));
        Pictures(cut).Should().BeEmpty();
        cut.Find(".nd-pics").TextContent.Should().Contain("2 hidden by SFW mode");

        Do(cut, () => Mode.SetModeAsync(ContentMode.Nsfw).GetAwaiter().GetResult());
        Pictures(cut).Should().HaveCount(2);
        Do(cut, () => Mode.SetModeAsync(ContentMode.Sfw).GetAwaiter().GetResult());
        Pictures(cut).Should().BeEmpty();
    }

    // Hundreds of them would be drawn again with every letter of the name.
    [Fact]
    public void TypingInTheWindow_DoesNotDrawThePicturesAgain()
    {
        Settings.Settings = Settings.Settings with { CaptionDialog = CaptionDialogSetting.Default };
        var cut = Overview();
        Drop(cut, _pictures);
        var pictures = cut.FindComponent<DroppedPictures>();
        var drawn = pictures.RenderCount;

        Do(cut, () => cut.Find(".dlg input[type=text]").Input("Robots"));
        Do(cut, () => cut.Find(".ca-subject").Change("Style"));

        pictures.RenderCount.Should().Be(drawn);
    }

    [Fact]
    public void ThePrompt_FollowsTheChoices()
    {
        Settings.Settings = Settings.Settings with { CaptionDialog = CaptionDialogSetting.Default };
        var cut = Overview();
        Drop(cut, _pictures);

        Do(cut, () => cut.Find(".ca-subject").Change("Concept"));
        Do(cut, () => cut.Find(".nd-most").Change("80"));

        cut.Find(".nd-told").TextContent.Should().Be(CaptionText.Instruction((CaptionAsk.Default with { Subject = CaptionSubject.Concept }).Instruction, 80));
    }

    [Fact]
    public void EveryChoice_SaysWhatItIs()
    {
        Settings.Settings = Settings.Settings with { CaptionDialog = CaptionDialogSetting.Default };
        var cut = Overview();
        Drop(cut, _pictures);
        Do(cut, () => cut.Find(".ca-subject").Change("Character"));

        cut.FindAll(".dlg .dlg-field, .dlg .dlg-check, .dlg .ca-trait").Should().HaveCountGreaterThan(18).And.OnlyContain(l => !string.IsNullOrWhiteSpace(l.GetAttribute("title")));
    }

    // Only here does the category settle what the captions are for.
    [Fact]
    public void TheCategory_PromisesNothing_WhereNoCaptionsAreWritten()
    {
        var cut = Overview();
        Do(cut, () => cut.Find(".ds-new").Click());
        cut.Find(".nd-category").ParentElement!.GetAttribute("title").Should().Be("Datasets are grouped by it.");
        cut.Find(".dlg-sum").ClassList.Should().NotContain("warn", "nobody has done anything yet");
        Do(cut, () => Button(cut, "Cancel").Click());

        Drop(cut, _pictures);
        cut.Find(".nd-category").ParentElement!.GetAttribute("title").Should().Contain("what the captions are for");

        Do(cut, () => cut.Find(".dlg input[data-opt=captions]").Change(false));
        cut.Find(".nd-category").ParentElement!.GetAttribute("title").Should().Be("Datasets are grouped by it.");
        Do(cut, () => cut.Find(".dlg input[data-opt=captions]").Change(true));

        Do(cut, () => TheEngine.Current = EngineStates.None);
        cut.WaitForAssertion(() => cut.Find(".nd-category").ParentElement!.GetAttribute("title").Should().Be("Datasets are grouped by it."), PatientWaits.Guard);
    }

    // Marked by the user himself: a set made of it is no safer.
    [Theory]
    [InlineData("V1", true)]
    [InlineData("V2", false)]
    public void WhatComesOutOfAnNsfwVersion_IsNsfw(string version, bool isNsfw)
    {
        Fixture.Picture(@"Hero\V1\1.png");
        Fixture.Picture(@"Hero\V2\1.png");
        Fixture.Settings("Hero", """{ "VersionNsfwFlags": { "1": true, "2": false } }""");
        var cut = Overview();

        Drop(cut, Fixture.PathOf("Hero", version));

        var box = cut.Find(".dlg input[data-opt=nsfw]");
        (box.HasAttribute("checked"), box.HasAttribute("disabled")).Should().Be((isNsfw, isNsfw));
        cut.Find(".dlg input[type=text]").GetAttribute("value").Should().Be("Hero 2");
    }

    [Fact]
    public void WhatComesOutOfAnNsfwVersion_IsNotShownInSfwMode()
    {
        Mode.Mode = ContentMode.Sfw;
        Fixture.Picture(@"Hero\V1\1.png");
        Fixture.Settings("Hero", """{ "VersionNsfwFlags": { "1": true } }""");
        var cut = Overview();

        Drop(cut, Fixture.PathOf("Hero", "V1"));

        cut.Find(".nd-pics").TextContent.Should().Contain("1 hidden by SFW mode");
        Pictures(cut).Should().BeEmpty();
    }

    // Its field may be out of sight in a low window, and "Create" would seem to do nothing.
    [Fact]
    public void WhenItCannotBeMade_TheReasonStandsBesideTheButton()
    {
        var cut = Overview();
        Drop(cut, _pictures);
        Do(cut, () => cut.Find(".dlg input[type=text]").Input("Robots"));
        Fixture.Picture(@"Robots\V1\1.png");

        Do(cut, () => Button(cut, "Create").Click());

        cut.WaitForAssertion(() => cut.Find(".dlg-sum.warn").TextContent.Should().Be(cut.Find(".dlg-error").TextContent).And.NotBeEmpty(), PatientWaits.Guard);
    }

    // One picture out of it is as NSFW as all of them, and a link is no way around that.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APictureOutOfAnNsfwVersion_IsNsfw_HoweverItIsReached(bool isLinked)
    {
        Fixture.Picture(@"Hero\V1\1.png");
        Fixture.Settings("Hero", """{ "VersionNsfwFlags": { "1": true } }""");
        var folder = Fixture.PathOf("Hero", "V1");
        if (isLinked)
        {
            var link = Path.Combine(Fixture.Other, "elsewhere");
            using var made = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd", ["/c", "mklink", "/J", link, folder]) { CreateNoWindow = true, RedirectStandardOutput = true })!;
            made.WaitForExit();
            folder = link;
        }

        var cut = Overview();
        Drop(cut, Path.Combine(folder, "1.png"));

        cut.Find(".dlg input[data-opt=nsfw]").HasAttribute("checked").Should().BeTrue();
    }

    // A card lies under "Create": without a dialog the second click of a double-click opened another dataset.
    [Fact]
    public async Task WhileTheFilesArrive_ADialogIsThere_AndACancelWritesNothing()
    {
        var letGo = await HoldAsync();
        var cut = Overview();
        Drop(cut, _pictures);

        Press(cut, "Create");

        cut.WaitForAssertion(() => cut.Find(".dlg h3").TextContent.Should().Be("Add to Robot, V1"), PatientWaits.Guard);
        Press(cut, "Cancel");
        letGo.SetResult();
        await Wait.Until(() => Address.StartsWith("datasets/", StringComparison.Ordinal), "the new dataset to be opened");

        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Contain("Nothing added · stopped"), PatientWaits.Guard);
        Address.Should().EndWith("step=images");
        await SettledAsync(cut);
        (Writer.Calls.Count, Checks.Started.Count).Should().Be((0, 0));
    }

    // The dialog said that none are written.
    [Fact]
    public async Task WhatWasSaidAtCreate_Holds_WhenTheEngineComesMeanwhile()
    {
        var letGo = await HoldAsync();
        var cut = Overview();
        Drop(cut, _pictures);
        TheEngine.Current = EngineStates.None;
        cut.WaitForAssertion(() => cut.FindAll(".nd-no-captions").Should().ContainSingle(), PatientWaits.Guard);
        Press(cut, "Create");
        cut.WaitForAssertion(() => cut.Find(".dlg h3").TextContent.Should().Be("Add to Robot, V1"), PatientWaits.Guard);

        TheEngine.Current = EngineStates.Ready();
        letGo.SetResult();
        await Wait.Until(() => Address.StartsWith("datasets/", StringComparison.Ordinal), "the new dataset to be opened");

        Address.Should().EndWith("step=captions");
        await SettledAsync(cut);
        Writer.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task WhenThePageIsLeftMeanwhile_TheSetSaysSo()
    {
        var letGo = await HoldAsync();
        var cut = Overview();
        Drop(cut, _pictures);
        Press(cut, "Create");
        cut.WaitForAssertion(() => cut.Find(".dlg h3").TextContent.Should().Be("Add to Robot, V1"), PatientWaits.Guard);

        Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo("datasets/Cat"));
        letGo.SetResult();
        await SettledAsync(cut);
        Address.Should().Be("datasets/Cat", "nobody asked to be taken anywhere");
        Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo("datasets/Robot"));

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("The page was left while the files were being added, so not all of them are here."), PatientWaits.Guard);
        Writer.Calls.Should().BeEmpty();
    }

    // By the search box, straight to it: its page is open before the import knows that it was stopped.
    [Fact]
    public async Task TheSetsOwnPage_HearsOfItToo()
    {
        var letGo = await HoldAsync();
        var cut = Overview();
        Drop(cut, _pictures);
        Press(cut, "Create");
        cut.WaitForAssertion(() => cut.Find(".dlg h3").TextContent.Should().Be("Add to Robot, V1"), PatientWaits.Guard);
        await cut.InvokeAsync(() => Services.GetRequiredService<IDatasetList>().RefreshAsync());

        Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo("datasets/Robot"));
        await SettledAsync(cut);
        letGo.SetResult();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("The page was left while the files were being added"), PatientWaits.Guard);
    }

    // The user presses "Cancel" on a drive that takes its time.
    [Fact]
    public async Task ACancelWhileItIsBeingMade_IsNotSilent()
    {
        var (held, letGo) = (new TaskCompletionSource(), new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        _ = Services.GetRequiredService<DatasetEditor>().LockedAsync(Path.Combine(Fixture.Root, "."), async () => { held.SetResult(); await letGo.Task; return 0; }, "", CancellationToken.None);
        await held.Task;
        var cut = Overview();
        Drop(cut, _pictures);
        Press(cut, "Create");

        Press(cut, "Cancel");
        letGo.SetResult();

        cut.WaitForAssertion(() => cut.FindAll(".ds-page").Select(p => p.TextContent).Should().Contain(t => t.Contains("Robot")), PatientWaits.Guard);
        Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo("datasets/Robot"));
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Nothing was added: that was cancelled, or the page was left, while the dataset was being made."), PatientWaits.Guard);
    }

    // The next set was dropped meanwhile, and its captions are what the writer knows of now.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheCheckIsStillWanted_AfterAnotherRunOfCaptions(bool isWritten)
    {
        var cut = await CreateAsync();
        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle(), PatientWaits.Guard);
        var there = Address;
        Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo("datasets/Cat"));
        if (isWritten) File.WriteAllText(Path.Combine(Folder, "b.txt"), "sks, written");

        Writer.Current = Ended(new CaptionOrder("Cat", Fixture.Read("Cat").Versions[0], [], new CaptionWish("x", "", null, "")), CaptionRunEnd.None) with { Id = 7 };
        Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo(there));

        if (isWritten) cut.WaitForAssertion(() => Checks.Started.Should().ContainSingle().Which.Folder.Should().Be(Folder), PatientWaits.Guard);
        else cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Contain("The set was not checked: some of its pictures have no caption."), PatientWaits.Guard);
        await SettledAsync(cut);
        Checks.Started.Should().HaveCount(isWritten ? 1 : 0);
    }

    // Studio asks the card, and the user is somewhere else before it has answered.
    [Fact]
    public async Task LeftBeforeTheCaptionsBegin_TheyBeginWhenHeIsBack()
    {
        var card = new TaskCompletionSource<CardIsFull?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var asked = 0;
        Writer.TooFull = () => { asked++; return card.Task; };
        var cut = await CreateAsync();
        cut.WaitForAssertion(() => asked.Should().Be(1), PatientWaits.Guard);
        var there = Address;

        Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo("datasets/Cat"));
        card.SetResult(null);
        await SettledAsync(cut);
        Writer.Orders.Should().BeEmpty("nobody could follow it with the check");
        Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo(there));

        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle(), PatientWaits.Guard);
        Writer.Current = Ended(Writer.Orders[0], CaptionRunEnd.Done);
        cut.WaitForAssertion(() => Checks.Started.Should().ContainSingle(), PatientWaits.Guard);
    }

    // Ctrl+Shift+N while the question is open: it is asked again, and "no" is an answer.
    [Fact]
    public async Task TheQuestionAboutTheCard_ComesBack_UntilItIsAnswered()
    {
        Writer.TooFull = () => Task.FromResult<CardIsFull?>(new CardIsFull(11 * EngineStates.GB, new CardMemory(3 * EngineStates.GB, [])));
        var cut = await CreateAsync();
        var there = Address;
        cut.WaitForAssertion(() => cut.FindComponents<Electron.Components.Engine.CardIsFullDialog>().Should().ContainSingle(), PatientWaits.Guard);

        Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo("datasets/Cat"));
        Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo(there));
        cut.WaitForAssertion(() => cut.FindComponents<Electron.Components.Engine.CardIsFullDialog>().Should().ContainSingle(), PatientWaits.Guard);

        Press(cut, "Cancel");
        Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo("datasets/Cat"));
        Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo(there));
        await SettledAsync(cut);
        cut.FindComponents<Electron.Components.Engine.CardIsFullDialog>().Should().BeEmpty();
        Writer.Orders.Should().BeEmpty();
    }

    // They were begun once. That he stopped them is an answer too.
    [Fact]
    public async Task CaptionsTheUserStopped_DoNotBeginAgain()
    {
        var cut = await CreateAsync();
        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle(), PatientWaits.Guard);
        var there = Address;
        Writer.Current = Ended(Writer.Orders[0], CaptionRunEnd.Stopped);
        await SettledAsync(cut);

        Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo("datasets/Cat"));
        Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo(there));

        await SettledAsync(cut);
        Writer.Orders.Should().ContainSingle();
        Checks.Started.Should().BeEmpty();
    }

    // What is unpacked goes again, whoever had it last.
    [Theory]
    [InlineData("Create")]
    [InlineData("Cancel")]
    public async Task AZipFile_LeavesNothingUnpacked(string answer)
    {
        var zip = Path.Combine(Fixture.Other, "Robot.zip");
        System.IO.Compression.ZipFile.CreateFromDirectory(_pictures, zip);
        var unpacked = Path.Combine(Fixture.Other, "import");
        var cut = Overview();
        Drop(cut, zip);
        Said(cut).Should().StartWith("2 pictures, 1 with a caption, go into it.");
        Directory.EnumerateDirectories(unpacked).Should().ContainSingle();

        Press(cut, answer);

        await Wait.Until(() => !Directory.EnumerateDirectories(unpacked).Any(), "what was unpacked to be gone");
        if (answer == "Create") cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Contain("2 added"), PatientWaits.Guard);
    }

    [Fact]
    public async Task WhenNoneOfThemArrives_NothingIsWrittenOrChecked()
    {
        File.WriteAllText(Path.Combine(_pictures, "b.txt"), "sks, too");
        var cut = await CreateAsync(_ => { foreach (var file in Directory.GetFiles(_pictures, "*.png")) File.Delete(file); });

        Address.Should().EndWith("step=images");
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("2 files could not be added"), PatientWaits.Guard);
        await SettledAsync(cut);
        (Writer.Calls.Count, Checks.Started.Count).Should().Be((0, 0));
    }

    [Fact]
    public void WhatCannotBeRead_IsNotCalledEmpty()
    {
        var zip = Path.Combine(Fixture.Other, "Robot.zip");
        File.WriteAllText(zip, "no archive");
        var cut = Overview();

        Drop(cut, zip);

        Said(cut).Should().Be("1 of the files you dropped could not be read, and there is no picture and no video in the rest. The Console says why.");
    }

    // Captions take minutes, and the user looks at something else meanwhile.
    [Fact]
    public async Task TheCheckIsStillWanted_WhenTheUserComesBack()
    {
        var cut = await CreateAsync();
        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle(), PatientWaits.Guard);
        var there = Address;

        Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo("datasets/Cat"));
        Writer.Current = Ended(Writer.Orders[0], CaptionRunEnd.Done);
        await SettledAsync(cut);
        Checks.Started.Should().BeEmpty();
        Do(cut, () => Services.GetRequiredService<NavigationManager>().NavigateTo(there));

        cut.WaitForAssertion(() => Checks.Started.Should().ContainSingle().Which.Folder.Should().Be(Folder), PatientWaits.Guard);
        Writer.Orders.Should().ContainSingle();
    }

    [Fact]
    public async Task WhatCouldNotBeAdded_IsSaidOnTheNewPage()
    {
        var cut = await CreateAsync(_ => File.Delete(Path.Combine(_pictures, "b.png")));

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("1 file could not be added: b.png"), PatientWaits.Guard);
    }

    // It becomes free, or goes, while the user reads.
    [Fact]
    public void TheDialogFollowsTheEngine()
    {
        TheEngine.Current = EngineStates.None;
        var cut = Overview();
        Drop(cut, _pictures);
        cut.FindAll(".nd-no-captions").Should().ContainSingle();

        TheEngine.Current = EngineStates.Ready();
        cut.WaitForAssertion(() => cut.FindAll(".dlg input[data-opt=captions]").Should().ContainSingle(), PatientWaits.Guard);

        TheEngine.Current = EngineStates.None;
        cut.WaitForAssertion(() => cut.FindAll(".nd-no-captions").Should().ContainSingle(), PatientWaits.Guard);
    }

    [Fact]
    public async Task EnterInTheTriggerBox_Creates()
    {
        var cut = Overview();
        Drop(cut, _pictures);

        Do(cut, () => { cut.Find(".nd-trigger").Input("sks"); cut.Find(".nd-trigger").KeyDown("Enter"); });

        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle().Which.Wish.Trigger.Should().Be("sks"), PatientWaits.Guard);
        await SettledAsync(cut);
    }

    // SFW mode hides what the user has just marked. What was asked for is done when he looks at it.
    [Fact]
    public async Task AnNsfwSet_InSfwMode_WaitsUntilItIsShown()
    {
        Mode.Mode = ContentMode.Sfw;

        var cut = await CreateAsync(c => Do(c, () => c.Find(".dlg input[data-opt=nsfw]").Change(true)));
        cut.WaitForAssertion(() => cut.Find(".ds-surface-title").TextContent.Should().Contain("hidden by SFW mode"), PatientWaits.Guard);
        Writer.Orders.Should().BeEmpty();

        Do(cut, () => Mode.SetModeAsync(ContentMode.Nsfw).GetAwaiter().GetResult());

        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle(), PatientWaits.Guard);
    }

    // Issue 176: it was deleted before anybody looked at it, and another one has its name.
    [Fact]
    public async Task AnotherSetOfThatName_GetsNoCaptions()
    {
        Mode.Mode = ContentMode.Sfw;
        var cut = await CreateAsync(c => Do(c, () => c.Find(".dlg input[data-opt=nsfw]").Change(true)));
        cut.WaitForAssertion(() => cut.Find(".ds-surface-title").TextContent.Should().Contain("hidden by SFW mode"), PatientWaits.Guard);

        // The page, or a virus scanner, may still read one of its files (#178).
        AtomicFile.Patiently(() => Directory.Move(Fixture.PathOf("Robot"), Path.Combine(Fixture.Other, "deleted")), attempts: 500);
        Fixture.Picture(@"Robot\V1\other.png");
        await Services.GetRequiredService<IDatasetList>().RefreshAsync();
        Do(cut, () => Mode.SetModeAsync(ContentMode.Nsfw).GetAwaiter().GetResult());

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("other"), PatientWaits.Guard);
        await SettledAsync(cut);
        (Writer.Calls.Count, Checks.Started.Count, cut.FindAll(".toast").Count).Should().Be((0, 0, 0));
    }

    [Fact]
    public void SingleFiles_ProposeNoName_AndASecondDropChangesNothing()
    {
        var cut = Overview();

        Drop(cut, Path.Combine(_pictures, "a.png"), Path.Combine(_pictures, "b.png"));

        cut.Find(".dlg input[type=text]").GetAttribute("value").Should().BeEmpty();
        Said(cut).Should().Be("2 pictures go into it. The originals stay where they are.");
        Button(cut, "Create").HasAttribute("disabled").Should().BeTrue();
        cut.Find(".dlg-sum.warn").TextContent.Should().Be("It needs a name.");
        Do(cut, () => cut.Find(".dlg input[type=text]").Input("a/b"));
        cut.Find(".dlg-sum.warn").TextContent.Should().Be(cut.Find(".dlg-error").TextContent, "the field may be out of sight in a low window").And.NotBeEmpty();
        Do(cut, () => cut.Find(".dlg input[type=text]").Input("Robots"));
        cut.FindAll(".dlg-sum.warn").Should().BeEmpty();
        Drop(cut, Path.Combine(_pictures, "a.png"));
        Said(cut).Should().StartWith("2 pictures go");
    }

    [Fact]
    public void WithoutAFolderForDatasets_ADropSaysWhatIsMissing()
    {
        Settings.Settings = Settings.Settings with { Imported = Settings.Settings.Imported with { DatasetStoragePath = null } };
        var cut = Overview();

        Drop(cut, _pictures);

        cut.FindAll(".dlg").Should().BeEmpty();
        cut.Find(".ds-error").TextContent.Should().Be("Choose the folder your datasets are in first. Then drop the pictures again.");
    }

    // ---------- the user's own presets (#173) ----------

    [Fact]
    public async Task APresetOfTheUsers_WritesTheCaptions()
    {
        var portraits = new CaptionPreset("Portraits", "Describe the face.", 30, "hat");
        Settings.Settings = Settings.Settings with { CaptionDialog = CaptionDialogSetting.Default, CaptionPresets = [portraits] };

        var cut = await CreateAsync(c =>
        {
            c.FindAll(".nd-source option").Select(o => o.TextContent).Should().Equal("Choose it here", "Portraits");
            c.Find(".nd-source").GetAttribute("value").Should().Be("choices");
            Do(c, () => c.Find(".nd-source").Change("preset:Portraits"));
            c.FindAll(".ca-subject, .nd-most").Should().BeEmpty();
            c.Find(".nd-how").TextContent.Should().StartWith("Written as “Portraits”, at most 30 words, without: hat.");
            Do(c, () => c.Find(".nd-category").Change("0"));
        });

        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle().Which.Wish.Should().Be(new CaptionWish("Describe the face.", "", 30, "hat")), PatientWaits.Guard);
        Settings.SavedCaptionDialogs.Should().Equal(new CaptionDialogSetting("Describe the face.", 30, "hat") { Preset = "Portraits", PlainMostWords = 200, PlainIsTyped = false, PlainLeaveOut = "" });
    }

    [Fact]
    public void ThePresetFromLastTime_IsThereOnce()
    {
        var portraits = new CaptionPreset("Portraits", "Describe the face.", 30, "hat");
        Settings.Settings = Settings.Settings with { CaptionDialog = new("Describe the face.", 30, "hat") { Preset = "Portraits" }, CaptionPresets = [portraits, new("Places", "Where?", null, "")] };
        var cut = Overview();
        Drop(cut, _pictures);

        cut.FindAll(".nd-source option").Select(o => o.TextContent).Should().Equal("As last time: Portraits", "Choose it here", "Places");
    }

    // A preset's words to leave out are not the user's general ones.
    [Fact]
    public async Task WhoChoosesHere_AfterAPreset_HasTheGeneralWordsToLeaveOut()
    {
        Settings.Settings = Settings.Settings with
        {
            CaptionDialog = new("Describe the face.", 30, "hat") { Preset = "Portraits", PlainLeaveOut = "text, watermark", PlainMostWords = 200 }, CaptionPresets = [new("Portraits", "Describe the face.", 30, "hat")]
        };
        var cut = await CreateAsync(c => Do(c, () => c.Find(".nd-source").Change("choices")));
        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle().Which.Wish.LeaveOut.Should().Be("text, watermark"), PatientWaits.Guard);
    }

    [Fact]
    public async Task ChooseHere_AfterAPreset_HasTheGeneralNumber()
    {
        Settings.Settings = Settings.Settings with
        {
            CaptionDialog = new("Describe the face.", 30, "hat") { Preset = "Portraits", PlainLeaveOut = "text", PlainMostWords = 120 }, CaptionPresets = [new("Portraits", "Describe the face.", 30, "hat")]
        };
        var cut = await CreateAsync(c => Do(c, () => c.Find(".nd-source").Change("choices")));
        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle(), PatientWaits.Guard);
        Settings.Settings.CaptionDialog.MostWords.Should().Be(120);
    }

    [Fact]
    public async Task ChooseHere_AfterADeletedMadePreset_HasTheGeneralNumber()
    {
        Settings.Settings = Settings.Settings with
        {
            CaptionDialog = new(CaptionAsk.Default.Instruction, 30, "hat") { Preset = "Knight", PlainLeaveOut = "text", PlainMostWords = 120 }, CaptionPresets = []
        };
        var cut = await CreateAsync(_ => { });
        cut.WaitForAssertion(() => Writer.Orders.Should().ContainSingle(), PatientWaits.Guard);
        Writer.Orders[0].Wish.MostWords.Should().Be(120);
    }

    // Both windows hear keys: Esc must close the upper one alone (#201).
    [Fact]
    public void TheHelpWithTheTriggerWord_LiesOverTheWindow()
    {
        var cut = Overview();
        Drop(cut, _pictures);

        Do(cut, () => cut.Find(".tw-link").Click());
        cut.FindAll(".dlg").Should().HaveCount(2);
        cut.FindAll(".dlg .dlg").Should().BeEmpty("the keys of the inner one would reach both");
        Do(cut, () => cut.FindAll(".dlg")[1].KeyDown("Escape"));
        cut.FindAll(".dlg").Should().ContainSingle();

        Do(cut, () => cut.Find(".tw-link").Click());
        Do(cut, () => cut.Find(".tw-word").Input("lenavaro"));
        Do(cut, () => cut.Find(".tw-word").KeyDown("Enter"));

        cut.FindAll(".dlg").Should().ContainSingle("Enter there creates nothing");
        cut.Find(".nd-trigger").GetAttribute("value").Should().Be("lenavaro");
    }

    // ---------- what the check learns of it (#215) ----------

    [Fact]
    public async Task WhatTheCaptionsLeaveOut_IsWhatTheCheckKnowsOfTheCharacter()
    {
        Settings.Settings = Settings.Settings with { CaptionDialog = CaptionDialogSetting.Default };

        await CreateAsync(c =>
        {
            Do(c, () => c.Find(".nd-category").Change("0"));
            foreach (var (name, isNamed) in new[] { ("Hair", true), ("Eyes", false), ("Skin", false), ("Body and age", true), ("Clothing", false), ("Accessories", true) })
                Do(c, () => c.FindAll(".ca-trait").Single(l => l.TextContent.Trim() == name).QuerySelector("input")!.Change(isNamed));
        });

        var kept = CheckFile.Read(Folder).Record.Settings;
        (kept.Belongs, kept.Clothing, kept.Kind).Should().Be((new Belonging(LoraKind.Character, SetTraits.Eyes | SetTraits.Skin, MayChange: SetTraits.Hair | SetTraits.Body | SetTraits.Accessories), new ClothingAnswer(true, ""), null));
    }

    [Fact]
    public async Task WhatItIs_IsKept_WhenTheCategoryDoesNotSayIt()
    {
        Settings.Settings = Settings.Settings with { CaptionDialog = CaptionDialogSetting.Default };

        await CreateAsync(c => Do(c, () => c.Find(".ca-subject").Change("Style")));

        var kept = CheckFile.Read(Folder).Record.Settings;
        (kept.Belongs, kept.Clothing, kept.Kind).Should().Be((null, null, LoraKind.Style));
    }

    // Nobody was asked, so nothing was said.
    [Fact]
    public async Task WithoutCaptions_NothingIsKeptOfIt()
    {
        Settings.Settings = Settings.Settings with { CaptionDialog = CaptionDialogSetting.Default };

        await CreateAsync(c =>
        {
            Do(c, () => c.Find(".nd-category").Change("0"));
            Do(c, () => c.Find(".dlg input[data-opt=captions]").Change(false));
        });

        File.Exists(Path.Combine(Folder, ".studio-check.json")).Should().BeFalse();
    }

    // The help opens as it was left, and speaks of what this LoRA learns (#201).
    [Fact]
    public void TheHelp_KnowsThatThereIsNoWord_AndWhatTheLoraLearns()
    {
        Settings.Settings = Settings.Settings with { CaptionDialog = CaptionDialogSetting.Default };
        var cut = Overview();
        Drop(cut, _pictures);
        Do(cut, () => cut.Find(".ca-subject").Change("Concept"));

        Do(cut, () => cut.Find(".tw-link").Click());
        cut.Find(".tw-three").TextContent.Should().Contain("It may turn up in pictures that do not ask for it.", "it is a concept");
        Do(cut, () => cut.Find(".tw-opt input[value=None]").Change("None"));
        Do(cut, () => cut.FindAll(".dlg-go")[^1].Click());
        Do(cut, () => cut.Find(".tw-link").Click());

        cut.Find(".tw-opt input[value=None]").HasAttribute("checked").Should().BeTrue();
    }

    [Fact]
    public async Task APreset_SaysNothingOfTheCharacter()
    {
        var ask = new CaptionAsk(CaptionSubject.Character, CaptionForm.Sentences, CaptionAsk.UsuallyNamed);
        Settings.Settings = Settings.Settings with { CaptionDialog = new CaptionDialogSetting(ask.Instruction, 200, "") { Preset = "Mine" }, CaptionPresets = [new CaptionPreset("Mine", ask.Instruction, 200, "")] };

        await CreateAsync(_ => { });

        CheckFile.Read(Folder).Record.Settings.Belongs.Should().BeNull();
    }

    [Fact]
    public async Task WhatThisCharacterHas_IsNotKeptForTheNextDataset()
    {
        var ask = new CaptionAsk(CaptionSubject.Character, CaptionForm.Sentences, CaptionAsk.UsuallyNamed);
        Settings.Settings = Settings.Settings with { CaptionDialog = CaptionDialogSetting.Default };

        await CreateAsync(c =>
        {
            Do(c, () => c.Find(".nd-category").Change("0"));
            foreach (var (name, isNamed) in new[] { ("Eyes", true), ("Pose and action", false) }) Do(c, () => c.FindAll(".ca-trait").Single(l => l.TextContent.Trim() == name).QuerySelector("input")!.Change(isNamed));
        });

        CaptionAsk.Of(Settings.Settings.CaptionDialog.Instruction).Should().Be(ask with { Named = CaptionAsk.UsuallyNamed & ~CharacterTraits.Pose });
        CheckFile.Read(Folder).Record.Settings.Belongs!.MayChange.Should().HaveFlag(SetTraits.Eyes);
    }
}
