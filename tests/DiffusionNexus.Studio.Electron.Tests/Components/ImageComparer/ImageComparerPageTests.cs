using AngleSharp.Dom;
using Bunit;
using DiffusionNexus.Studio.Core.Comparing;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Electron.Components.Comparing;
using DiffusionNexus.Studio.Electron.Components.Pages.ImageComparer;
using DiffusionNexus.Studio.Electron.Components.Shared;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Comparing;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Tests.Components.Datasets;
using DiffusionNexus.Studio.Electron.Tests.Services.Comparing;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.ImageComparer;

/// <summary>The Image Comparer page (#113) on real folders in the temp folder.</summary>
public class ImageComparerPageTests : DatasetPagesContext
{
    private ComparerSession Session => Services.GetRequiredService<ComparerSession>();

    private PageSearch Search => Services.GetRequiredService<PageSearch>();

    private void Version(string dataset, int version, params string[] names)
    {
        foreach (var name in names) Fixture.Picture(Path.Combine(dataset, $"V{version}", name + ".png"));
    }

    private string Folder(string folder, params string[] names)
    {
        var path = Directory.CreateDirectory(Path.Combine(Fixture.Other, folder)).FullName;
        foreach (var name in names) ComparerBench.Picture(Path.Combine(path, name + ".png"));
        return path;
    }

    private IRenderedComponent<IComponent> RenderPage()
    {
        var cut = RenderWithHeader<ImageComparerPage>();
        cut.WaitForAssertion(() => cut.Find(".cmp-side.before select").TextContent.Should().NotContain("Reading"));
        return cut;
    }

    /// <summary>With "P" chosen, V1 against V2.</summary>
    private async Task<IRenderedComponent<IComponent>> RenderPairsAsync(params string[] names)
    {
        Version("P", 1, names);
        Version("P", 2, names);
        var cut = RenderPage();
        await cut.InvokeAsync(() => Session.ChooseDatasetAsync(ComparerSide.Before, "P"));
        cut.WaitForAssertion(() => Tiles(cut).Should().HaveCount(names.Length));
        return cut;
    }

    private static IReadOnlyList<string> Tiles(IRenderedComponent<IComponent> cut) => [.. cut.FindAll(".cmp-strip .cmp-tile em").Select(e => e.TextContent)];

    private static string[] Row(IRenderedComponent<IComponent> cut, string side) => [.. cut.FindAll($".cmp-row.{side} .cmp-tile em").Select(e => e.TextContent)];

    private static string Position(IRenderedComponent<IComponent> cut) => cut.Find(".cmp-pos").TextContent;

    /// <summary>The names on the stage, once its pictures are loaded.</summary>
    private static string Stage(IRenderedComponent<IComponent> cut)
    {
        Do(cut, () =>
        {
            foreach (var side in (string[])["before", "after"])
            {
                if (cut.FindAll($".cmp-layer.waiting .cmp-half.{side} img") is [var img]) img.TriggerEvent("onload", new ProgressEventArgs());
            }
        });
        return string.Join(" > ", cut.FindAll(".cmp-layer.shown .cmp-label").Select(l => l.QuerySelector("small")!.TextContent.Split("· ")[1] + "/" + l.QuerySelector("b")!.TextContent));
    }

    private static IElement Button(IRenderedComponent<IComponent> cut, string text) => cut.FindAll("button").Single(b => b.TextContent.Trim() == text);

    private static Task KeyAsync(IRenderedComponent<IComponent> cut, string key)
    {
        var stage = cut.FindComponent<CompareStage>();
        return cut.InvokeAsync(() => stage.Instance.Key(key));
    }

    // ---------- empty ----------

    [Fact]
    public void AtTheStart_ThePageSaysWhatCanBeDone()
    {
        Version("P", 1, "a");
        var cut = RenderPage();

        cut.Find(".crumb").TextContent.Should().Be("Image Comparer");
        cut.Find(".cmp-empty").TextContent.Should().Contain("Compare two pictures, or whole sets of them").And.Contain("Drop pictures or a folder here");
        cut.FindAll(".cmp-tools, .cmp-strip, .cmp-count, .cmp-notes p").Should().BeEmpty();
        Button(cut, "Clear").HasAttribute("disabled").Should().BeTrue();
        cut.Find(".cmp-side.before select").QuerySelectorAll("option").Select(o => o.TextContent).Should().Equal("Choose a dataset…", "P");
        cut.Markup.Should().NotContain("mockup-banner");
        Search.Narrows.Should().Be(SearchKind.Comparer);
    }

