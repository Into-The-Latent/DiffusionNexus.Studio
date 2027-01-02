using DiffusionNexus.Studio.Electron.Tests.Support;
using System.IO.Compression;
using AngleSharp.Dom;
using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Electron.Components.Layout;
using DiffusionNexus.Studio.Electron.Components.Pages.Datasets;
using DiffusionNexus.Studio.Electron.Components.Shared;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Sections;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Datasets;

/// <summary>What the dataset page's dialogs do: a new version, adding and replacing pictures, and the export.</summary>
public class DatasetDialogsTests : DatasetPagesContext
{
    private static readonly TimeSpan Patience = PatientWaits.Guard;

    private NavigationManager Navigation => Services.GetRequiredService<NavigationManager>();

    private string Uri => Navigation.ToBaseRelativePath(Navigation.Uri);

    // V1: one picture. V2 (NSFW): one. V3: a (ready, captioned), b (trash, captioned), c.
    private void Seed()
    {
        Fixture.Picture(@"Robot\V1\old.png");
        Fixture.Picture(@"Robot\V2\x.png");
        Fixture.Picture(@"Robot\V3\a.png");
        Fixture.Write(@"Robot\V3\a.txt", "caption a");
        Fixture.Picture(@"Robot\V3\b.png");
        Fixture.Write(@"Robot\V3\b.txt", "caption b");
        Fixture.Picture(@"Robot\V3\c.png");
        Fixture.Write(@"Robot\V3\.ratings.json", """{ "version": 1, "ratings": { "a.png": "Approved", "b.png": "Rejected" } }""");
        Fixture.Settings("Robot", """{ "VersionNsfwFlags": { "2": true } }""");
    }

    private IRenderedComponent<IComponent> RenderPage(string address = "datasets/Robot")
    {
        Navigation.NavigateTo(address);
        var cut = Render(b =>
        {
            b.OpenComponent<SectionOutlet>(0);
            b.AddAttribute(1, nameof(SectionOutlet.SectionName), MainLayout.HeaderSection);
            b.CloseComponent();
            b.OpenComponent<PageForAddress>(2);
            b.CloseComponent();
        });
        cut.WaitForAssertion(() => cut.FindAll(".ds-loading").Should().BeEmpty(), Patience);
        return cut;
    }

    private static IReadOnlyList<string?> Names(IRenderedComponent<IComponent> cut) =>
        [.. cut.FindAll(".sgrid-tile").Select(t => t.GetAttribute("aria-label"))];

    private static string Sum(IRenderedComponent<IComponent> cut) => cut.Find(".dlg-sum").TextContent;

    private static IElement Check(IRenderedComponent<IComponent> cut, string key) => cut.Find($".dlg input[data-opt='{key}']");

    private static void Go(IRenderedComponent<IComponent> cut) => Do(cut, () => cut.Find(".dlg-go").Click());

    private IReadOnlyList<DatasetItem> OnDisk(int version) => Fixture.Content("Robot", version).Items;

