using Bunit;
using DiffusionNexus.Studio.Electron.Components.Layout;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components;

/// <summary>The Ctrl K palette: type to filter, arrows to pick, Enter to open, Esc or a click outside to close.</summary>
public class SearchPaletteTests : BunitContext
{
    private int _closes;
    private readonly FakeContentModeService _mode = new();

    private sealed class FakeDatasets : ISearchSource
    {
        public IEnumerable<SearchEntry> Entries =>
        [
            new SearchEntry("Anime Girl", "datasets/anime-girl", "Dataset"),
            new SearchEntry("Studio Portraits", "datasets/studio-portraits", "Dataset", IsNsfw: true),
        ];
    }

    public SearchPaletteTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IContentModeService>(_mode);
        Services.AddSingleton(new SearchIndex([new PageSearchSource(), new FakeDatasets()]));
    }

    private string Uri => Services.GetRequiredService<NavigationManager>().Uri;

    private IRenderedComponent<SearchPalette> RenderOpen() =>
        Render<SearchPalette>(p => p
            .Add(s => s.IsOpen, true)
            .Add(s => s.OnClose, () => _closes++));

    private static void Key(IRenderedComponent<SearchPalette> cut, string key) =>
        cut.Find("input.palette-input").KeyDown(new KeyboardEventArgs { Key = key });

    [Fact]
    public void Closed_palette_renders_nothing()
    {
        var cut = Render<SearchPalette>(p => p.Add(s => s.IsOpen, false));

        cut.FindAll(".palette").Should().BeEmpty();
    }

    [Fact]
    public void Empty_query_lists_pages()
    {
        var cut = RenderOpen();

        var rows = cut.FindAll("li.result");
        rows.Should().HaveCount(10);
        rows.Select(r => r.QuerySelector(".kind")!.TextContent).Should().OnlyContain(k => k == "Page");
        rows[0].ClassList.Should().Contain("sel");
    }

    [Fact]
    public void Typing_filters()
    {
        var cut = RenderOpen();

        cut.Find("input.palette-input").Input("anime");

        var rows = cut.FindAll("li.result");
        rows.Should().HaveCount(1);
        rows[0].QuerySelector(".title")!.TextContent.Should().Be("Anime Girl");
        rows[0].QuerySelector(".kind")!.TextContent.Should().Be("Dataset");
    }

    [Fact]
    public void No_match_shows_nothing_found_and_Enter_does_nothing()
    {
        var cut = RenderOpen();
        var before = Uri;

        cut.Find("input.palette-input").Input("zzz");
        Key(cut, "Enter");

        cut.Find("li.empty").TextContent.Should().Be("Nothing found");
        Uri.Should().Be(before);
        _closes.Should().Be(0);
    }

    [Fact]
    public void Arrows_move_the_selection_and_Enter_opens_it()
    {
        var cut = RenderOpen();

        Key(cut, "ArrowDown");
        Key(cut, "ArrowDown");

        var rows = cut.FindAll("li.result");
        rows[2].ClassList.Should().Contain("sel");
        rows[0].ClassList.Should().NotContain("sel");

        Key(cut, "Enter");

        Uri.Should().EndWith("/gallery");
        _closes.Should().Be(1);
    }

    [Fact]
    public void ArrowUp_at_the_top_stays_at_the_top()
    {
        var cut = RenderOpen();

        Key(cut, "ArrowUp");

        cut.FindAll("li.result")[0].ClassList.Should().Contain("sel");
    }

    [Fact]
    public void ArrowDown_at_the_bottom_stays_at_the_bottom()
    {
        var cut = RenderOpen();

        for (var i = 0; i < 20; i++) Key(cut, "ArrowDown");

        var rows = cut.FindAll("li.result");
        rows[rows.Count - 1].ClassList.Should().Contain("sel");
    }

    [Fact]
    public void Typing_resets_the_selection_to_the_first_result()
    {
        var cut = RenderOpen();
        Key(cut, "ArrowDown");

        cut.Find("input.palette-input").Input("i");

        cut.FindAll("li.result")[0].ClassList.Should().Contain("sel");
    }

    [Fact]
    public void Clicking_a_result_opens_it()
    {
        var cut = RenderOpen();
        cut.Find("input.palette-input").Input("anime");

        cut.Find("li.result").Click();

        Uri.Should().EndWith("/datasets/anime-girl");
        _closes.Should().Be(1);
    }

    [Fact]
    public void Escape_closes()
    {
        var cut = RenderOpen();

        Key(cut, "Escape");

        _closes.Should().Be(1);
    }

    [Fact]
    public void Backdrop_click_closes()
    {
        var cut = RenderOpen();

        cut.Find(".palette-backdrop").Click();

        _closes.Should().Be(1);
    }

    // Slice 3: SFW hides results and says how many; a switch while open re-filters at once.
    [Fact]
    public void Sfw_hides_and_says_how_many()
    {
        var cut = RenderOpen();

        cut.Find("input.palette-input").Input("portraits");

        cut.Find("li.empty").TextContent.Should().Be("Nothing found");
        cut.Find("li.hidden-note").TextContent.Should().Be("1 hidden by SFW mode");
    }

    [Fact]
    public async Task Switching_mode_while_open_refilters()
    {
        var cut = RenderOpen();
        cut.Find("input.palette-input").Input("portraits");

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));

        cut.WaitForAssertion(() =>
        {
            cut.FindAll("li.result").Select(r => r.QuerySelector(".title")!.TextContent).Should().Equal("Studio Portraits");
            cut.FindAll("li.hidden-note").Should().BeEmpty();
        });
    }

    // Review round 1 of #10: the hiding direction, with the selection on the row that goes away.
    [Fact]
    public async Task Switching_to_sfw_while_open_hides_the_result_and_says_so()
    {
        _mode.Mode = ContentMode.Nsfw;
        var cut = RenderOpen();
        cut.Find("input.palette-input").Input("portraits");
        cut.FindAll("li.result").Should().HaveCount(1);

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() =>
        {
            cut.FindAll("li.result").Should().BeEmpty();
            cut.Find("li.hidden-note").TextContent.Should().Be("1 hidden by SFW mode");
        });
    }
}
