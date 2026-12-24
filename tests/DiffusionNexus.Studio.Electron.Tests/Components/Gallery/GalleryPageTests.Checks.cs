using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Electron.Components.Pages.Gallery;
using DiffusionNexus.Studio.Electron.Services.Gallery;
using DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Bunit;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Gallery;

/// <summary>"Check my pictures" on the page (#82): the button, the question, how far a run is and what came of it.</summary>
public partial class GalleryPageTests
{
    private const string CheckButton = ".ga-check-pictures";

    private static string? CheckLine(IRenderedComponent<IComponent> cut) =>
        cut.FindAll(".ga-checking .lv-progress-count, .ga-check-end .lv-progress-count").SingleOrDefault()?.TextContent;

    /// <summary>The page with one picture and the button. NSFW mode shows the tiles before the library has answered, and the button only after it.</summary>
    private IRenderedComponent<IComponent> RenderWithTheButton()
    {
        var cut = RenderWithTiles(1);
        Eventually(cut, () => cut.FindAll(CheckButton).Should().HaveCount(1));
        return cut;
    }

    private IRenderedComponent<IComponent> AskedToCheck(PictureCheckPlan plan)
    {
        _checks.Plan = plan;
        _fixture.Picture("a.png");
        var cut = RenderWithTheButton();
        Press(cut, CheckButton);
        Eventually(cut, () => cut.FindAll(".dlg .gc-what").Should().HaveCount(1));
        return cut;
    }

    // ---------- the button ----------

    [Fact]
    public async Task TheButton_StandsBesideTheLineThatCounts_InBothModes()
    {
        _mode.Mode = ContentMode.Nsfw;
        _fixture.Picture("a.png");
        var cut = RenderWithTheButton();

        UncheckedLine(cut).Text.Should().Be("1 picture is not checked for NSFW.");
        cut.Find(".ga-check").TextContent.Trim().Should().Be("Check my pictures");
        cut.Find(CheckButton).GetAttribute("type").Should().Be("button");

        await Switch(cut, ContentMode.Sfw);
        Eventually(cut, () => UncheckedLine(cut).Text.Should().StartWith("1 picture is not checked for NSFW, so SFW mode blurs it"));
        cut.FindAll(CheckButton).Should().HaveCount(1);
    }

    // Or "Check all pictures again" could never be reached.
    [Fact]
    public void WhenAllIsChecked_ItIsStillThere_WithTheReason()
    {
        _marks.Rate(_fixture.Picture("a.png"), "general");

        var cut = RenderWithTheButton();

        cut.FindAll(".ga-unchecked").Should().BeEmpty();
        cut.Find(".ga-check span").TextContent.Should().Be("The pictures shown here are checked for NSFW.");
        cut.FindAll(CheckButton).Should().HaveCount(1);
    }

    [Fact]
    public void WithoutAPicture_OrWithoutTheLibrary_ThereIsNone()
    {
        _fixture.Video("clip.mp4");
        var cut = RenderWithTiles(1);
        cut.FindAll(CheckButton).Should().BeEmpty("nobody looks at a video");
    }

    [Fact]
    public void WhileTheLibraryIsNotOpen_ThereIsNoButton()
    {
        _database.Status = Data.Store.DatabaseStatus.Opening;
        _fixture.Picture("a.png");

        RenderWithTiles(1).FindAll(CheckButton).Should().BeEmpty();
    }

    // ---------- the question ----------

    [Fact]
    public void TheQuestion_SaysWhatWillHappen_WithTheNumbers()
    {
        var cut = AskedToCheck(new PictureCheckPlan(5300, 12480, 378_844_778));

        cut.Find(".dlg h3").TextContent.Should().Be("Check my pictures");
        cut.Find(".gc-what").TextContent.Should().Contain("5,300 pictures").And.Contain("all your gallery folders");
        cut.Find(".gc-fetch").TextContent.Should().Contain("361.3 MB, once");
        cut.Find(".dlg-body").TextContent.Should().Contain("your processor and can take long");
        cut.Find(".dlg-count").TextContent.Should().Be("12,480 pictures");
        _checks.Starts.Should().BeEmpty("nothing begins before the answer");

        Do(cut, () => cut.Find(".gc-all").Change(true));
        cut.Find(".gc-what").TextContent.Should().Contain("12,480 pictures");
    }

