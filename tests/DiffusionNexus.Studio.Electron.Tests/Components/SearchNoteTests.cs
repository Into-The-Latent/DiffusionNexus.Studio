using System.Globalization;
using Bunit;
using DiffusionNexus.Studio.Electron.Components.Layout;
using DiffusionNexus.Studio.Electron.Services;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components;

/// <summary>The line every narrowed page shows, so a filtered page never looks like an empty one.</summary>
public class SearchNoteTests : BunitContext
{
    public SearchNoteTests() => Services.AddScoped<PageSearch>();

    private IRenderedComponent<SearchNote> RenderNote(int matches, int total, SearchKind kind = SearchKind.Loras, string text = "cyber") =>
        Render<SearchNote>(p => p.Add(n => n.Text, text).Add(n => n.Matches, matches).Add(n => n.Total, total).Add(n => n.Kind, kind));

    [Theory]
    [InlineData(7, 1815, SearchKind.Loras, "7 of 1,815 LoRAs match \"cyber\" · Clear search")]
    [InlineData(1, 5, SearchKind.Datasets, "1 of 5 datasets matches \"cyber\" · Clear search")]
    [InlineData(0, 1815, SearchKind.Loras, "None of the 1,815 LoRAs matches \"cyber\" · Clear search")]
    [InlineData(0, 0, SearchKind.Loras, "There are no LoRAs to search · Clear search")]
    public void ItSaysWhatMatched_InInvariantNumbers(int matches, int total, SearchKind kind, string expected)
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            RenderNote(matches, total, kind).Find(".search-note").TextContent.Trim().Should().Be(expected);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void APageThatShowsSomethingElse_SaysItsOwnNoun()
    {
        var cut = Render<SearchNote>(p => p.Add(n => n.Text, "cyber").Add(n => n.Matches, 7).Add(n => n.Total, 9)
            .Add(n => n.Kind, SearchKind.Comparer).Add(n => n.Noun, "pictures"));

        cut.Find(".search-note").TextContent.Trim().Should().Be("7 of 9 pictures match \"cyber\" · Clear search");
    }

    [Fact]
    public void ThePagesOwnPart_StandsBeforeClearSearch()
    {
        var cut = Render<SearchNote>(p => p.Add(n => n.Text, "cyber").Add(n => n.Matches, 7).Add(n => n.Total, 9)
            .Add(n => n.Kind, SearchKind.Loras).Add(n => n.Middle, "4 hidden"));

        cut.Find(".search-note").TextContent.Trim().Should().Be("7 of 9 LoRAs match \"cyber\" · 4 hidden · Clear search");
    }

    [Fact]
    public void ClearSearch_ClearsIt()
    {
        var search = Services.GetRequiredService<PageSearch>();
        search.SetText("cyber");

        RenderNote(7, 9).Find("button").Click();

        search.Text.Should().BeEmpty();
    }
}
