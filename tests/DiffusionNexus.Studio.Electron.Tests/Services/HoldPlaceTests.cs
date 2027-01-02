using System.Text.Json;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services;

/// <summary>
/// Captions arrive in rows above the one the user is at, and each makes its row higher (<c>dnShell.holdPlace</c>, #163): the box with the cursor, else the row under the mouse, stays
/// where it is on the screen. The script is run in plain Node on a stand-in for the page; the sums of a real browser are not in it.
/// </summary>
public class HoldPlaceTests
{
    private static readonly object[] Frame = ["frame"], Rest = ["rest"];

    private static object[] Grow(int row, double by) => ["grow", row, by];

    private static object[] Focus(int? row) => ["focus", row!];

    private static object[] Mouse(int y) => ["mouse", y];

    private static object[] Scroll(int by) => ["scroll", by];

    private sealed record Held(double[] Tops, string Anchor, int Listening);

    // Twenty rows of 100 px in a list that begins at 50 and shows 600: row 4 begins at 450.
    private static Task<Held> RunAsync(int watch, int scrollTop, params object[][] steps) => RunWithAsync(0, watch, scrollTop, steps);

    private static Task<Held> RunWithAsync(int gap, int watch, int scrollTop, params object[][] steps) => RunBelowAsync(0, gap, watch, scrollTop, steps);

    private static Task<Held> RunBelowAsync(int head, int gap, int watch, int scrollTop, params object[][] steps) =>
        NodeScript.RunAsync<Held>(Path.Combine("Shell", "run-hold-place.js"), AppContext.BaseDirectory, Path.Combine(StartUpScreenTests.FindProjectFolder(), "wwwroot", "shell.js"),
            JsonSerializer.Serialize(new { rows = Enumerable.Repeat(100, 20), gap, top = 50, height = 600, scrollTop, watch, steps, head }));

    [Theory]
    [InlineData(0, 450)] // the browser itself holds nothing at the top of a list
    [InlineData(200, 250)]
    public async Task TheBoxWithTheCursor_Stays(int scrollTop, double top)
    {
        var held = await RunAsync(4, scrollTop, Focus(4), Grow(0, 90), Frame, Grow(3, 120), Frame);
        held.Tops[2].Should().Be(top);
        held.Tops[4].Should().Be(top);
    }

    [Fact]
    public async Task WhatGrowsBelowIt_MovesNothing()
    {
        var held = await RunAsync(4, 0, Focus(4), Grow(5, 90), Grow(4, 90), Frame);
        held.Tops[^1].Should().Be(450);
    }

    // A click aimed at a waiting row landed in another one.
    [Fact]
    public async Task WithoutACursor_TheRowUnderTheMouseStays()
    {
        var held = await RunAsync(3, 0, Mouse(390), Grow(0, 90), Frame, Grow(1, 90), Frame);
        held.Tops[2].Should().Be(350);
        held.Tops[4].Should().Be(350);
    }

    [Fact]
    public async Task TheCursor_GoesBeforeTheMouse()
    {
        var held = await RunAsync(4, 0, Focus(4), Mouse(160), Grow(2, 90), Frame);
        held.Tops[^1].Should().Be(450);
    }

    // The mouse moves in every frame, and it is told before the sizes are.
    [Fact]
    public async Task AMouseThatMoves_DoesNotMakeItForgetWhereTheBoxWas()
    {
        var held = await RunAsync(4, 0, Focus(4), Grow(0, 90), Mouse(300), Frame, Grow(0, 90), Mouse(301), Frame);
        held.Tops[3].Should().Be(450);
        held.Tops[^1].Should().Be(450);
    }

    [Fact]
    public async Task TheRowUnderAMouseThatMoves_Stays()
    {
        var held = await RunAsync(3, 0, Mouse(390), Grow(0, 90), Mouse(391), Frame);
        held.Tops[^1].Should().Be(350);
    }

    [Fact]
    public async Task WhoScrolls_IsNotPulledBack()
    {
        var held = await RunAsync(4, 0, Focus(4), Scroll(150), Frame, Rest, Grow(0, 90), Frame);
        held.Tops[2].Should().Be(300);
        held.Tops[^1].Should().Be(300, "it is held where it is now");
    }

    // Review round 1: the browser has scrolled already when it tells of the mouse or of the focus, and tells of the scrolling only after that. The list went back to where it was.
    [Fact]
    public async Task WhoScrolls_WhileTheMouseMoves_IsNotPulledBack()
    {
        var held = await RunAsync(4, 0, Focus(4), Mouse(300), Scroll(120), Mouse(301), Frame, Scroll(120), Mouse(302), Frame, Rest, Grow(0, 90), Frame);
        held.Tops[3].Should().Be(330);
        held.Tops[6].Should().Be(210);
        held.Tops[^1].Should().Be(210, "and it is held where it is now");
    }

    [Fact]
    public async Task ABoxTheFocusBringsIntoView_StaysInView()
    {
        var held = await RunAsync(9, 0, Mouse(300), Scroll(500), Focus(9), Frame, Rest, Grow(0, 90), Frame);
        held.Tops[2].Should().Be(450);
        held.Tops[^1].Should().Be(450);
    }

    [Fact]
    public async Task BetweenTwoRows_TheNextOneIsTheOneUnderTheMouse()
    {
        // Row 3 begins at 50 + 3 * 108.
        var held = await RunWithAsync(8, 3, 0, Mouse(370), Grow(0, 90), Frame);
        held.Tops[^1].Should().Be(374);
    }

