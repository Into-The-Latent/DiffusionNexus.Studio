using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Electron.Components.Pages.Datasets;
using DiffusionNexus.Studio.Electron.Services;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Datasets;

/// <summary>The overview: the datasets of the folder in their groups, and everything that can be done with a whole one.</summary>
public class DatasetsPageTests : DatasetPagesContext
{
    private PageSearch Search => Services.GetRequiredService<PageSearch>();

    private string Uri => Services.GetRequiredService<NavigationManager>().Uri;

    // Robot: Style, three versions, the middle one NSFW. Cat: Character. Loose: no category. Secret: NSFW only.
    private void Seed()
    {
        Fixture.Picture(@"Robot\V1\1.png");
        Fixture.Write(@"Robot\V1\1.txt", "words");
        Fixture.Picture(@"Robot\V2\1.png");
        Fixture.Picture(@"Robot\V2\2.png");
        Fixture.Picture(@"Robot\V3\1.png");
        Fixture.Write(@"Robot\V3\clip.mp4");
        Fixture.Write(@"Robot\V3\TrainingRuns\first\x.txt");
        Fixture.Settings("Robot", """
            { "CategoryOrder": 1, "Type": 0, "VersionDescriptions": { "1": "for Flux", "2": "spicy", "3": "newest" }, "VersionNsfwFlags": { "2": true } }
            """);
        Fixture.Picture(@"Cat\V1\1.png");
        Fixture.Settings("Cat", """{ "CategoryOrder": 0, "Type": 1 }""");
        Fixture.Picture(@"Loose\V1\1.png");
        Fixture.Settings("Loose", """{ "CategoryOrder": 9 }""");
        Fixture.Picture(@"Secret\V1\1.png");
        Fixture.Settings("Secret", """{ "CategoryOrder": 0, "VersionNsfwFlags": { "1": true } }""");
    }

    private IRenderedComponent<IComponent> RenderPage()
    {
        var cut = RenderWithHeader<DatasetsPage>();
        cut.WaitForAssertion(() => cut.FindAll(".ds-loading").Should().BeEmpty(), TimeSpan.FromSeconds(10));
        return cut;
    }

    private static IReadOnlyList<string> Names(IRenderedComponent<IComponent> cut) =>
        [.. cut.FindAll(".ds-card .ds-name").Select(n => n.TextContent)];

    private static AngleSharp.Dom.IElement Card(IRenderedComponent<IComponent> cut, string name) =>
        cut.FindAll(".ds-card").First(c => c.QuerySelector(".ds-name")!.TextContent == name);

    private static string Text(AngleSharp.Dom.IElement element, string selector) =>
        string.Join("|", element.QuerySelectorAll(selector).Select(e => e.TextContent.Trim()));

    // ---------- what it shows ----------

    [Fact]
    public void Groups_InTheOrderOfTheCategories_AndTheRestLast()
    {
        Seed();
        var cut = RenderPage();

        cut.FindAll(".ds-group").Select(g => g.TextContent.Trim()).Should().Equal("Character 2 datasets", "Style 1 dataset", "Uncategorized 1 dataset");
        Names(cut).Should().Equal("Cat", "Secret", "Robot", "Loose");
    }

    [Fact]
    public void ACard_InNsfwMode_CountsEveryVersion()
    {
        Seed();
        var card = Card(RenderPage(), "Robot");

        Text(card, ".ds-badge").Should().Be("3 versions|1 training run");
        Text(card, ".ds-desc").Should().Be("newest");
        Text(card, ".ds-meta").Should().Be("4 pictures · 1 video · 1 caption");
        card.QuerySelector("a")!.GetAttribute("href").Should().Be("datasets/Robot");
    }

    // Counts must agree: the numbers are those of the versions that show, and the hidden one is named.
    [Fact]
    public void ACard_InSfwMode_CountsWhatShows_AndNamesTheRest()
    {
        Seed();
        Mode.Mode = ContentMode.Sfw;
        var cut = RenderPage();

        Names(cut).Should().Equal("Cat", "Robot", "Loose");
        cut.Find(".hidden-note").TextContent.Should().Be("1 dataset hidden by SFW mode");
        Text(Card(cut, "Robot"), ".ds-badge").Should().Be("2 versions|1 training run");
        Text(Card(cut, "Robot"), ".ds-meta").Should().Be("2 pictures · 1 video · 1 caption · 1 version hidden");
        cut.Markup.Should().NotContain("Secret").And.NotContain("spicy");
    }

