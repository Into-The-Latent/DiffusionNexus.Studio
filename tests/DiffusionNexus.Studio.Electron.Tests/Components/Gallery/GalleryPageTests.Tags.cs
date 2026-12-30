using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Electron.Components.Pages.Gallery;
using DiffusionNexus.Studio.Electron.Services.Gallery;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Gallery;

/// <summary>The filter by tags on the page (#83): the button, the panel beside the grid, the strip above it and the notes.</summary>
public partial class GalleryPageTests
{
    /// <summary>
    /// Seven files, newest first. Two safe ones with tags, two NSFW ones with tags ("nude" is only theirs), a checked one without any, a picture
    /// nobody checked and a video.
    /// </summary>
    private void TaggedFiles()
    {
        _marks.RateWith(_fixture.Picture("sea.png", minutes: 7), "general", "beach", "long_hair", "smile");
        _marks.RateWith(_fixture.Picture("hill.png", minutes: 6), "sensitive", "long_hair", "smile");
        _marks.RateWith(_fixture.Picture("night.png", minutes: 5), "explicit", "long_hair", "nude", "smile");
        _marks.RateWith(_fixture.Picture("bare.png", minutes: 4), "explicit", "nude");
        _marks.RateWith(_fixture.Picture("plain.png", minutes: 3), "general");
        _fixture.Picture("new.png", minutes: 2);
        _fixture.Video("clip.mp4", minutes: 1);
    }

    private IRenderedComponent<IComponent> RenderTagged(ContentMode mode = ContentMode.Nsfw)
    {
        TaggedFiles();
        _mode.Mode = mode;
        var cut = RenderWithTiles(mode == ContentMode.Sfw ? 5 : 7);
        Eventually(cut, () => Session.View!.Knowledge.IsKnown.Should().BeTrue());
        return cut;
    }

    private IRenderedComponent<IComponent> RenderWithPanel(ContentMode mode = ContentMode.Nsfw)
    {
        var cut = RenderTagged(mode);
        Press(cut, ".ga-tags-button");
        Eventually(cut, () => cut.FindAll(".ga-tag").Should().NotBeEmpty());
        return cut;
    }

    /// <summary>The panel's rows as the user reads them: "long_hair 3", a ticked one "* long_hair 3".</summary>
    private static IEnumerable<string> TagRows(IRenderedComponent<IComponent> cut) => cut.FindAll(".ga-tag").Select(r =>
        $"{(r.QuerySelector("input")!.HasAttribute("checked") ? "* " : "")}{r.QuerySelector(".ga-tag-name")!.TextContent} {r.QuerySelector(".ga-tag-count")!.TextContent}");

    /// <summary>The strip's buttons by what a screen reader says, "Clear tags" the last; none while there is no strip.</summary>
    private static IEnumerable<string> Strip(IRenderedComponent<IComponent> cut) =>
        cut.FindAll(".ga-ticked button").Select(b => b.GetAttribute("aria-label") ?? b.TextContent);

    /// <summary>Not in the same moment as the last one: the second click of a double-click is not taken.</summary>
    private void TickRow(IRenderedComponent<IComponent> cut, string tag, bool isTicked = true)
    {
        _clock.Advance(TimeSpan.FromSeconds(1));
        Do(cut, () => cut.FindAll(".ga-tag").Single(r => r.QuerySelector(".ga-tag-name")!.TextContent == tag).QuerySelector("input")!.Change(isTicked));
    }

    private void PressInStrip(IRenderedComponent<IComponent> cut, string label)
    {
        _clock.Advance(TimeSpan.FromSeconds(1));
        Do(cut, () => cut.FindAll(".ga-ticked button").Single(b => (b.GetAttribute("aria-label") ?? b.TextContent) == label).Click());
    }

    // ---------- the button and the panel ----------

