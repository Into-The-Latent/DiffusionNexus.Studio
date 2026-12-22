using Bunit;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Electron.Components.Viewer;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Viewer;

/// <summary>The viewer's panel that says whether a picture is NSFW and what is in it (#75).</summary>
public class ContentPanelTests : BunitContext
{
    private class Plain : IViewerItem
    {
        public string Key => "a.png";
        public string Title => Key;
        public double AspectRatio => 1;
        public ViewerPicture Picture { get; } = new(null, 40);
    }

    private sealed class Tagged(IReadOnlyList<GalleryTag>? tags) : Plain, IContentTagsItem
    {
        public IReadOnlyList<GalleryTag>? Tags { get; } = tags;
    }

    /// <summary>The test is the page: it sets the mark the panel asked for.</summary>
    private sealed class Markable(string? rating = null) : Plain, INsfwMarkItem
    {
        public bool? Mark { get; set; }

        public bool IsKnown { get; set; } = true;

        public GalleryVerdict Verdict => Mark is { } mark ? new GalleryVerdict(mark, GalleryVerdictSource.Mark, null)
            : rating is not null ? new GalleryVerdict(GalleryNsfwRules.IsNsfwLabel(rating), GalleryVerdictSource.Tagger, rating)
            : new GalleryVerdict(false, GalleryVerdictSource.NotChecked, null);
    }

    private readonly List<bool?> _asked = [];

    private IRenderedComponent<ContentPanel> RenderPanel(IViewerItem item) => Render<ContentPanel>(p => p.Add(c => c.Item, item).Add(c => c.OnMark, isNsfw =>
    {
        _asked.Add(isNsfw);
        ((Markable)item).Mark = isNsfw;
    }));

    private static string[] On(IRenderedComponent<ContentPanel> cut) => [.. cut.FindAll(".seg button.on").Select(b => b.TextContent)];

    private static AngleSharp.Dom.IElement Side(IRenderedComponent<ContentPanel> cut, string label) =>
        cut.FindAll(".seg button").Single(b => b.TextContent == label);

    // ---------- the line ----------

    [Theory]
    [InlineData(true, GalleryVerdictSource.Mark, null, "NSFW · your mark")]
    [InlineData(false, GalleryVerdictSource.Mark, null, "Safe · your mark")]
    [InlineData(true, GalleryVerdictSource.Tagger, "explicit", "NSFW · the tagger says explicit")]
    [InlineData(false, GalleryVerdictSource.Tagger, "general", "Safe · the tagger says general")]
    [InlineData(true, GalleryVerdictSource.Tagger, "", "NSFW · the tagger gave no rating")]
    [InlineData(false, GalleryVerdictSource.NotChecked, null, "Not checked yet")]
    public void TheLine_SaysWhatCounts_AndWhoSaysSo(bool isNsfw, GalleryVerdictSource source, string? label, string text) =>
        ContentPanel.VerdictText(new GalleryVerdict(isNsfw, source, label)).Should().Be(text);

    // ---------- the mark ----------

    [Fact]
    public void WithoutAMark_NoSideIsOn_AndThereIsNothingToTakeBack()
    {
        var cut = RenderPanel(new Markable("explicit"));

        cut.Find(".vc-verdict").TextContent.Should().Be("NSFW · the tagger says explicit");
        cut.FindAll(".seg button").Select(b => b.TextContent).Should().Equal("Safe", "NSFW");
        On(cut).Should().BeEmpty("only the user's own mark is on, never the tagger's word");
        cut.FindAll(".vc-take-back").Should().BeEmpty();
    }

    [Fact]
    public void TheMark_IsAskedFor_Changed_AndTakenBack()
    {
        var item = new Markable("explicit");
        var cut = RenderPanel(item);

        Side(cut, "Safe").Click();
        _asked.Should().Equal(false);
        On(cut).Should().Equal("Safe");
        cut.Find(".vc-verdict").TextContent.Should().Be("Safe · your mark");

        Side(cut, "NSFW").Click();
        _asked.Should().Equal(false, true);
        On(cut).Should().Equal("NSFW");
        Side(cut, "NSFW").GetAttribute("aria-pressed").Should().Be("true");

        cut.Find(".vc-take-back").TextContent.Should().Be("As the tagger says");
        cut.Find(".vc-take-back").Click();
        _asked.Should().Equal(false, true, null);
        On(cut).Should().BeEmpty();
        cut.FindAll(".vc-take-back").Should().BeEmpty();
    }

