using Bunit;
using DiffusionNexus.Studio.Electron.Components.Pages.ImageComparer;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.ImageComparer;

/// <summary>A row of tiles of one width that draws only those near the view (#113). Where it is scrolled to is told by shell.js.</summary>
public class ComparerRowTests : BunitContext
{
    public ComparerRowTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private IRenderedComponent<ComparerRow<string>> RenderRow(int count, int current = -1) => Render<ComparerRow<string>>(p => p
        .Add(r => r.Items, [.. Enumerable.Range(0, count).Select(i => $"item {i}")])
        .Add(r => r.Current, current).Add(r => r.Pitch, 100)
        .Add(r => r.ChildContent, item => $"<b>{item}</b>"));

    private static (string First, string Last, int Count) Drawn(IRenderedComponent<ComparerRow<string>> row)
    {
        var tiles = row.FindAll("b");
        return (tiles[0].TextContent, tiles[^1].TextContent, tiles.Count);
    }

    [Fact]
    public void AFewItems_AreAllDrawn_EachAtItsPlace()
    {
        var row = RenderRow(3);

        Drawn(row).Should().Be(("item 0", "item 2", 3));
        row.FindAll(".cmp-slot").Select(s => s.GetAttribute("style")).Should().Equal("left:0px", "left:100px", "left:200px");
        row.Find(".cmp-tiles-box").GetAttribute("style").Should().Be("width:300px");
    }

    [Fact]
    public void BeforeTheFirstReport_TheTilesAroundTheCurrentOneAreDrawn()
    {
        Drawn(RenderRow(2000)).Should().Be(("item 0", "item 29", 30));
        Drawn(RenderRow(2000, current: 1000)).Should().Be(("item 985", "item 1014", 30));
        Drawn(RenderRow(2000, current: 1999)).Should().Be(("item 1970", "item 1999", 30));
    }

    [Fact]
    public async Task AfterAReport_ThoseWithinOneViewOfTheViewAreDrawn()
    {
        var row = RenderRow(2000);

        await row.InvokeAsync(() => row.Instance.Near(first: 500, count: 12));

        Drawn(row).Should().Be(("item 488", "item 523", 36));
        await row.InvokeAsync(() => row.Instance.Near(first: 1992, count: 12));
        Drawn(row).Should().Be(("item 1980", "item 1999", 20));
    }

    [Fact]
    public async Task AShorterList_IsDrawnFromItsEnd()
    {
        var row = RenderRow(2000);
        await row.InvokeAsync(() => row.Instance.Near(first: 500, count: 12));

        row.Render(p => p.Add(r => r.Items, ["a", "b"]));

        Drawn(row).Should().Be(("a", "b", 2));
    }

    [Fact]
    public void TheCurrentOne_IsBroughtIntoView_WhenItIsAnother()
    {
        var row = RenderRow(50, current: 3);
        JSInterop.VerifyInvoke("dnShell.compareRowTo", 1);

        row.Render(p => p.Add(r => r.Current, 3));
        JSInterop.VerifyInvoke("dnShell.compareRowTo", 1);

        row.Render(p => p.Add(r => r.Current, 4));
        JSInterop.VerifyInvoke("dnShell.compareRowTo", 2);
        row.Render(p => p.Add(r => r.Current, -1));
        JSInterop.VerifyInvoke("dnShell.compareRowTo", 2);
    }

    // The mode was switched in another window, and this one's browser side is gone without a word: the call ends after a minute, cancelled.
    [Fact]
    public async Task Dispose_WithoutABrowserThatAnswers_IsNoError()
    {
        JSInterop.SetupVoid("dnShell.uncompareRow", _ => true).SetCanceled();
        var row = RenderRow(3);

        await FluentActions.Awaiting(() => row.Instance.DisposeAsync().AsTask()).Should().NotThrowAsync();
    }

    [Fact]
    public async Task Dispose_LetsGoOfTheElement()
    {
        RenderRow(3);
        JSInterop.VerifyInvoke("dnShell.compareRow");

        await DisposeComponentsAsync();

        JSInterop.VerifyInvoke("dnShell.uncompareRow");
    }
}