    [Fact]
    public void WhenTheTaggerIsThere_NothingIsSaidOfADownload() =>
        AskedToCheck(new PictureCheckPlan(1, 1, 0)).FindAll(".gc-fetch").Should().BeEmpty();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Start_BeginsTheRunThatWasChosen_AndClosesTheQuestion(bool all)
    {
        var cut = AskedToCheck(new PictureCheckPlan(1, 2, 0));
        if (all) Do(cut, () => cut.Find(".gc-all").Change(true));

        Press(cut, ".dlg-go");

        _checks.Starts.Should().Equal(all);
        Eventually(cut, () => cut.FindAll(".dlg").Should().BeEmpty());
        Eventually(cut, () => cut.FindAll(CheckButton).Should().BeEmpty("one run at a time"));
        CheckLine(cut).Should().Be("Getting ready to check your pictures…");
    }

    [Fact]
    public void Cancel_BeginsNothing()
    {
        var cut = AskedToCheck(new PictureCheckPlan(1, 1, 0));

        Press(cut, ".dlg-cancel");

        cut.FindAll(".dlg").Should().BeEmpty();
        _checks.Starts.Should().BeEmpty();
        cut.FindAll(CheckButton).Should().HaveCount(1);
    }

    [Fact]
    public void WhenEverythingIsChecked_OnlyAllAgainIsLeftToChoose()
    {
        var cut = AskedToCheck(new PictureCheckPlan(0, 3, 0));

        cut.Find(".gc-what").TextContent.Should().Be("Every picture in your gallery folders is checked.");
        cut.Find(".dlg-go").HasAttribute("disabled").Should().BeTrue();

        Do(cut, () => cut.Find(".gc-all").Change(true));
        cut.Find(".dlg-go").HasAttribute("disabled").Should().BeFalse();
    }

    // Review round 1: "every picture" was said of folders nobody could read.
    [Theory]
    [InlineData(0, 3, 1, 0, "Every picture Studio could read is checked.", "1 of your gallery folders could not be read.")]
    [InlineData(0, 3, 2, 1, "Every picture Studio could read is checked.", "2 of your gallery folders could not be read. 1 folder inside your gallery folders could not be read.")]
    [InlineData(0, 0, 1, 0, "Studio found no picture to check.", "1 of your gallery folders could not be read.")]
    [InlineData(5, 9, 0, 2, null, "2 folders inside your gallery folders could not be read.")]
    [InlineData(0, 3, 0, 0, "Every picture in your gallery folders is checked.", null)]
    public void FoldersThatCouldNotBeRead_AreSaidInTheQuestion(int notChecked, int all, int folders, int inside, string? what, string? unread)
    {
        var cut = AskedToCheck(new PictureCheckPlan(notChecked, all, 0) { Unread = new UnreadFolders(folders, inside) });

        if (what is not null) cut.Find(".gc-what").TextContent.Should().Be(what);
        Note(cut, ".gc-unread").Should().Be(unread);
    }

    // The page says "0 not checked" of ten pictures he marked himself, and the question "10 pictures".
    [Fact]
    public void PicturesTheUserMarkedHimself_ExplainTheNumber()
    {
        var cut = AskedToCheck(new PictureCheckPlan(10, 12, 0) { UncheckedMarked = 10, AllMarked = 11 });

        cut.Find(".gc-what").TextContent.Should().Contain("10 pictures");
        Note(cut, ".gc-marked").Should().Be("You marked them yourself. Your mark stays; Studio adds what is in them.");

        Do(cut, () => cut.Find(".gc-all").Change(true));
        Note(cut, ".gc-marked").Should().StartWith("11 of them ");
    }

    [Theory]
    [InlineData(0, 3, null)]
    [InlineData(1, 1, "You marked it yourself. Your mark stays; Studio adds what is in it.")]
    [InlineData(3, 3, "You marked them yourself. Your mark stays; Studio adds what is in them.")]
    [InlineData(1, 5, "1 of them you marked yourself. Your mark stays; Studio adds what is in it.")]
    [InlineData(3, 5, "3 of them you marked yourself. Your mark stays; Studio adds what is in them.")]
    public void PicturesTheUserMarkedHimself_InWords(int marked, int all, string? text)
    {
        GalleryWords.MarkedText(marked, all).Should().Be(text);
        Note(AskedToCheck(new PictureCheckPlan(all, 9, 0) { UncheckedMarked = marked }), ".gc-marked").Should().Be(text, "the question says the same");
    }

    // Nobody knows how many there are before the files are opened.
    [Fact]
    public void WhatIsLeftOut_IsSaidInTheQuestion() =>
        Note(AskedToCheck(new PictureCheckPlan(1, 1, 0)), ".gc-left-out").Should().Be("Animated pictures and videos are left out: Studio looks at still pictures only.");