    [Fact]
    public void TheModeSwitch_ChangesThePageAtOnce()
    {
        Seed();
        var cut = RenderPage();

        cut.InvokeAsync(() => Mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() => Names(cut).Should().NotContain("Secret"));
    }

    [Fact]
    public async Task Flattened_EveryVersionHasItsCard_AndTheSwitchIsRemembered()
    {
        Seed();
        var cut = RenderPage();

        Do(cut, () => cut.Find(".ds-flatten input").Change(true));

        cut.WaitForAssertion(() => Names(cut).Should().Equal("Cat", "Secret", "Robot", "Robot", "Robot", "Loose"));
        var versions = cut.FindAll(".ds-card").Where(c => c.QuerySelector(".ds-name")!.TextContent == "Robot").ToList();
        versions.Select(c => Text(c, ".ds-badge")).Should().Equal("V1", "V2", "V3|1 training run");
        versions.Select(c => Text(c, ".ds-desc")).Should().Equal("for Flux", "spicy", "newest");
        versions[1].QuerySelector("a")!.GetAttribute("href").Should().Be("datasets/Robot?v=2&step=images");
        Settings.Settings.DatasetsFlattened.Should().BeTrue();
        cut.FindAll(".ds-group").Select(g => g.TextContent.Trim()).Should().Contain("Style 1 dataset", "versions are no datasets");

        await DisposeComponentsAsync();
        Names(RenderPage()).Should().HaveCount(6, "it opens as it was left");
    }

    [Fact]
    public void TheTypeFilter_SaysWhatItHides()
    {
        Seed();
        var cut = RenderPage();

        Do(cut, () => cut.Find("select.ds-type").Change("Video"));

        Names(cut).Should().Equal("Cat");
        cut.Find(".ds-filtered").TextContent.Should().Be("3 datasets of another type hidden · Show all");
        Do(cut, () => cut.Find(".ds-filtered button").Click());
        Names(cut).Should().HaveCount(4);
        cut.FindAll(".ds-filtered").Should().BeEmpty();
    }

    [Fact]
    public void TheSearchBox_NarrowsThePage()
    {
        Seed();
        var cut = RenderPage();
        Search.Narrows.Should().Be(SearchKind.Datasets);

        cut.InvokeAsync(() => Search.SetText("FLUX"));
        cut.WaitForAssertion(() => Names(cut).Should().Equal("Robot"));
        cut.Find(".search-note").TextContent.Should().Be("1 of 4 datasets matches \"FLUX\" · Clear search");

        cut.InvokeAsync(() => Search.SetText("xyz"));
        cut.WaitForAssertion(() => cut.Find(".search-note").TextContent.Should().StartWith("None of the 4 datasets matches"));
    }

    // The number in the note is the search list's; what the type filter holds back of it is said too.
    [Fact]
    public void SearchAndType_Together_StillAddUp()
    {
        Seed();
        var cut = RenderPage();
        Do(cut, () => cut.Find("select.ds-type").Change("Video"));

        cut.InvokeAsync(() => Search.SetText("o"));

        cut.WaitForAssertion(() => cut.Find(".search-note").TextContent.Should().Be("2 of 4 datasets match \"o\" · 2 of another type hidden · Show all · Clear search"));
        Names(cut).Should().BeEmpty();
    }

    [Fact]
    public void ASettingsFileThatCannotBeUsed_IsSaidOnTheCard()
    {
        Fixture.Picture(@"Odd\V1\1.png");
        Fixture.Settings("Odd", "{ broken");

        Text(Card(RenderPage(), "Odd"), ".ds-error").Should().Contain("damaged");
    }

    // Review Focus 2.
    [Fact]
    public void ANameWithSpecialCharacters_LinksToItsPage()
    {
        Fixture.Picture(@"100% #1 & more\V1\1.png");

        Card(RenderPage(), "100% #1 & more").QuerySelector("a")!.GetAttribute("href").Should().Be("datasets/100%25%20%231%20%26%20more");
    }

