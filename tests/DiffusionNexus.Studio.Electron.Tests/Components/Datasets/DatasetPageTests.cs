using AngleSharp.Dom;
using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Electron.Components.Layout;
using DiffusionNexus.Studio.Electron.Components.Pages.Datasets;
using DiffusionNexus.Studio.Electron.Components.Viewer;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Sections;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Datasets;

/// <summary>One dataset: its versions, its pictures with their ratings, and its captions, on real files.</summary>
public class DatasetPageTests : DatasetPagesContext
{
    private static readonly TimeSpan Patience = PatientWaits.Guard;

    private NavigationManager Navigation => Services.GetRequiredService<NavigationManager>();

    private string Uri => Navigation.ToBaseRelativePath(Navigation.Uri);

    // V1: two pictures. V2 (NSFW): one. V3: a (ready, captioned), b (trash), c, and a video.
    private void Seed()
    {
        Fixture.Picture(@"Robot\V1\1.png");
        Fixture.Picture(@"Robot\V1\2.png");
        Fixture.Write(@"Robot\V1\1.txt", "first");
        Fixture.Picture(@"Robot\V2\1.png");
        Fixture.Picture(@"Robot\V3\a.png");
        Fixture.Write(@"Robot\V3\a.txt", "caption a");
        Fixture.Picture(@"Robot\V3\b.png");
        Fixture.Picture(@"Robot\V3\c.png");
        Fixture.Write(@"Robot\V3\clip.mp4");
        Fixture.Write(@"Robot\V3\.ratings.json", """{ "version": 1, "ratings": { "a.png": "Approved", "b.png": "Rejected" } }""");
        Fixture.Settings("Robot", """
            { "CategoryOrder": 1, "Type": 0, "VersionDescriptions": { "1": "for Flux" }, "VersionBranchedFrom": { "2": 1, "3": 1 },
              "VersionNsfwFlags": { "2": true }, "FutureKey": 7 }
            """);
    }

    // As in the app: the header's outlet, the page for the address, and the docked viewer's overlay.
    private IRenderedComponent<IComponent> RenderPage(string address = "datasets/Robot", bool wait = true)
    {
        Navigation.NavigateTo(address);
        var cut = Render(b =>
        {
            b.OpenComponent<SectionOutlet>(0);
            b.AddAttribute(1, nameof(SectionOutlet.SectionName), MainLayout.HeaderSection);
            b.CloseComponent();
            b.OpenComponent<PageForAddress>(2);
            b.CloseComponent();
        });
        if (wait) cut.WaitForAssertion(() => cut.FindAll(".ds-loading").Should().BeEmpty(), Patience);
        return cut;
    }

    private static IReadOnlyList<IElement> Tiles(IRenderedComponent<IComponent> cut) => cut.FindAll(".sgrid-tile");

    private static IReadOnlyList<string?> Names(IRenderedComponent<IComponent> cut) => [.. Tiles(cut).Select(t => t.GetAttribute("aria-label"))];

    private static IElement Tile(IRenderedComponent<IComponent> cut, string name) => Tiles(cut).Single(t => t.GetAttribute("aria-label") == name);

    private static string Badge(IRenderedComponent<IComponent> cut, string name) =>
        Tile(cut, name).QuerySelector(".ds-rating")?.GetAttribute("title") ?? "";

    private static string Side(IRenderedComponent<IComponent> cut, string row) => cut.Find($"[data-side='{row}'] .n").TextContent.Trim();

    private static void Click(IRenderedComponent<IComponent> cut, string name, bool ctrl = false) =>
        Do(cut, () => Tile(cut, name).Click(new MouseEventArgs { CtrlKey = ctrl }));

    private static void OpenVersions(IRenderedComponent<IComponent> cut) => Do(cut, () => cut.Find("button.ver").Click());

    private static string Version(IRenderedComponent<IComponent> cut) => cut.Find("button.ver").TextContent.Trim().Split(' ')[0];

    private ImageRating RatingOnDisk(string name, int version = 3) =>
        Fixture.Content("Robot", version).Items.Single(i => i.Media.Name == name).Rating;

    private string CaptionOnDisk(string name, int version = 3) =>
        Fixture.Content("Robot", version).Items.Single(i => i.Media.Name == name).Caption;

    // ---------- opening ----------

    [Fact]
    public void Opens_TheNewestVersion_OnTheImagesStep()
    {
        Seed();
        var cut = RenderPage();

        Version(cut).Should().Be("V3");
        cut.Find(".seg a.on").TextContent.Should().Be("Images");
        cut.Find(".crumb b").TextContent.Should().Be("Robot");
        Names(cut).Should().Equal("a.png", "b.png", "c.png", "clip.mp4");
        Badge(cut, "a.png").Should().Be("Ready");
        Badge(cut, "b.png").Should().Be("Trash");
        Tile(cut, "c.png").QuerySelector(".ds-nocap").Should().NotBeNull();
        Tile(cut, "a.png").QuerySelector(".ds-nocap").Should().BeNull();
    }

    // Counts must agree: the side panel, the version menu and the tiles say the same.
    [Fact]
    public void TheNumbers_AreThoseOfTheTiles()
    {
        Seed();
        var cut = RenderPage();

        Side(cut, "pictures").Should().Be("3");
        Side(cut, "videos").Should().Be("1");
        Side(cut, "no-caption").Should().Be("3");
        Side(cut, "ready").Should().Be("1");
        Side(cut, "trash").Should().Be("1");
        Side(cut, "unrated").Should().Be("2");
        OpenVersions(cut);
        cut.FindAll(".mi.version").Select(v => v.QuerySelector(".cnt")!.TextContent).Should().Equal(
            "3 pictures · 1 video · 1 caption", "1 picture · 0 captions", "2 pictures · 1 caption");
        cut.FindAll(".mi.version").Select(v => v.QuerySelector(".vd")!.TextContent).Should().Equal("made from V1", "made from V1", "for Flux");
        cut.FindAll(".mi.version")[1].QuerySelector(".nsfw").Should().NotBeNull();
    }

    [Theory]
    [InlineData("datasets/Robot?v=1", "V1", "Images")]
    [InlineData("datasets/Robot?v=1&step=captions", "V1", "Captions")]
    [InlineData("datasets/Robot?step=TRAIN", "V3", "Train")]
    [InlineData("datasets/Robot?v=1&step=check", "V1", "Check")]
    [InlineData("datasets/Robot?v=99&step=nonsense", "V3", "Images")]
    [InlineData("datasets/robot", "V3", "Images")]
    public void TheAddress_SaysWhatIsOpen(string address, string version, string step)
    {
        Seed();
        var cut = RenderPage(address);

        (Version(cut), cut.Find(".seg a.on").TextContent).Should().Be((version, step));
    }

    [Fact]
    public void PickingAVersion_GoesToItsAddress_OnTheSameStep()
    {
        Seed();
        var cut = RenderPage("datasets/Robot?step=captions");
        OpenVersions(cut);

        Do(cut, () => cut.FindAll(".mi.version")[2].Click());

        Uri.Should().Be("datasets/Robot?v=1&step=captions");
        cut.WaitForAssertion(() => cut.FindAll(".cap-row").Should().HaveCount(2), Patience);
        cut.FindAll(".menu").Should().BeEmpty();
        cut.FindAll(".seg a").Select(a => a.GetAttribute("href")).Should().Equal(
            "datasets/Robot?v=1&step=images", "datasets/Robot?v=1&step=captions", "datasets/Robot?v=1&step=check", "datasets/Robot?v=1&step=train");
    }