    [Fact]
    public void WhileItCounts_AndWhenItCannot_NothingCanBeStarted()
    {
        var gate = new TaskCompletionSource();
        _checks.PlanGate = gate.Task;
        _checks.PlanError = new IOException(@"X:\studio.db is locked");
        _fixture.Picture("a.png");
        var cut = RenderWithTheButton();
        Press(cut, CheckButton);

        cut.Find(".gc-counting").TextContent.Should().Be("Counting your pictures…");
        cut.Find(".dlg-go").HasAttribute("disabled").Should().BeTrue();

        gate.SetResult();
        Eventually(cut, () => cut.Find(".dlg-error").TextContent.Should().Be("Studio's library could not be asked right now. Try again in a moment."));
        cut.Find(".dlg-go").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public async Task OneQuestionAtATime()
    {
        var cut = AskedToCheck(new PictureCheckPlan(1, 1, 0));

        await cut.InvokeAsync(() => Session.Selection.Select([Item("a.png")]));
        PressKey(cut, "Delete");

        cut.FindAll(".dlg").Should().HaveCount(1);
    }

    // ---------- the run ----------

    [Fact]
    public void ARun_ShowsHowFarItIs_AndCanBeStopped()
    {
        _fixture.Picture("a.png");
        var cut = RenderWithTiles(1);

        Publish(cut, new PictureCheckProgress(PictureCheckPhase.Fetching, Total: 5300) { Bytes = (120L << 20, 361L << 20) });
        Eventually(cut, () => CheckLine(cut).Should().Be("Downloading the picture tagger: 120.0 MB of 361.0 MB"));
        Publish(cut, new PictureCheckProgress(PictureCheckPhase.Checking, 119, 5300));
        Eventually(cut, () => CheckLine(cut).Should().Be("Checking 120 of 5,300…"));
        cut.FindAll(".ga-checking .lv-progress-phase").Should().BeEmpty();
        Publish(cut, new PictureCheckProgress(PictureCheckPhase.Checking, 120, 5300) { Left = TimeSpan.FromMinutes(80) });
        Eventually(cut, () => cut.Find(".ga-checking .lv-progress-phase").TextContent.Should().Be("about 1 h 20 min left"));
        cut.FindAll(CheckButton).Should().BeEmpty();
        cut.FindAll(".ga-check-close").Should().BeEmpty();

        Press(cut, ".ga-check-stop");
        _checks.Stops.Should().Be(1);
    }

    [Fact]
    public void ItsEnd_IsOneSentence_UntilItIsClosed()
    {
        _fixture.Picture("a.png");
        var cut = RenderWithTiles(1);
        Publish(cut, new PictureCheckProgress(PictureCheckPhase.Checking, 1, 5300));
        Eventually(cut, () => cut.FindAll(CheckButton).Should().BeEmpty());

        Publish(cut, new PictureCheckProgress(PictureCheckPhase.Completed, 5288, 5300, 12));

        Eventually(cut, () => CheckLine(cut).Should().Be("5,288 of 5,300 pictures checked. 12 could not be checked."));
        cut.FindAll(".ga-check-stop").Should().BeEmpty();
        Eventually(cut, () => cut.FindAll(CheckButton).Should().HaveCount(1));

        Press(cut, ".ga-check-close");
        Eventually(cut, () => CheckLine(cut).Should().BeNull());
    }

    // Review round 1: a run may end while the page takes in that it began. Asked on the run's thread, the end was no news then.
    [Fact]
    public void ARunThatEndsWhileThePageHearsOfItsBeginning_GivesTheButtonBack()
    {
        _fixture.Picture("a.png");
        var cut = RenderWithTiles(1);
        var isFirst = 1;
        _checks.OnRead = () =>
        {
            // The page's own reading, on its own thread, of a run that goes.
            if (!Renderer.Dispatcher.CheckAccess() || Interlocked.Exchange(ref isFirst, 0) == 0) return;

            _checks.OnRead = null;
            var end = new Thread(() => _checks.Current = new PictureCheckProgress(PictureCheckPhase.Completed, 1, 1));
            end.Start();
            end.Join();
        };

        _checks.Current = new PictureCheckProgress(PictureCheckPhase.Checking, 0, 1);

        Eventually(cut, () => CheckLine(cut).Should().Be("1 picture checked."));
        Eventually(cut, () => cut.FindAll(CheckButton).Should().HaveCount(1));
    }

    // The run is the app's, not the page's.
    [Fact]
    public void APageThatIsOpenedDuringARun_ShowsIt()
    {
        _checks.Current = new PictureCheckProgress(PictureCheckPhase.Checking, 1, 3);
        _fixture.Picture("a.png");

        var cut = RenderWithTiles(1);

        CheckLine(cut).Should().Be("Checking 2 of 3…");
        cut.FindAll(CheckButton).Should().BeEmpty();
    }

    [Fact]
    public async Task APageThatIsLeft_HearsNothingMore()
    {
        _fixture.Picture("a.png");
        var cut = RenderWithTiles(1);
        _checks.Listeners.Should().Be(2, "the page and its line");

        await DisposeComponentsAsync();

        _checks.Listeners.Should().Be(0);
    }

    // What a run finds is drawn as it arrives: the library says so, not the run.
    [Fact]
    public async Task WhatTheRunFinds_IsOnThePageAtOnce()
    {
        _mode.Mode = ContentMode.Sfw;
        var safe = _fixture.Picture("safe.png");
        var nsfw = _fixture.Picture("nsfw.png", minutes: 1);
        var cut = RenderWithTiles(2);
        BlurredTiles(cut).Should().HaveCount(2);

        await _marks.SaveChecksAsync([.. new[] { (safe, "general"), (nsfw, "explicit") }.Select(p =>
            new Core.Gallery.PictureCheck(p.Item1, new FileInfo(p.Item1).Length, File.GetLastWriteTimeUtc(p.Item1), new Core.Gallery.PictureTags(p.Item2, 1, [])))]);

        Eventually(cut, () => Names(cut).Should().Equal("safe.png"));
        BlurredTiles(cut).Should().BeEmpty();
        Note(cut, ".hidden-note").Should().Be("1 hidden by SFW mode");
    }

    private void Publish(IRenderedComponent<IComponent> cut, PictureCheckProgress progress) =>
        cut.InvokeAsync(() => _checks.Current = progress).GetAwaiter().GetResult();

    // ---------- the words ----------

    public static TheoryData<PictureCheckProgress, string> Ends => new()
    {
        { new(PictureCheckPhase.Completed), "Every picture in your gallery folders is checked." },
        { new(PictureCheckPhase.Completed) { FoundNone = true }, "There is no picture in your gallery folders." },
        { new(PictureCheckPhase.Completed) { Unread = new(1, 0) }, "Every picture Studio could read is checked. 1 of your gallery folders could not be read." },
        { new(PictureCheckPhase.Completed, 5300, 5300) { Unread = new(0, 1) }, "5,300 pictures checked. 1 folder inside your gallery folders could not be read." },
        { new(PictureCheckPhase.Stopped, 1, 3, 1) { Unread = new(2, 0) }, "Stopped. 1 of 3 pictures checked, and that is saved. 1 could not be checked. 2 of your gallery folders could not be read." },
        { new(PictureCheckPhase.Completed, 1, 1), "1 picture checked." },
        { new(PictureCheckPhase.Completed, 5300, 5300), "5,300 pictures checked." },
        { new(PictureCheckPhase.Completed, 0, 1, 1), "0 of 1 picture checked. 1 could not be checked." },
        { new(PictureCheckPhase.Stopped), "Stopped before the first picture was checked." },
        { new(PictureCheckPhase.Stopped, 0, 403), "Stopped before the first picture was checked." },
        { new(PictureCheckPhase.Stopped, 0, 403, 2) { Unread = new(1, 0) }, "Stopped before the first picture was checked. 2 could not be checked. 1 of your gallery folders could not be read." },
        { new(PictureCheckPhase.Completed, 400, 403) { Animated = 3 }, "400 of 403 pictures checked. 3 are animated and were left out: Studio looks at still pictures only." },
        { new(PictureCheckPhase.Completed, 1, 3, 1) { Animated = 1 }, "1 of 3 pictures checked. 1 could not be checked. 1 is animated and was left out: Studio looks at still pictures only." },
        { new(PictureCheckPhase.Completed, 0, 1) { Animated = 1 }, "0 of 1 picture checked. 1 is animated and was left out: Studio looks at still pictures only." },
        { new(PictureCheckPhase.Stopped, 120, 5300), "Stopped. 120 of 5,300 pictures checked, and that is saved." },
        { new(PictureCheckPhase.Stopped, 120, 5300, 2), "Stopped. 120 of 5,300 pictures checked, and that is saved. 2 could not be checked." },
        { new(PictureCheckPhase.Failed) { Message = "The import runs." }, "The import runs." },
        { new(PictureCheckPhase.Failed, 25, 100) { Message = "It broke off." }, "It broke off. 25 of 100 pictures checked by then, and that is saved." },
    };

    [Theory]
    [MemberData(nameof(Ends))]
    public void TheEnd_InWords(PictureCheckProgress end, string text) => GalleryWords.CheckedText(end).Should().Be(text);

    [Fact]
    public void TheLastPicture_IsNeverMoreThanAll() =>
        GalleryWords.CheckingText(new PictureCheckProgress(PictureCheckPhase.Checking, 3, 3)).Should().Be("Checking 3 of 3…");
}