    [Fact]
    public void WithoutADatasetFolder_FoldersStillWork()
    {
        Settings.Settings = new Core.Settings.StudioSettings(Core.Settings.UpdateChannel.Stable);
        var cut = RenderWithHeader<ImageComparerPage>();

        cut.WaitForAssertion(() => cut.Find(".cmp-side.before select").TextContent.Should().Contain("No datasets"));
        cut.Find(".cmp-side.before select").HasAttribute("disabled").Should().BeTrue();
        cut.FindAll(".cmp-side.before button").Should().ContainSingle().Which.HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void InTheStaticPrerender_NothingIsRead()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));

        var cut = RenderWithHeader<ImageComparerPage>();

        Settings.LoadCalls.Should().Be(0);
        cut.FindAll("select, img").Should().BeEmpty();
    }

    // ---------- pairs ----------

    [Fact]
    public async Task OneChoice_ShowsThePairs_AndTheNumbersAgree()
    {
        Version("P", 1, "a", "b", "c", "alone");
        Version("P", 2, "a", "b", "c");
        var cut = RenderPage();

        await cut.InvokeAsync(() => cut.Find(".cmp-side.before select").ChangeAsync(new ChangeEventArgs { Value = "P" }));

        cut.WaitForAssertion(() => Tiles(cut).Should().Equal("a.png", "b.png", "c.png"));
        cut.Find(".cmp-count").TextContent.Should().Be("3 pairs");
        Position(cut).Should().Be("Pair 1 of 3");
        Button(cut, "Pairs 3").ClassList.Should().Contain("on");
        Button(cut, "All pictures · 1 unpaired");
        Stage(cut).Should().Be("P V1/a.png > P V2/a.png");
        cut.WaitForAssertion(() => cut.Find(".cmp-label.before").TextContent.Should().Contain("4 × 4"));

        var version = cut.FindAll(".cmp-side.after select")[1];
        version.QuerySelectorAll("option").Select(o => o.TextContent).Should().Equal("V2 · 3 pictures", "V1 · 4 pictures");
        version.GetAttribute("value").Should().Be("2");
    }

    [Fact]
    public async Task KeysTilesAndArrows_StepThroughThePairs()
    {
        var cut = await RenderPairsAsync("a", "b", "c");
        cut.Find(".cmp-previous").HasAttribute("disabled").Should().BeTrue();

        await KeyAsync(cut, "ArrowRight");
        cut.WaitForAssertion(() => Position(cut).Should().Be("Pair 2 of 3"));
        cut.FindAll(".cmp-tile").Select(t => t.GetAttribute("aria-current")).Should().Equal(null, "true", null);
        await KeyAsync(cut, "End");
        cut.WaitForAssertion(() => Position(cut).Should().Be("Pair 3 of 3"));
        cut.Find(".cmp-next").HasAttribute("disabled").Should().BeTrue();
        await KeyAsync(cut, "Home");
        cut.WaitForAssertion(() => Position(cut).Should().Be("Pair 1 of 3"));
        Do(cut, () => cut.Find(".cmp-next").Click());
        cut.WaitForAssertion(() => Position(cut).Should().Be("Pair 2 of 3"));
        Do(cut, () => cut.FindAll(".cmp-tile")[0].Click());

        cut.WaitForAssertion(() => Position(cut).Should().Be("Pair 1 of 3"));
        Stage(cut).Should().Be("P V1/a.png > P V2/a.png");
    }

    [Fact]
    public async Task TheNeighbours_AreLoadedAhead()
    {
        var cut = await RenderPairsAsync("a", "b", "c");
        await KeyAsync(cut, "ArrowRight");

        cut.WaitForAssertion(() => cut.FindAll(".cmp-ahead").Should().HaveCount(4));
    }

    [Fact]
    public async Task Swap_ByButtonAndKey()
    {
        var cut = await RenderPairsAsync("a", "b");

        Do(cut, () => cut.Find(".cmp-swap").Click());
        cut.WaitForAssertion(() => Stage(cut).Should().Be("P V2/a.png > P V1/a.png"));
        JSInterop.Invocations["dnShell.compareRow"].Should().HaveCount(2);
        await KeyAsync(cut, "x");
        cut.WaitForAssertion(() => Stage(cut).Should().Be("P V1/a.png > P V2/a.png"));
    }

    [Fact]
    public async Task Clear_EmptiesThePage()
    {
        var cut = await RenderPairsAsync("a", "b");

        Do(cut, () => Button(cut, "Clear").Click());

        cut.WaitForAssertion(() => cut.FindAll(".cmp-empty").Should().ContainSingle());
        cut.FindAll(".cmp-strip, .cmp-tools").Should().BeEmpty();
        cut.Find(".cmp-side.before select").GetAttribute("value").Should().BeNullOrEmpty();
    }

    // The zoom stays for the next pair of a set, not for what is opened after the comparer was cleared. In SFW mode with something hidden the stage
    // is another one after it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Clear_TakesTheZoomBack(bool isSomethingHidden)
    {
        Mode.Mode = ContentMode.Sfw;
        Version("P", 1, "a");
        Version("P", 2, "a");
        Version("S", 1, "h");
        Fixture.Settings("S", """{ "VersionNsfwFlags": { "1": true } }""");
        var cut = RenderPage();
        await cut.InvokeAsync(() => Session.ChooseDatasetAsync(ComparerSide.Before, "P"));
        string[] paths = [Fixture.PathOf("P", "V1", "a.png"), .. isSomethingHidden ? (string[])[Fixture.PathOf("S", "V1", "h.png")] : []];
        await cut.InvokeAsync(() => Session.DropAsync(ComparerSide.Before, paths));
        Session.State.HiddenPictures.Should().Be(isSomethingHidden ? 1 : 0);
        JSInterop.VerifyNotInvoke("dnShell.compareForget");

        Do(cut, () => Button(cut, "Clear").Click());

        cut.WaitForAssertion(() => cut.FindAll(".cmp-empty").Should().ContainSingle());
        cut.WaitForAssertion(() => JSInterop.VerifyInvoke("dnShell.compareForget", 1)[0].Arguments.Should().Equal("comparer"));
        cut.FindComponent<CompareStage>().Instance.KeepAs.Should().Be("comparer");
    }

    [Fact]
    public async Task FilesThatCannotBeRead_AreCounted_AndNotNamed()
    {
        var folder = Folder("one", "x", "x_upscaled");
        var cut = RenderPage();

        await cut.InvokeAsync(() => Session.DropAsync(ComparerSide.Before, [.. Directory.GetFiles(folder), Path.Combine(folder, "gone.png")]));

        cut.WaitForAssertion(() => cut.Find(".cmp-notes").TextContent.Should().Contain("1 file cannot be found or read").And.NotContain("gone"));
    }

    [Fact]
    public async Task AnotherVersion_IsChosenInItsList_AndARefusedOneJumpsBack()
    {
        Version("P", 1, "a", "b");
        Version("P", 2, "a", "b");
        Version("P", 3, "b");
        var cut = RenderPage();
        await cut.InvokeAsync(() => Session.ChooseDatasetAsync(ComparerSide.Before, "P"));

        await cut.InvokeAsync(() => cut.FindAll(".cmp-side.before select")[1].ChangeAsync(new ChangeEventArgs { Value = "1" }));
        cut.WaitForAssertion(() => Stage(cut).Should().Be("P V1/b.png > P V3/b.png"));

        foreach (var file in Directory.GetFiles(Fixture.PathOf("P", "V2"))) File.Delete(file);
        await cut.InvokeAsync(() => cut.FindAll(".cmp-side.before select")[1].ChangeAsync(new ChangeEventArgs { Value = "2" }));
        cut.WaitForAssertion(() => cut.Find(".cmp-notes").TextContent.Should().Contain("No pictures in this version."));
        cut.FindAll(".cmp-side.before select")[1].GetAttribute("value").Should().Be("1");
    }

    // ---------- folders ----------

    [Fact]
    public async Task AFolder_IsPulledIn_ByEitherButton()
    {
        Shell.PickedFolder = Folder("Tests", "x", "x_upscaled", "y");
        var cut = RenderPage();

        await cut.InvokeAsync(() => Button(cut, "Choose a folder…").ClickAsync(new MouseEventArgs()));
        cut.WaitForAssertion(() => Stage(cut).Should().Be("Tests/x.png > Tests/x_upscaled.png"));
        cut.Find(".cmp-side.after select").QuerySelector("option")!.TextContent.Should().Be("Folder: Tests");

        Shell.PickedFolder = Folder("Others", "x");
        await cut.InvokeAsync(() => cut.Find(".cmp-side.after button").ClickAsync(new MouseEventArgs()));
        cut.WaitForAssertion(() => Stage(cut).Should().Be("Tests/x.png > Others/x.png"));
    }

    [Fact]
    public async Task AFolderWithoutPictures_SaysSo_AndACancelledDialogDoesNothing()
    {
        var cut = await RenderPairsAsync("a", "b");

        await cut.InvokeAsync(() => cut.Find(".cmp-side.before button").ClickAsync(new MouseEventArgs()));
        cut.FindAll(".cmp-notes p").Should().BeEmpty();
        Shell.PickedFolder = Folder("Nothing");
        await cut.InvokeAsync(() => cut.Find(".cmp-side.before button").ClickAsync(new MouseEventArgs()));

        cut.WaitForAssertion(() => cut.Find(".cmp-notes").TextContent.Should().Contain("No pictures in this folder."));
        Stage(cut).Should().Be("P V1/a.png > P V2/a.png");
        await KeyAsync(cut, "ArrowRight");
        cut.WaitForAssertion(() => cut.FindAll(".cmp-notes p").Should().BeEmpty());
    }

    [Fact]
    public async Task Dropping_IsOneSetOnAnEmptyPage_AndASideOnAFilledOne()
    {
        var folder = Folder("Tests", "x", "x_upscaled");
        var cut = RenderPage();
        var area = cut.FindComponent<DropArea>();
        cut.Find(".drop-area").HasAttribute("data-drop-right").Should().BeFalse();

        await cut.InvokeAsync(() => area.Instance.Dropped([folder], last: true));
        cut.WaitForAssertion(() => Tiles(cut).Should().Equal("x_upscaled.png"));
        cut.Find(".drop-area").GetAttribute("data-drop").Should().Be("Use as Before");
        cut.Find(".drop-area").GetAttribute("data-drop-right").Should().Be("Use as After");

        await cut.InvokeAsync(() => area.Instance.Dropped([Folder("Others", "x")], last: true, right: true));
        cut.WaitForAssertion(() => Stage(cut).Should().Be("Tests/x.png > Others/x.png"));
    }

    [Fact]
    public async Task OnePictureAlone_AsksForTheOther()
    {
        var cut = RenderPage();
        await cut.InvokeAsync(() => Session.DropAsync(ComparerSide.Before, [Path.Combine(Folder("Tests", "x"), "x.png")]));

        cut.WaitForAssertion(() => cut.Find(".cmp-rest.after").TextContent.Should().Contain("Choose where the other picture comes from"));
        cut.Find(".cmp-side.before select").QuerySelector("option")!.TextContent.Should().Be("1 picture");
        cut.Find(".cmp-side.after select").GetAttribute("value").Should().BeNullOrEmpty();
    }

    // ---------- by hand ----------

    [Fact]
    public async Task AllPictures_ShowsBothRows_AndAPairIsAddedByHand()
    {
        Version("P", 1, "a", "left");
        Version("P", 2, "a", "right");
        var cut = RenderPage();
        await cut.InvokeAsync(() => Session.ChooseDatasetAsync(ComparerSide.Before, "P"));
        cut.WaitForAssertion(() => Tiles(cut).Should().HaveCount(1));
        cut.FindAll(".cmp-add").Should().BeEmpty();

        Do(cut, () => Button(cut, "All pictures · 2 unpaired").Click());
        cut.WaitForAssertion(() => Row(cut, "before").Should().Equal("left.png", "a.png"));
        Row(cut, "after").Should().Equal("right.png", "a.png");
        cut.FindAll(".cmp-tile.lone").Should().HaveCount(2);

        Do(cut, () => cut.FindAll(".cmp-row.before .cmp-tile")[0].Click());
        Do(cut, () => cut.FindAll(".cmp-row.after .cmp-tile")[0].Click());
        cut.WaitForAssertion(() => Position(cut).Should().Be("Chosen by hand"));
        Do(cut, () => cut.Find(".cmp-add").Click());

        cut.WaitForAssertion(() => Position(cut).Should().Be("Pair 2 of 2"));
        cut.FindAll(".cmp-add").Should().BeEmpty();
        Button(cut, "All pictures");
        cut.Find(".cmp-count").TextContent.Should().Be("2 pairs");
        Do(cut, () => Button(cut, "Pairs 2").Click());
        cut.WaitForAssertion(() => Tiles(cut).Should().Equal("a.png", "right.png"));
    }

    [Fact]
    public async Task WithoutAnyPair_AllPicturesIsOpen_AndTheOtherViewIsOff()
    {
        Shell.PickedFolder = Folder("Tests", "x", "y", "z");
        var cut = RenderPage();
        await cut.InvokeAsync(() => Button(cut, "Choose a folder…").ClickAsync(new MouseEventArgs()));

        cut.WaitForAssertion(() => Row(cut, "before").Should().Equal("x.png", "y.png", "z.png"));
        cut.Find(".cmp-count").TextContent.Should().Be("No pairs");
        cut.Find(".cmp-notes").TextContent.Should().Contain("No two names belong together: click a picture in each row to compare the two.");
        Button(cut, "Pairs 0").HasAttribute("disabled").Should().BeTrue();
        Stage(cut).Should().Be("Tests/x.png > Tests/y.png");
        cut.FindAll(".cmp-next:not([disabled]), .cmp-previous:not([disabled])").Should().BeEmpty();
    }

    [Fact]
    public async Task AFolderWithOnePicture_SaysThatItIsTheOnlyOne()
    {
        Shell.PickedFolder = Folder("Tests", "x");
        var cut = RenderPage();
        await cut.InvokeAsync(() => Button(cut, "Choose a folder…").ClickAsync(new MouseEventArgs()));

        cut.WaitForAssertion(() => cut.Find(".cmp-rest.after").TextContent.Should().Contain("This is the only picture here."));
        cut.FindAll(".cmp-notes p").Should().BeEmpty();
    }

    // ---------- the bar at the bottom ----------

    private static string Bar(IRenderedComponent<IComponent> cut) => cut.Find(".cmp-bar .on").TextContent;

    [Fact]
    public async Task TheBar_IsHidden_AndTheArrowsStillStep()
    {
        var cut = await RenderPairsAsync("a", "b", "c");
        Bar(cut).Should().Be("Show bar");

        Do(cut, () => Button(cut, "Hide bar").Click());

        cut.WaitForAssertion(() => cut.FindAll(".cmp-strip").Should().BeEmpty());
        Bar(cut).Should().Be("Hide bar");
        await KeyAsync(cut, "ArrowRight");
        cut.WaitForAssertion(() => Position(cut).Should().Be("Pair 2 of 3"));
        Stage(cut).Should().Be("P V1/b.png > P V2/b.png");

        Do(cut, () => Button(cut, "Show bar").Click());
        cut.WaitForAssertion(() => Tiles(cut).Should().Equal("a.png", "b.png", "c.png"));
        cut.Find(".cmp-tile.on em").TextContent.Should().Be("b.png");
        Settings.SavedComparerBars.Should().Equal(CompareBar.Hidden, CompareBar.Shown);
    }

    // shell.js opens and closes it, and only while it is there.
    [Fact]
    public async Task TheBar_HidesItself_AndIsTurnedOffAgain()
    {
        var cut = await RenderPairsAsync("a", "b");
        JSInterop.VerifyNotInvoke("dnShell.compareTray");

        Do(cut, () => Button(cut, "Auto-hide").Click());

        cut.WaitForAssertion(() => cut.FindAll(".cmp-tray > .cmp-strip .cmp-tile em").Select(e => e.TextContent).Should().Equal("a.png", "b.png"));
        cut.FindAll(".cmp-strip").Should().ContainSingle();
        cut.FindAll(".cmp-tray > .cmp-grip").Should().ContainSingle();
        Bar(cut).Should().Be("Auto-hide");
        JSInterop.VerifyInvoke("dnShell.compareTray", 1);
        JSInterop.VerifyNotInvoke("dnShell.uncompareTray");

        Do(cut, () => Button(cut, "Show bar").Click());

        cut.WaitForAssertion(() => cut.FindAll(".cmp-tray").Should().BeEmpty());
        Tiles(cut).Should().Equal("a.png", "b.png");
        JSInterop.VerifyInvoke("dnShell.uncompareTray", 1);
        Settings.SavedComparerBars.Should().Equal(CompareBar.AutoHide, CompareBar.Shown);
    }

    // Both only change what is in the bar: with the bar hidden the click would do nothing.
    [Theory]
    [InlineData("Pairs 2", new[] { "a.png", "b.png" })]
    [InlineData("All pictures", new[] { "a.png", "b.png", "a.png", "b.png" })]
    public async Task AClickOnWhatTheBarShows_BringsItBack(string button, string[] tiles)
    {
        var cut = await RenderPairsAsync("a", "b");
        Do(cut, () => Button(cut, "Hide bar").Click());
        cut.WaitForAssertion(() => cut.FindAll(".cmp-strip").Should().BeEmpty());

        Do(cut, () => Button(cut, button).Click());

        cut.WaitForAssertion(() => Tiles(cut).Should().Equal(tiles));
        Bar(cut).Should().Be("Show bar");
        Settings.SavedComparerBars.Should().Equal(CompareBar.Hidden, CompareBar.Shown);
    }

    // The one that hides itself slides up instead, and goes on hiding itself.
    [Theory]
    [InlineData("Pairs 2", 2)]
    [InlineData("All pictures", 4)]
    public async Task AClickOnWhatTheBarShows_OpensTheOneThatHidesItself(string button, int tiles)
    {
        var cut = await RenderPairsAsync("a", "b");
        Do(cut, () => Button(cut, "Auto-hide").Click());
        cut.WaitForAssertion(() => cut.FindAll(".cmp-tray").Should().ContainSingle());
        JSInterop.VerifyNotInvoke("dnShell.compareTrayOpen");

        Do(cut, () => Button(cut, button).Click());

        cut.WaitForAssertion(() => cut.FindAll(".cmp-tray .cmp-tile").Should().HaveCount(tiles));
        JSInterop.VerifyInvoke("dnShell.compareTrayOpen", 1);
        Bar(cut).Should().Be("Auto-hide");
        Settings.SavedComparerBars.Should().Equal(CompareBar.AutoHide);
    }

    [Theory]
    [InlineData(CompareBar.Shown, "click a picture in each row to compare the two.")]
    [InlineData(CompareBar.AutoHide, "choose the two pictures in the bar at the lower edge.")]
    [InlineData(CompareBar.Hidden, "choose the two pictures under \"Show bar\".")]
    public async Task TheBar_StaysAsItWasLeft_AndTheTextNamesTheWayToThePictures(CompareBar bar, string text)
    {
        Settings.Settings = Settings.Settings with { ComparerBar = bar };
        Shell.PickedFolder = Folder("Tests", "x", "y", "z");
        var cut = RenderPage();
        await cut.InvokeAsync(() => Button(cut, "Choose a folder…").ClickAsync(new MouseEventArgs()));

        cut.WaitForAssertion(() => cut.Find(".cmp-notes").TextContent.Should().Contain("No two names belong together: " + text));
        cut.FindAll(".cmp-content > .cmp-strip").Should().HaveCount(bar == CompareBar.Shown ? 1 : 0);
        cut.FindAll(".cmp-tray").Should().HaveCount(bar == CompareBar.AutoHide ? 1 : 0);
        Stage(cut).Should().Be("Tests/x.png > Tests/y.png");
    }

    // It narrows what the arrows go through: that must not happen unsaid.
    [Theory]
    [InlineData("Hide bar", 0)]
    [InlineData("Auto-hide", 1)]
    public async Task WithTheBarAway_ASearchIsStillSaid(string button, int tiles)
    {
        var cut = await RenderPairsAsync("cat_1", "cat_2", "dog_1");
        Do(cut, () => Button(cut, button).Click());

        await cut.InvokeAsync(() => Search.SetText("dog"));

        cut.WaitForAssertion(() => cut.Find(".cmp-content > .cmp-strip .search-note").TextContent.Should().Contain("1 of 3 pairs matches \"dog\""));
        cut.FindAll(".search-note").Should().ContainSingle();
        cut.FindAll(".cmp-tile").Should().HaveCount(tiles);
        await cut.InvokeAsync(Search.Clear);
        cut.WaitForAssertion(() => cut.FindAll(".cmp-content > .cmp-strip").Should().BeEmpty());
    }

    // ---------- the search ----------

    [Fact]
    public async Task TheSearch_NarrowsTheStrip_AndSaysSo()
    {
        var cut = await RenderPairsAsync("cat_1", "cat_2", "dog_1");

        await cut.InvokeAsync(() => Search.SetText("dog"));
        cut.WaitForAssertion(() => Tiles(cut).Should().Equal("dog_1.png"));
        cut.Find(".search-note").TextContent.Should().Contain("1 of 3 pairs matches \"dog\"");
        Position(cut).Should().Be("Not in this search");
        JSInterop.Invocations["dnShell.compareRow"].Should().HaveCount(2, "another list is another row: it starts at its beginning");
        cut.Find(".cmp-count").TextContent.Should().Be("3 pairs");
        Stage(cut).Should().Be("P V1/cat_1.png > P V2/cat_1.png");

        Do(cut, () => Button(cut, "All pictures").Click());
        cut.WaitForAssertion(() => cut.Find(".search-note").TextContent.Should().Contain("2 of 6 pictures match \"dog\""));

        await cut.InvokeAsync(Search.Clear);
        cut.WaitForAssertion(() => cut.FindAll(".search-note").Should().BeEmpty());
    }

    // ---------- SFW mode ----------

    [Fact]
    public async Task InSfwMode_HiddenDatasetsAndVersionsAreCountedAndNeverNamed()
    {
        Mode.Mode = ContentMode.Sfw;
        Version("P", 1, "a");
        Version("P", 2, "a");
        Version("P", 3, "a");
        Version("Secret", 1, "a");
        Fixture.Settings("P", """{ "VersionNsfwFlags": { "3": true } }""");
        Fixture.Settings("Secret", """{ "VersionNsfwFlags": { "1": true } }""");
        var cut = RenderPage();

        cut.Find(".cmp-side.before select").QuerySelectorAll("option").Select(o => o.TextContent).Should().Equal("Choose a dataset…", "P", "1 hidden by SFW mode");
        await cut.InvokeAsync(() => Session.ChooseDatasetAsync(ComparerSide.Before, "P"));

        cut.WaitForAssertion(() => cut.FindAll(".cmp-side.after select")[1].QuerySelectorAll("option").Select(o => o.TextContent)
            .Should().Equal("V2 · 1 picture", "V1 · 1 picture", "1 hidden by SFW mode"));
        cut.Markup.Should().NotContain("Secret");
    }

    [Fact]
    public async Task ASwitchToSfw_TakesTheHiddenPairAway_WithItsNames()
    {
        Version("P", 1, "a", "b");
        Version("P", 2, "a", "b");
        Fixture.Settings("P", """{ "VersionNsfwFlags": { "1": true, "2": true } }""");
        var cut = RenderPage();
        await cut.InvokeAsync(() => Session.ChooseDatasetAsync(ComparerSide.Before, "P"));
        Stage(cut).Should().Be("P V1/a.png > P V2/a.png");

        await cut.InvokeAsync(() => Mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() => cut.Find(".cmp-notes").TextContent.Should().Contain("2 pairs hidden by SFW mode"));
        cut.FindAll("img").Should().BeEmpty();
        cut.Find(".cmp-rest").TextContent.Trim().Should().Be("SFW mode hides all of these pictures.");
        cut.Markup.Should().NotContain("a.png").And.NotContain("P V1").And.NotContain(">P<");
        cut.Find(".cmp-side.before select").QuerySelector("option")!.TextContent.Should().Be("Hidden by SFW mode");
        cut.FindAll(".cmp-side select").Should().HaveCount(2);

        await cut.InvokeAsync(() => Mode.SetModeAsync(ContentMode.Nsfw));
        cut.WaitForAssertion(() => Stage(cut).Should().Be("P V1/a.png > P V2/a.png"));
    }

    [Fact]
    public async Task UncheckedPairs_AreBlurred_UntilTheUserShowsThem()
    {
        Mode.Mode = ContentMode.Sfw;
        Shell.PickedFolder = Folder("Tests", "x", "x_upscaled", "y", "y_upscaled", "z");
        var cut = RenderPage();
        await cut.InvokeAsync(() => Button(cut, "Choose a folder…").ClickAsync(new MouseEventArgs()));

        cut.WaitForAssertion(() => cut.Find(".cmp-notes").TextContent.Should().Contain("2 pairs and 1 picture are blurred: nobody has checked them for NSFW yet."));
        cut.FindAll(".cmp-tile .ga-blur").Should().HaveCount(4);
        Stage(cut);
        Do(cut, () => cut.Find(".cmp-show").Click());
        cut.WaitForAssertion(() => cut.FindAll(".cmp-blur").Should().BeEmpty());
        cut.Find(".cmp-notes").TextContent.Should().Contain("1 pair and 1 picture are blurred");

        Do(cut, () => Button(cut, "Show them").Click());
        cut.WaitForAssertion(() => cut.FindAll(".ga-blur, .cmp-notes p").Should().BeEmpty());
    }

    [Fact]
    public async Task WhileTheLibraryOpens_ThePageSaysWhyNothingIsThere()
    {
        Mode.Mode = ContentMode.Sfw;
        Database.Status = DatabaseStatus.Opening;
        Shell.PickedFolder = Folder("Tests", "x", "x_upscaled");
        var cut = RenderPage();
        await cut.InvokeAsync(() => Button(cut, "Choose a folder…").ClickAsync(new MouseEventArgs()));

        cut.WaitForAssertion(() => cut.Find(".cmp-rest").TextContent.Should().Contain("Studio's library is still opening."));
        cut.FindAll("img").Should().BeEmpty();

        Database.SetStatus(DatabaseStatus.Ready);
        cut.WaitForAssertion(() => cut.FindAll(".cmp-tile").Should().ContainSingle());
    }

    [Fact]
    public async Task Videos_AreCounted()
    {
        var folder = Folder("Tests", "x", "x_upscaled");
        File.WriteAllText(Path.Combine(folder, "clip.mp4"), "video");
        Shell.PickedFolder = folder;
        var cut = RenderPage();
        await cut.InvokeAsync(() => Button(cut, "Choose a folder…").ClickAsync(new MouseEventArgs()));

        cut.WaitForAssertion(() => cut.Find(".cmp-notes").TextContent.Should().Contain("1 video left out"));
    }

    // ---------- the page itself ----------

    [Fact]
    public async Task TheLayout_IsChosenInTheHeader_AndSaved()
    {
        var cut = await RenderPairsAsync("a");
        cut.Find(".cmp-head .on").TextContent.Should().Be("Slider");

        Do(cut, () => Button(cut, "Side by side").Click());

        cut.WaitForAssertion(() => cut.Find(".cmp-head .on").TextContent.Should().Be("Side by side"));
        cut.Find(".cmp-layer").GetAttribute("data-view").Should().Be("side");
        Settings.SavedComparerViews.Should().Equal(CompareLayout.SideBySide);
    }

    [Fact]
    public async Task BackInTheWindow_ANewUpscaleAppears()
    {
        var folder = Folder("Tests", "x", "x_upscaled", "y");
        Shell.PickedFolder = folder;
        var cut = RenderPage();
        await cut.InvokeAsync(() => Button(cut, "Choose a folder…").ClickAsync(new MouseEventArgs()));
        cut.WaitForAssertion(() => Tiles(cut).Should().HaveCount(1));

        ComparerBench.Picture(Path.Combine(folder, "y_upscaled.png"));
        await cut.InvokeAsync(() => Services.GetRequiredService<WindowFocus>().RaiseReturned());

        cut.WaitForAssertion(() => Tiles(cut).Should().Equal("x_upscaled.png", "y_upscaled.png"));
    }

    [Fact]
    public async Task LeavingThePage_LetsGoOfEverything_AndComingBackFindsItAsItWas()
    {
        var cut = await RenderPairsAsync("a", "b");
        await KeyAsync(cut, "ArrowRight");
        await cut.InvokeAsync(() => Search.SetText("a"));
        cut.WaitForAssertion(() => Tiles(cut).Should().HaveCount(1));

        await DisposeComponentsAsync();
        Mode.Listeners.Should().Be(0);
        Marks.Listeners.Should().Be(0);
        Database.ChangedSubscribers.Should().Be(0);
        Subscribers(Session, nameof(ComparerSession.Changed)).Should().Be(0);
        Subscribers(Services.GetRequiredService<IDatasetList>(), nameof(IDatasetList.Changed)).Should().Be(0);
        Subscribers(Services.GetRequiredService<WindowFocus>(), nameof(WindowFocus.Returned)).Should().Be(0);

        await Renderer.Dispatcher.InvokeAsync(Search.Clear);
        var again = RenderPage();
        again.WaitForAssertion(() => Position(again).Should().Be("Pair 2 of 2"));
        Tiles(again).Should().HaveCount(2);
    }

    private static int Subscribers(object publisher, string name) =>
        ((Delegate?)publisher.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(publisher))
        ?.GetInvocationList().Length ?? 0;
}