    // Review Focus 2.
    [Fact]
    public void ANameWithSpecialCharacters_OpensAndLinks()
    {
        Fixture.Picture(@"100% #1 & more\V1\1.png");

        var cut = RenderPage("datasets/100%25%20%231%20%26%20more");

        Names(cut).Should().Equal("1.png");
        cut.FindAll(".seg a")[1].GetAttribute("href").Should().Be("datasets/100%25%20%231%20%26%20more?v=1&step=captions");
    }

    // Review Focus 5.
    [Fact]
    public void ADatasetThatIsNotThere_SaysSo()
    {
        Seed();
        var cut = RenderPage("datasets/Nope");

        cut.Find(".ds-surface").TextContent.Should().Contain("Nope").And.Contain("not there");
        cut.Find(".ds-surface a").GetAttribute("href").Should().Be("datasets");
    }

    [Fact]
    public void ADatasetDeletedMeanwhile_SaysSo()
    {
        Seed();
        var cut = RenderPage();
        Directory.Delete(Fixture.PathOf("Robot"), recursive: true);

        Services.GetRequiredService<WindowFocus>().RaiseReturned();

        cut.WaitForAssertion(() => cut.Find(".ds-surface").TextContent.Should().Contain("not there"), Patience);
    }

    [Fact]
    public void AVersionDeletedMeanwhile_MovesOn_AndSaysSo()
    {
        Seed();
        var cut = RenderPage();
        Directory.Delete(Fixture.PathOf("Robot", "V3"), recursive: true);

        Services.GetRequiredService<WindowFocus>().RaiseReturned();

        cut.WaitForAssertion(() => cut.Find(".ds-version-note").TextContent.Should().Be("V3 is no longer there"), Patience);
        cut.WaitForAssertion(() => Names(cut).Should().Equal("1.png"), Patience);
        Version(cut).Should().Be("V2");
    }

    // ---------- SFW ----------

    [Fact]
    public void Sfw_TheMenuListsOnlyWhatShows_AndCountsTheRest()
    {
        Seed();
        Mode.Mode = ContentMode.Sfw;
        var cut = RenderPage();
        OpenVersions(cut);

        cut.FindAll(".mi.version .v").Select(v => v.TextContent).Should().Equal("V3", "V1");
        cut.Find(".menu .hidden-note").TextContent.Should().Be("1 version hidden by SFW mode");
    }

    [Fact]
    public async Task Sfw_AHiddenVersionThatIsOpen_IsLeft_AndComesBack()
    {
        Seed();
        var cut = RenderPage("datasets/Robot?v=2");

        await cut.InvokeAsync(() => Mode.SetModeAsync(ContentMode.Sfw));
        cut.WaitForAssertion(() => Version(cut).Should().Be("V3"));
        cut.Find(".ds-version-note").TextContent.Should().Be("V2 is hidden by SFW mode");
        cut.WaitForAssertion(() => Names(cut).Should().HaveCount(4), Patience);

        await cut.InvokeAsync(() => Mode.SetModeAsync(ContentMode.Nsfw));
        cut.WaitForAssertion(() => Version(cut).Should().Be("V2"));
        cut.FindAll(".ds-version-note").Should().BeEmpty();
    }

    [Fact]
    public void Sfw_MarkingTheOpenVersion_MovesAway()
    {
        Seed();
        Mode.Mode = ContentMode.Sfw;
        var cut = RenderPage();
        OpenVersions(cut);
        cut.Find(".nsfw-toggle").TextContent.Should().Be("Mark V3 as NSFW");

        Do(cut, () => cut.Find(".nsfw-toggle").Click());

        cut.WaitForAssertion(() => Version(cut).Should().Be("V1"), Patience);
        cut.Find(".ds-version-note").TextContent.Should().Be("V3 is hidden by SFW mode");
        Fixture.Read("Robot").Versions.Single(v => v.Number == 3).IsNsfw.Should().BeTrue();
        File.ReadAllText(Fixture.PathOf("Robot", ".dataset", "config.json")).Should().Contain("FutureKey");
    }

    [Fact]
    public void Sfw_AHiddenDataset_DoesNotSayItsName()
    {
        Fixture.Picture(@"Secret\V1\1.png");
        Fixture.Settings("Secret", """{ "VersionNsfwFlags": { "1": true } }""");
        Mode.Mode = ContentMode.Sfw;
        var cut = RenderPage("datasets/Secret");

        cut.Find(".ds-surface").TextContent.Should().Contain("hidden by SFW mode");
        cut.Markup.Should().NotContain("Secret");
        Do(cut, () => cut.Find("button.switch-nsfw").Click());

        cut.WaitForAssertion(() => Names(cut).Should().Equal("1.png"), Patience);
    }

    // ---------- rating ----------

    [Fact]
    public void Thumbs_OnATile_RateIt_AndLeaveTheSelectionAlone()
    {
        Seed();
        var cut = RenderPage();

        Do(cut, () => Tile(cut, "c.png").QuerySelector(".ds-up")!.Click());

        cut.WaitForAssertion(() => RatingOnDisk("c.png").Should().Be(ImageRating.Ready), Patience);
        Badge(cut, "c.png").Should().Be("Ready");
        Side(cut, "ready").Should().Be("2");
        cut.Find(".sbar-count").TextContent.Should().Be("Nothing selected");

        Do(cut, () => Tile(cut, "c.png").QuerySelector(".ds-up")!.Click());
        cut.WaitForAssertion(() => RatingOnDisk("c.png").Should().Be(ImageRating.None, "a second click on the same thumb clears it"), Patience);
        Badge(cut, "c.png").Should().Be("");
    }

    [Fact]
    public void TheSelection_IsRatedWithTheBarOrAKey()
    {
        Seed();
        var cut = RenderPage();
        Click(cut, "a.png");
        Click(cut, "c.png", ctrl: true);

        Do(cut, () => cut.Find(".sbar .rate-trash").Click());
        cut.WaitForAssertion(() => (RatingOnDisk("a.png"), RatingOnDisk("c.png")).Should().Be((ImageRating.Trash, ImageRating.Trash)), Patience);

        Do(cut, () => cut.Find(".sgrid").KeyDown(new KeyboardEventArgs { Key = "1" }));
        cut.WaitForAssertion(() => (RatingOnDisk("a.png"), RatingOnDisk("c.png")).Should().Be((ImageRating.Ready, ImageRating.Ready)), Patience);
        RatingOnDisk("b.png").Should().Be(ImageRating.Trash);
    }

    [Fact]
    public void SelectByRating()
    {
        Seed();
        var cut = RenderPage();

        Do(cut, () => cut.Find("[data-side='unrated'] button").Click());

        cut.Find(".sbar-count").TextContent.Should().Be("2 selected");
        cut.FindAll(".sgrid-tile.sel").Select(t => t.GetAttribute("aria-label")).Should().Equal("c.png", "clip.mp4");
    }