    private string Outside(string relative, string content = "x")
    {
        var path = Path.Combine(Fixture.Other, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    // ---------- a new version ----------

    private static void OpenNewVersion(IRenderedComponent<IComponent> cut)
    {
        Do(cut, () => cut.Find("button.ver").Click());
        Do(cut, () => cut.Find(".mi.new-version").Click());
        cut.WaitForAssertion(() => cut.Find(".dlg-sum").TextContent.Should().NotBeEmpty(), Patience);
    }

    [Fact]
    public void NewVersion_CopiesWhatWasChosen_AndOpensIt()
    {
        Seed();
        var cut = RenderPage();
        OpenNewVersion(cut);

        // At first: everything that is not trash.
        Sum(cut).Should().Be("2 pictures, 1 caption");
        cut.Find(".dlg-go").TextContent.Should().Be("Create V4");
        Do(cut, () => Check(cut, "trash").Change(true));
        Sum(cut).Should().Be("3 pictures, 2 captions");
        Do(cut, () => Check(cut, "unrated").Change(false));
        Do(cut, () => Check(cut, "captions").Change(false));
        Sum(cut).Should().Be("2 pictures");
        Go(cut);

        cut.WaitForAssertion(() => Uri.Should().Be("datasets/Robot?v=4&step=images"), Patience);
        cut.WaitForAssertion(() => Names(cut).Should().Equal("a.png", "b.png"), Patience);
        OnDisk(4).Select(i => (i.Caption, i.Rating)).Should().Equal(("", ImageRating.Ready), ("", ImageRating.Trash));
        cut.Find(".toast").TextContent.Should().Be("V4 created with 2 pictures. V3 stays as it is.");
        OnDisk(3).Should().HaveCount(3);
    }

    [Fact]
    public void NewVersion_FromAnotherOne_OrEmpty()
    {
        Seed();
        var cut = RenderPage();
        OpenNewVersion(cut);
        cut.FindAll(".nv-from option").Select(o => o.TextContent).Should().Equal("V3 (3 pictures)", "V2 (1 picture)", "V1 (1 picture)");

        Do(cut, () => cut.Find(".nv-from").Change("2"));
        cut.WaitForAssertion(() => Sum(cut).Should().Be("1 picture, 0 captions"), Patience);
        Do(cut, () => Check(cut, "unrated").Change(false));
        Sum(cut).Should().Be("Nothing to copy");
        cut.Find(".dlg-go").HasAttribute("disabled").Should().BeTrue();

        Do(cut, () => Check(cut, "empty").Change(true));
        Sum(cut).Should().Be("V4 starts empty");
        Go(cut);
        cut.WaitForAssertion(() => cut.Find(".ds-empty").TextContent.Should().Contain("This version is empty"), Patience);
        Fixture.Read("Robot").Versions.Single(v => v.Number == 4).IsNsfw.Should().BeFalse("an empty one is made from the open V3");
    }

    [Fact]
    public void NewVersion_InSfwMode_DoesNotOfferHiddenOnes()
    {
        Seed();
        Mode.Mode = ContentMode.Sfw;
        var cut = RenderPage();
        OpenNewVersion(cut);

        cut.FindAll(".nv-from option").Select(o => o.TextContent).Should().Equal("V3 (3 pictures)", "V1 (1 picture)");
        cut.Find(".dlg-go").TextContent.Should().Be("Create V4", "the hidden V2 keeps its number");
    }

    [Fact]
    public void NewVersion_ThatCannotBeMade_SaysWhy()
    {
        Seed();
        var cut = RenderPage();
        OpenNewVersion(cut);
        using (new FileStream(Fixture.PathOf("Robot", "V3", "c.png"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Go(cut);
            cut.WaitForAssertion(() => cut.Find(".dlg-error").TextContent.Should().Contain("could not be made"), Patience);
        }

        Fixture.Read("Robot").Versions.Should().HaveCount(3);
        cut.WaitForAssertion(() => cut.Find(".dlg-go").HasAttribute("disabled").Should().BeFalse("it can be tried again"), Patience);
    }

    // ---------- adding pictures ----------

    private static void Drop(IRenderedComponent<IComponent> cut, params string[] paths) =>
        cut.InvokeAsync(() => cut.FindComponents<DropArea>()[0].Instance.Dropped(paths, last: true)).GetAwaiter().GetResult();

    [Fact]
    public void Drop_WithoutAClash_AddsAtOnce()
    {
        Seed();
        var cut = RenderPage();

        Drop(cut, Outside("new.png"), Outside("new.txt", "fresh"), Outside("alone.txt"), Outside("notes.pdf"));

        cut.WaitForAssertion(() => Names(cut).Should().Equal("a.png", "b.png", "c.png", "new.png"), Patience);
        cut.Find(".toast").TextContent.Should().Be("1 added · 1 caption file without a picture left out · 1 other file left out");
        cut.FindAll(".dlg").Should().BeEmpty();
        OnDisk(3)[3].Caption.Should().Be("fresh");
    }

    [Fact]
    public void Drop_WithAClash_Compares()
    {
        Seed();
        var cut = RenderPage();

        Drop(cut, Outside("new.png"), Outside("A.jpg", "other"), Outside("b.png", "other"), Outside("c.txt", "words"));

        cut.WaitForAssertion(() => cut.FindAll(".clash").Should().HaveCount(2), Patience);
        cut.Find(".dlg-body").TextContent.Should().Contain("1 new picture").And.Contain("2 have a name");
        cut.FindAll(".clash .clash-name").Select(n => n.TextContent).Should().Equal("A.jpg", "b.png");
        cut.FindAll(".clash input[value='Rename']").Should().OnlyContain(i => i.HasAttribute("checked"));
        Do(cut, () => cut.FindAll(".clash")[0].QuerySelector("input[value='Override']")!.Change("Override"));
        Do(cut, () => cut.FindAll(".clash")[1].QuerySelector("input[value='Ignore']")!.Change("Ignore"));
        Sum(cut).Should().Be("2 to add, 1 to replace");
        Go(cut);

        cut.WaitForAssertion(() => Names(cut).Should().Equal("a.jpg", "b.png", "c.png", "new.png"), Patience);
        File.ReadAllText(Fixture.PathOf("Robot", "V3", "a.jpg")).Should().Be("other");
        OnDisk(3).Select(i => i.Caption).Should().Equal("caption a", "caption b", "words", "");
        cut.Find(".toast").TextContent.Should().Be("2 added · 1 replaced · 1 ignored");
        Fixture.Bin.Taken.Should().ContainSingle().Which.Should().EndWith("a.png");
    }

    [Fact]
    public void Clash_ForAll()
    {
        Seed();
        var cut = RenderPage();
        Drop(cut, Outside("a.png", "1"), Outside("b.png", "2"));
        cut.WaitForAssertion(() => cut.FindAll(".clash").Should().HaveCount(2), Patience);

        Do(cut, () => cut.FindAll(".clash-all button").Single(b => b.TextContent == "Ignore").Click());

        cut.FindAll(".clash input[value='Ignore']").Should().OnlyContain(i => i.HasAttribute("checked"));
        Sum(cut).Should().Be("Nothing to add");
        Do(cut, () => cut.Find(".dlg-cancel").Click());
        cut.FindAll(".dlg").Should().BeEmpty();
        Names(cut).Should().HaveCount(3);
    }

    [Fact]
    public void Clash_ACaptionAlone_ShowsBothTexts()
    {
        Seed();
        var cut = RenderPage();

        Drop(cut, Outside("a.txt", "new words"));

        cut.WaitForAssertion(() => cut.Find(".clash").TextContent.Should().Contain("caption a").And.Contain("new words"), Patience);
        cut.FindAll(".clash input").Should().HaveCount(2, "a caption cannot be kept beside the other one");
        Do(cut, () => cut.Find(".clash input[value='Override']").Change("Override"));
        Go(cut);
        cut.WaitForAssertion(() => OnDisk(3)[0].Caption.Should().Be("new words"), Patience);
    }

    [Fact]
    public void AddTile_AsksForFilesOrAFolder()
    {
        Seed();
        Outside(@"more\d.png");
        var cut = RenderPage();
        Do(cut, () => cut.Find(".ds-add").Click());
        cut.Find(".dlg-body").TextContent.Should().Contain("originals stay where they are");

        Shell.PickedFolder = Path.Combine(Fixture.Other, "more");
        Do(cut, () => cut.Find(".add-folder").Click());
        cut.WaitForAssertion(() => Names(cut).Should().Equal("a.png", "b.png", "c.png", "d.png"), Patience);

        Do(cut, () => cut.Find(".ds-add").Click());
        Shell.PickedFiles = [Outside("e.png")];
        Do(cut, () => cut.Find(".add-files").Click());
        cut.WaitForAssertion(() => Names(cut).Should().Contain("e.png"), Patience);
        cut.FindAll(".dlg").Should().BeEmpty();
    }

    [Fact]
    public void AnEmptyVersion_TakesADropToo()
    {
        Directory.CreateDirectory(Fixture.PathOf("Empty", "V1"));
        var cut = RenderPage("datasets/Empty");

        Drop(cut, Outside("first.png"));

        cut.WaitForAssertion(() => Names(cut).Should().Equal("first.png"), Patience);
    }

    [Fact]
    public void NothingUsable_IsSaid()
    {
        Seed();
        var cut = RenderPage();

        Drop(cut, Outside("notes.pdf"), Path.Combine(Fixture.Other, "gone.png"));

        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Be("Nothing to add · 1 other file left out · 1 could not be read"), Patience);
    }

    [Fact]
    public void AFileThatCannotBeAdded_IsNamed_AndStaysOnScreen()
    {
        Seed();
        var bad = Outside("bad.png");
        var cut = RenderPage();
        using (new FileStream(bad, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Drop(cut, bad, Outside("good.png"));
            cut.WaitForAssertion(() => cut.Find(".ds-problem").TextContent.Should().Contain("bad.png"), Patience);
        }

        cut.WaitForAssertion(() => Names(cut).Should().Contain("good.png"), Patience);
    }

    // Found in the real window: the notice of the new version and the one after it lay on top of each other.
    [Fact]
    public void OnlyOneNotice_ShowsAtATime()
    {
        Seed();
        var cut = RenderPage();
        OpenNewVersion(cut);
        Go(cut);
        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().StartWith("V4 created"), Patience);
        cut.WaitForAssertion(() => Names(cut).Should().Equal("a.png", "c.png"), Patience);

        Drop(cut, Outside("new.png"));

        // Looked at the moment the new one is there: the older one would go by itself a few seconds later.
        IReadOnlyList<string> notices = [];
        cut.WaitForState(() => (notices = [.. cut.FindAll(".toast").Select(t => t.TextContent)]).Contains("1 added"), Patience);
        notices.Should().Equal("1 added");
    }

    // ---------- replacing ----------

    [Fact]
    public void Replace_KeepsCaptionAndRating()
    {
        Seed();
        Shell.PickedFiles = [Outside("better.jpg", "better")];
        var cut = RenderPage();

        Do(cut, () => cut.FindAll(".sgrid-tile")[0].QuerySelector(".ds-tile-more")!.Click(new MouseEventArgs()));
        Do(cut, () => cut.FindAll("[role=menuitem]").Single(i => i.TextContent == "Replace picture…").Click());

        cut.WaitForAssertion(() => Names(cut).Should().Equal("a.jpg", "b.png", "c.png"), Patience);
        OnDisk(3)[0].Should().Match<DatasetItem>(i => i.Caption == "caption a" && i.Rating == ImageRating.Ready);
        cut.Find(".toast").TextContent.Should().Be("a.png replaced. The old picture is in the Recycle Bin.");
    }

    [Fact]
    public void Replace_Refused_SaysWhy()
    {
        Seed();
        Fixture.Bin.Refused.Add("a.png");
        Shell.PickedFiles = [Outside("better.png", "better")];
        var cut = RenderPage();

        Do(cut, () => cut.FindAll(".sgrid-tile")[0].QuerySelector(".ds-tile-more")!.Click(new MouseEventArgs()));
        Do(cut, () => cut.FindAll("[role=menuitem]").Single(i => i.TextContent == "Replace picture…").Click());

        cut.WaitForAssertion(() => cut.Find(".ds-problem").TextContent.Should().Contain("not replaced"), Patience);
    }

    // ---------- export ----------

    private IRenderedComponent<IComponent> OpenExport(string sum = "2 pictures, 1 caption")
    {
        Seed();
        var cut = RenderPage("datasets/Robot?step=train");
        Do(cut, () => cut.Find(".train-export").Click());
        Sum(cut).Should().Be(sum);
        return cut;
    }

    [Fact]
    public void Export_IntoAFolder()
    {
        var cut = OpenExport();
        Shell.PickedFolder = Fixture.Other;

        Go(cut);

        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().BeEmpty(), Patience);
        var folder = Path.Combine(Fixture.Other, "Robot_V3");
        Directory.EnumerateFiles(folder).Select(Path.GetFileName).Should().BeEquivalentTo("a.png", "a.txt", "c.png");
        Shell.OpenedFolders.Should().Equal(folder);
        cut.Find(".toast").TextContent.Should().Be("2 pictures exported.");
    }

    [Fact]
    public void Export_IntoAZip_WithTheChosenRatings()
    {
        var cut = OpenExport();
        Do(cut, () => Check(cut, "zip").Change(true));
        Do(cut, () => Check(cut, "trash").Change(true));
        Sum(cut).Should().Be("3 pictures, 2 captions");
        Shell.PickedSaveFile = Path.Combine(Fixture.Other, "set.zip");

        Go(cut);

        cut.WaitForAssertion(() => Shell.ShownItems.Should().Equal(Shell.PickedSaveFile), Patience);
        Shell.ProposedFileNames.Single().Should().Match("Robot_V3-????-??-??.zip");
        using var zip = ZipFile.OpenRead(Shell.PickedSaveFile!);
        zip.Entries.Should().HaveCount(5);
    }

    // Trainers leave them out without a word (#142), so they arrive as PNG files, and the dialog says so.
    [Fact]
    public void Export_SaysWhichPicturesBecomePngFiles()
    {
        Fixture.Picture(@"Robot\V3\d.bmp");
        var cut = OpenExport("3 pictures, 1 caption");
        cut.Find(".ex-png").TextContent.Should().Be("1 BMP or GIF picture becomes a PNG file, because trainers do not read it.");

        Do(cut, () => Check(cut, "unrated").Change(false));
        cut.FindAll(".ex-png").Should().BeEmpty();
    }

    [Fact]
    public void Export_SaysThatAGifArrivesAsItsFirstPicture()
    {
        Fixture.Picture(@"Robot\V3\d.bmp");
        Fixture.Picture(@"Robot\V3\e.gif");

        OpenExport("4 pictures, 1 caption").Find(".ex-png").TextContent.Should()
            .Be("2 BMP or GIF pictures become PNG files, because trainers do not read them. Of a GIF that is its first picture.");
    }

    [Fact]
    public void Export_CancelledAtTheFolder_LeavesTheDialogOpen()
    {
        var cut = OpenExport();

        Go(cut);

        cut.FindAll(".dlg").Should().ContainSingle();
        Shell.FolderPickCalls.Should().Be(1);
    }

    [Fact]
    public void Export_IntoAiToolkit_AsksForItOnce()
    {
        var toolkit = Directory.CreateDirectory(Path.Combine(Fixture.Other, "toolkit", "datasets")).Parent!.FullName;
        var cut = OpenExport();
        Do(cut, () => Check(cut, "toolkit").Change(true));
        cut.Find(".dlg-go").HasAttribute("disabled").Should().BeTrue("it does not know an AI-Toolkit yet");

        // Not an AI-Toolkit: said, and not remembered.
        Shell.PickedFolder = Fixture.Root;
        Do(cut, () => cut.Find(".ex-choose").Click());
        cut.WaitForAssertion(() => cut.Find(".dlg-error").TextContent.Should().Contain("AI-Toolkit"), Patience);
        Settings.Settings.AiToolkitFolder.Should().BeNull();

        Shell.PickedFolder = toolkit;
        Do(cut, () => cut.Find(".ex-choose").Click());
        cut.WaitForAssertion(() => Settings.Settings.AiToolkitFolder.Should().Be(toolkit), Patience);
        cut.Find(".ex-name").GetAttribute("value").Should().Be("Robot");
        Go(cut);

        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().BeEmpty(), Patience);
        Directory.EnumerateFiles(Path.Combine(toolkit, "datasets", "Robot")).Should().HaveCount(3);
    }

    [Fact]
    public void Export_IntoAiToolkit_AFolderWithFiles_IsAskedAbout()
    {
        var target = Path.Combine(Fixture.Other, "toolkit", "datasets", "Robot");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "other.png"), "x");
        Settings.Settings = Settings.Settings with { AiToolkitFolder = Path.Combine(Fixture.Other, "toolkit") };
        var cut = OpenExport();
        Do(cut, () => Check(cut, "toolkit").Change(true));
        cut.Find(".ex-there").TextContent.Should().Contain("has 1 file");

