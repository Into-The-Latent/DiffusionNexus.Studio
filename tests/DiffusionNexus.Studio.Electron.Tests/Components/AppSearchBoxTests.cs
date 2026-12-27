using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Electron.Components.Layout;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components;

/// <summary>
/// The one search box (#29): typing lists what matches at once and, after a short wait, narrows the page in front when
/// that page has a list.
/// </summary>
[Collection(SearchDelayCollection.Name)]
public class AppSearchBoxTests : BunitContext
{
    private sealed class FakeLoras : ISearchSource
    {
        public List<SearchEntry> Entries { get; } =
        [
            .. Enumerable.Range(1, 7).Select(i => new SearchEntry($"Cyber {i}", "lora-viewer", ItemKey: $"key-{i}",
                Picture: i == 2 ? null : new ViewerPicture($"library/images/{i}?size=thumb", null))),
        ];

        public string? Message { get; set; }

        public int Prepared { get; private set; }

        public SearchKind Kind => SearchKind.Loras;

        public string? HomeHref => "lora-viewer";

        public bool HasPictures => true;

        public event Action? Changed;

        public SearchAnswer Find(string text, ContentMode mode) => Message is not null
            ? new SearchAnswer([], Message)
            : new SearchAnswer([.. Entries.Where(e => e.Title.Contains(text, StringComparison.OrdinalIgnoreCase))]);

        public void Prepare() => Prepared++;

        public void RaiseChanged() => Changed?.Invoke();
    }

    private sealed class FakeDatasets : ISearchSource
    {
        private static readonly SearchEntry[] All =
        [
            new("Cyberpunk City", "datasets/cyberpunk-city", Picture: new ViewerPicture(null, 190)),
            new("Studio Portraits", "datasets/studio-portraits", IsNsfw: true),
        ];

        public SearchKind Kind => SearchKind.Datasets;

        public string? HomeHref => "datasets";

        public bool HasPictures => true;

        public SearchAnswer Find(string text, ContentMode mode) =>
            new([.. All.Where(e => e.Title.Contains(text, StringComparison.OrdinalIgnoreCase))]);
    }

    private readonly FakeContentModeService _mode = new();
    private readonly FakeLoras _loras = new();

    public AppSearchBoxTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        AppSearchBox.Delay = _ => Task.CompletedTask;
        Services.AddSingleton<IContentModeService>(_mode);
        Services.AddSingleton(new SearchIndex([new PageSearchSource(), new FakeDatasets(), _loras]));
        Services.AddScoped<PageSearch>();
        Services.AddScoped<DiffusionNexus.Studio.Electron.Services.Downloads.DownloadPrompt>();
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    protected override void Dispose(bool disposing)
    {
        AppSearchBox.Delay = AppSearchBox.DefaultDelay;
        base.Dispose(disposing);
    }

    // ---------- helpers ----------

    private PageSearch Search => Services.GetRequiredService<PageSearch>();

    private NavigationManager Navigation => Services.GetRequiredService<NavigationManager>();

    private string Path => Navigation.ToBaseRelativePath(Navigation.Uri);

    /// <summary>The box on the LoRA Viewer (a page with a list), or on Settings (a page without one).</summary>
    private IRenderedComponent<AppSearchBox> RenderBox(bool withList = true)
    {
        Navigation.NavigateTo(withList ? "lora-viewer" : "settings");
        var cut = Render<AppSearchBox>();
        if (withList)
            cut.InvokeAsync(() => Search.Register(SearchKind.Loras));
        return cut;
    }

    private static AngleSharp.Dom.IElement Input(IRenderedComponent<AppSearchBox> cut) => cut.Find("input.app-search-input");

    private static string Text(IRenderedComponent<AppSearchBox> cut) => Input(cut).GetAttribute("value") ?? "";

    private static void Type(IRenderedComponent<AppSearchBox> cut, string text)
    {
        Input(cut).Focus();
        Input(cut).Input(text);
    }

    private static void Key(IRenderedComponent<AppSearchBox> cut, string key, int times = 1)
    {
        for (var i = 0; i < times; i++)
            Input(cut).KeyDown(new KeyboardEventArgs { Key = key });
    }