    [Fact]
    public void TheButton_OpensThePanelBesideTheGrid_AndClosesIt()
    {
        var cut = RenderTagged();
        var button = cut.Find(".ga-tools .ga-tags-button");
        (button.GetAttribute("type"), button.TextContent, button.GetAttribute("aria-pressed")).Should().Be(("button", "Tags", "false"));
        cut.FindAll(".ga-tags, .ga-ticked").Should().BeEmpty();
        _marks.AllTagsReads.Should().BeEmpty("nobody needs them yet");
        var grid = cut.FindComponent<DiffusionNexus.Studio.Electron.Components.Grid.SelectableGrid<GalleryItem>>().Instance;

        Press(cut, ".ga-tags-button");

        Eventually(cut, () => TagRows(cut).Should().Equal("long_hair 3", "smile 3", "nude 2", "beach 1"));
        cut.Find(".ga-tags-button").GetAttribute("aria-pressed").Should().Be("true");
        cut.Find(".ga-main").ClassList.Should().Contain("with-tags");
        cut.Find(".ga-main > aside.ga-tags h2").TextContent.Should().Be("Tags");
        cut.Find(".ga-tags-what").TextContent.Should().Be("4 tags in the 6 pictures shown");
        cut.FindAll(".sgrid-tile").Should().HaveCount(7);
        cut.FindComponent<DiffusionNexus.Studio.Electron.Components.Grid.SelectableGrid<GalleryItem>>().Instance
            .Should().BeSameAs(grid, "a new one would lose its place and its tiles");

        Press(cut, ".ga-tags-button");
        Eventually(cut, () => cut.FindAll(".ga-tags").Should().BeEmpty());
        cut.Find(".ga-main").ClassList.Should().NotContain("with-tags");
    }

    private IEnumerable<string?> FocusedByItself() =>
        JSInterop.Invocations["Blazor._internal.domWrapper.focus"].Select(i => ((ElementReference)i.Arguments[0]!).Id);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OpenedByTheButton_ItsTextBoxHasTheFocus_AndClosing_GivesItBack(bool withEsc)
    {
        var cut = RenderTagged();
        FocusedByItself().Should().BeEmpty();

        Press(cut, ".ga-tags-button");
        await Wait.Until(() => FocusedByItself().Count() == 1, "the focus in the text box");
        if (withEsc) Do(cut, () => cut.Find(".ga-tags").KeyDown(new KeyboardEventArgs { Key = "Escape" }));
        else Press(cut, ".ga-tags .lv-detail-close");

        Eventually(cut, () => cut.FindAll(".ga-tags").Should().BeEmpty());
        await Wait.Until(() => FocusedByItself().Count() == 2, "the focus on the button");
        FocusedByItself().Should().OnlyHaveUniqueItems();
        var toolbar = cut.FindComponent<GalleryToolbar>();
        await toolbar.InvokeAsync(async () => await toolbar.Instance.FocusTagsAsync());
        FocusedByItself().Last().Should().Be(FocusedByItself().ElementAt(1), "that is the button");
    }

    // Review round 2: a gallery drive that goes and comes back makes the panel anew. The user may be typing somewhere else by then.
    [Fact]
    public async Task FilesThatGoAndComeBack_BringThePanel_WithoutTheFocus()
    {
        var cut = RenderWithPanel();
        await Wait.Until(() => FocusedByItself().Count() == 1, "the text box");

        foreach (var file in Directory.GetFiles(_fixture.Root)) File.Delete(file);
        await cut.InvokeAsync(Session.RefreshAsync);
        Eventually(cut, () => cut.FindAll(".ga-tags").Should().BeEmpty());
        TaggedFiles();

        // They are other files by their time: the ratings made of them have to be read, or they count only when all of this took less than a second.
        _marks.RaiseChanged();
        await cut.InvokeAsync(Session.RefreshAsync);
        Eventually(cut, () => cut.FindAll(".ga-tag").Should().NotBeEmpty());
        await cut.InvokeAsync(() => { });
        FocusedByItself().Should().HaveCount(1);

        // The button still gives it.
        Press(cut, ".ga-tags-button");
        Eventually(cut, () => cut.FindAll(".ga-tags").Should().BeEmpty());
        Press(cut, ".ga-tags-button");
        await Wait.Until(() => FocusedByItself().Count() == 2, "the text box");
    }