    [Fact]
    public void ThePrerender_ReadsNothing()
    {
        Seed();
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));

        var cut = RenderWithHeader<DatasetsPage>();

        cut.FindAll(".ds-loading").Should().ContainSingle();
        Settings.LoadCalls.Should().Be(0);
    }

    // ---------- looking again ----------

    [Fact]
    public void BackInTheWindow_ItShowsWhatIsThereNow()
    {
        Seed();
        var cut = RenderPage();
        Do(cut, () => cut.Find("select.ds-type").Change("Image"));
        Fixture.Picture(@"Fresh\V1\1.png");
        Fixture.Settings("Fresh", """{ "Type": 0 }""");

        Services.GetRequiredService<WindowFocus>().RaiseReturned();

        cut.WaitForAssertion(() => Names(cut).Should().Equal("Robot", "Fresh"), TimeSpan.FromSeconds(10));
    }

    // ---------- the folder ----------

    [Fact]
    public void WithoutAFolder_ItAsksForOne()
    {
        Settings.Settings = new(Core.Settings.UpdateChannel.Stable);
        Seed();
        var cut = RenderPage();
        cut.Find(".ds-surface").TextContent.Should().Contain("Choose the folder");
        cut.FindAll(".ds-new").Should().BeEmpty();

        Shell.PickedFolder = Fixture.Root;
        Do(cut, () => cut.Find(".ds-choose").Click());

        cut.WaitForAssertion(() => Names(cut).Should().HaveCount(4), TimeSpan.FromSeconds(10));
        Settings.Settings.Imported.DatasetStoragePath.Should().Be(Fixture.Root);
    }

    // Review Focus 5.
    [Fact]
    public void AFolderThatIsNotThere_IsNamed_AndCanComeBack()
    {
        Directory.Delete(Fixture.Root, recursive: true);
        var cut = RenderPage();
        cut.Find(".ds-surface").TextContent.Should().Contain(Fixture.Root);

        Seed();
        Do(cut, () => cut.Find(".ds-again").Click());

        cut.WaitForAssertion(() => Names(cut).Should().HaveCount(4), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void AnEmptyFolder_OffersTheFirstDataset()
    {
        var cut = RenderPage();

        cut.Find(".ds-surface").TextContent.Should().Contain("No datasets yet");
        cut.FindAll(".ds-new").Should().NotBeEmpty();
    }

    // ---------- a new dataset ----------

    [Fact]
    public void NewDataset_IsMadeAndOpened()
    {
        Seed();
        var cut = RenderPage();
        Do(cut, () => cut.Find(".ds-new").Click());
        cut.Find(".dlg-go").HasAttribute("disabled").Should().BeTrue("it has no name yet");

        Do(cut, () => cut.Find(".dlg input[type=text]").Input("ROBOT"));
        cut.Find(".dlg-error").TextContent.Should().Contain("already");
        cut.Find(".dlg-go").HasAttribute("disabled").Should().BeTrue();

        Do(cut, () => cut.Find(".dlg input[type=text]").Input("  My #1 set "));
        Do(cut, () => cut.Find(".dlg select.nd-category").Change("2"));
        Do(cut, () => cut.Find(".dlg select.nd-type").Change("Video"));
        Do(cut, () => cut.Find(".dlg input[type=checkbox]").Change(true));
        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => Uri.Should().EndWith("datasets/My%20%231%20set"), TimeSpan.FromSeconds(10));
        var made = Fixture.Read("My #1 set");
        (made.Category, made.Type, made.IsNsfw, made.Versions.Count).Should().Be((2, Core.Datasets.DatasetType.Video, true, 1));
    }

    [Fact]
    public void NewDataset_ThatCannotBeMade_SaysWhyAndStaysOpen()
    {
        Seed();
        var cut = RenderPage();
        Do(cut, () => cut.Find(".ds-new").Click());
        Do(cut, () => cut.Find(".dlg input[type=text]").Input("Late"));
        Directory.CreateDirectory(Fixture.PathOf("Late"));

        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => cut.Find(".dlg-error").TextContent.Should().Contain("already"), TimeSpan.FromSeconds(10));
        Uri.Should().NotContain("Late");
    }

    // ---------- the card's menu ----------

    private static void OpenMenu(IRenderedComponent<IComponent> cut, string name, string entry)
    {
        Do(cut, () => Card(cut, name).QuerySelector(".ds-more")!.Click(new MouseEventArgs()));
        Do(cut, () => cut.FindAll("[role=menuitem]").Single(i => i.TextContent.Trim() == entry).Click());
    }

    [Fact]
    public void Menu_OpensTheFolder()
    {
        Seed();
        OpenMenu(RenderPage(), "Robot", "Open folder");

        Shell.OpenedFolders.Should().Equal(Fixture.PathOf("Robot"));
    }

    [Fact]
    public void Delete_TheChosenVersions()
    {
        Seed();
        var cut = RenderPage();
        OpenMenu(cut, "Robot", "Delete…");
        cut.FindAll(".dv-version").Should().HaveCount(3);
        cut.Find(".dlg-sum").TextContent.Should().Be("The whole dataset goes");

        // Newest first: V3, V2, V1.
        Do(cut, () => cut.FindAll(".dv-version input")[0].Change(false));
        cut.Find(".dlg-sum").TextContent.Should().Be("2 versions of 3");
        cut.Find(".dlg-go").TextContent.Should().Be("Move to the Recycle Bin");
        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().BeEmpty(), TimeSpan.FromSeconds(10));
        Fixture.Read("Robot").Versions.Select(v => v.Number).Should().Equal(3);
        cut.Find(".toast").TextContent.Should().Be("V1 and V2 of Robot moved to the Recycle Bin.");
        cut.WaitForAssertion(() => Text(Card(cut, "Robot"), ".ds-meta").Should().Be("1 picture · 1 video · 0 captions"));
    }

    [Fact]
    public void Delete_InSfwMode_LeavesHiddenVersionsAlone_AndSaysSo()
    {
        Seed();
        Mode.Mode = ContentMode.Sfw;
        var cut = RenderPage();
        OpenMenu(cut, "Robot", "Delete…");

        cut.FindAll(".dv-version").Should().HaveCount(2);
        cut.Find(".dv-hidden").TextContent.Should().Be("1 version is hidden by SFW mode and stays.");
        cut.Find(".dlg-sum").TextContent.Should().Be("2 versions of 3");
        cut.Markup.Should().NotContain("spicy");
        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().BeEmpty(), TimeSpan.FromSeconds(10));
        Fixture.Read("Robot").Versions.Select(v => v.Number).Should().Equal(2);
    }

    [Fact]
    public void Delete_Refused_OffersForGood_AsAQuestionOfItsOwn()
    {
        Seed();
        Fixture.Bin.Refused.Add("Cat");
        var cut = RenderPage();
        OpenMenu(cut, "Cat", "Delete…");

        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => cut.Find(".dlg-go").TextContent.Should().Be("Delete for good"), TimeSpan.FromSeconds(10));
        cut.Find(".dlg").TextContent.Should().Contain("Nothing was deleted").And.Contain("cannot be undone");
        Directory.Exists(Fixture.PathOf("Cat")).Should().BeTrue();

        Do(cut, () => cut.Find(".dlg-go").Click());
        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().BeEmpty(), TimeSpan.FromSeconds(10));
        Directory.Exists(Fixture.PathOf("Cat")).Should().BeFalse();
        cut.Find(".toast").TextContent.Should().Be("Cat deleted for good.");
    }

    // What can be taken back and what cannot must not be mixed up.
    [Fact]
    public void Delete_PartlyForGood_SaysWhichIsWhich()
    {
        Seed();
        Fixture.Bin.Refused.Add("V2");
        var cut = RenderPage();
        OpenMenu(cut, "Robot", "Delete…");
        Do(cut, () => cut.FindAll(".dv-version input")[0].Change(false));
        Do(cut, () => cut.Find(".dlg-go").Click());
        cut.WaitForAssertion(() => cut.Find(".dlg-go").TextContent.Should().Be("Delete for good"), TimeSpan.FromSeconds(10));
        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().BeEmpty(), TimeSpan.FromSeconds(10));
        cut.Find(".toast").TextContent.Should().Be("V1 of Robot moved to the Recycle Bin, V2 deleted for good.");
    }

    // ---------- review round 2 ----------

    [Fact]
    public void Delete_WhatSfwModeHidesMeanwhile_LeavesTheDialogAndStays()
    {
        Seed();
        var cut = RenderPage();
        OpenMenu(cut, "Robot", "Delete…");
        var hidden = Fixture.Read("Robot").Versions.Single(v => v.IsNsfw).Number;

        Do(cut, () => Mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() => cut.FindAll(".dv-version").Should().HaveCount(2), TimeSpan.FromSeconds(10));
        cut.Find(".dlg-sum").TextContent.Should().Be("2 versions of 3");
        cut.Markup.Should().NotContain("spicy");
        Do(cut, () => cut.Find(".dlg-go").Click());
        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().BeEmpty(), TimeSpan.FromSeconds(10));
        Fixture.Read("Robot").Versions.Select(v => v.Number).Should().Equal(hidden);
    }

    [Fact]
    public void Delete_AllThatShow_WhileANewVersionArrives_DoesNotClaimTheDataset()
    {
        Seed();
        var cut = RenderPage();
        OpenMenu(cut, "Robot", "Delete…");
        Fixture.Picture(@"Robot\V9\new.png");

        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Be("V1, V2 and V3 of Robot moved to the Recycle Bin."), TimeSpan.FromSeconds(10));
        Fixture.Read("Robot").Versions.Select(v => v.Number).Should().Equal(9);
    }

    // The numbers of the cards are those of what shows: what is missing from them is said.
    [Fact]
    public void Flattened_InSfwMode_SaysThatVersionsAreHidden()
    {
        Seed();
        Mode.Mode = ContentMode.Sfw;
        Settings.Settings = Settings.Settings with { DatasetsFlattened = true };

        RenderPage().Find(".hidden-note").TextContent.Should().Be("1 dataset and 1 version hidden by SFW mode");
    }

    // ---------- review round 3 ----------

    [Fact]
    public void DeleteForGood_WithALeftover_SaysWhereItIs()
    {
        Fixture.Picture(@"Cat\V1\1.png");
        Fixture.Undeletable("Cat", "V1");
        Fixture.Bin.Refused.Add("Cat");
        var cut = RenderPage();
        OpenMenu(cut, "Cat", "Delete…");
        Do(cut, () => cut.Find(".dlg-go").Click());
        cut.WaitForAssertion(() => cut.Find(".dlg-go").TextContent.Should().Be("Delete for good"), TimeSpan.FromSeconds(10));
        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => cut.Find(".ds-problem").TextContent.Should().Contain(".deleting-"), TimeSpan.FromSeconds(10));
        cut.Find(".toast").TextContent.Should().Be("Cat deleted for good.");
    }

    // Nothing of it shows, so there is nothing to choose from.
    [Fact]
    public void ADatasetThatCannotBeRead_HasNoDelete()
    {
        ListInstead = new OneUnreadable(Fixture.Root);
        var cut = RenderPage();

        Do(cut, () => cut.Find(".ds-more").Click(new MouseEventArgs()));

        cut.FindAll("[role=menuitem]").Select(i => i.TextContent.Trim()).Should().Equal("Open folder");
    }

    private sealed class OneUnreadable(string root) : Electron.Services.Datasets.IDatasetList
    {
        public Electron.Services.Datasets.DatasetListState Current { get; } = new(root, true,
            [new Dataset("Robot", Path.Combine(root, "Robot"), null, null, "This dataset cannot be read: Access is denied.", [])], [], null);

        public event Action? Changed { add { } remove { } }

        public Task<Electron.Services.Datasets.DatasetListState> RefreshAsync(CancellationToken ct = default) => Task.FromResult(Current);
    }

    [Fact]
    public void Delete_OneFlattenedCard_ChoosesThatVersion()
    {
        Seed();
        Settings.Settings = Settings.Settings with { DatasetsFlattened = true };
        var cut = RenderPage();
        Do(cut, () => cut.FindAll(".ds-card").Where(c => c.QuerySelector(".ds-name")!.TextContent == "Robot").ElementAt(1)
            .QuerySelector(".ds-more")!.Click(new MouseEventArgs()));
        Do(cut, () => cut.FindAll("[role=menuitem]").Single(i => i.TextContent.Trim() == "Delete…").Click());

        cut.FindAll(".dv-version input").Select(i => i.HasAttribute("checked")).Should().Equal(false, true, false);
    }
}