    private static bool ListIsOpen(IRenderedComponent<AppSearchBox> cut) => cut.FindAll(".app-search-list").Count == 1;

    private static IReadOnlyList<string> Rows(IRenderedComponent<AppSearchBox> cut) =>
        [.. cut.FindAll(".sr-row").Select(r => r.TextContent.Trim())];

    private static string? Marked(IRenderedComponent<AppSearchBox> cut) =>
        cut.FindAll(".sr-row[aria-selected='true']").SingleOrDefault()?.TextContent.Trim();

    /// <summary>Holds every wait until the test releases it; a cancelled wait ends cancelled.</summary>
    private static List<TaskCompletionSource> HoldDelays()
    {
        var waits = new List<TaskCompletionSource>();
        AppSearchBox.Delay = ct =>
        {
            var wait = new TaskCompletionSource();
            ct.Register(() => wait.TrySetCanceled());
            waits.Add(wait);
            return wait.Task;
        };
        return waits;
    }

    // ---------- the box ----------

    [Theory]
    [InlineData(null, "Search Studio…")]
    [InlineData(SearchKind.Loras, "Search LoRAs…")]
    [InlineData(SearchKind.Datasets, "Search datasets…")]
    [InlineData(SearchKind.Recipes, "Search recipes, or paste a link…")]
    [InlineData(SearchKind.Comparer, "Search these pictures…")]
    public async Task ThePlaceholder_NamesWhatTypingNarrows(SearchKind? kind, string expected)
    {
        var cut = RenderBox(withList: false);

        if (kind is { } narrows)
            await cut.InvokeAsync(() => Search.Register(narrows));

        cut.WaitForAssertion(() => Input(cut).GetAttribute("placeholder").Should().Be(expected));
    }