    // The browser glides, and whoever writes the place ends that.
    [Fact]
    public async Task WhileItScrolls_TheListIsLeftToTheBrowser()
    {
        var held = await RunAsync(4, 0, Focus(4), Scroll(50), Frame, Grow(0, 90), Frame);
        held.Tops[^1].Should().Be(490, "nothing has written the place");
        held.Anchor.Should().Be("", "the browser holds what it can meanwhile");
    }

    // Two that hold would move it twice as far.
    [Fact]
    public async Task WhatIsHeldHere_TheBrowserDoesNotHoldToo()
    {
        (await RunAsync(4, 200, Focus(4))).Anchor.Should().Be("none");
        (await RunAsync(4, 200, Focus(4), Focus(null))).Anchor.Should().Be("");
    }

    [Fact]
    public async Task ABoxOutOfSight_HoldsNothing()
    {
        var held = await RunAsync(4, 0, Focus(4), Scroll(900), Frame, Rest, Grow(0, 90), Frame);
        held.Tops[^1].Should().Be(-360, "the browser does it, which is not in this page");
        held.Anchor.Should().Be("");
    }

    // A screen has whole points, a row has not.
    [Fact]
    public async Task PartsOfAPixel_DoNotAddUp()
    {
        var held = await RunAsync(4, 0, [Focus(4), .. Enumerable.Range(0, 30).SelectMany(_ => new[] { Grow(0, 0.6), Frame })]);
        held.Tops[^1].Should().BeApproximately(450, 1);
    }

    // Captions taken back: there is no way further up, and what comes next begins from there.
    [Fact]
    public async Task WhereTheListCannotFollow_ItGoesOnFromThere()
    {
        var held = await RunAsync(4, 0, Focus(4), Grow(0, -80), Frame, Grow(1, 90), Frame);
        held.Tops[2].Should().Be(370);
        held.Tops[^1].Should().Be(370);
    }

    // The bar of a run comes and goes above the list.
    [Fact]
    public async Task WhenTheListItselfGetsLower_TheBoxStaysOnTheScreen()
    {
        var held = await RunAsync(4, 100, Focus(4), ["bar", 44], Frame, ["bar", -44], Frame);
        held.Tops[2].Should().Be(350);
        held.Tops[^1].Should().Be(350);
        (await RunAsync(1, 100, Focus(1), ["bar", 44], Frame)).Tops[^1].Should().Be(74, "its box, 20 px further down, would be under the bar");
    }

    [Fact]
    public async Task ARowThatComes_IsHeldOff_AndWatchedToo()
    {
        var held = await RunAsync(4, 0, Focus(4), ["add", 1, 100], Frame, Grow(1, 90), Frame);
        held.Tops[2].Should().Be(450);
        held.Tops[^1].Should().Be(450);
    }

    [Fact]
    public async Task WhenTheMouseHasGone_NothingIsHeld()
    {
        var held = await RunAsync(3, 0, Mouse(390), Mouse(20), Grow(0, 90), Frame);
        held.Tops[^1].Should().Be(440);
    }

    // Review round 2: a shorter caption near the end. The list is too short for its place then, and the browser scrolls it back: nobody has scrolled.
    [Fact]
    public async Task AShorterCaption_NearTheEnd_MovesNothing()
    {
        var held = await RunAsync(15, 1360, Focus(15), Mouse(300), Grow(0, -90), Frame, Grow(1, 90), Frame);
        held.Tops[0].Should().Be(190);
        held.Tops[3].Should().Be(190);
        held.Tops[^1].Should().Be(190);
        (await RunAsync(15, 1360, Focus(15), Grow(0, -90), Mouse(300), Frame)).Tops[^1].Should().Be(190, "also when the mouse is told first");
    }

    // A window over the list ("Write captions…") has the mouse, and nothing says that it has gone.
    [Fact]
    public async Task TheMouse_IsHeardByTheWholePage_AsLongAsTheListIsThere()
    {
        (await RunAsync(3, 0, Mouse(390))).Listening.Should().Be(1);
        (await RunAsync(3, 0, Mouse(390), ["close"], Mouse(391))).Listening.Should().Be(0);
    }

    // The corner of a box that is drawn larger: it has to stay under the mouse.
    [Fact]
    public async Task ABoxThatIsPulledLarger_StaysUnderTheMouse()
    {
        var held = await RunAsync(1, 0, Focus(4), ["press", 1, 240], Grow(1, 60), ["mouse", 300, 1], Frame);
        held.Tops[^1].Should().Be(150);
        held = await RunAsync(4, 0, Focus(4), ["press", 1, 240], Grow(1, 60), ["mouse", 300, 1], Frame, Mouse(300), Grow(0, 90), Frame);
        held.Tops[^1].Should().Be(510, "the button was let go, and the cursor is what counts again");
    }

    // A new line at the lower edge: the browser brings the cursor into view, and that is over at once.
    [Fact]
    public async Task WhoTypesAtTheEdge_IsHeldAtOnce()
    {
        var held = await RunAsync(4, 0, Focus(4), ["type"], Scroll(40), Frame, Grow(0, 90), Frame);
        held.Tops[^1].Should().Be(410);
    }

    // The Check step: its rows are below the rating and the boxes, and all of it scrolls. Row 2 begins at 550.
    [Fact]
    public async Task RowsBelowOtherThings_AreHeldAsWell()
    {
        var held = await RunBelowAsync(300, 0, 2, 0, Mouse(590), Grow(0, 90), Frame, Grow(1, 90), Frame);
        held.Tops[2].Should().Be(550);
        held.Tops[4].Should().Be(550);
    }

    [Fact]
    public async Task AMouseAboveTheRows_HoldsNone()
    {
        var held = await RunBelowAsync(300, 0, 2, 0, Mouse(200), Grow(0, 90), Frame);
        (held.Tops[^1], held.Anchor).Should().Be((640, ""));
    }
}