    [Fact]
    public void ARatingThatCannotBeSaved_GoesBack_AndSaysWhy()
    {
        Seed();
        var cut = RenderPage();
        using (new FileStream(Fixture.PathOf("Robot", "V3", ".ratings.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Do(cut, () => Tile(cut, "c.png").QuerySelector(".ds-up")!.Click());
            cut.WaitForAssertion(() => cut.Find(".ds-problem").TextContent.Should().Contain("ratings"), Patience);
        }

        Badge(cut, "c.png").Should().Be("");
        Side(cut, "ready").Should().Be("1");
    }

    // What cannot be read is not "no ratings": what is known stays on the screen, with the reason above it.
    [Fact]
    public void ALookThatCannotReadTheRatings_KeepsTheKnownOnes()
    {
        Seed();
        var cut = RenderPage();
        using (new FileStream(Fixture.PathOf("Robot", "V3", ".ratings.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Services.GetRequiredService<WindowFocus>().RaiseReturned();
            cut.WaitForAssertion(() => cut.Find(".ds-problem").TextContent.Should().Contain("ratings"), Patience);

            Side(cut, "ready").Should().Be("1");
            Side(cut, "trash").Should().Be("1");
        }

        Services.GetRequiredService<WindowFocus>().RaiseReturned();
        cut.WaitForAssertion(() => cut.FindAll(".ds-problem").Should().BeEmpty(), Patience);
        Side(cut, "ready").Should().Be("1");
    }

    // ---------- deleting ----------

    [Fact]
    public void Delete_TheSelection()
    {
        Seed();
        var cut = RenderPage();
        Click(cut, "a.png");
        Click(cut, "b.png", ctrl: true);

        Do(cut, () => cut.Find(".sgrid").KeyDown(new KeyboardEventArgs { Key = "Delete" }));
        cut.Find(".dlg").TextContent.Should().Contain("2 pictures and 1 caption");
        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => Names(cut).Should().Equal("c.png", "clip.mp4"), Patience);
        File.Exists(Fixture.PathOf("Robot", "V3", "a.txt")).Should().BeFalse();
        cut.Find(".toast").TextContent.Should().Be("2 pictures moved to the Recycle Bin.");
        Side(cut, "pictures").Should().Be("1");
    }

    [Fact]
    public void Delete_Refused_StaysAndOffersForGood()
    {
        Seed();
        Fixture.Bin.Refused.Add("c.png");
        var cut = RenderPage();
        Do(cut, () => Tile(cut, "c.png").QuerySelector(".ds-tile-more")!.Click(new MouseEventArgs()));
        Do(cut, () => cut.FindAll("[role=menuitem]").Single(i => i.TextContent == "Delete…").Click());
        cut.Find(".dlg").TextContent.Should().Contain("c.png");

        Do(cut, () => cut.Find(".dlg-go").Click());
        cut.WaitForAssertion(() => cut.Find(".dlg-go").TextContent.Should().Be("Delete for good"), Patience);
        Names(cut).Should().Contain("c.png");

        Do(cut, () => cut.Find(".dlg-go").Click());
        cut.WaitForAssertion(() => Names(cut).Should().NotContain("c.png"), Patience);
        File.Exists(Fixture.PathOf("Robot", "V3", "c.png")).Should().BeFalse();
    }

    [Fact]
    public void Delete_TheOpenVersion_OpensTheNextOne()
    {
        Seed();
        var cut = RenderPage();
        OpenVersions(cut);

        Do(cut, () => cut.Find(".mi.delete-version").Click());
        cut.Find(".dlg-sum").TextContent.Should().Be("1 version of 3");
        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => Version(cut).Should().Be("V2"), Patience);
        cut.FindAll(".ds-version-note").Should().BeEmpty("the user knows why");
        Fixture.Read("Robot").Versions.Select(v => v.Number).Should().Equal(1, 2);
    }

    [Fact]
    public void Delete_TheLastVersion_GoesToTheOverview()
    {
        Fixture.Picture(@"Solo\V1\1.png");
        var cut = RenderPage("datasets/Solo");
        OpenVersions(cut);
        Do(cut, () => cut.Find(".mi.delete-version").Click());

        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => Uri.Should().Be("datasets"), Patience);
        Directory.Exists(Fixture.PathOf("Solo")).Should().BeFalse();
    }

    // ---------- captions ----------

    private static IElement Row(IRenderedComponent<IComponent> cut, string name) =>
        cut.FindAll(".cap-row").Single(r => r.QuerySelector(".cap-name")!.TextContent == name);

    [Fact]
    public void ACaption_IsSavedWhenItsBoxIsLeft()
    {
        Seed();
        var cut = RenderPage("datasets/Robot?step=captions");
        Row(cut, "a.png").QuerySelector("textarea")!.GetAttribute("value").Should().Be("caption a");

        Do(cut, () => Row(cut, "c.png").QuerySelector("textarea")!.Change("new words"));

        cut.WaitForAssertion(() => CaptionOnDisk("c.png").Should().Be("new words"), Patience);
        cut.WaitForAssertion(() => Side(cut, "no-caption").Should().Be("2"));
        Do(cut, () => Row(cut, "c.png").QuerySelector(".cap-undo")!.Click());
        cut.WaitForAssertion(() => CaptionOnDisk("c.png").Should().BeEmpty(), Patience);
    }

    // Review Focus 1: leaving the box and leaving the page are one click. The save must outlive the page.
    [Fact]
    public async Task Caption_LeavingThePageWithATypedText_SavesIt()
    {
        Seed();
        var cut = RenderPage("datasets/Robot?step=captions");

        Do(cut, () =>
        {
            Row(cut, "c.png").QuerySelector("textarea")!.Change("typed just now");
            Navigation.NavigateTo("lora-viewer");
        });
        await DisposeComponentsAsync();

        await Wait.Until(() => CaptionOnDisk("c.png").Length > 0, "the caption to be saved");
        CaptionOnDisk("c.png").Should().Be("typed just now");
    }

    [Fact]
    public void ACaptionThatCannotBeSaved_StaysInTheBox_AndCanBeTriedAgain()
    {
        Seed();
        var cut = RenderPage("datasets/Robot?step=captions");
        using (new FileStream(Fixture.PathOf("Robot", "V3", "a.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Do(cut, () => Row(cut, "a.png").QuerySelector("textarea")!.Change("my words"));
            cut.WaitForAssertion(() => Row(cut, "a.png").QuerySelector(".cap-note.failed").Should().NotBeNull(), Patience);
            Row(cut, "a.png").QuerySelector("textarea")!.GetAttribute("value").Should().Be("my words");
        }

        // Another step and back: the text is still there and still not saved.
        Do(cut, () => Navigation.NavigateTo("datasets/Robot?v=3&step=images"));
        Do(cut, () => Navigation.NavigateTo("datasets/Robot?v=3&step=captions"));
        Row(cut, "a.png").QuerySelector("textarea")!.GetAttribute("value").Should().Be("my words");

        Do(cut, () => Row(cut, "a.png").QuerySelector(".cap-again")!.Click());
        cut.WaitForAssertion(() => CaptionOnDisk("a.png").Should().Be("my words"), Patience);
        cut.WaitForAssertion(() => Row(cut, "a.png").QuerySelectorAll(".cap-note.failed").Should().BeEmpty());
    }

    [Fact]
    public void ACaptionChangedByAnotherProgram_IsOneUndoStepBack()
    {
        Seed();
        var cut = RenderPage("datasets/Robot?step=captions");
        Fixture.Write(@"Robot\V3\a.txt", "theirs");

        Do(cut, () => Row(cut, "a.png").QuerySelector("textarea")!.Change("mine"));
        cut.WaitForAssertion(() => Row(cut, "a.png").QuerySelector(".cap-note")!.TextContent.Should().Contain("another program"), Patience);
        CaptionOnDisk("a.png").Should().Be("mine");

        Do(cut, () => Row(cut, "a.png").QuerySelector(".cap-undo")!.Click());
        cut.WaitForAssertion(() => CaptionOnDisk("a.png").Should().Be("theirs"), Patience);
    }

    // Review Focus 3: one file, two pictures. What is typed for one shows for the other.
    [Fact]
    public void TwoPicturesOfOneName_ShareTheirCaption()
    {
        Fixture.Picture(@"Twins\V1\cat.png");
        Fixture.Picture(@"Twins\V1\CAT.jpg.png");
        Fixture.Picture(@"Twins\V1\cat.webp");
        var cut = RenderPage("datasets/Twins?step=captions");

        Do(cut, () => Row(cut, "cat.png").QuerySelector("textarea")!.Change("a cat"));

        cut.WaitForAssertion(() => Row(cut, "cat.webp").QuerySelector("textarea")!.GetAttribute("value").Should().Be("a cat"), Patience);
        Row(cut, "CAT.jpg.png").QuerySelector("textarea")!.GetAttribute("value").Should().Be("");
        Side(cut, "no-caption").Should().Be("1");
    }

    // ---------- the viewer ----------

    [Fact]
    public void TheViewer_SharesCaptionAndRatingWithThePage()
    {
        Seed();
        var cut = RenderPage();
        Do(cut, () => Tile(cut, "c.png").DoubleClick());
        var session = Services.GetRequiredService<DockedViewerHost>().Session!;
        var viewer = Render<ImageViewer>(p => p.Add(v => v.Session, session));
        viewer.Find(".viewer-title").TextContent.Should().Be("c.png");

        Do(viewer, () => viewer.Find(".rate-ready").Click());
        cut.WaitForAssertion(() => Badge(cut, "c.png").Should().Be("Ready"), Patience);
        cut.WaitForAssertion(() => RatingOnDisk("c.png").Should().Be(ImageRating.Ready), Patience);

        Do(viewer, () => viewer.Find("textarea").Change("from the viewer"));
        cut.WaitForAssertion(() => CaptionOnDisk("c.png").Should().Be("from the viewer"), Patience);
        cut.WaitForAssertion(() => Tile(cut, "c.png").QuerySelector(".ds-nocap").Should().BeNull());

        Do(viewer, () => viewer.Find(".viewer-delete").Click());
        cut.WaitForAssertion(() => cut.Find(".dlg").TextContent.Should().Contain("c.png"), Patience);
        Do(cut, () => cut.Find(".dlg-go").Click());
        viewer.WaitForAssertion(() => viewer.Find(".viewer-title").TextContent.Should().Be("clip.mp4"), Patience);
        viewer.Markup.Should().NotContain("SFW");
        viewer.Find("video").GetAttribute("src").Should().StartWith("datasets-media/");
    }

    // ---------- "Send To…" (#113) ----------

    private Electron.Services.Comparing.ComparerSession Comparer => Services.GetRequiredService<Electron.Services.Comparing.ComparerSession>();

    [Fact]
    public async Task SendTo_TheSelectedPictures_OpensTheComparer()
    {
        Seed();
        var cut = RenderPage("datasets/Robot?v=3");
        cut.Find(".ds-send .dest-btn").HasAttribute("disabled").Should().BeTrue("nothing is selected");
        Click(cut, "clip.mp4");
        cut.WaitForAssertion(() => cut.Find(".ds-send .dest-btn").GetAttribute("title").Should().Be("The Image Comparer takes pictures only."), Patience);
        Click(cut, "a.png", ctrl: true);
        Click(cut, "c.png", ctrl: true);

        cut.WaitForAssertion(() => cut.Find(".ds-send .dest-btn").HasAttribute("disabled").Should().BeFalse(), Patience);
        Do(cut, () => cut.Find(".ds-send .dest-btn").Click());
        Do(cut, () => cut.FindAll(".ds-send .dest-item").Single(i => i.TextContent == "Comparer").Click());

        Uri.Should().Be("image-comparer");
        await Wait.Until(() => Comparer.State.Pairs.Count == 1, "the two pictures");
        Comparer.State.Videos.Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SendTo_FromTheViewer_FindsThePictureOfTheOtherVersion(bool isUndocked)
    {
        Seed();
        Fixture.Picture(@"Robot\V1\a.png");
        var cut = RenderPage("datasets/Robot?v=3");
        Do(cut, () => Tile(cut, "a.png").DoubleClick());
        var session = Services.GetRequiredService<DockedViewerHost>().Session!;
        var viewer = Render<ImageViewer>(p => p.Add(v => v.Session, session));
        if (isUndocked) session.Placement = ViewerPlacement.Undocked;

        Do(viewer, () => viewer.Find(".viewer-bar .dest-btn").Click());
        Do(viewer, () => viewer.FindAll(".viewer-bar .dest-item").Should().ContainSingle().Which.Click());

        cut.WaitForAssertion(() => Uri.Should().Be("image-comparer"), Patience);
        await Wait.Until(() => Comparer.State.IsPair, "the pair");
        (Comparer.State.ShownBefore!.Place, Comparer.State.ShownAfter!.Place).Should().Be(("Robot V1", "Robot V3"));
        Shell.MainWindowFocused.Should().Be(isUndocked ? 1 : 0);
    }

    // ---------- the side panel ----------

    [Fact]
    public void Description_Category_AndType_SaveThemselves()
    {
        Seed();
        var cut = RenderPage();

        Do(cut, () => cut.Find(".side textarea").Change("ready for training"));
        cut.WaitForAssertion(() => Fixture.Read("Robot").Versions[2].Description.Should().Be("ready for training"), Patience);
        Do(cut, () => cut.Find(".side select.sp-category").Change("2"));
        cut.WaitForAssertion(() => Fixture.Read("Robot").Category.Should().Be(2), Patience);
        Do(cut, () => cut.Find(".side select.sp-type").Change(""));
        cut.WaitForAssertion(() => Fixture.Read("Robot").Type.Should().BeNull(), Patience);

        Fixture.Read("Robot").Versions[0].Description.Should().Be("for Flux");
        Do(cut, () => cut.Find(".side .sp-folder").Click());
        Shell.OpenedFolders.Should().Equal(Fixture.PathOf("Robot", "V3"));
    }

    [Fact]
    public void ASettingsFileThatCannotBeUsed_IsSaid_AndItsFieldsAreOff()
    {
        Seed();
        Fixture.Settings("Robot", "{ broken");
        var cut = RenderPage();

        cut.Find(".side .ds-error").TextContent.Should().Contain("damaged");
        cut.Find(".side textarea").HasAttribute("disabled").Should().BeTrue();
        cut.FindAll(".side select").Should().OnlyContain(s => s.HasAttribute("disabled"));
        Names(cut).Should().HaveCount(4, "the pictures can still be rated and captioned");
    }

    // ---------- looking again ----------

    [Fact]
    public void BackInTheWindow_NewFilesShow_GoneOnesGo_AndTheSelectionStays()
    {
        Seed();
        var cut = RenderPage();
        Click(cut, "a.png");
        Fixture.Picture(@"Robot\V3\aa.png");
        File.Delete(Fixture.PathOf("Robot", "V3", "b.png"));
        Fixture.Write(@"Robot\V3\c.txt", "written elsewhere");

        Services.GetRequiredService<WindowFocus>().RaiseReturned();

        cut.WaitForAssertion(() => Names(cut).Should().Equal("a.png", "aa.png", "c.png", "clip.mp4"), Patience);
        cut.FindAll(".sgrid-tile.sel").Select(t => t.GetAttribute("aria-label")).Should().Equal("a.png");
        Tile(cut, "c.png").QuerySelector(".ds-nocap").Should().BeNull();
        Tile(cut, "a.png").QuerySelector("img").Should().NotBeNull();
    }

    [Fact]
    public void AnEmptyVersion_InvitesPictures()
    {
        Directory.CreateDirectory(Fixture.PathOf("Empty", "V1"));

        var cut = RenderPage("datasets/Empty");

        cut.Find(".ds-empty").TextContent.Should().Contain("This version is empty");
        Side(cut, "pictures").Should().Be("0");
    }

    [Fact]
    public void TrainStep_SumsUpTheVersion()
    {
        Seed();
        Fixture.Write(@"Robot\V3\TrainingRuns\first\x.txt");
        var cut = RenderPage("datasets/Robot?step=train");

        cut.Find("[data-train='contents']").TextContent.Should().Contain("3 pictures · 1 video");
        cut.Find("[data-train='captions']").TextContent.Should().Contain("1 of 4");
        cut.Find("[data-train='runs']").TextContent.Should().Contain("1");
    }

    // ---------- review round 1 ----------

    // Refuses nothing, but takes its time: the test lets it take one file after the other.
    [Fact]
    public void Delete_Stopped_SaysWhatWent_AndShowsWhatIsLeft()
    {
        Seed();
        var gate = Fixture.Bin.Gate = new SemaphoreSlim(0);
        var cut = RenderPage();
        Do(cut, () => cut.Find(".sbar-all").Click());
        Do(cut, () => cut.Find(".ds-delete").Click());

        Do(cut, () => cut.Find(".dlg-go").Click());
        cut.WaitForAssertion(() => cut.Find(".dlg-busy").TextContent.Should().Be("0 of 4"), Patience);
        gate.Release();
        cut.WaitForAssertion(() => cut.Find(".dlg-busy").TextContent.Should().Be("1 of 4"), Patience);
        Do(cut, () => cut.Find(".dlg-cancel").Click());
        cut.FindAll(".dlg").Should().ContainSingle("the picture that was begun is finished first");
        gate.Release(10);

        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().BeEmpty(), Patience);
        cut.WaitForAssertion(() => Names(cut).Should().Equal("c.png", "clip.mp4"), Patience);
        cut.Find(".toast").TextContent.Should().Be("2 pictures moved to the Recycle Bin. Stopped.");
    }

    // What can be taken back and what cannot must not be mixed up.
    [Fact]
    public void Delete_PartlyForGood_SaysWhichIsWhich()
    {
        Seed();
        Fixture.Bin.Refused.Add("b.png");
        var cut = RenderPage();
        Do(cut, () => cut.Find(".sbar-all").Click());
        Do(cut, () => cut.Find(".ds-delete").Click());
        Do(cut, () => cut.Find(".dlg-go").Click());
        cut.WaitForAssertion(() => cut.Find(".dlg-go").TextContent.Should().Be("Delete for good"), Patience);
        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().BeEmpty(), Patience);
        cut.Find(".toast").TextContent.Should().Be("3 pictures and videos moved to the Recycle Bin, b.png deleted for good.");
    }

    [Fact]
    public void Delete_ACaptionThatStays_IsSaid()
    {
        Seed();
        Fixture.Bin.Refused.Add("a.txt");
        var cut = RenderPage();
        Click(cut, "a.png");
        Do(cut, () => cut.Find(".ds-delete").Click());

        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => cut.Find(".ds-problem").TextContent.Should().Contain("a.txt"), Patience);
    }

    // Not "hidden by SFW mode" with a switch that does not help.
    [Fact]
    public void ADatasetThatCannotBeRead_SaysWhy()
    {
        ListInstead = new UnreadableList(Fixture.Root, nsfw: false);
        var cut = RenderPage();

        cut.Find(".ds-surface").TextContent.Should().Contain("Access is denied").And.NotContain("SFW");
        cut.FindAll(".switch-nsfw").Should().BeEmpty();
    }

    // ---------- review round 2 ----------

    // Not even the reason in SFW mode: it has the dataset's path in it.
    [Fact]
    public void ADatasetThatCannotBeRead_AndIsNsfw_IsHiddenLikeAnyOther()
    {
        ListInstead = new UnreadableList(Fixture.Root, nsfw: true);
        Mode.Mode = ContentMode.Sfw;
        var cut = RenderPage();
        cut.Find(".ds-surface").TextContent.Should().Contain("hidden by SFW mode").And.NotContain("Access is denied");

        Do(cut, () => cut.Find(".switch-nsfw").Click());

        cut.WaitForAssertion(() => cut.Find(".ds-surface").TextContent.Should().Contain("Access is denied"), Patience);
    }

    [Fact]
    public void Delete_AVersionThatSfwModeHidesMeanwhile_Stays()
    {
        Seed();
        var cut = RenderPage("datasets/Robot?v=2");
        OpenVersions(cut);
        Do(cut, () => cut.Find(".mi.delete-version").Click());

        Do(cut, () => Mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() => cut.FindAll(".dv-version").Should().HaveCount(2), Patience);
        cut.Find(".dlg-sum").TextContent.Should().Be("0 versions of 3");
        cut.Find(".dlg-go").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void NewVersion_DoesNotCopyAVersionThatSfwModeHidesMeanwhile()
    {
        Seed();
        var cut = RenderPage("datasets/Robot?v=2");
        OpenVersions(cut);
        Do(cut, () => cut.Find(".mi.new-version").Click());
        cut.WaitForAssertion(() => cut.Find(".dlg-sum").TextContent.Should().StartWith("1 picture"), Patience);

        Do(cut, () => Mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() => cut.Find(".dlg-sum").TextContent.Should().Be("2 pictures and 1 video, 1 caption"), Patience);
        cut.Find(".nv-from option[selected]").GetAttribute("value").Should().Be("3");
    }

    private void LeaveBox(IRenderedComponent<IComponent> cut, string name, string text) =>
        Do(cut, () => Row(cut, name).QuerySelector("textarea")!.Change(text));

    private static string Box(IRenderedComponent<IComponent> cut, string name) =>
        Row(cut, name).QuerySelector("textarea")!.GetAttribute("value") ?? "";

    // The drive went off, or the version's folder was renamed: the text is nowhere but on this page.
    [Theory]
    [InlineData("")]
    [InlineData("Robot")]
    [InlineData(@"Robot\V3")]
    public void ACaptionThatCannotBeSaved_StaysWhenItsFolderGoes(string folder)
    {
        Seed();
        var path = Path.Combine(Fixture.Root, folder).TrimEnd('\\');
        var away = Path.Combine(Fixture.Other, "away");
        var cut = RenderPage("datasets/Robot?v=3&step=captions");
        Directory.Move(path, away);

        LeaveBox(cut, "a.png", "twenty minutes of work");
        cut.WaitForAssertion(() => cut.Find(".ds-version-note").TextContent.Should().NotBeEmpty(), Patience);
        Box(cut, "a.png").Should().Be("twenty minutes of work");

        Directory.Move(away, path);
        Services.GetRequiredService<WindowFocus>().RaiseReturned();
        cut.WaitForAssertion(() => cut.FindAll(".ds-version-note").Should().BeEmpty(), Patience);
        Box(cut, "a.png").Should().Be("twenty minutes of work");
        Do(cut, () => Row(cut, "a.png").QuerySelector(".cap-again")!.Click());
        cut.WaitForAssertion(() => CaptionOnDisk("a.png").Should().Be("twenty minutes of work"), Patience);
    }

    [Fact]
    public void ACaptionThatCannotBeSaved_StaysWhenThePictureIsChangedOutside()
    {
        Seed();
        var cut = RenderPage("datasets/Robot?v=3&step=captions");
        using (new FileStream(Fixture.PathOf("Robot", "V3", "a.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            LeaveBox(cut, "a.png", "my words");
            cut.WaitForAssertion(() => Row(cut, "a.png").QuerySelector(".cap-note.failed").Should().NotBeNull(), Patience);
        }

        Fixture.Picture(@"Robot\V3\a.png", 9, 9);
        Fixture.Picture(@"Robot\V3\d.png");
        Services.GetRequiredService<WindowFocus>().RaiseReturned();

        cut.WaitForAssertion(() => cut.FindAll(".cap-row").Should().HaveCount(5), Patience);
        Box(cut, "a.png").Should().Be("my words");
        Row(cut, "a.png").QuerySelector(".cap-note.failed").Should().NotBeNull();
        Row(cut, "a.png").QuerySelector(".cap-undo")!.HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public async Task TwoQuickUndos_AreNotTakenForAnotherProgram()
    {
        Seed();
        var cut = RenderPage("datasets/Robot?v=3&step=captions");
        foreach (var text in new[] { "one", "two", "three" })
        {
            LeaveBox(cut, "a.png", text);
            cut.WaitForAssertion(() => CaptionOnDisk("a.png").Should().Be(text), Patience);
        }

        Do(cut, () =>
        {
            Row(cut, "a.png").QuerySelector(".cap-undo")!.Click();
            Row(cut, "a.png").QuerySelector(".cap-undo")!.Click();
        });

        cut.WaitForAssertion(() => CaptionOnDisk("a.png").Should().Be("one"), Patience);
        await Task.Delay(300); // the save also has to come back to the page
        Row(cut, "a.png").QuerySelector(".cap-note").Should().BeNull();
        Box(cut, "a.png").Should().Be("one");
    }

    [Fact]
    public void Replace_WithThePictureItself_SaysThatNothingHappened()
    {
        Seed();
        Shell.PickedFiles = [Fixture.PathOf("Robot", "V3", "a.png")];
        var cut = RenderPage();
        Do(cut, () => Tile(cut, "a.png").QuerySelector(".ds-tile-more")!.Click(new MouseEventArgs()));
        Do(cut, () => cut.FindAll("[role=menuitem]").Single(i => i.TextContent.StartsWith("Replace")).Click());

        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Contain("same file").And.NotContain("Recycle Bin"), Patience);
        Fixture.Bin.Taken.Should().BeEmpty();
    }

    private static void Tick(IRenderedComponent<IComponent> cut, params int[] versions)
    {
        foreach (var number in new[] { 1, 2, 3 })
            Do(cut, () => cut.FindAll(".dv-version").Single(v => v.TextContent.Contains($"V{number}")).QuerySelector("input")!.Change(versions.Contains(number)));
    }

    // V1 cannot go, V2 goes, then it is stopped: both are said.
    [Fact]
    public void Delete_VersionsStopped_AlsoNamesTheOneThatStayed()
    {
        Seed();
        Fixture.Bin.Refused.Add("V1");
        var gate = Fixture.Bin.Gate = new SemaphoreSlim(0);
        var cut = RenderPage("datasets/Robot?v=3");
        Fixture.Picture(@"Robot\V4\x.png");
        OpenVersions(cut);
        Do(cut, () => cut.Find(".mi.delete-version").Click());
        Tick(cut, 1, 2, 3);

        Do(cut, () => cut.Find(".dlg-go").Click());
        gate.Release();
        cut.WaitForAssertion(() => cut.Find(".dlg-busy").TextContent.Should().Be("1 of 3"), Patience);
        Do(cut, () => cut.Find(".dlg-cancel").Click());
        gate.Release(5);

        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should()
            .Be("V2 of Robot moved to the Recycle Bin. V1 could not be deleted. Stopped."), Patience);
    }

    // The list is read again while the second question is open: what went before still counts as what it was.
    [Fact]
    public async Task Delete_Declined_AfterTheListChanged_NamesTheVersions()
    {
        Seed();
        Fixture.Bin.Refused.Add("V3");
        var cut = RenderPage("datasets/Robot?v=3");
        Fixture.Picture(@"Robot\V4\x.png");
        OpenVersions(cut);
        Do(cut, () => cut.Find(".mi.delete-version").Click());
        Tick(cut, 1, 2, 3);
        Do(cut, () => cut.Find(".dlg-go").Click());
        cut.WaitForAssertion(() => cut.Find(".dlg-go").TextContent.Should().Be("Delete for good"), Patience);
        await Services.GetRequiredService<Electron.Services.Datasets.IDatasetList>().RefreshAsync();

        Do(cut, () => cut.Find(".dlg-cancel").Click());

        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Be("V1 and V2 of Robot moved to the Recycle Bin."), Patience);
    }

    // Deleted in Explorer while the dialog is open: what did not go by this is not claimed.
    [Fact]
    public void Delete_AVersionThatIsGoneAlready_IsNotClaimed()
    {
        Seed();
        var cut = RenderPage("datasets/Robot?v=3");
        Fixture.Picture(@"Robot\V4\x.png");
        OpenVersions(cut);
        Do(cut, () => cut.Find(".mi.delete-version").Click());
        Tick(cut, 1, 2, 3);
        Directory.Delete(Fixture.PathOf("Robot", "V1"), recursive: true);

        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Be("V2 and V3 of Robot moved to the Recycle Bin."), Patience);
    }

    // ---------- review round 3 ----------

    private void RaiseReturned() => Services.GetRequiredService<WindowFocus>().RaiseReturned();

    private void TickOnly(IRenderedComponent<IComponent> cut, params int[] versions)
    {
        OpenVersions(cut);
        Do(cut, () => cut.Find(".mi.delete-version").Click());
        Tick(cut, versions);
    }

    private static void Go(IRenderedComponent<IComponent> cut) => Do(cut, () => cut.Find(".dlg-go").Click());

    private static void GoForGood(IRenderedComponent<IComponent> cut)
    {
        Go(cut);
        cut.WaitForAssertion(() => cut.Find(".dlg-go").TextContent.Should().Be("Delete for good"), Patience);
        Go(cut);
    }

    [Fact]
    public void DeleteForGood_WithALeftover_SaysWhatWentAndWhatIsLeft()
    {
        Seed();
        Fixture.Undeletable("Robot", "V2");
        Fixture.Bin.Refused.UnionWith(["V1", "V2"]);
        var cut = RenderPage("datasets/Robot?v=3");
        TickOnly(cut, 1, 2);

        GoForGood(cut);

        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().BeEmpty(), Patience);
        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Be("V1 and V2 of Robot deleted for good."), Patience);
        cut.WaitForAssertion(() => cut.Find(".ds-problem").TextContent.Should().Contain(".deleting-"), Patience);
        Fixture.Read("Robot").Versions.Select(v => v.Number).Should().Equal(3);
    }

    [Fact]
    public void DeleteForGood_TheWholeDataset_WithALeftover_SaysSo()
    {
        Seed();
        Fixture.Undeletable("Robot", "V2");
        Fixture.Bin.Refused.Add("Robot");
        var cut = RenderPage("datasets/Robot?v=3");
        TickOnly(cut, 1, 2, 3);

        GoForGood(cut);

        cut.WaitForAssertion(() => cut.Find(".ds-problem").TextContent.Should().Contain(".deleting-"), Patience);
        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Be("Robot deleted for good."), Patience);
    }

    [Fact]
    public void TheFolderGoesAndComesBack_TheSameVersionIsOpen()
    {
        Seed();
        var away = Path.Combine(Fixture.Other, "away");
        var cut = RenderPage("datasets/Robot?v=1");
        Directory.Move(Fixture.Root, away);
        RaiseReturned();
        cut.WaitForAssertion(() => cut.Find(".ds-surface").TextContent.Should().Contain("is not there"), Patience);

        Directory.Move(away, Fixture.Root);
        RaiseReturned();

        cut.WaitForAssertion(() => Version(cut).Should().Be("V1"), Patience);
        cut.FindAll(".ds-version-note").Should().BeEmpty();
    }

    [Fact]
    public void ADatasetThatCannotBeReadForAMoment_OpensTheSameVersionAgain()
    {
        Seed();
        var list = new UnreadableList(Fixture.Root, nsfw: false);
        var unreadable = list.Current;
        list.Show(unreadable with { Datasets = [Fixture.Read("Robot")] });
        ListInstead = list;
        var cut = RenderPage("datasets/Robot?v=1");
        Version(cut).Should().Be("V1");

        list.Show(unreadable);
        cut.WaitForAssertion(() => cut.Find(".ds-surface").TextContent.Should().Contain("Access is denied"), Patience);
        list.Show(unreadable with { Datasets = [Fixture.Read("Robot")] });

        cut.WaitForAssertion(() => Version(cut).Should().Be("V1"), Patience);
        cut.FindAll(".ds-version-note").Should().BeEmpty();
    }

    // The page stays for an unsaved caption, and its menu follows the content mode all the same.
    [Fact]
    public void AStayingPage_HidesNsfwVersionsInSfwMode()
    {
        Seed();
        var away = Path.Combine(Fixture.Other, "away");
        var cut = RenderPage("datasets/Robot?v=3&step=captions");
        Directory.Move(Fixture.Root, away);
        LeaveBox(cut, "a.png", "my words");
        cut.WaitForAssertion(() => cut.Find(".ds-version-note").TextContent.Should().NotBeEmpty(), Patience);

        Do(cut, () => Mode.SetModeAsync(ContentMode.Sfw));
        OpenVersions(cut);

        cut.WaitForAssertion(() => cut.Find(".menu .hidden-note").TextContent.Should().Contain("1 version"), Patience);
        Box(cut, "a.png").Should().Be("my words");
        Directory.Move(away, Fixture.Root);
    }

    [Fact]
    public void AStayingPage_LeavesWhenTheTextIsTakenBack()
    {
        Seed();
        var cut = RenderPage("datasets/Robot?v=3&step=captions");
        Directory.Move(Fixture.PathOf("Robot", "V3"), Path.Combine(Fixture.Other, "away"));
        LeaveBox(cut, "a.png", "my words");
        cut.WaitForAssertion(() => cut.Find(".ds-version-note").TextContent.Should().Contain("not saved"), Patience);

        Do(cut, () => Row(cut, "a.png").QuerySelector(".cap-undo")!.Click());

        cut.WaitForAssertion(() => Version(cut).Should().Be("V2"), Patience);
        cut.Find(".ds-version-note").TextContent.Should().Be("V3 is no longer there");
    }

    private FileStream HoldCaption(string name) =>
        new(Fixture.PathOf("Robot", "V3", name), FileMode.Open, FileAccess.Read, FileShare.Read);

    // Has the turn among a folder's writes until it is told to end, so a save behind it is on its way for as long as a test
    // needs. A locked file is no such hold: the save gives up after a quarter of a second, and a slow PC clicks later (#124).
    private sealed class WriteTurn
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _end = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Task _turn;

        public WriteTurn(DatasetEditor editor, string folder) => _turn = editor.LockedAsync(folder, async () =>
        {
            _started.SetResult();
            await _end.Task;
            return true;
        }, "The turn could not be held", CancellationToken.None);

        public Task Started => _started.Task.WaitAsync(PatientWaits.Guard);

        public Task EndAsync()
        {
            _end.TrySetResult();
            return _turn;
        }
    }

    /// <summary>Two changes, the second while the save of the first is on its way; then the disk between the two saves.</summary>
    private async Task WhileTheFirstIsSaved(string folder, Action first, Action second, Action between)
    {
        var editor = Services.GetRequiredService<DatasetEditor>();
        var before = new WriteTurn(editor, folder);
        await before.Started;
        first();
        var after = new WriteTurn(editor, folder);
        second();

        await before.EndAsync();
        await after.Started;
        between();
        await after.EndAsync();
    }

    // One caption file for two pictures: the text that was typed last counts.
    [Fact]
    public async Task TwoPicturesWithOneCaption_TheNewerTextWins()
    {
        Seed();
        Fixture.Picture(@"Robot\V3\a.jpg");
        var cut = RenderPage("datasets/Robot?v=3&step=captions");
        await WhileTheFirstIsSaved(Fixture.PathOf("Robot", "V3"),
            () => LeaveBox(cut, "a.jpg", "first text"),
            () => LeaveBox(cut, "a.png", "second, newer text"),
            () => CaptionOnDisk("a.png").Should().Be("first text"));

        cut.WaitForAssertion(() => CaptionOnDisk("a.png").Should().Be("second, newer text"), Patience);
        cut.WaitForAssertion(() => Box(cut, "a.jpg").Should().Be("second, newer text"), Patience);
        Box(cut, "a.png").Should().Be("second, newer text");
        cut.FindAll(".cap-note").Should().BeEmpty();
    }

    [Fact]
    public async Task Viewer_UndoWhileTheSaveBeforeItRuns_IsSavedToo()
    {
        Seed();
        var cut = RenderPage("datasets/Robot?v=3");
        Do(cut, () => Tile(cut, "a.png").DoubleClick());
        var session = Services.GetRequiredService<DockedViewerHost>().Session!;
        var item = (Electron.Services.Datasets.DatasetPictureItem)session.Current!;
        await WhileTheFirstIsSaved(Fixture.PathOf("Robot", "V3"),
            () => Do(cut, () => { item.Caption.Commit("B"); session.NotifyEdited(item); }),
            () => Do(cut, () => { item.Caption.Undo(); session.NotifyEdited(item); }),
            () => CaptionOnDisk("a.png").Should().Be("B"));

        await Wait.Until(() => CaptionOnDisk("a.png") == "caption a", "the undo to be saved");
        item.Caption.Text.Should().Be("caption a");
    }

    // A look while another program moves the pictures: one is missing for a moment.
    [Fact]
    public void ACaptionThatCannotBeSaved_ComesBackWithItsPicture()
    {
        Seed();
        var cut = RenderPage("datasets/Robot?v=3&step=captions");
        using (HoldCaption("a.txt"))
        {
            LeaveBox(cut, "a.png", "my words");
            cut.WaitForAssertion(() => Row(cut, "a.png").QuerySelector(".cap-note.failed").Should().NotBeNull(), Patience);
        }

        var away = Path.Combine(Fixture.Other, "a.png");
        File.Move(Fixture.PathOf("Robot", "V3", "a.png"), away);
        RaiseReturned();
        cut.WaitForAssertion(() => cut.FindAll(".cap-row").Should().HaveCount(3), Patience);

        File.Move(away, Fixture.PathOf("Robot", "V3", "a.png"));
        RaiseReturned();
        cut.WaitForAssertion(() => cut.FindAll(".cap-row").Should().HaveCount(4), Patience);
        Box(cut, "a.png").Should().Be("my words");
        Row(cut, "a.png").QuerySelector(".cap-note.failed").Should().NotBeNull();
    }

    [Fact]
    public void ACaptionThatCannotBeSaved_GoesWithADeletedPicture()
    {
        Seed();
        var cut = RenderPage("datasets/Robot?v=3&step=captions");
        using (HoldCaption("a.txt"))
        {
            LeaveBox(cut, "a.png", "my words");
            cut.WaitForAssertion(() => Row(cut, "a.png").QuerySelector(".cap-note.failed").Should().NotBeNull(), Patience);
        }

        Do(cut, () => Navigation.NavigateTo("datasets/Robot?v=3&step=images"));
        Click(cut, "a.png");
        Do(cut, () => cut.Find(".ds-delete").Click());
        Go(cut);
        cut.WaitForAssertion(() => Names(cut).Should().NotContain("a.png"), Patience);
        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Contain("a.png"), Patience);

        Fixture.Picture(@"Robot\V3\a.png", 7, 7);
        Fixture.Write(@"Robot\V3\a.txt", "another picture");
        RaiseReturned();
        Do(cut, () => Navigation.NavigateTo("datasets/Robot?v=3&step=captions"));
        cut.WaitForAssertion(() => cut.FindAll(".cap-row").Should().HaveCount(4), Patience);
        Box(cut, "a.png").Should().Be("another picture");
    }

    // A second click while the first is still being saved takes it back, also on the disk.
    [Fact]
    public async Task TwoQuickClicksOnAThumb_LeaveNoRating()
    {
        Seed();
        var cut = RenderPage();
        await WhileTheFirstIsSaved(Fixture.PathOf("Robot"),
            () => Do(cut, () => Tile(cut, "c.png").QuerySelector(".ds-up")!.Click()),
            () => Do(cut, () => Tile(cut, "c.png").QuerySelector(".ds-up")!.Click()),
            () => RatingOnDisk("c.png").Should().Be(ImageRating.Ready));

        await Wait.Until(() => RatingOnDisk("c.png") == ImageRating.None, "the second click to be saved");
        Badge(cut, "c.png").Should().Be("");
        cut.FindAll(".ds-problem").Should().BeEmpty();
    }

    // The old app gives an old dataset its "V1" while a caption is not saved.
    [Fact]
    public void ACaptionThatCannotBeSaved_StaysWhenTheOldAppMakesVersions()
    {
        Fixture.Picture(@"Old\a.png");
        Fixture.Write(@"Old\a.txt", "start");
        var cut = RenderPage("datasets/Old?step=captions");
        using (new FileStream(Fixture.PathOf("Old", "a.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            LeaveBox(cut, "a.png", "my words");
            cut.WaitForAssertion(() => cut.Find(".cap-note.failed"), Patience);
        }

        Directory.CreateDirectory(Fixture.PathOf("Old", "V1"));
        Directory.CreateDirectory(Fixture.PathOf("Old", "V2"));
        foreach (var name in new[] { "a.png", "a.txt" }) File.Move(Fixture.PathOf("Old", name), Fixture.PathOf("Old", "V1", name));
        RaiseReturned();

        cut.WaitForAssertion(() => Box(cut, "a.png").Should().Be("my words"), Patience);
        for (var i = 0; i < 20; i++)
        {
            Thread.Sleep(50);
            Box(cut, "a.png").Should().Be("my words");
        }

        Do(cut, () => Row(cut, "a.png").QuerySelector(".cap-again")!.Click());
        cut.WaitForAssertion(() => File.ReadAllText(Fixture.PathOf("Old", "V1", "a.txt")).Should().Be("my words"), Patience);
    }

    // V1 is in the bin already when SFW mode takes the rest away: that is still said, without the dataset's name.
    [Fact]
    public async Task Delete_HiddenInTheMiddle_StillSaysWhatWent()
    {
        Seed();
        Fixture.Settings("Robot", """{ "VersionNsfwFlags": { "2": true, "3": true } }""");
        Fixture.Bin.Refused.Add("V2");
        var cut = RenderPage("datasets/Robot?v=3");
        TickOnly(cut, 1, 2);
        Go(cut);
        cut.WaitForAssertion(() => cut.Find(".dlg-go").TextContent.Should().Be("Delete for good"), Patience);
        RaiseReturned();
        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().NotBeEmpty(), Patience);
        var list = Services.GetRequiredService<Electron.Services.Datasets.IDatasetList>();
        await Wait.Until(() => list.Current.Datasets!.Single().Versions.Count <= 2, "the list to know that V1 is gone");

        Do(cut, () => Mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Be("V1 moved to the Recycle Bin."), Patience);
        cut.FindAll(".dlg").Should().BeEmpty();
    }

    [Fact]
    public void DeleteForGood_IsNoLongerAsked_WhenSfwModeHidesTheVersion()
    {
        Seed();
        Fixture.Bin.Refused.Add("V2");
        var cut = RenderPage("datasets/Robot?v=2");
        OpenVersions(cut);
        Do(cut, () => cut.Find(".mi.delete-version").Click());
        Go(cut);
        cut.WaitForAssertion(() => cut.Find(".dlg-go").TextContent.Should().Be("Delete for good"), Patience);

        Do(cut, () => Mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().BeEmpty(), Patience);
        Fixture.Read("Robot").Versions.Should().HaveCount(3);
    }

    private sealed class UnreadableList(string root, bool nsfw) : Electron.Services.Datasets.IDatasetList
    {
        public Electron.Services.Datasets.DatasetListState Current { get; private set; } = new(root, true,
            [new Dataset("Robot", Path.Combine(root, "Robot"), null, null, "This dataset cannot be read: Access is denied.", []) { HasNsfwMark = nsfw }], [], null);

        public event Action? Changed;

        public void Show(Electron.Services.Datasets.DatasetListState state)
        {
            Current = state;
            Changed?.Invoke();
        }

        public Task<Electron.Services.Datasets.DatasetListState> RefreshAsync(CancellationToken ct = default) => Task.FromResult(Current);
    }
}
