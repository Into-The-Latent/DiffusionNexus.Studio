using Bunit;
using Bunit.TestDoubles;
using DiffusionNexus.Studio.Electron.Services;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services;

/// <summary>
/// The link between the header's search box and the page in front. On a navigation the new page may register before or
/// after the location event reaches this class: both orders must give the same.
/// </summary>
public class PageSearchTests : BunitContext
{
    private NavigationManager Navigation => Services.GetRequiredService<NavigationManager>();

    private PageSearch On(string path)
    {
        Navigation.NavigateTo(path);
        return new PageSearch(Navigation);
    }

    /// <summary>
    /// A navigation manager whose location event reaches the opened page first, as Blazor's router does: it renders the new
    /// page before the next subscriber hears of the navigation.
    /// </summary>
    private PageSearch OnWithPageFirst(string path, Action<PageSearch> pageOpens)
    {
        Navigation.NavigateTo(path);
        PageSearch? search = null;
        Navigation.LocationChanged += (_, _) => pageOpens(search!);
        search = new PageSearch(Navigation);
        return search;
    }

    [Fact]
    public void SetText_IsTrimmed_AndSaysSoOnce()
    {
        var search = On("lora-viewer");
        var changes = 0;
        search.Changed += () => changes++;

        search.SetText("  neon ");
        search.SetText("neon");

        search.Text.Should().Be("neon");
        changes.Should().Be(1);
    }

    [Fact]
    public void Leaving_ClearsTheText_AndSaysItWasReplaced()
    {
        var search = On("lora-viewer");
        search.SetText("neon");
        var replaced = 0;
        search.TextReplaced += () => replaced++;

        Navigation.NavigateTo("settings");

        search.Text.Should().BeEmpty();
        replaced.Should().Be(1);
    }

    // The box may hold text that never reached Text: it must hear of the navigation all the same.
    [Fact]
    public void Leaving_WithoutAText_SaysItWasReplacedToo()
    {
        var search = On("lora-viewer");
        var replaced = 0;
        search.TextReplaced += () => replaced++;

        Navigation.NavigateTo("settings");

        replaced.Should().Be(1);
    }

    [Theory]
    [InlineData("datasets/anime-girl?step=captions")]
    [InlineData("Datasets/Anime-Girl")]
    [InlineData("datasets/anime-girl#top")]
    public void AnotherQuery_OnTheSamePath_KeepsIt(string uri)
    {
        var search = On("datasets/anime-girl");
        search.SetText("neon");

        Navigation.NavigateTo(uri);

        search.Text.Should().Be("neon");
    }

    [Fact]
    public void Clear_EmptiesTheText_AndSaysItWasReplaced()
    {
        var search = On("lora-viewer");
        search.SetText("neon");
        var replaced = 0;
        search.TextReplaced += () => replaced++;

        search.Clear();

        search.Text.Should().BeEmpty();
        replaced.Should().Be(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Open_HandsTheTextAndThePick_ToTheOpenedPage_WhicheverComesFirst(bool pageFirst)
    {
        (string Text, string? Pick)? seen = null;
        void PageOpens(PageSearch s)
        {
            s.Register(SearchKind.Loras);
            seen = (s.Text, s.Pick);
        }

        var search = pageFirst ? OnWithPageFirst("settings", PageOpens) : On("settings");

        search.Open("lora-viewer", "neon", "card-1");
        if (!pageFirst)
            PageOpens(search);

        Navigation.ToBaseRelativePath(Navigation.Uri).Should().Be("lora-viewer");
        seen.Should().Be(("neon", "card-1"));
        (search.Text, search.Pick, search.Narrows).Should().Be(("neon", "card-1", SearchKind.Loras));
    }

    [Fact]
    public void AHandOver_IsGone_AfterTheNextNavigation()
    {
        var search = On("settings");
        search.Open("lora-viewer", "neon", "card-1");

        Navigation.NavigateTo("gallery");
        Navigation.NavigateTo("lora-viewer");

        (search.Text, search.Pick).Should().Be(("", (string?)null));
    }

    [Fact]
    public void Open_OnTheSamePage_SetsThePick_AndKeepsTheText()
    {
        var search = On("lora-viewer");
        search.SetText("neon");
        var changes = 0;
        search.Changed += () => changes++;

        search.Open("lora-viewer", pick: "card-1");

        (search.Text, search.Pick, changes).Should().Be(("neon", "card-1", 1));
    }

    [Fact]
    public void TakePick_ReturnsItOnce()
    {
        var search = On("lora-viewer");
        search.Open("lora-viewer", pick: "card-1");

        search.TakePick().Should().Be("card-1");
        search.TakePick().Should().BeNull();
        search.Pick.Should().BeNull();
    }

    // Review round 1: a pick still waiting for the cards is over once the user searches for something else.
    [Fact]
    public void ANewText_ForgetsAPickNobodyTook()
    {
        var search = On("settings");
        search.Open("lora-viewer", pick: "card-1");
        search.SetText("");
        search.Pick.Should().Be("card-1", "the text did not change");

        search.SetText("forest");

        search.Pick.Should().BeNull();
    }

    // The old page is disposed after the new one registered.
    [Fact]
    public void AnOldRegistrationsDispose_DoesNotUnregisterTheNewPage()
    {
        var search = On("datasets");
        var old = search.Register(SearchKind.Datasets);
        var current = search.Register(SearchKind.Loras);

        old.Dispose();
        search.Narrows.Should().Be(SearchKind.Loras);

        current.Dispose();
        search.Narrows.Should().BeNull();
    }

    [Fact]
    public void Disposed_ItNoLongerFollowsTheNavigation()
    {
        var search = On("lora-viewer");
        search.SetText("neon");

        search.Dispose();
        Navigation.NavigateTo("settings");

        search.Text.Should().Be("neon");
    }
}