        Do(cut, () => cut.Find(".ex-name").Input(@"..\x"));
        cut.Find(".dlg-go").HasAttribute("disabled").Should().BeTrue();
        Do(cut, () => cut.Find(".ex-name").Input("Robot"));
        Do(cut, () => Check(cut, "empty-first").Change(true));
        Go(cut);

        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().BeEmpty(), Patience);
        Directory.EnumerateFiles(target).Select(Path.GetFileName).Should().BeEquivalentTo("a.png", "a.txt", "c.png");
        Fixture.Bin.Taken.Should().Equal(target);
    }

    [Fact]
    public void Export_ThatFails_SaysWhy()
    {
        var cut = OpenExport();
        Shell.PickedFolder = Fixture.Other;
        File.Delete(Fixture.PathOf("Robot", "V3", "c.png"));

        Go(cut);

        cut.WaitForAssertion(() => cut.Find(".dlg-error").TextContent.Should().Contain("The export failed"), Patience);
        Directory.Exists(Path.Combine(Fixture.Other, "Robot_V3")).Should().BeFalse();
    }

    // Who trains with another program has nobody who adds it (#201).
    [Fact]
    public void Export_SaysHowManyCaptionsLackTheTriggerWord()
    {
        Directory.CreateDirectory(Fixture.PathOf("Robot", "V3"));
        CheckFile.Change(Fixture.PathOf("Robot", "V3"), r => r with { Settings = r.Settings with { Trigger = "zzz" } });
        var cut = OpenExport();

        cut.Find(".ex-trigger").TextContent.Should().Be("1 caption does not hold the trigger word “zzz”. AI-Toolkit puts it in front by itself when it is the trigger word of the job, unless it is a part of a longer word there. Another program may not.");
    }

    [Fact]
    public void Export_IsSilentAboutAWordNobodyNamed() => OpenExport().FindAll(".ex-trigger").Should().BeEmpty();
}