    // The old app's rule: such a click must not create a mark, or save one again.
    [Fact]
    public void AClickOnTheSideThatIsTheMark_DoesNothing()
    {
        var item = new Markable { Mark = true };
        var cut = RenderPanel(item);

        Side(cut, "NSFW").Click();

        _asked.Should().BeEmpty();
    }

    // Review round 1: it said "Not checked yet" of every picture.
    [Fact]
    public void WithoutTheLibrary_NothingIsKnown_AndNothingCanBeMarked()
    {
        var item = new Markable { IsKnown = false };
        var cut = RenderPanel(item);

        cut.Find(".vc-verdict").TextContent.Should().Be("Studio's library is not open right now, so its NSFW marks are not known.");
        cut.FindAll(".vc-mark button").Should().HaveCount(2).And.OnlyContain(b => b.HasAttribute("disabled"));

        item.IsKnown = true;
        cut.Render();
        cut.Find(".vc-verdict").TextContent.Should().Be("Not checked yet");
        cut.FindAll(".vc-mark button").Should().OnlyContain(b => !b.HasAttribute("disabled"));
    }

    // ---------- the tags ----------

    [Fact]
    public void TheTags_AreInTheirOrder_AndNotClickable()
    {
        var cut = RenderPanel(new Tagged([new GalleryTag("outdoor", 0.9), new GalleryTag("dog", 0.4)]));

        cut.FindAll(".vc-tags .chip").Select(c => c.TextContent).Should().Equal("outdoor", "dog");
        cut.FindAll(".vc-tags button, .vc-tags a, .vc-more").Should().BeEmpty();
        cut.FindAll(".seg, .vc-verdict").Should().BeEmpty("this item cannot be marked");
    }

    [Theory]
    [InlineData(40, 40, null)]
    [InlineData(41, 40, "+ 1 more")]
    [InlineData(1300, 40, "+ 1,260 more")]
    public void FortyTagsAtMost_ThenHowManyMore(int count, int chips, string? more)
    {
        var cut = RenderPanel(new Tagged([.. Enumerable.Range(0, count).Select(i => new GalleryTag($"tag {i}", 1 - i / 2000.0))]));

        cut.FindAll(".vc-tags .chip").Should().HaveCount(chips);
        cut.FindAll(".vc-more").Select(m => m.TextContent).SingleOrDefault().Should().Be(more);
    }

    [Fact]
    public void NoTags_AreSaid_AndTagsThatAreNotReadYetAreNot()
    {
        RenderPanel(new Tagged([])).Find(".vc-no-tags").TextContent.Should().Be("No tags");
        RenderPanel(new Tagged(null)).Find(".viewer-content").Children.Should().BeEmpty();
    }

    // ---------- in the viewer ----------

    [Fact]
    public void TheViewer_ShowsThePanel_ForWhatAnItemCanDo()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IClipboard>(new NullClipboard());
        Services.AddSingleton<DiffusionNexus.Studio.Core.Content.IContentModeService>(new FakeContentModeService());
        IViewerItem[] items = [new Plain(), new Markable(), new Tagged([])];
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));
        var session = new ViewerSession(items, items[0], [], clock);
        var asked = new List<IViewerItem>();
        session.MarkRequested += (item, isNsfw) =>
        {
            asked.Add(item);
            ((Markable)item).Mark = isNsfw;
            session.Refresh();
        };
        var cut = Render<ImageViewer>(p => p.Add(v => v.Session, session));
        cut.FindAll(".viewer-content").Should().BeEmpty();

        session.Next();
        clock.Advance(TimeSpan.FromSeconds(1));
        cut.WaitForAssertion(() => cut.Find(".vc-verdict").TextContent.Should().Be("Not checked yet"));
        cut.FindAll(".seg button")[1].Click();
        asked.Should().Equal(items[1]);
        cut.WaitForAssertion(() => cut.Find(".vc-verdict").TextContent.Should().Be("NSFW · your mark"));

        // The button goes with the mark; without the focus the viewer would no longer hear a key.
        var focused = JSInterop.Invocations.Count(i => i.Identifier.Contains("focus", StringComparison.OrdinalIgnoreCase));
        cut.Find(".vc-take-back").Click();
        cut.WaitForAssertion(() => JSInterop.Invocations.Count(i => i.Identifier.Contains("focus", StringComparison.OrdinalIgnoreCase)).Should().BeGreaterThan(focused));

        session.Next();
        cut.WaitForAssertion(() => cut.FindAll(".vc-no-tags").Should().HaveCount(1));
        cut.FindAll(".vc-verdict").Should().BeEmpty();
    }
}