    // A search type brings its own ✕ and its own Esc.
    [Fact]
    public void Empty_ItShowsTheKey_WithText_TheClearButton()
    {
        var cut = RenderBox();
        Input(cut).GetAttribute("type").Should().Be("text");
        cut.Find(".kbd").TextContent.Should().Be("Ctrl K");
        cut.FindAll(".app-search-clear").Should().BeEmpty();

        Type(cut, "cyber");

        cut.FindAll(".kbd").Should().BeEmpty();
        cut.Find(".app-search-clear").Click();
        (Text(cut), Search.Text, ListIsOpen(cut)).Should().Be(("", "", false));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void WhileItNarrowsAPage_ItSaysSo(bool withList, bool narrowing)
    {
        var cut = RenderBox(withList);
        cut.Find(".app-search").ClassList.Should().NotContain("narrowing");

        Type(cut, "cyber");

        cut.Find(".app-search").ClassList.Contains("narrowing").Should().Be(narrowing);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ABlankText_OpensNoList_AndNarrowsNothing(string text)
    {
        var cut = RenderBox();

        Type(cut, text);

        ListIsOpen(cut).Should().BeFalse();
        Search.Text.Should().BeEmpty();
    }

    [Fact]
    public void Disabled_ItTakesNoText()
    {
        Input(RenderBox()).HasAttribute("disabled").Should().BeFalse();
        Render<AppSearchBox>(p => p.Add(b => b.Disabled, true)).Find("input").HasAttribute("disabled").Should().BeTrue();
    }

    // ---------- the wait ----------

    [Fact]
    public void Typing_OpensTheListAtOnce_AndNarrowsAfterTheWait()
    {
        var waits = HoldDelays();
        var cut = RenderBox();

        Type(cut, "cyber");

        Rows(cut).Should().NotBeEmpty();
        Search.Text.Should().BeEmpty();
        cut.InvokeAsync(() => waits.Single().TrySetResult());
        Search.Text.Should().Be("cyber");
    }

    [Fact]
    public void Typing_OnlyTheLastTextCounts()
    {
        var waits = HoldDelays();
        var cut = RenderBox();
        var seen = new List<string>();
        Search.Changed += () => seen.Add(Search.Text);

        Type(cut, "a");
        Type(cut, "ab");
        waits.Should().HaveCount(2);
        cut.InvokeAsync(() => waits[0].TrySetResult());
        cut.InvokeAsync(() => waits[1].TrySetResult());

        seen.Should().Equal("ab");
    }

    // Review focus: a sidebar click within the wait. The old text must not land on the new page.
    [Fact]
    public void TypingThenLeaving_WithinTheWait_NarrowsNothing()
    {
        var waits = HoldDelays();
        var cut = RenderBox();
        Type(cut, "cyber");

        cut.InvokeAsync(() => Navigation.NavigateTo("datasets"));
        cut.InvokeAsync(() => waits.Single().TrySetResult());

        (Text(cut), Search.Text, ListIsOpen(cut)).Should().Be(("", "", false));
    }

    // ---------- the list ----------

    [Fact]
    public void TheList_HasAHeadlinePerKind_WithItsNumber_AndShowAll()
    {
        var cut = RenderBox();

        Type(cut, "cyber");

        cut.FindAll(".sr-heading").Select(h => h.TextContent.Trim()).Should().Equal("Datasets", "LoRAs");
        cut.FindAll(".sr-count").Select(h => h.TextContent.Trim()).Should().Equal("1", "7");
        Rows(cut).Should().Equal("Cyberpunk City", "Cyber 1", "Cyber 2", "Cyber 3", "Show all 7 LoRAs");

        // Only the group of the page in front says that the page shows it too.
        cut.FindAll(".sr-group").Select(g => g.QuerySelector(".sr-here")?.TextContent).Should().Equal(null, "also on this page");
    }

    [Fact]
    public void OnAPageWithoutAList_NoGroupIsOnThisPage()
    {
        var cut = RenderBox(withList: false);

        Type(cut, "cyber");

        cut.FindAll(".sr-here").Should().BeEmpty();
    }

    [Fact]
    public void ExactlyThree_HaveNoShowAll()
    {
        _loras.Entries.RemoveRange(3, 4);
        var cut = RenderBox();

        Type(cut, "cyber ");

        Rows(cut).Should().NotContain(r => r.StartsWith("Show all"));
    }

    [Fact]
    public void ARow_HasItsPicture_OrTheGreyIcon_AndPagesHaveNeither()
    {
        var cut = RenderBox();
        Type(cut, "cyber");

        var pictures = cut.FindAll(".sr-row:not(.sr-all)").Select(r => r.QuerySelector(".sr-pic span")?.GetAttribute("style")).ToList();
        pictures[0].Should().Be("--hue:190");
        pictures[1].Should().Contain("library/images/1?size=thumb");
        pictures[2].Should().BeNull();
        cut.FindAll(".sr-row:not(.sr-all) .sr-pic").Should().HaveCount(4);

        Type(cut, "settings");
        Rows(cut).Should().Equal("Settings");
        cut.FindAll(".sr-pic").Should().BeEmpty();
    }

    [Fact]
    public void TheMatchingPart_IsMarked()
    {
        var cut = RenderBox();

        Type(cut, "PUNK");

        cut.Find(".sr-row mark").TextContent.Should().Be("punk");
        cut.Find(".sr-title").TextContent.Should().Be("Cyberpunk City");
    }

    // Review focus: whatever is typed is text, never markup, and matched as it is.
    [Theory]
    [InlineData("\"")]
    [InlineData("<b>")]
    [InlineData("[krea")]
    public void OddText_IsShownAndMatchedLiterally(string text)
    {
        _loras.Entries.Add(new SearchEntry($"Odd {text} name", "lora-viewer", ItemKey: "odd"));
        var cut = RenderBox();

        Type(cut, text);

        Text(cut).Should().Be(text);
        Rows(cut).Should().Equal($"Odd {text} name");
        cut.Find(".sr-row mark").TextContent.Should().Be(text);
        cut.FindAll(".sr-row b").Should().BeEmpty();
        Search.Text.Should().Be(text);
    }

    [Fact]
    public void NoMatch_SaysNothingFound()
    {
        var cut = RenderBox();

        Type(cut, "zzz");

        cut.Find(".sr-empty").TextContent.Should().Be("Nothing found");
    }

    [Fact]
    public void Sfw_SaysHowManyMatchesItHides()
    {
        var cut = RenderBox(withList: false);

        Type(cut, "portraits");
        cut.Find(".sr-empty").TextContent.Should().Be("Nothing found");
        cut.Find(".sr-hidden").TextContent.Should().Be("1 match hidden by SFW mode");
        cut.Markup.Should().NotContain("Studio Portraits");

        _loras.Entries.Add(new SearchEntry("Portraits A", "lora-viewer", IsNsfw: true, ItemKey: "a"));
        _loras.Entries.Add(new SearchEntry("Portraits B", "lora-viewer", IsNsfw: true, ItemKey: "b"));
        Type(cut, "portrait");
        cut.Find(".sr-hidden").TextContent.Should().Be("3 matches hidden by SFW mode");
    }

    [Fact]
    public async Task AModeSwitch_WhileOpen_AnswersAgain_AndKeepsTheText()
    {
        var cut = RenderBox(withList: false);
        Type(cut, "portraits");

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));
        cut.WaitForAssertion(() => Rows(cut).Should().Equal("Studio Portraits"));

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));
        cut.WaitForAssertion(() => Rows(cut).Should().BeEmpty());
        Text(cut).Should().Be("portraits");
    }

    [Fact]
    public void ALibraryThatIsNotReady_SaysSo_AndTheResultsComeByThemselves()
    {
        _loras.Message = "Loading LoRAs…";
        var cut = RenderBox(withList: false);

        Type(cut, "cyber 1");

        cut.Find(".sr-message").TextContent.Should().Be("Loading LoRAs…");
        cut.FindAll(".sr-count").Should().BeEmpty();
        cut.FindAll(".sr-empty").Should().BeEmpty();

        // The read ends on another thread.
        _loras.Message = null;
        Task.Run(_loras.RaiseChanged);

        cut.WaitForAssertion(() => Rows(cut).Should().Equal("Cyber 1"));
        Marked(cut).Should().Be("Cyber 1");
    }

    [Fact]
    public void Focus_PreparesTheSources_AndOpensTheListAgain()
    {
        var cut = RenderBox();
        Type(cut, "cyber");
        _loras.Prepared.Should().Be(1);

        // Tab or a click outside: the list goes, the text stays and keeps narrowing.
        Input(cut).Blur();
        (ListIsOpen(cut), Text(cut), Search.Text).Should().Be((false, "cyber", "cyber"));

        Input(cut).Focus();
        ListIsOpen(cut).Should().BeTrue();
        _loras.Prepared.Should().Be(2);
    }

    // ---------- picking ----------

    [Fact]
    public void APage_IsOpened()
    {
        var cut = RenderBox();
        Type(cut, "settings");

        cut.Find(".sr-row").Click();

        (Path, Text(cut), ListIsOpen(cut)).Should().Be(("settings", "", false));
    }

    [Fact]
    public void ALora_FromAnotherPage_IsHandedToTheViewer()
    {
        var cut = RenderBox(withList: false);
        Type(cut, "cyber");

        cut.FindAll(".sr-row")[2].Click();

        (Path, Text(cut), Search.Text, Search.Pick, ListIsOpen(cut)).Should().Be(("lora-viewer", "", "", "key-2", false));
    }

    // Within the wait: the text counts at once, so the card is picked on the narrowed page.
    [Fact]
    public void ALora_OnTheViewer_KeepsTheSearch()
    {
        HoldDelays();
        var cut = RenderBox();
        Type(cut, "cyber");

        cut.FindAll(".sr-row")[2].Click();

        (Path, Text(cut), Search.Text, Search.Pick, ListIsOpen(cut)).Should().Be(("lora-viewer", "cyber", "cyber", "key-2", false));
    }

    [Fact]
    public void ShowAll_FromAnotherPage_OpensTheNarrowedPage()
    {
        var cut = RenderBox(withList: false);
        Type(cut, " cyber ");

        cut.Find(".sr-all").Click();

        (Path, Text(cut), Search.Text, Search.Pick, ListIsOpen(cut)).Should().Be(("lora-viewer", "cyber", "cyber", null, false));
    }

    [Fact]
    public void ShowAll_OfThePageInFront_ClosesTheList_AndNarrowsAtOnce()
    {
        HoldDelays();
        var cut = RenderBox();
        Type(cut, "cyber");

        cut.Find(".sr-all").Click();

        (Path, Text(cut), Search.Text, ListIsOpen(cut)).Should().Be(("lora-viewer", "cyber", "cyber", false));
    }

    // ---------- keys (the design's table) ----------

    [Fact]
    public void Arrows_OnAPageWithAList_StartUnmarked_AndStopAtBothEnds()
    {
        var cut = RenderBox();
        Type(cut, "cyber");
        Marked(cut).Should().BeNull();

        Key(cut, "ArrowDown");
        Marked(cut).Should().Be("Cyberpunk City");
        Key(cut, "ArrowDown", 9);
        Marked(cut).Should().Be("Show all 7 LoRAs");
        Key(cut, "ArrowUp", 4);
        Marked(cut).Should().Be("Cyberpunk City");
        Key(cut, "ArrowUp", 2);
        Marked(cut).Should().BeNull();
    }

    [Fact]
    public void Arrows_OnAPageWithoutAList_StartOnTheFirstRow()
    {
        var cut = RenderBox(withList: false);
        Type(cut, "cyber");
        Marked(cut).Should().Be("Cyberpunk City");

        Key(cut, "ArrowUp");
        Marked(cut).Should().Be("Cyberpunk City");
        Key(cut, "ArrowDown");
        Marked(cut).Should().Be("Cyber 1");

        // New text starts over.
        Type(cut, "cybe");
        Marked(cut).Should().Be("Cyberpunk City");
    }

    // Review round 1: an import adds a name before the marked one. Enter opens what the user marked, not what slid into
    // its place.
    [Fact]
    public void TheMark_StaysOnItsRow_WhenTheAnswerChanges()
    {
        var cut = RenderBox();
        Type(cut, "cyber");
        Key(cut, "ArrowDown", 3);
        Marked(cut).Should().Be("Cyber 2");

        _loras.Entries.Insert(0, new SearchEntry("Cyber 0", "lora-viewer", ItemKey: "key-0"));
        cut.InvokeAsync(_loras.RaiseChanged);
        Marked(cut).Should().Be("Cyber 2");

        // Pushed behind "Show all": no row is marked rather than another one.
        _loras.Entries.Insert(0, new SearchEntry("Cyber 00", "lora-viewer", ItemKey: "key-00"));
        cut.InvokeAsync(_loras.RaiseChanged);
        Marked(cut).Should().BeNull();

        // "Show all" is a row like any other, also when its number changes.
        Key(cut, "ArrowDown", 9);
        Marked(cut).Should().Be("Show all 9 LoRAs");
        _loras.Entries.Insert(0, new SearchEntry("Cyber 000", "lora-viewer", ItemKey: "key-000"));
        cut.InvokeAsync(_loras.RaiseChanged);
        Marked(cut).Should().Be("Show all 10 LoRAs");
    }

    // Review round 2: the same on a page without a list, where the first row is marked from the start. A row the user went
    // to and that is gone leaves no mark; it must not jump to the first row.
    [Fact]
    public void TheMark_OnAPageWithoutAList_DoesNotJump_WhenItsRowGoes()
    {
        var cut = RenderBox(withList: false);
        Type(cut, "cyber");
        Key(cut, "ArrowDown", 3);
        Marked(cut).Should().Be("Cyber 3");

        _loras.Entries.Insert(0, new SearchEntry("Cyber 0", "lora-viewer", ItemKey: "key-0"));
        cut.InvokeAsync(_loras.RaiseChanged);

        Marked(cut).Should().BeNull();
        Key(cut, "Enter");
        Path.Should().Be("settings", "Enter opens nothing the user did not mark");
        Key(cut, "ArrowDown");
        Marked(cut).Should().Be("Cyberpunk City");
    }

    // Review round 2: the LoRA Viewer recovers from a failed read while the list is open, and can be narrowed from then on.
    // A mark the user did not set follows the rule of the page; one set with an arrow key stays.
    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "Cyber 1")]
    public async Task WhenThePageCanBeNarrowedMeanwhile_OnlyTheUsersOwnMarkStays(bool moved, string? expected)
    {
        var cut = RenderBox(withList: false);
        Type(cut, "cyber");
        if (moved)
            Key(cut, "ArrowDown");

        await cut.InvokeAsync(() => Search.Register(SearchKind.Loras));

        cut.WaitForAssertion(() => Marked(cut).Should().Be(expected));
        ListIsOpen(cut).Should().BeTrue();
    }

    // Review round 1: coming back from another program focuses the box again. A list closed on purpose stays closed.
    [Theory]
    [InlineData("Enter")]
    [InlineData("Escape")]
    public void AListClosedByAKey_StaysClosed_WhenTheWindowComesBack(string key)
    {
        var cut = RenderBox();
        Type(cut, "cyber");
        Key(cut, key);

        Input(cut).Blur();
        Input(cut).Focus();

        (ListIsOpen(cut), Text(cut)).Should().Be((false, "cyber"));
    }

    [Fact]
    public void Enter_OnAMarkedRow_OpensIt()
    {
        var cut = RenderBox();
        Type(cut, "cyber");

        Key(cut, "ArrowDown");
        Key(cut, "Enter");

        Path.Should().Be("datasets/cyberpunk-city");
    }

    [Fact]
    public void Enter_OnShowAll_OpensTheNarrowedPage()
    {
        var cut = RenderBox(withList: false);
        Type(cut, "cyber");

        Key(cut, "ArrowDown", 4);
        Key(cut, "Enter");

        (Path, Search.Text).Should().Be(("lora-viewer", "cyber"));
    }

    [Fact]
    public void Enter_WithoutAMark_ClosesTheList_AndNarrowsAtOnce()
    {
        HoldDelays();
        var cut = RenderBox();
        Type(cut, "cyber");

        Key(cut, "Enter");

        (Path, Text(cut), Search.Text, ListIsOpen(cut)).Should().Be(("lora-viewer", "cyber", "cyber", false));
    }

    [Fact]
    public void Enter_WithNothingFound_OnAPageWithoutAList_DoesNothing()
    {
        var cut = RenderBox(withList: false);
        Type(cut, "zzz");

        Key(cut, "Enter");

        (Path, Text(cut)).Should().Be(("settings", "zzz"));
    }

    [Fact]
    public void Escape_ClosesTheListOverANarrowedPage_ThenClearsTheBox()
    {
        var cut = RenderBox();
        Type(cut, "cyber");

        Key(cut, "Escape");
        (ListIsOpen(cut), Text(cut), Search.Text).Should().Be((false, "cyber", "cyber"));

        Key(cut, "Escape");
        (ListIsOpen(cut), Text(cut), Search.Text).Should().Be((false, "", ""));
    }

    [Fact]
    public void Escape_OnAPageWithoutAList_ClearsTheBox()
    {
        var cut = RenderBox(withList: false);
        Type(cut, "cyber");

        Key(cut, "Escape");

        (ListIsOpen(cut), Text(cut)).Should().Be((false, ""));
    }

    [Theory]
    [InlineData("key")]
    [InlineData("click")]
    public void AClosedList_OpensAgain_WithArrowDownOrAClick(string how)
    {
        var cut = RenderBox();
        Type(cut, "cyber");
        Key(cut, "Escape");

        if (how == "key") Key(cut, "ArrowDown");
        else Input(cut).Click();

        ListIsOpen(cut).Should().BeTrue();
        Marked(cut).Should().BeNull();
    }

    // ---------- for assistive tools ----------

    [Fact]
    public void ItIsACombobox_ThatNamesTheMarkedRow()
    {
        var cut = RenderBox();
        Input(cut).GetAttribute("role").Should().Be("combobox");
        Input(cut).GetAttribute("aria-expanded").Should().Be("false");

        Type(cut, "cyber");
        Key(cut, "ArrowDown");

        Input(cut).GetAttribute("aria-expanded").Should().Be("true");
        Input(cut).GetAttribute("aria-controls").Should().Be(cut.Find("[role='listbox']").Id);
        Input(cut).GetAttribute("aria-activedescendant").Should().Be(cut.Find(".sr-row[aria-selected='true']").Id);
    }

    // Found in the real window: the circuit's first render replaces the prerendered page, and what was typed into the
    // prerendered box was gone. It takes text only once it keeps it.
    [Fact]
    public void Prerendered_ItTakesNoTextYet()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));

        Render<AppSearchBox>().Find("input").HasAttribute("disabled").Should().BeTrue();
    }
}
