using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Electron.Components.Pages.Gallery;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Gallery;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Gallery;

/// <summary>The Tags panel on its own (#83): it draws the list it is given, narrows it by what is typed, and only reports ticks.</summary>
public class GalleryTagsPanelTests : BunitContext
{
    private readonly ManualClock _clock = new(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero));
    private readonly List<(string Tag, bool IsTicked)> _ticks = [];
    private readonly DockedViewerHost _docked = new();
    private int _tries;
    private int _closed;

    public GalleryTagsPanelTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<TimeProvider>(_clock);
        Services.AddSingleton(_docked);
    }

    private static GalleryTagsView Listed(params GalleryTagCount[] rows)
    {
        var ticked = rows.Where(r => r.IsTicked).Aggregate(GalleryTagChoice.None, (all, row) => all.With(row.Name));
        return new GalleryTagsView(GalleryTagsStatus.Known, ticked, ticked.Names, [], rows);
    }

    private static GalleryTagCount Row(string name, int count, bool isTicked = false) => new(name, count, isTicked);

    private static GalleryView ViewOf(GalleryTagsView tags, int pictures = 10, int videos = 0, GalleryKnowledgeState? knowledge = null) => new(
        null!, [], knowledge ?? new GalleryKnowledgeState(GalleryKnowledgeStatus.Known), ContentMode.Nsfw, [], 0, default, GalleryViewSetting.Default, "",
        new Dictionary<GalleryItem, GalleryGroup>(), 0, 0, pictures, videos, 0, 0, tags);

    private IRenderedComponent<GalleryTagsPanel> RenderPanel(GalleryView view, bool takesFocus = false) => Render<GalleryTagsPanel>(p => p
        .Add(c => c.View, view)
        .Add(c => c.Ticked, view.Tags.Ticked)
        .Add(c => c.OnTick, ((string, bool) t) => _ticks.Add(t))
        .Add(c => c.OnTryAgain, () => { _tries++; })
        .Add(c => c.OnClose, () => { _closed++; })
        .Add(c => c.TakesFocus, () => takesFocus));

    private static void Give(IRenderedComponent<GalleryTagsPanel> cut, GalleryView view) =>
        cut.Render(p => p.Add(c => c.View, view).Add(c => c.Ticked, view.Tags.Ticked));

    private static IEnumerable<string> Names(IRenderedComponent<GalleryTagsPanel> cut) => cut.FindAll(".ga-tag-name").Select(n => n.TextContent);

    private static string? Said(IRenderedComponent<GalleryTagsPanel> cut) => cut.FindAll(".ga-tags-says").SingleOrDefault()?.TextContent;

    /// <summary>What was given the focus, if nothing else had it.</summary>
    private IEnumerable<string?> Focused => JSInterop.Invocations["dnShell.focusIfNone"].Select(i => ((ElementReference)i.Arguments[0]!).Id);

    // ---------- the list ----------

    [Fact]
    public void ARow_IsALabelWithARealCheckbox_TheNameAsItIsStored_AndItsNumber()
    {
        var cut = RenderPanel(ViewOf(Listed(Row("smile", 1204, true), Row("long_hair", 1204), Row("beach", 7)), pictures: 1204));

        Names(cut).Should().Equal("smile", "long_hair", "beach");
        cut.FindAll(".ga-tag-count").Select(c => c.TextContent).Should().Equal("1,204", "1,204", "7");
        cut.FindAll("label.ga-tag > input[type=checkbox]").Select(b => b.HasAttribute("checked")).Should().Equal(true, false, false);
        cut.Find(".ga-tags-what").TextContent.Should().Be("3 tags in the 1,204 pictures shown");
        RenderedKeys.Of(Renderer, cut.ComponentId, "label").Should().Equal("smile", "long_hair", "beach");
        cut.FindAll(".ga-tags-more").Should().BeEmpty();
    }

    [Fact]
    public void ATick_IsReported_AndSoIsItsEnd()
    {
        var cut = RenderPanel(ViewOf(Listed(Row("smile", 3, true), Row("beach", 1))));

        cut.FindAll(".ga-tag input")[1].Change(true);
        _clock.Advance(ViewerSession.MeantForTheOneBefore);
        cut.FindAll(".ga-tag input")[0].Change(false);

        _ticks.Should().Equal(("beach", true), ("smile", false));
    }

    // The ticked row goes to the top, and the next one slides under the mouse.
    [Fact]
    public void TheSecondClickOfADoubleClick_TicksNoOtherTag_ButMayTakeTheFirstBack()
    {
        var view = ViewOf(Listed(Row("smile", 3), Row("beach", 1)));
        var cut = RenderPanel(view);

        cut.FindAll(".ga-tag input")[0].Change(true);
        _clock.Advance(ViewerSession.MeantForTheOneBefore - TimeSpan.FromMilliseconds(1));
        cut.FindAll(".ga-tag input")[1].Change(true);

        _ticks.Should().Equal(("smile", true));
        cut.FindAll(".ga-tag input")[1].HasAttribute("checked").Should().BeFalse("the box shows what is ticked");
        cut.FindAll(".ga-tag input")[0].Change(false);
        _ticks.Should().Equal(("smile", true), ("smile", false));
    }

    // ---------- the text box ----------

    [Theory]
    [InlineData("long hair", new[] { "long_hair", "very_long_hair" })]
    [InlineData("LONG_HAIR", new[] { "long_hair", "very_long_hair" })]
    [InlineData("  long  ", new[] { "long_hair", "very_long_hair", "oblong" })]
    [InlineData("g_h", new[] { "long_hair", "very_long_hair" })]
    [InlineData(":", new[] { ":d" })]
    [InlineData("", new[] { "long_hair", "very_long_hair", "oblong", ":d" })]
    public void TheText_NarrowsTheList_ABlankAndAnUnderscoreAreTheSame(string text, string[] names)
    {
        var cut = RenderPanel(ViewOf(Listed(Row("long_hair", 9), Row("very_long_hair", 5), Row("oblong", 2), Row(":d", 1))));

        cut.Find(".ga-tags-text").Input(text);

        Names(cut).Should().Equal(names);
        cut.Find(".ga-tags-what").TextContent.Should().Be(names.Length == 4 ? "4 tags in the 10 pictures shown" : $"{names.Length} of 4 tags in the 10 pictures shown");
        _ticks.Should().BeEmpty();
    }

    [Fact]
    public void TheText_StaysWhenTheListChanges()
    {
        var cut = RenderPanel(ViewOf(Listed(Row("cat", 9), Row("dog", 5))));
        cut.Find(".ga-tags-text").Input("cat");

        Give(cut, ViewOf(Listed(Row("cat_ears", 9), Row("cat", 8), Row("dog", 5))));

        Names(cut).Should().Equal("cat_ears", "cat");
        cut.Find(".ga-tags-text").GetAttribute("value").Should().Be("cat");
        cut.Find(".ga-tags-text").Input("zebra");
        Said(cut).Should().Be("No tag matches.");
    }

    // ---------- every tag can be reached ----------

    [Fact]
    public async Task TwoHundredRows_AreDrawnAtOnce_AndTheTextLooksAtAllOfThem()
    {
        var rows = Enumerable.Range(0, 450).Select(i => Row($"tag_{i:000}", 1000 - i)).ToArray();
        var cut = RenderPanel(ViewOf(Listed(rows)));
        cut.FindAll(".ga-tag").Should().HaveCount(200);
        cut.Find(".ga-tags-more span").TextContent.Should().Be("250 more tags");
        cut.Find(".ga-tags-what").TextContent.Should().StartWith("450 tags");

        cut.Find(".ga-tags-more button").TextContent.Should().Be("Show 200 more");
        cut.Find(".ga-tags-more button").Click();
        cut.FindAll(".ga-tag").Should().HaveCount(400);
        cut.Find(".ga-tags-more button").TextContent.Should().Be("Show 50 more");
        Focused.Should().BeEmpty("the button is still there");
        cut.Find(".ga-tags-more button").Click();
        Names(cut).Should().Equal(rows.Select(r => r.Name));
        cut.FindAll(".ga-tags-more").Should().BeEmpty();
        await Wait.Until(() => Focused.Any(), "the focus, which was on the button");

        cut.Find(".ga-tags-text").Input("tag 44");
        Names(cut).Should().HaveCount(10).And.StartWith("tag_440");
        cut.Find(".ga-tags-text").Input("");
        cut.FindAll(".ga-tag").Should().HaveCount(200, "another list starts at its top");
    }

    // ---------- the focus ----------

    // The row that had it moves to the top, or goes: the browser drops the focus either way, and Esc would not reach the panel.
    [Fact]
    public async Task AfterATick_TheFocusIsOnTheRow_OrInTheTextBoxWhenTheRowIsGone()
    {
        var cut = RenderPanel(ViewOf(Listed(Row("smile", 3), Row("beach", 1))));
        var box = cut.FindAll(".ga-tag input")[1].GetAttribute("blazor:elementreference");
        var text = cut.Find(".ga-tags-text").GetAttribute("blazor:elementreference");
        (box, text).Should().NotBe((null, null));

        cut.FindAll(".ga-tag input")[1].Change(true);
        await Wait.Until(() => Focused.Count() == 1, "the focus");
        Focused.Single().Should().Be(box);

        // Unticked, and nothing that is shown carries it: its row goes with the new view.
        Give(cut, ViewOf(Listed(Row("beach", 0, true), Row("smile", 3))));
        cut.Render(p => p.Add(c => c.OnTick, ((string, bool) _) => Give(cut, ViewOf(Listed(Row("smile", 3))))));
        _clock.Advance(TimeSpan.FromSeconds(1));
        cut.FindAll(".ga-tag input")[0].Change(false);
        await Wait.Until(() => Focused.Count() == 2, "the focus");
        Focused.Last().Should().Be(text);
    }

    // Review round 1: a switch of the mode, a batch of the tagger and the header's search change the list too, and the row with the focus may go or move.
    [Fact]
    public async Task WhoeverChangesTheList_TheFocusStaysInThePanel()
    {
        var cut = RenderPanel(ViewOf(Listed(Row("smile", 3), Row("beach", 1), Row("nude", 1))));
        var box = cut.FindAll(".ga-tag input")[1].GetAttribute("blazor:elementreference");
        var nude = cut.FindAll(".ga-tag input")[2].GetAttribute("blazor:elementreference");
        var text = cut.Find(".ga-tags-text").GetAttribute("blazor:elementreference");
        Give(cut, ViewOf(Listed(Row("beach", 4), Row("smile", 3), Row("nude", 1))));
        Focused.Should().BeEmpty("nothing in the list had it");

        // Another row is first by now: the browser drops the focus of one that is moved.
        cut.FindAll(".ga-tag input")[0].FocusIn();
        Give(cut, ViewOf(Listed(Row("smile", 5), Row("beach", 4), Row("nude", 1))));
        await Wait.Until(() => Focused.Count() == 1, "the focus");
        Focused.Last().Should().Be(box);

        // The user went on to the next one, and then to another window: the browser says that the row has lost the focus, and it is still the row's
        // when he is back (review round 2).
        cut.FindAll(".ga-tag input")[2].FocusIn();
        ((Action)(() => cut.FindAll(".ga-tag input")[2].FocusOut())).Should().Throw<MissingEventHandlerException>("neither the row nor anything around it takes that for the end");
        Give(cut, ViewOf(Listed(Row("smile", 6), Row("beach", 4), Row("nude", 1))));
        await Wait.Until(() => Focused.Count() == 2, "the focus");
        Focused.Last().Should().Be(nude, "the row stays");
        Give(cut, ViewOf(Listed(Row("smile", 5), Row("beach", 4))));
        await Wait.Until(() => Focused.Count() == 3, "the focus");
        Focused.Last().Should().Be(text, "the row is gone");

        // Something in here that stays has it: whatever changes in the list takes no focus.
        foreach (var other in new[] { ".ga-tags-text", ".lv-detail-close", "aside.ga-tags" })
        {
            cut.FindAll(".ga-tag input")[0].FocusIn();
            cut.Find(other).FocusIn();
            Give(cut, ViewOf(Listed(Row("beach", 4))));
            Give(cut, ViewOf(Listed(Row("beach", 4), Row("smile", 3))));
            await cut.InvokeAsync(() => { });
            Focused.Should().HaveCount(3, other);
        }
    }

    [Fact]
    public async Task WhenTheListGoesAltogether_TheTextBoxHasTheFocus()
    {
        var cut = RenderPanel(ViewOf(Listed([.. Enumerable.Range(0, 300).Select(i => Row($"tag_{i:000}", 1000 - i))])));
        var text = cut.Find(".ga-tags-text").GetAttribute("blazor:elementreference");

        cut.Find(".ga-tags-more button").FocusIn();
        Give(cut, ViewOf(Told(GalleryTagsStatus.Unreadable)));

        await Wait.Until(() => Focused.Any(), "the focus");
        Focused.Should().Equal(text);
    }

    // Review round 2: every key, and every step out of a row, drew them all.
    [Fact]
    public void WhatChangesNothing_DrawsNoRow()
    {
        var cut = RenderPanel(ViewOf(Listed([.. Enumerable.Range(0, 300).Select(i => Row($"tag_{i:000}", 1000 - i))])));
        var before = cut.RenderCount;

        cut.FindAll(".ga-tag input")[0].FocusIn();
        cut.FindAll(".ga-tag input")[1].FocusIn();
        cut.Find(".ga-tags-more button").FocusIn();
        cut.Find(".ga-tags-text").FocusIn();
        cut.Find("aside.ga-tags").FocusIn();
        foreach (var key in new[] { "Tab", "Shift", "a", "ArrowDown", " " }) cut.Find(".ga-tags-text").KeyDown(new KeyboardEventArgs { Key = key });
        cut.RenderCount.Should().Be(before);

        cut.Find(".ga-tags-text").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        _closed.Should().Be(1);
        cut.Find(".ga-tags-text").Input("tag_29");
        cut.RenderCount.Should().Be(before + 1, "another list is drawn");
    }

    // A click on the heading, or beside the rows, has to leave the focus in here: Esc closes the panel from there.
    [Fact]
    public void ThePanelItself_CanHaveTheFocus()
    {
        var panel = RenderPanel(ViewOf(Listed(Row("smile", 3)))).Find("aside.ga-tags");

        panel.GetAttribute("tabindex").Should().Be("-1");
        panel.KeyDown(new KeyboardEventArgs { Key = "Escape" });
        _closed.Should().Be(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheTextBox_TakesTheFocus_OnlyWhenTheUserOpenedThePanel(bool takesFocus)
    {
        var cut = RenderPanel(ViewOf(Listed(Row("smile", 3))), takesFocus);
        cut.Render();
        await cut.InvokeAsync(() => { });

        JSInterop.Invocations["Blazor._internal.domWrapper.focus"].Should().HaveCount(takesFocus ? 1 : 0);
        Focused.Should().BeEmpty();
    }

    [Fact]
    public void Esc_AndTheCross_CloseIt_NotWhileAViewerCoversThePage()
    {
        var cut = RenderPanel(ViewOf(Listed(Row("smile", 3))));

        cut.Find(".ga-tags-text").KeyDown(new KeyboardEventArgs { Key = "a" });
        _closed.Should().Be(0);
        cut.Find(".ga-tags-text").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        _closed.Should().Be(1);
        cut.Find(".lv-detail-close").Click();
        _closed.Should().Be(2);

        // The key is the viewer's own then.
        var item = new GalleryItem(new GalleryFile(new DatasetMedia("a.png", @"X:\pictures\a.png", false, 1, default, null), default, @"X:\pictures"), new DatasetMediaKeys());
        _docked.Open(new ViewerSession([item], item, [], _clock));
        cut.Find(".ga-tags-text").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        _closed.Should().Be(2);
    }

    // ---------- why there is no list ----------

    private static GalleryTagsView Told(GalleryTagsStatus status) => new(status, GalleryTagChoice.None, [], [], null);

    [Fact]
    public async Task TagsThatCannotBeRead_CanBeTriedAgain_AndTheFocusStaysInThePanel()
    {
        var cut = RenderPanel(ViewOf(Told(GalleryTagsStatus.Unreadable)));
        Said(cut).Should().Be("The tags could not be read. The console says why.");
        var button = cut.Find(".ga-tags-again");
        (button.GetAttribute("type"), button.TextContent).Should().Be(("button", "Try again"));

        button.Click();
        _tries.Should().Be(1);
        Give(cut, ViewOf(Told(GalleryTagsStatus.Unreadable)));
        Focused.Should().BeEmpty("it failed again, and the button is still there");
        Give(cut, ViewOf(Listed(Row("smile", 3))));

        await Wait.Until(() => Focused.Any(), "the focus, which was on the button");
        Names(cut).Should().Equal("smile");
    }

    // Review round 2: the next batch brings them, and nobody has clicked.
    [Fact]
    public async Task TagsThatComeByThemselves_TakeTheButton_AndLeaveItsFocusToTheTextBox()
    {
        var cut = RenderPanel(ViewOf(Told(GalleryTagsStatus.Unreadable)));
        var text = cut.Find(".ga-tags-text").GetAttribute("blazor:elementreference");
        cut.Find(".ga-tags-again").FocusIn();

        Give(cut, ViewOf(Listed(Row("smile", 3))));

        await Wait.Until(() => Focused.Any(), "the focus");
        (Focused.Single(), _tries).Should().Be((text, 0));
    }

    [Fact]
    public void WhileTheyAreRead_ItSaysSo()
    {
        var cut = RenderPanel(ViewOf(Told(GalleryTagsStatus.Reading)));
        Said(cut).Should().Be("Reading the tags");
        cut.FindAll(".lv-waiting").Should().HaveCount(1);

        // Known, and the view of the panel's first moment has no list yet: never "no tags".
        Give(cut, ViewOf(Told(GalleryTagsStatus.Known)));
        Said(cut).Should().Be("Reading the tags");
    }

    [Theory]
    [InlineData(GalleryKnowledgeStatus.Opening, null, "Opening your library")]
    [InlineData(GalleryKnowledgeStatus.Unavailable, "the file is locked", "Studio's library could not be opened, so there are no tags: the file is locked")]
    public void WithoutTheLibrary_ItSaysThePagesWords(GalleryKnowledgeStatus status, string? reason, string text) =>
        Said(RenderPanel(ViewOf(Told(GalleryTagsStatus.LibraryNotOpen), knowledge: new GalleryKnowledgeState(status, reason)))).Should().Be(text);

    [Theory]
    [InlineData(4, 2, "None of the pictures shown has tags yet. \"Check my pictures\" finds them.")]
    [InlineData(0, 2, "Videos have no tags.")]
    [InlineData(0, 0, "No picture is shown.")]
    public void WithoutATag_ItSaysWhy(int pictures, int videos, string text)
    {
        var cut = RenderPanel(ViewOf(Listed(), pictures, videos));

        Said(cut).Should().Be(text);
        cut.FindAll("button").Should().ContainSingle("there is no second button for the checking").Which.ClassList.Should().Contain("lv-detail-close");
    }

    [Theory]
    [InlineData(312, 312, 4120, "312 tags in the 4,120 pictures shown")]
    [InlineData(1, 1, 1, "1 tag in the 1 picture shown")]
    [InlineData(14, 312, 4120, "14 of 312 tags in the 4,120 pictures shown")]
    [InlineData(2, 2, 0, "No picture is shown.")]
    public void WhatTheListIs(int listed, int all, int pictures, string text) => GalleryWords.TagsListText(listed, all, pictures).Should().Be(text);
}