    // The ticks and the panel are this window's for as long as it lives, and so the page finds them again. It takes no focus then.
    [Fact]
    public async Task LeavingThePage_KeepsThePanelAndTheTicks()
    {
        var cut = RenderWithPanel();
        TickRow(cut, "nude");
        Eventually(cut, () => Names(cut).Should().Equal("night.png", "bare.png"));
        var focused = FocusedByItself().Count();

        await DisposeComponentsAsync();
        var again = RenderWithTiles(2);

        Eventually(again, () => TagRows(again).Should().Equal("* nude 2", "long_hair 1", "smile 1"));
        Strip(again).Should().Equal("Remove the tag nude", "Clear tags");
        FocusedByItself().Should().HaveCount(focused);
        _settings.SavedGalleryViews.Should().BeEmpty();
    }

    // ---------- ticking ----------

    [Fact]
    public void Ticks_NarrowTheGrid_AndTheStripTakesThemBack()
    {
        var cut = RenderWithPanel();

        TickRow(cut, "long_hair");
        Eventually(cut, () => Names(cut).Should().Equal("sea.png", "hill.png", "night.png"));
        Eventually(cut, () => TagRows(cut).Should().Equal("* long_hair 3", "smile 3", "beach 1", "nude 1"));
        Note(cut, ".ga-tags-button").Should().Be("Tags · 1");
        Note(cut, ".ga-filtered").Should().Be("Your filters hide 4: 4 without the ticked tag. Show all");
        Strip(cut).Should().Equal("Remove the tag long_hair", "Clear tags");
        cut.Find(".ga-ticked > span").TextContent.Should().Be("Filtered by:");
        cut.FindAll(".ga-ticked button").Should().OnlyContain(b => b.GetAttribute("type") == "button");

        TickRow(cut, "nude");
        Eventually(cut, () => Names(cut).Should().Equal("night.png"));
        Eventually(cut, () => Note(cut, ".ga-filtered").Should().Be("Your filters hide 6: 6 without the ticked tags. Show all"));
        Note(cut, ".ga-tags-button").Should().Be("Tags · 2");

        TickRow(cut, "long_hair", isTicked: false);
        Eventually(cut, () => Names(cut).Should().Equal("night.png", "bare.png"));
        TickRow(cut, "smile");
        Eventually(cut, () => Strip(cut).Should().Equal("Remove the tag nude", "Remove the tag smile", "Clear tags"));
        PressInStrip(cut, "Remove the tag nude");
        Eventually(cut, () => Names(cut).Should().Equal("sea.png", "hill.png", "night.png"));
        PressInStrip(cut, "Clear tags");
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(7));
        cut.FindAll(".ga-ticked, .ga-filtered").Should().BeEmpty();
        Note(cut, ".ga-tags-button").Should().Be("Tags");
    }

    // The box shows what is ticked at once, though the grid is still being worked out.
    [Fact]
    public void ATick_ShowsAtOnce()
    {
        var cut = RenderWithPanel();
        using var hold = new ManualResetEventSlim();
        _clock.Advance(TimeSpan.FromSeconds(1));
        _clock.Hold = hold;
        try
        {
            _ = cut.InvokeAsync(() => Session.TickAsync("smile", true));
            cut.FindComponent<GalleryPage>().Render();
            TagRows(cut).Should().Equal("long_hair 3", "* smile 3", "nude 2", "beach 1");
            Note(cut, ".ga-tags-button").Should().Be("Tags · 1");
            cut.FindAll(".sgrid-tile").Should().HaveCount(7);
        }
        finally
        {
            _clock.Hold = null;
            hold.Set();
        }

        Eventually(cut, () => TagRows(cut).First().Should().Be("* smile 3"));
    }

    // Every number the user can read is one of the seven files: the header, "Select all N", SFW mode's note, the filter line and the rows.
    [Theory]
    [InlineData(ContentMode.Nsfw, "", new[] { "smile" }, 3, "Your filters hide 4: 4 without the ticked tag.")]
    [InlineData(ContentMode.Sfw, "", new[] { "smile" }, 2, "Your filters hide 3: 3 without the ticked tag.")]
    [InlineData(ContentMode.Nsfw, "", new[] { "smile", "nude" }, 1, "Your filters hide 6: 6 without the ticked tags.")]
    [InlineData(ContentMode.Nsfw, "i", new[] { "smile" }, 2, "Your filters hide 5: 4 without the ticked tag, 1 by the search.")]
    [InlineData(ContentMode.Sfw, "ea", new[] { "smile", "beach" }, 1, "Your filters hide 4: 4 without the ticked tags.")]
    [InlineData(ContentMode.Sfw, "hill", new[] { "smile", "long_hair" }, 1, "Your filters hide 4: 3 without the ticked tags, 1 by the search.")]
    public async Task WithTickedTags_EveryNumberAgrees(ContentMode mode, string search, string[] tags, int shown, string filters)
    {
        var cut = RenderWithPanel(mode);
        foreach (var tag in tags)
        {
            TickRow(cut, tag);
            Eventually(cut, () => TagRows(cut).Should().Contain(r => r.StartsWith($"* {tag} ")));
        }

        await Type(cut, search);

        // The search's own note first: the tiles and the filter line may be the same before the search as after it (#128).
        if (search.Length > 0) Eventually(cut, () => Note(cut, ".search-note").Should().Contain($"{shown} of {shown + Session.View!.Filtered.BySearch} "));
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(shown));
        Eventually(cut, () => Note(cut, ".ga-filtered").Should().Be(filters + " Show all"));
        Note(cut, ".sbar-all").Should().Be($"Select all {shown}");
        NumbersIn(Note(cut, ".ga-count")).Sum().Should().Be(shown);
        Note(cut, ".hidden-note").Should().Be(mode == ContentMode.Sfw ? "2 hidden by SFW mode" : null);
        (shown + NumbersIn(Note(cut, ".hidden-note")).Sum() + NumbersIn(filters).First()).Should().Be(7);
        NumbersIn(filters).Skip(1).Sum().Should().Be(NumbersIn(filters).First());
        TagRows(cut).Take(tags.Length).Should().Equal(tags.Select(t => $"* {t} {shown}"));
        Note(cut, ".ga-tags-what").Should().EndWith($" in the {(shown == 1 ? "1 picture" : $"{shown} pictures")} shown");
        if (mode == ContentMode.Sfw) cut.Markup.Should().NotContain("nude").And.NotContain("night").And.NotContain("bare");
    }

    [Theory]
    [InlineData(0, 1204, 0, 1, "Your filters hide 1,204: 1,204 without the ticked tag.")]
    [InlineData(1500, 1204, 3, 2, "Your filters hide 2,707: 1,500 without a star, 1,204 without the ticked tags, 3 by the search.")]
    public void TheFilterLine_NamesTheTagsPart(int notFavorites, int withoutTheTags, int bySearch, int ticked, string text) =>
        GalleryWords.FilteredText(new Core.Gallery.GalleryFiltered(0, 0, 0, notFavorites, withoutTheTags, bySearch), Core.Gallery.GalleryViewSetting.Default, ticked)
            .Should().Be(text);

    [Fact]
    public void TheStrip_StandsAboveTheGrid_AlsoWhileThePanelIsClosed()
    {
        var cut = RenderWithPanel();
        TickRow(cut, "beach");
        Eventually(cut, () => Names(cut).Should().Equal("sea.png"));

        Press(cut, ".ga-tags-button");

        Eventually(cut, () => cut.FindAll(".ga-tags").Should().BeEmpty());
        Strip(cut).Should().Equal("Remove the tag beach", "Clear tags");
        cut.Find(".ga-files").Children.Select(c => c.ClassList[0]).Should().Equal("ga-ticked", "sbar", "sgrid");
        cut.Find(".ga-tags-button").TextContent.Should().Be("Tags · 1");
        PressInStrip(cut, "Remove the tag beach");
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(7));
    }

    // The next tag slides under the mouse.
    [Fact]
    public void ADoubleClickInTheStrip_TakesOneTag()
    {
        var cut = RenderWithPanel();
        TickRow(cut, "smile");
        TickRow(cut, "long_hair");
        Eventually(cut, () => Strip(cut).Should().HaveCount(3));

        PressInStrip(cut, "Remove the tag smile");
        Eventually(cut, () => Strip(cut).Should().Equal("Remove the tag long_hair", "Clear tags"));
        Do(cut, () => cut.Find(".ga-ticked-tag").Click());
        Do(cut, () => cut.Find(".ga-clear-tags").Click());

        Session.Ticked.Names.Should().Equal("long_hair");
        PressInStrip(cut, "Remove the tag long_hair");
        Session.Ticked.Count.Should().Be(0);
    }

    // Review round 1: with the last tag the strip goes, and the bar takes its place. A selection of two became one of all.
    [Theory]
    [InlineData("Remove the tag smile", ".sbar-all", 7)]
    [InlineData("Clear tags", ".sbar-clear", 0)]
    [InlineData("Remove the tag smile", ".ga-select-favorites", 1)]
    public async Task ADoubleClickOnTheStripsLastButton_LeavesTheSelection(string inStrip, string inBar, int selectedLater)
    {
        var cut = RenderWithPanel();
        await cut.InvokeAsync(() => Session.FavoriteAsync([Item("sea.png")], true));
        TickRow(cut, "smile");
        Eventually(cut, () => Names(cut).Should().Equal("sea.png", "hill.png", "night.png"));
        SelectOnly(cut, "hill.png", "night.png");
        void InBar() => Do(cut, () => cut.Find(inBar).Click());

        PressInStrip(cut, inStrip);
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(7));
        cut.FindAll(".ga-ticked").Should().BeEmpty();
        _clock.Advance(ViewerSession.MeantForTheOneBefore - TimeSpan.FromMilliseconds(1));
        InBar();
        Session.Selection.Selected.Select(i => i.Title).Should().BeEquivalentTo("hill.png", "night.png");

        _clock.Advance(TimeSpan.FromMilliseconds(1));
        InBar();
        Session.Selection.Count.Should().Be(selectedLater);
    }

    // The bar's other buttons are the page's: none of them asks, saves, marks or opens anything either.
    [Fact]
    public async Task ADoubleClickOnTheStripsLastButton_StartsNothingInTheBar()
    {
        var cut = RenderWithPanel();
        TickRow(cut, "smile");
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(3));
        SelectOnly(cut, "hill.png", "night.png");
        PressInStrip(cut, "Clear tags");
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(7));

        foreach (var button in new[] { ".sbar .fav-toggle", ".ga-add", ".ga-explorer", ".ga-delete" }) Press(cut, button);
        MarkSelectionAs(cut, "NSFW");

        // Stars and marks are saved one call after the other, in the background: when these two are done, whatever a click had begun is done too.
        await cut.InvokeAsync(() => Session.FavoriteAsync([], true));
        await cut.InvokeAsync(() => Session.MarkAsync([], null));
        cut.FindAll(".dlg").Should().BeEmpty();
        (Session.View!.Favorites, _marks.Saved.Sum(s => s.Paths.Length), _shell.ShownItems.Count).Should().Be((0, 0, 0));
        _clock.Advance(ViewerSession.MeantForTheOneBefore);
        Press(cut, ".ga-delete");
        Eventually(cut, () => cut.FindAll(".dlg").Should().HaveCount(1));
    }

    // The button that had the focus is gone: Ctrl+A and Esc have to reach the grid.
    [Fact]
    public async Task ATagTakenOffTheStrip_LeavesTheFocusToTheGrid()
    {
        var cut = RenderWithPanel();
        TickRow(cut, "smile");
        Eventually(cut, () => Strip(cut).Should().HaveCount(2));
        await Wait.Until(() => JSInterop.Invocations["dnShell.focusIfNone"].Count == 1, "the row's focus");

        PressInStrip(cut, "Remove the tag smile");

        var grid = cut.FindComponent<DiffusionNexus.Studio.Electron.Components.Grid.SelectableGrid<GalleryItem>>().Instance.Element.Id;
        await Wait.Until(() => JSInterop.Invocations["dnShell.focusIfNone"].Any(i => ((ElementReference)i.Arguments[0]!).Id == grid), "the focus");
    }

    [Fact]
    public async Task ShowAll_ClearsTheTagsToo()
    {
        var cut = RenderWithPanel();
        TickRow(cut, "smile");
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(3));
        await Type(cut, "sea");
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(1));

        Press(cut, ".ga-show-all");

        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(7));
        (Session.Ticked.Count, Session.IsTagsOpen).Should().Be((0, true));
        Eventually(cut, () => TagRows(cut).Should().NotContain(r => r.StartsWith('*')));
        cut.FindAll(".ga-ticked, .ga-filtered, .search-note").Should().BeEmpty();
    }

    // The same picture stays shown and selected: only the tick can take the note away.
    [Fact]
    public void TheNoteAboutADataset_GoesWithATick()
    {
        ADataset();
        var cut = RenderWithPanel();
        SelectOnly(cut, "sea.png");
        Ask(cut);
        AddTo(cut, 1);
        Eventually(cut, () => Added(cut).Should().Be("1 added"));

        TickRow(cut, "smile");

        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(3));
        cut.FindAll(".ga-added").Should().BeEmpty();
        Session.Selection.Count.Should().Be(1);
    }

    // Another filter is another list, and starts at its top; the same tags are the same list, in whatever order they were ticked.
    [Fact]
    public async Task ThePlace_BelongsToTheTickedTags()
    {
        var cut = RenderTagged();
        List<object?> Places() => [.. JSInterop.Invocations["dnShell.keepScroll"].Select(i => i.Arguments[2])];
        async Task Ticked(params string[] tags)
        {
            var before = Places().Count;
            await cut.InvokeAsync(Session.ClearTagsAsync);
            await Wait.Until(() => Places().Count > before, "the whole list's place");
            foreach (var tag in tags)
            {
                before = Places().Count;
                await cut.InvokeAsync(() => Session.TickAsync(tag, true));
                await Wait.Until(() => Places().Count > before, $"the place with {tag}");
            }
        }

        await Wait.Until(() => Places().Count == 1, "the first place");
        await cut.InvokeAsync(() => Session.TickAsync("nude", true));
        await Wait.Until(() => Places().Count == 2, "the second");
        await Ticked("smile", "long_hair");
        var one = Places()[^1];
        await Ticked("long_hair", "smile");

        Places()[^1].Should().Be(one);
        Places().Distinct().Should().HaveCount(5, "all, nude, smile, long_hair, and both");
    }

    [Fact]
    public void NoTagIsCountedInARender()
    {
        var cut = RenderWithPanel();
        TickRow(cut, "smile");
        Eventually(cut, () => Names(cut).Should().HaveCount(3));
        Eventually(cut, () => cut.Find(".ga-refresh").HasAttribute("disabled").Should().BeFalse());
        var (arrangements, list) = (Session.Arrangements, Session.View!.Tags.List);

        SelectTile(cut, 1, 1);
        cut.Find(".ga-tags-text").Input("hair");
        cut.FindComponent<GalleryPage>().Render();

        (Session.Arrangements, ReferenceEquals(Session.View.Tags.List, list)).Should().Be((arrangements, true));
    }

    // ---------- nothing is shown ----------

    [Fact]
    public async Task WhenNothingIsLeft_ThePanelAndTheStripStay()
    {
        var cut = RenderWithPanel();
        TickRow(cut, "beach");
        Eventually(cut, () => Names(cut).Should().Equal("sea.png"));
        var panel = cut.FindComponent<GalleryTagsPanel>().Instance;

        await Type(cut, "zebra");

        Eventually(cut, () => Note(cut, ".ga-no-match").Should().Be("Nothing matches your filters."));
        cut.FindComponent<GalleryTagsPanel>().Instance.Should().BeSameAs(panel, "a new one would lose the keyboard focus");
        TagRows(cut).Should().Equal("* beach 0");
        Note(cut, ".ga-tags-what").Should().Be("No picture is shown.");
        TickRow(cut, "beach", isTicked: false);
        Eventually(cut, () => Note(cut, ".ga-tags-says").Should().Be("No picture is shown."));
        cut.FindAll(".ga-ticked").Should().BeEmpty();
    }

    // ---------- SFW mode ----------

    [Fact]
    public async Task ATagOfHiddenPicturesOnly_IsNotNamedInSfwMode_AndItsChipTakesItAway()
    {
        var cut = RenderWithPanel();
        TickRow(cut, "nude");
        Eventually(cut, () => Strip(cut).Should().HaveCount(2));
        TickRow(cut, "smile");
        Eventually(cut, () => Names(cut).Should().Equal("night.png"));

        await Switch(cut, ContentMode.Sfw);

        Eventually(cut, () => Strip(cut).Should().Equal("Remove the tag smile", "Remove 1 tag not named in SFW mode", "Clear tags"));
        cut.Markup.Should().NotContain("nude").And.NotContain("night");
        TagRows(cut).Should().Equal("* smile 0");
        Note(cut, ".ga-tags-button").Should().Be("Tags · 2");
        Note(cut, ".ga-no-match").Should().NotBeNull();

        await Switch(cut, ContentMode.Nsfw);
        Eventually(cut, () => Strip(cut).Should().Equal("Remove the tag nude", "Remove the tag smile", "Clear tags"));
        await Switch(cut, ContentMode.Sfw);
        PressInStrip(cut, "Remove 1 tag not named in SFW mode");
        Eventually(cut, () => Names(cut).Should().Equal("sea.png", "hill.png"));
        Session.Ticked.Names.Should().Equal("smile");
    }

    // Ctrl+Shift+N leaves a field so that its edit is saved, and with it went the focus of the panel (review round 1). What the browser does with it
    // no test here sees; that the script still names the panel's fields as they are, this one does.
    [Fact]
    public void TheShortcutForTheMode_LeavesTheFocusInThePanel()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "DiffusionNexus.Studio.slnx"))) root = Path.GetDirectoryName(root)!;
        var script = File.ReadAllText(Path.Combine(root, "src", "DiffusionNexus.Studio.Electron", "wwwroot", "shell.js"));
        var kept = System.Text.RegularExpressions.Regex.Match(script, @"!active\.matches\('([^']+)'\)").Groups[1].Value;

        var cut = RenderWithPanel();

        cut.FindAll(".ga-tags input").Should().HaveCount(5).And.OnlyContain(i => i.Matches(kept));
    }

    // Review round 1: its row goes with the switch, and the keyboard focus went with it.
    [Fact]
    public async Task ARowWithTheFocus_ThatSfwModeTakesAway_LeavesItToTheTextBox()
    {
        var cut = RenderWithPanel();
        IEnumerable<string?> Focused() => JSInterop.Invocations["dnShell.focusIfNone"].Select(i => ((ElementReference)i.Arguments[0]!).Id);
        await Wait.Until(() => FocusedByItself().Any(), "the text box, which has the focus of the opening");
        var text = FocusedByItself().Single();
        Do(cut, () => cut.FindAll(".ga-tag").Single(r => r.TextContent.Contains("nude")).QuerySelector("input")!.FocusIn());

        await Switch(cut, ContentMode.Sfw);

        await Wait.Until(() => Focused().Any(), "the focus");
        Focused().Should().Equal(text);
    }

    // Review round 1: what was typed to find the tag stayed in the box.
    [Fact]
    public async Task ATagsNameThatWasTyped_LeavesTheBoxWithTheSwitchToSfwMode_AndWithNoOtherChange()
    {
        var cut = RenderWithPanel();
        string? Typed() => cut.Find(".ga-tags-text").GetAttribute("value");
        Do(cut, () => cut.Find(".ga-tags-text").Input("nude"));
        Eventually(cut, () => TagRows(cut).Should().Equal("nude 2"));
        TickRow(cut, "nude");
        Eventually(cut, () => Names(cut).Should().Equal("night.png", "bare.png"));
        Typed().Should().Be("nude");

        await Switch(cut, ContentMode.Sfw);

        Eventually(cut, () => Strip(cut).Should().Equal("Remove 1 tag not named in SFW mode", "Clear tags"));
        Typed().Should().BeNullOrEmpty();
        cut.Markup.Should().NotContain("nude").And.NotContain("night").And.NotContain("bare");

        PressInStrip(cut, "Clear tags");
        Eventually(cut, () => TagRows(cut).Should().Equal("long_hair 2", "smile 2", "beach 1"));
        Do(cut, () => cut.Find(".ga-tags-text").Input("long"));
        await Switch(cut, ContentMode.Nsfw);
        Eventually(cut, () => TagRows(cut).Should().Equal("long_hair 3"));
        Typed().Should().Be("long");
    }

    [Theory]
    [InlineData(1, "1 tag not named in SFW mode")]
    [InlineData(3, "3 tags not named in SFW mode")]
    public void TagsThatAreNotNamed_AreCounted(int count, string text) => GalleryWords.UnnamedTagsText(count).Should().Be(text);

    // ---------- when the tags cannot be told ----------

    [Fact]
    public void TagsThatCannotBeRead_HideEverything_AndClearTagsIsTheWayOut()
    {
        var cut = RenderWithPanel();
        TickRow(cut, "smile");
        Eventually(cut, () => Names(cut).Should().HaveCount(3));
        _marks.AllTagsError = new IOException("Fixture: the disk is asleep.");

        _marks.RaiseChanged();

        Eventually(cut, () => Note(cut, ".ga-tags-problem").Should()
            .Be("The tags could not be read, so the tag filter hides everything. Clear the tags to see the gallery."));
        cut.Find(".ga-tags-problem").GetAttribute("role").Should().Be("alert");
        cut.FindAll(".sgrid-tile").Should().BeEmpty();
        Note(cut, ".ga-filtered").Should().Be("Your filters hide 7: 7 without the ticked tag. Show all");
        Note(cut, ".ga-tags-says").Should().Be("The tags could not be read. The console says why.");
        cut.Markup.Should().NotContain("asleep");

        PressInStrip(cut, "Clear tags");
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(7));
        cut.FindAll(".ga-tags-problem").Should().BeEmpty("nothing is hidden for it");

        _marks.AllTagsError = null;
        Press(cut, ".ga-tags-again");
        Eventually(cut, () => TagRows(cut).Should().HaveCount(4));
    }

    [Fact]
    public async Task WhileTheTagsAreRead_ItSaysSo()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _marks.AllTagsGate = gate.Task;
        var cut = RenderTagged();
        Press(cut, ".ga-tags-button");
        await cut.InvokeAsync(() => Session.TickAsync("smile", true));

        Eventually(cut, () => Note(cut, ".ga-tags-problem").Should().Be("Reading the tags…"));
        cut.Find(".ga-tags-problem").GetAttribute("role").Should().Be("status");
        cut.Find(".ga-tags .ga-tags-says").GetAttribute("aria-label").Should().Be("Reading the tags…");
        cut.FindAll(".sgrid-tile").Should().BeEmpty();

        gate.SetResult();
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(3));
        cut.FindAll(".ga-tags-problem, .ga-tags-says").Should().BeEmpty();
    }

    [Fact]
    public async Task WhileTheLibraryOpens_ThePanelAndTheNoteSaySo_AndThenFollowByThemselves()
    {
        _database.Status = DatabaseStatus.Opening;
        TaggedFiles();
        var cut = RenderWithTiles(7);
        Press(cut, ".ga-tags-button");
        Eventually(cut, () => Note(cut, ".ga-tags-says").Should().Be("Opening your library"));
        cut.FindAll(".ga-tags-problem").Should().BeEmpty("nothing is ticked");
        await cut.InvokeAsync(() => Session.TickAsync("smile", true));
        Eventually(cut, () => Note(cut, ".ga-tags-problem").Should().Be("Studio's library is still opening, so the tag filter hides everything until then."));

        await Switch(cut, ContentMode.Sfw);
        Eventually(cut, () => cut.FindAll(".ga-opening").Should().HaveCount(1));
        cut.FindAll(".ga-tags-problem").Should().BeEmpty("SFW mode shows nothing anyway, and says why");
        cut.Markup.Should().NotContain("Remove the tag smile", "nobody can tell yet whose tag it is");
        await Switch(cut, ContentMode.Nsfw);

        _database.SetStatus(DatabaseStatus.Unavailable, "the file is locked");
        Eventually(cut, () => Note(cut, ".ga-tags-problem").Should().Be("Studio's library could not be opened, so the tag filter hides everything: the file is locked"));
        Note(cut, ".ga-tags-says").Should().Be("Studio's library could not be opened, so there are no tags: the file is locked");
        _database.SetStatus(DatabaseStatus.Ready);
        Eventually(cut, () => Names(cut).Should().Equal("sea.png", "hill.png", "night.png"));
        Eventually(cut, () => TagRows(cut).Should().HaveCount(4));
    }
}
