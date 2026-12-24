using System.Runtime.Versioning;
using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Electron.Components.Pages.Gallery;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Gallery;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Gallery;

/// <summary>Adding gallery files to a dataset (#80): the dialog alone, on real gallery and dataset folders in the temp folder.</summary>
[SupportedOSPlatform("windows")]
public sealed class AddToDatasetDialogTests : BunitContext
{
    private readonly GalleryFixture _gallery = new();
    private readonly DatasetFixture _sets = new();
    private readonly FakeStudioSettingsStore _settings = new();
    private readonly FakeContentModeService _mode = new() { Mode = ContentMode.Nsfw };
    private readonly FakeGalleryMarks _marks = new();
    private readonly FakeStudioDatabase _database = new();

    private HeldList _datasets = null!;

    /// <summary>What the dialog said at its end, one entry for each time.</summary>
    private readonly List<GalleryAdded?> _done = [];

    public AddToDatasetDialogTests()
    {
        _settings.Settings = new StudioSettings(UpdateChannel.Stable, Imported: _sets.StudioSettings().Imported with
        {
            GalleryFolders = [new FolderSetting(_gallery.Root, true)]
        });

        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IStudioSettingsStore>(_settings);
        Services.AddSingleton<IContentModeService>(_mode);
        Services.AddSingleton<IGalleryMarks>(_marks);
        Services.AddSingleton<IGalleryTagIndex, GalleryTagIndex>();
        Services.AddSingleton<Electron.Services.Gallery.Tagging.IStillLook>(new FakeStillLook());
        Services.AddSingleton<IStudioDatabase>(_database);
        Services.AddSingleton<IRecycleBin>(_sets.Bin);
        Services.AddSingleton<IGalleryList>(new GalleryList(_settings, new GalleryFolderChanges(), _sets.Bin, _marks));
        Services.AddSingleton(new DatasetMediaKeys());
        Services.AddSingleton(new DatasetPreviews(_gallery.Previews));
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<GallerySession>();
        Services.AddSingleton<DatasetReader>();
        Services.AddSingleton<DatasetEditor>();
        Services.AddSingleton(sp => new DatasetImport(sp.GetRequiredService<DatasetEditor>(), Path.Combine(_sets.Other, "import")));
        Services.AddSingleton<IDatasetList>(sp => _datasets = new HeldList(ActivatorUtilities.CreateInstance<DatasetList>(sp)));
        Services.AddSingleton<Electron.Services.IDesktopShell>(new FakeDesktopShell());
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (_junction is not null) Directory.Delete(_junction);
        _gallery.Dispose();
        _sets.Dispose();
    }

    private GallerySession Session => Services.GetRequiredService<GallerySession>();

    private string NavigatedTo => Services.GetRequiredService<NavigationManager>().ToBaseRelativePath(Services.GetRequiredService<NavigationManager>().Uri);

    // Robot: V1 safe with one picture, V2 NSFW with two pictures and a video. Night: NSFW only. Tree: one safe version, empty.
    private void Seed()
    {
        _sets.Picture(@"Robot\V1\old.png");
        _sets.Picture(@"Robot\V2\x.png");
        _sets.Picture(@"Robot\V2\y.png");
        _sets.Write(@"Robot\V2\z.mp4");
        _sets.Settings("Robot", """{ "VersionNsfwFlags": { "2": true } }""");
        _sets.Picture(@"Night\V1\n.png");
        _sets.Settings("Night", """{ "VersionNsfwFlags": { "1": true } }""");
        Directory.CreateDirectory(_sets.PathOf("Tree", "V1"));
    }

    /// <summary>The files are in the gallery, those named "night…" rated explicit; the dialog is about all of them.</summary>
    private async Task<IRenderedComponent<AddToDatasetDialog>> OpenAsync(params string[] files)
    {
        foreach (var file in files)
        {
            var path = file.EndsWith(".mp4", StringComparison.Ordinal) ? _gallery.Video(file) : _gallery.Picture(file);
            if (Path.GetFileName(file).StartsWith("night", StringComparison.Ordinal)) _marks.Mark(path, true);
        }

        return await OpenOnWhatIsThereAsync();
    }

    private async Task<IRenderedComponent<AddToDatasetDialog>> OpenOnWhatIsThereAsync(Func<GalleryItem, bool>? isChosen = null)
    {
        await Session.StartAsync();
        if (_database.Status == DatabaseStatus.Ready) await Wait.Until(() => Session.View?.Knowledge.IsKnown == true, "the library's answer");
        IReadOnlyList<GalleryItem> items = [.. Session.View!.Shown.Where(isChosen ?? (_ => true)).OrderBy(i => i.Title, StringComparer.Ordinal)];
        var cut = Render<AddToDatasetDialog>(p => p.Add(d => d.Items, items).Add(d => d.OnDone, d => _done.Add(d)));
        Eventually(cut, () => cut.FindAll(".ad-waiting").Should().BeEmpty());
        return cut;
    }

    private static void Eventually(IRenderedComponent<IComponent> cut, Action assertion) => cut.WaitForAssertion(assertion, TimeSpan.FromSeconds(10));

    private static void Do(IRenderedComponent<IComponent> cut, Action act) => cut.InvokeAsync(act).GetAwaiter().GetResult();

    private static void Choose(IRenderedComponent<IComponent> cut, string select, string value) => Do(cut, () => cut.Find(select).Change(value));

    private static void Add(IRenderedComponent<IComponent> cut) => Do(cut, () => cut.Find(".dlg-go").Click());

    private static IEnumerable<string> Options(IRenderedComponent<IComponent> cut, string select) => cut.FindAll($"{select} option").Select(o => o.TextContent);

    private static string? Chosen(IRenderedComponent<IComponent> cut, string select) => cut.Find(select).GetAttribute("value");

    private static string? Text(IRenderedComponent<IComponent> cut, string selector) => cut.FindAll(selector).SingleOrDefault()?.TextContent.Trim();

    private static string? Title(IRenderedComponent<IComponent> cut) => Text(cut, ".dlg h3");

    /// <summary>As the page does after a switch: it hears of it and draws the dialog again.</summary>
    private void Switch(IRenderedComponent<AddToDatasetDialog> cut, ContentMode mode)
    {
        _mode.Mode = mode;
        cut.Render();
    }

    private IEnumerable<string> In(string dataset, int version) => _sets.Content(dataset, version).Items.Select(i => i.Media.Name);

    private DatasetVersion Version(string dataset, int version) => _sets.Read(dataset).Versions.Single(v => v.Number == version);

    private GalleryAdded? End(IRenderedComponent<IComponent> cut)
    {
        Eventually(cut, () => _done.Should().HaveCount(1));
        return _done.Single();
    }

    private void InTheGallery(params string[] names) =>
        Directory.EnumerateFiles(_gallery.Root).Select(Path.GetFileName).Where(n => !n!.StartsWith('.')).Should().BeEquivalentTo(names);

    // ---------- where ----------

    [Fact]
    public async Task InNsfwMode_EveryDatasetAndVersionIsOffered_TheHighestVersionFirst()
    {
        Seed();
        var cut = await OpenAsync("a.png");

        Title(cut).Should().Be("Add to dataset");
        Options(cut, ".ad-dataset").Should().Equal("Night", "Robot", "Tree", "New dataset…");
        Chosen(cut, ".ad-dataset").Should().Be("Night");
        Choose(cut, ".ad-dataset", "Robot");
        Options(cut, ".ad-version").Should().Equal("V2 (2 pictures and 1 video)", "V1 (1 picture)", "New version (empty)");
        Chosen(cut, ".ad-version").Should().Be("2");
        Choose(cut, ".ad-version", "1");
        Choose(cut, ".ad-dataset", "Tree");
        Options(cut, ".ad-version").Should().Equal("V1 (empty)", "New version (empty)");
        cut.FindAll(".dv-hidden").Should().BeEmpty();
        cut.FindAll("input[type=radio]").Select(r => (r.GetAttribute("value"), r.HasAttribute("checked"))).Should().Equal(("copy", true), ("move", false));
        cut.Find(".ad-how").TextContent.Should().Be("The originals go to the Recycle Bin once they are in the dataset.");
    }

    [Fact]
    public async Task InSfwMode_NothingNsfwIsOffered_AndTheHiddenOnesAreCounted()
    {
        Seed();
        _mode.Mode = ContentMode.Sfw;
        var cut = await OpenAsync("a.png");

        Options(cut, ".ad-dataset").Should().Equal("Robot", "Tree", "New dataset…");
        Options(cut, ".ad-version").Should().Equal("V1 (1 picture)", "New version (empty)");
        Chosen(cut, ".ad-version").Should().Be("1");
        Text(cut, ".dv-hidden").Should().Be("1 dataset and 1 version hidden by SFW mode");
        cut.Markup.Should().NotContain("Night").And.NotContain("V2");
    }

    // An open dialog follows the mode: the question about where, and the files it is about.
    [Fact]
    public async Task ASwitchToSfwMode_TakesTheHiddenOnesOutOfTheChoice()
    {
        Seed();
        var cut = await OpenAsync("a.png", "b.png", "night.png");
        Text(cut, ".dlg-sum").Should().Be("3 pictures");
        Chosen(cut, ".ad-dataset").Should().Be("Night");

        Switch(cut, ContentMode.Sfw);

        (Chosen(cut, ".ad-dataset"), Chosen(cut, ".ad-version"), Text(cut, ".dlg-sum")).Should().Be(("Robot", "1", "2 pictures"));
        cut.Markup.Should().NotContain("Night");
        Add(cut);
        End(cut)!.Message.Should().Be("2 added");
        In("Robot", 1).Should().BeEquivalentTo("a.png", "b.png", "old.png");
    }

    [Fact]
    public async Task WhenSfwModeHidesEveryFile_ItIsOver()
    {
        Seed();
        var cut = await OpenAsync("night.png");

        Switch(cut, ContentMode.Sfw);

        End(cut).Should().BeNull();
    }

    [Theory]
    [InlineData("a.png", "1 picture")]
    [InlineData("a.png,b.png,c.mp4", "2 pictures and 1 video")]
    [InlineData("c.mp4,d.mp4", "2 videos")]
    public async Task TheSummary_CountsBothKinds(string files, string text)
    {
        Seed();
        var cut = await OpenAsync(files.Split(','));

        Text(cut, ".dlg-sum").Should().Be(text);
        cut.Find(".dlg-go").TextContent.Should().Be("Add");
    }

    [Theory]
    [InlineData(1, 1, "This version will be marked NSFW, because the file is.")]
    [InlineData(1, 5, "This version will be marked NSFW, because 1 of the files is.")]
    [InlineData(1400, 1402, "This version will be marked NSFW, because 1,400 of the files are.")]
    public void WhyAVersionIsMarked(int nsfw, int all, string text) => GalleryWords.WillBeMarkedText(nsfw, all).Should().Be(text);

    [Fact]
    public async Task Cancel_ChangesNothing()
    {
        Seed();
        var cut = await OpenAsync("night.png");
        Choose(cut, ".ad-dataset", "Robot");
        Choose(cut, ".ad-version", "/new");

        Do(cut, () => cut.Find(".dlg-cancel").Click());

        End(cut).Should().BeNull();
        _sets.Read("Robot").Versions.Should().HaveCount(2);
        InTheGallery("night.png");
    }

    // ---------- without datasets ----------

    [Fact]
    public async Task WithoutADatasetFolder_ItOnlyOffersTheSettings()
    {
        _settings.Settings = GalleryFixture.SettingsWith(_gallery.Root);
        var cut = await OpenAsync("a.png");

        Text(cut, ".ad-no-folder").Should().Be("The folder of your datasets is not set.");
        cut.FindAll("select, input").Should().BeEmpty();
        cut.FindAll(".dlg-foot button").Select(b => b.TextContent).Should().Equal("Cancel", "Open Settings");
        Add(cut);
        NavigatedTo.Should().Be("settings");
    }

    [Fact]
    public async Task WhenTheDatasetFolderIsAway_ItSaysSo()
    {
        var gone = _sets.PathOf("gone");
        _settings.Settings = _settings.Settings with { Imported = _settings.Settings.Imported with { DatasetStoragePath = gone } };
        var cut = await OpenAsync("a.png");

        Text(cut, ".ad-no-folder").Should().Be($"The dataset folder is not there. {gone} cannot be found. Its drive may be off.");
        cut.FindAll("select, input").Should().BeEmpty();
    }

    // A browser reports no choice of the one entry that is chosen already.
    [Fact]
    public async Task WithoutADataset_NothingIsChosen_AndANewOneCanBeMade()
    {
        var cut = await OpenAsync("a.png");

        Options(cut, ".ad-dataset").Should().Equal("Choose…", "New dataset…");
        Chosen(cut, ".ad-dataset").Should().BeEmpty();
        cut.Find(".dlg-go").HasAttribute("disabled").Should().BeTrue();
        Choose(cut, ".ad-dataset", "/new");
        Title(cut).Should().Be("New dataset");
    }

    [Fact]
    public async Task ADatasetWhoseSettingsCannotBeRead_GetsNoNewVersion_AndSaysWhy()
    {
        _sets.Picture(@"Robot\V1\old.png");
        _sets.Settings("Robot", "{ damaged");
        var cut = await OpenAsync("a.png", "night.png");

        Options(cut, ".ad-version").Should().Equal("V1 (1 picture)");
        Text(cut, ".ad-no-version").Should().Be("The settings file of this dataset is damaged. A new version needs it.");
        cut.FindAll(".ad-will-mark").Should().BeEmpty("it counts as NSFW");

        Add(cut);
        End(cut)!.Message.Should().Be("2 added");
        In("Robot", 1).Should().BeEquivalentTo("a.png", "night.png", "old.png");
    }

    // ---------- a new dataset ----------

    [Fact]
    public async Task ANewDataset_ComesBackChosen()
    {
        Seed();
        var cut = await OpenAsync("a.png");
        Choose(cut, ".ad-dataset", "Robot");
        Choose(cut, ".ad-dataset", "/new");
        Title(cut).Should().Be("New dataset");
        cut.Find(".dlg input[type=checkbox]").HasAttribute("disabled").Should().BeFalse();
        Do(cut, () => cut.Find(".dlg-cancel").Click());
        Chosen(cut, ".ad-dataset").Should().Be("Robot", "nothing was made");

        Choose(cut, ".ad-dataset", "/new");
        Do(cut, () => cut.Find(".dlg input[type=text]").Input("Moon"));
        Add(cut);

        Eventually(cut, () => Title(cut).Should().Be("Add to dataset"));
        (Chosen(cut, ".ad-dataset"), Chosen(cut, ".ad-version")).Should().Be(("Moon", "1"));
        Version("Moon", 1).IsNsfw.Should().BeFalse();
        Add(cut);
        End(cut).Should().BeEquivalentTo(new GalleryAdded("1 added", [], "datasets/Moon?v=1&step=images", 1, WasMove: false));
        In("Moon", 1).Should().Equal("a.png");
        InTheGallery("a.png");
    }

    [Fact]
    public async Task ANewDatasetForNsfwFiles_IsNsfw_AndTheTickIsFixed()
    {
        Seed();
        var cut = await OpenAsync("a.png", "night.png");
        Choose(cut, ".ad-dataset", "/new");

        var tick = cut.Find(".dlg input[type=checkbox]");
        (tick.HasAttribute("checked"), tick.HasAttribute("disabled")).Should().Be((true, true));
        Do(cut, () => cut.Find(".dlg input[type=text]").Input("Moon"));
        Add(cut);

        Eventually(cut, () => Title(cut).Should().Be("Add to dataset"));
        Version("Moon", 1).IsNsfw.Should().BeTrue();
        cut.FindAll(".ad-will-mark").Should().BeEmpty("it is marked already");
        Add(cut);
        End(cut)!.Message.Should().Be("2 added");
        Version("Moon", 1).IsNsfw.Should().BeTrue();
    }

    [Fact]
    public async Task ANewNsfwDataset_InSfwMode_IsNotChosen_AndItSaysWhy()
    {
        Seed();
        _mode.Mode = ContentMode.Sfw;
        var cut = await OpenAsync("a.png");
        Choose(cut, ".ad-dataset", "/new");
        Do(cut, () => cut.Find(".dlg input[type=text]").Input("Moon"));
        Do(cut, () => cut.Find(".dlg input[type=checkbox]").Change(true));
        Add(cut);

        Eventually(cut, () => Text(cut, ".dlg-error").Should().Be("The new dataset is marked NSFW, so SFW mode hides it here."));
        Chosen(cut, ".ad-dataset").Should().Be("Robot");
        cut.Markup.Should().NotContain("Moon");
    }

    // ---------- a new version ----------

    [Fact]
    public async Task ANewVersion_IsMadeAtAdd_NotWhenItIsPicked()
    {
        Seed();
        _mode.Mode = ContentMode.Sfw;
        var cut = await OpenAsync("a.png");
        Choose(cut, ".ad-version", "/new");
        Chosen(cut, ".ad-version").Should().Be("/new");
        _sets.Read("Robot").Versions.Should().HaveCount(2);

        Add(cut);

        End(cut)!.Address.Should().Be("datasets/Robot?v=3&step=images");
        In("Robot", 3).Should().Equal("a.png");
        (Version("Robot", 3).MadeFrom, Version("Robot", 3).IsNsfw).Should().Be((1, false), "the newest that is shown is safe, or SFW mode would hide the new one");
    }

    [Fact]
    public async Task ANewVersionOfAnOldDataset_GetsTheFiles_AndTheOldOnesMoveIntoV1()
    {
        _sets.Picture(@"Old\o.png");
        var cut = await OpenAsync("a.png", "night.png");
        Choose(cut, ".ad-version", "/new");
        Text(cut, ".ad-will-mark").Should().Be("This version will be marked NSFW, because 1 of the files is.");

        Add(cut);

        End(cut)!.Message.Should().Be("2 added");
        In("Old", 1).Should().Equal("o.png");
        In("Old", 2).Should().Equal("a.png", "night.png");
        (Version("Old", 1).IsNsfw, Version("Old", 2).IsNsfw).Should().Be((false, true));
    }

    // The folders are asked once more before anything is changed, which may take a while.
    [Fact]
    public async Task CancelBeforeTheVersionIsMade_MakesNone_AndAfterIt_SaysThatItIsThere()
    {
        Seed();
        _mode.Mode = ContentMode.Sfw;
        var cut = await OpenAsync("a.png");
        Choose(cut, ".ad-version", "/new");
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _datasets.Holds.Enqueue(gate.Task);
        Do(cut, () => { _ = cut.Find(".dlg-go").ClickAsync(new()); });
        Eventually(cut, () => Text(cut, ".dlg-busy").Should().Be("Preparing"));
        cut.FindAll("select, input").Should().OnlyContain(e => e.HasAttribute("disabled"));
        Do(cut, () => cut.Find(".dlg-cancel").Click());
        gate.SetResult();
        End(cut).Should().BeNull();
        _sets.Read("Robot").Versions.Should().HaveCount(2);

        _done.Clear();
        cut = await OpenOnWhatIsThereAsync();
        Choose(cut, ".ad-version", "/new");
        gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _datasets.Holds.Enqueue(Task.CompletedTask);
        _datasets.Holds.Enqueue(gate.Task);
        Do(cut, () => { _ = cut.Find(".dlg-go").ClickAsync(new()); });
        await Wait.Until(() => _sets.Read("Robot").Versions.Count == 3, "the new version");
        Do(cut, () => cut.Find(".dlg-cancel").Click());
        gate.SetResult();

        End(cut).Should().BeEquivalentTo(new GalleryAdded("Nothing added", [], "datasets/Robot?v=3&step=images", 0, WasMove: false));
        In("Robot", 3).Should().BeEmpty();
    }

    // The settings file can be read and not written: the version could not be marked, so nothing is added.
    [Fact]
    public async Task WhenTheVersionCannotBeMarked_NothingIsAdded_AndItSaysWhy()
    {
        Seed();
        var cut = await OpenAsync("night.png");
        Choose(cut, ".ad-dataset", "Robot");
        Choose(cut, ".ad-version", "1");
        using (new FileStream(_sets.PathOf("Robot", ".dataset", "config.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Add(cut);
            Eventually(cut, () => Text(cut, ".dlg-error").Should().StartWith("The settings of this dataset could not be saved"));
        }

        In("Robot", 1).Should().Equal("old.png");
        _done.Should().BeEmpty();
        Add(cut);
        End(cut)!.Message.Should().Be("1 added");
    }

    // Review round 1: the editor's sentence holds the dataset's path, and stood there after the dropdown had dropped the dataset.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhyItFailed_GoesWithTheMode_ItWasAskedIn(bool isSwitchedMeanwhile)
    {
        Seed();
        var cut = await OpenAsync("a.png");
        Chosen(cut, ".ad-dataset").Should().Be("Night");
        Choose(cut, ".ad-version", "/new");
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (isSwitchedMeanwhile) _datasets.Holds.Enqueue(gate.Task);
        _sets.Write(@"Night\V2", "a file where the new version's folder would be");
        Do(cut, () => { _ = cut.Find(".dlg-go").ClickAsync(new()); });
        if (isSwitchedMeanwhile)
        {
            Switch(cut, ContentMode.Sfw);
            gate.SetResult();
            Eventually(cut, () => cut.FindAll(".dlg-busy").Should().BeEmpty());
        }
        else
        {
            Eventually(cut, () => Text(cut, ".dlg-error").Should().Contain("Night"));
            Switch(cut, ContentMode.Sfw);
        }

        Text(cut, ".dlg-error").Should().BeEmpty();
        cut.Markup.Should().NotContain("Night");
        Switch(cut, ContentMode.Nsfw);
        Text(cut, ".dlg-error").Should().BeEmpty("it does not come back");
    }

    [Fact]
    public async Task ANewDatasetThatIsNotFoundAgain_InNsfwMode_IsNotSaidToBeHidden()
    {
        Seed();
        var cut = await OpenAsync("a.png");
        Choose(cut, ".ad-dataset", "/new");
        Do(cut, () => cut.Find(".dlg input[type=text]").Input("Moon"));
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _datasets.Holds.Enqueue(gate.Task);
        Do(cut, () => { _ = cut.Find(".dlg-go").ClickAsync(new()); });
        await Wait.Until(() => File.Exists(_sets.PathOf("Moon", ".dataset", "config.json")) && _datasets.Holds.Count == 0, "the new dataset");
        Directory.Delete(_sets.PathOf("Moon"), recursive: true);
        gate.SetResult();

        Eventually(cut, () => Text(cut, ".dlg-error").Should().Be("What was chosen is no longer there."));
    }

    // ---------- names that are taken: the datasets' own question ----------

    [Theory]
    [InlineData(NameClash.Override, "1 replaced", new[] { "old.png" })]
    [InlineData(NameClash.Rename, "1 added", new[] { "old.png", "old_1.png" })]
    [InlineData(NameClash.Ignore, null, new[] { "old.png" })]
    public async Task ANameThatIsTaken_IsAskedAbout(NameClash choice, string? message, string[] files)
    {
        Seed();
        _mode.Mode = ContentMode.Sfw;
        _sets.Write(@"Robot\V1\.ratings.json", """{ "version": 1, "ratings": { "old.png": "Approved" } }""");
        var cut = await OpenAsync("old.png");
        var before = File.ReadAllBytes(_sets.PathOf("Robot", "V1", "old.png"));
        File.WriteAllBytes(Path.Combine(_gallery.Root, "old.png"), DatasetFixture.Encode(9, 9, SkiaSharp.SKColors.Red, SkiaSharp.SKEncodedImageFormat.Png));
        Add(cut);
        Eventually(cut, () => Title(cut).Should().Be("Add to Robot, V1"));
        cut.FindAll(".clash").Should().HaveCount(1);
        In("Robot", 1).Should().Equal("old.png");

        Do(cut, () => cut.FindAll(".clash-all button").Single(b => b.TextContent == choice.ToString()).Click());
        if (choice != NameClash.Ignore) Add(cut);
        else
        {
            cut.Find(".dlg-go").HasAttribute("disabled").Should().BeTrue();
            Do(cut, () => cut.Find(".dlg-cancel").Click());
            End(cut).Should().BeNull();
            return;
        }

        End(cut)!.Message.Should().Be(message);
        In("Robot", 1).Should().Equal(files);
        File.ReadAllBytes(_sets.PathOf("Robot", "V1", "old.png")).SequenceEqual(before).Should().Be(choice == NameClash.Rename);
        _sets.Content("Robot", 1).Items.First().Rating.Should().Be(choice == NameClash.Rename ? ImageRating.Ready : ImageRating.None, "the import clears the rating of the one that went");
    }

    // ---------- content made from NSFW content ----------

    [Fact]
    public async Task ASafeVersionThatGetsAnNsfwFile_IsMarkedBeforeTheFirstOne()
    {
        Seed();
        var cut = await OpenAsync("a.png", "night 1.png", "night 2.png", "old.png");
        Choose(cut, ".ad-dataset", "Robot");
        cut.FindAll(".ad-will-mark").Should().BeEmpty("V2 is NSFW already");
        Choose(cut, ".ad-version", "1");
        Text(cut, ".ad-will-mark").Should().Be("This version will be marked NSFW, because 2 of the files are.");
        Version("Robot", 1).IsNsfw.Should().BeFalse();

        Add(cut);

        Eventually(cut, () => cut.FindAll(".clash").Should().HaveCount(1));
        In("Robot", 1).Should().Equal(["old.png"], "nothing is added while it asks");
        Version("Robot", 1).IsNsfw.Should().BeTrue();
        Add(cut);
        End(cut)!.Message.Should().Be("4 added");
        Version("Robot", 1).IsNsfw.Should().BeTrue();
    }

    [Fact]
    public async Task OnlySafeFiles_MarkNothing()
    {
        Seed();
        var cut = await OpenAsync("a.png", "b.mp4");
        Choose(cut, ".ad-dataset", "Tree");
        cut.FindAll(".ad-note").Should().BeEmpty("a file that nobody has checked is not NSFW");

        Add(cut);

        End(cut)!.Message.Should().Be("2 added");
        Version("Tree", 1).IsNsfw.Should().BeFalse();
    }

    public enum HowItDidNotArrive { Ignored, Failed, Cancelled, PageLeft }

    [Theory]
    [InlineData(HowItDidNotArrive.Ignored)]
    [InlineData(HowItDidNotArrive.Failed)]
    [InlineData(HowItDidNotArrive.Cancelled)]
    [InlineData(HowItDidNotArrive.PageLeft)]
    public async Task WhenNoNsfwFileArrived_TheMarkIsTakenBack(HowItDidNotArrive how)
    {
        Seed();
        _sets.Picture(@"Robot\V1\night.png");
        var cut = await OpenAsync("a.png", "night.png");
        Choose(cut, ".ad-dataset", "Robot");
        Choose(cut, ".ad-version", "1");
        Add(cut);
        Eventually(cut, () => cut.FindAll(".clash").Should().HaveCount(1));
        Version("Robot", 1).IsNsfw.Should().BeTrue();

        if (how == HowItDidNotArrive.PageLeft)
        {
            await DisposeComponentsAsync();
            await Wait.Until(() => !Version("Robot", 1).IsNsfw, "the mark to go");
            In("Robot", 1).Should().BeEquivalentTo("night.png", "old.png");
            return;
        }

        if (how == HowItDidNotArrive.Cancelled)
        {
            Do(cut, () => cut.Find(".dlg-cancel").Click());
            End(cut).Should().BeNull();
        }
        else
        {
            using var held = how == HowItDidNotArrive.Failed
                ? new FileStream(Path.Combine(_gallery.Root, "night.png"), FileMode.Open, FileAccess.Read, FileShare.None) : null;
            if (how == HowItDidNotArrive.Ignored) Do(cut, () => cut.FindAll(".clash-all button").Single(b => b.TextContent == "Ignore").Click());
            Add(cut);
            End(cut)!.Message.Should().Be(how == HowItDidNotArrive.Failed ? "1 added" : "1 added · 1 ignored");
            _done.Single()!.Problems.Should().HaveCount(how == HowItDidNotArrive.Failed ? 1 : 0);
        }

        Version("Robot", 1).IsNsfw.Should().BeFalse();
    }

    [Fact]
    public async Task AVersionThatWasNsfwBefore_StaysSo()
    {
        Seed();
        var cut = await OpenAsync("x.png", "night.png");
        Choose(cut, ".ad-dataset", "Robot");
        Add(cut);
        Eventually(cut, () => cut.FindAll(".clash").Should().HaveCount(1));

        Do(cut, () => cut.Find(".dlg-cancel").Click());

        End(cut).Should().BeNull();
        Version("Robot", 2).IsNsfw.Should().BeTrue();
    }

    // The old app works on the same folders. The dialog knows the version as it was when it opened.
    [Fact]
    public async Task AMarkTheOldAppMadeMeanwhile_IsNotTakenBack()
    {
        Seed();
        var cut = await OpenAsync("old.png", "night.png");
        Choose(cut, ".ad-dataset", "Robot");
        Choose(cut, ".ad-version", "1");
        _sets.Settings("Robot", """{ "VersionNsfwFlags": { "1": true, "2": true } }""");
        Add(cut);
        Eventually(cut, () => cut.FindAll(".clash").Should().HaveCount(1));

        Do(cut, () => cut.Find(".dlg-cancel").Click());

        End(cut).Should().BeNull();
        Version("Robot", 1).IsNsfw.Should().BeTrue();
    }

    [Fact]
    public async Task AVersionThatIsGoneByNow_IsSaid_AndNothingIsAdded()
    {
        Seed();
        var cut = await OpenAsync("a.png");
        Choose(cut, ".ad-dataset", "Robot");
        Directory.Delete(_sets.PathOf("Robot", "V2"), recursive: true);

        Add(cut);

        Eventually(cut, () => Text(cut, ".dlg-error").Should().Be("What was chosen is no longer there."));
        Chosen(cut, ".ad-version").Should().Be("1");
        In("Robot", 1).Should().Equal("old.png");
    }

    // The question shows the picture and names the file and the dataset.
    [Fact]
    public async Task ASwitchToSfwMode_DuringTheQuestion_TakesItAway_AndAddsNothing()
    {
        Seed();
        var cut = await OpenAsync("night.png", "old.png");
        Choose(cut, ".ad-dataset", "Robot");
        Choose(cut, ".ad-version", "1");
        Add(cut);
        Eventually(cut, () => cut.FindAll(".clash").Should().HaveCount(1));

        Switch(cut, ContentMode.Sfw);

        cut.FindAll(".dlg").Should().BeEmpty();
        End(cut).Should().BeNull();
        Version("Robot", 1).IsNsfw.Should().BeFalse();
        In("Robot", 1).Should().Equal("old.png");
    }

    [Fact]
    public async Task ASwitchToSfwMode_DuringTheQuestion_ThatHidesNothingOfIt_LeavesItOpen()
    {
        Seed();
        var cut = await OpenAsync("a.png", "old.png");
        Choose(cut, ".ad-dataset", "Robot");
        Choose(cut, ".ad-version", "1");
        Add(cut);
        Eventually(cut, () => cut.FindAll(".clash").Should().HaveCount(1));

        Switch(cut, ContentMode.Sfw);

        cut.FindAll(".clash").Should().HaveCount(1);
        Add(cut);
        End(cut)!.Message.Should().Be("2 added");
    }

    private GalleryItem Item(string title) => Session.View!.Items.Single(i => i.Title == title);

    /// <summary>"Add" on V1 of Robot, up to the question about old.png.</summary>
    private static void AskAboutNames(IRenderedComponent<AddToDatasetDialog> cut)
    {
        Choose(cut, ".ad-dataset", "Robot");
        Choose(cut, ".ad-version", "1");
        Add(cut);
        Eventually(cut, () => cut.FindAll(".clash").Should().HaveCount(1));
    }

    /// <summary>The answer "Override" to all, while the bin holds the picture that is replaced.</summary>
    private async Task OverrideUpToTheBinAsync(IRenderedComponent<AddToDatasetDialog> cut)
    {
        Do(cut, () => cut.FindAll(".clash-all button").Single(b => b.TextContent == "Override").Click());
        _sets.Bin.Gate = new SemaphoreSlim(0);
        Do(cut, () => { _ = cut.Find(".dlg-go").ClickAsync(new()); });
        await Wait.Until(() => _sets.Bin.Asked.Count == 1, "the picture that is replaced");
    }

    // Review round 1: what is NSFW was only asked at "Add". From its own window the viewer marks while the question is open.
    [Fact]
    public async Task AFileMarkedNsfwWhileTheNamesAreAsked_MarksTheVersion()
    {
        Seed();
        var cut = await OpenAsync("a.png", "old.png");
        AskAboutNames(cut);
        Version("Robot", 1).IsNsfw.Should().BeFalse();

        await cut.InvokeAsync(() => Session.MarkAsync([Item("a.png")], true));
        Add(cut);

        var end = End(cut)!;
        (end.Message, end.Problems.Count).Should().Be(("2 added", 0));
        Version("Robot", 1).IsNsfw.Should().BeTrue();
    }

    [Fact]
    public async Task AFileMarkedNsfwWhileItIsAdded_InSfwMode_StopsTheRest_AndMarksTheVersion()
    {
        Seed();
        _sets.Picture(@"Robot\V1\x.png");
        _mode.Mode = ContentMode.Sfw;
        var cut = await OpenAsync("a.png", "old.png", "x.png");
        Choose(cut, ".ad-dataset", "Robot");
        Add(cut);
        Eventually(cut, () => cut.FindAll(".clash").Should().HaveCount(2));
        await OverrideUpToTheBinAsync(cut);

        await cut.InvokeAsync(() => Session.MarkAsync([Item("a.png")], true));
        cut.Render();
        cut.FindAll(".dlg").Should().BeEmpty();
        _sets.Bin.Gate!.Release(5);

        var end = End(cut)!;
        end.Message.Should().Be("1 added · 1 replaced · stopped");
        end.Address.Should().BeNull("SFW mode hides V1 now");
        Version("Robot", 1).IsNsfw.Should().BeTrue();
    }

    [Fact]
    public async Task WhenTheLibraryAnswersOnlyAfterAdd_TheVersionIsMarkedAllTheSame()
    {
        Seed();
        _database.Status = DatabaseStatus.Opening;
        _marks.Rate(_gallery.Picture("rated.png"), "explicit");
        var cut = await OpenAsync("old.png");
        AskAboutNames(cut);
        Version("Robot", 1).IsNsfw.Should().BeFalse();

        _database.Status = DatabaseStatus.Ready;
        _database.RaiseChanged();
        await Wait.Until(() => Item("rated.png").Verdict.IsNsfw, "the library's answer");
        Add(cut);

        End(cut)!.Message.Should().Be("2 added");
        Version("Robot", 1).IsNsfw.Should().BeTrue();
    }

    // Review round 2: the version was judged before the originals went, and never again.
    [Theory]
    [InlineData(ContentMode.Nsfw)]
    [InlineData(ContentMode.Sfw)]
    public async Task AFileMarkedNsfwWhileTheOriginalsGo_MarksTheVersion(ContentMode mode)
    {
        Seed();
        _mode.Mode = mode;
        var cut = await OpenAsync("a.png", "b.png");
        Choose(cut, ".ad-dataset", "Tree");
        Move(cut);
        _sets.Bin.Gate = new SemaphoreSlim(0);
        Do(cut, () => { _ = cut.Find(".dlg-go").ClickAsync(new()); });
        await Wait.Until(() => _sets.Bin.Asked.Count == 1, "the first file");
        await cut.InvokeAsync(() => Session.MarkAsync([Item("b.png")], true));
        cut.Render();
        Version("Tree", 1).IsNsfw.Should().BeFalse();
        _sets.Bin.Gate.Release(5);

        var end = End(cut)!;
        (end.Message, end.Problems.Count, end.WasMarkedLate).Should().Be(("2 added · 2 moved to the Recycle Bin", 0, true));
        end.Address.Should().Be(mode == ContentMode.Sfw ? null : "datasets/Tree?v=1&step=images");
        Version("Tree", 1).IsNsfw.Should().BeTrue();
    }

    // Nobody sees the end of it, and the version is marked all the same.
    [Fact]
    public async Task AFileMarkedNsfwWhileTheOriginalsGo_MarksTheVersion_AlsoWhenThePageWasLeft()
    {
        Seed();
        var cut = await OpenAsync("a.png", "b.png");
        Choose(cut, ".ad-dataset", "Tree");
        Move(cut);
        _sets.Bin.Gate = new SemaphoreSlim(0);
        Do(cut, () => { _ = cut.Find(".dlg-go").ClickAsync(new()); });
        await Wait.Until(() => _sets.Bin.Asked.Count == 1, "the first file");
        await cut.InvokeAsync(() => Session.MarkAsync([Item("b.png")], true));

        await DisposeComponentsAsync();
        _sets.Bin.Gate.Release(5);

        await Wait.Until(() => Version("Tree", 1).IsNsfw, "the mark");
        _sets.Bin.Asked.Should().HaveCount(1, "the page was left");
    }

    // Review round 3: judged again only when an original had gone.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFileMarkedNsfwWhileTheVersionIsLookedThrough_MarksTheVersion_AlsoWhenNoOriginalGoes(bool isPageLeft)
    {
        var cut = await OpenForAMoveAsync();
        using var hold = new ManualResetEventSlim();
        using var inside = new ManualResetEventSlim();
        cut.Instance.FilesIn = folder =>
        {
            inside.Set();
            hold.Wait(TimeSpan.FromSeconds(20));
            return isPageLeft ? Directory.EnumerateFiles(folder) : throw new IOException("away");
        };
        Do(cut, () => { _ = cut.Find(".dlg-go").ClickAsync(new()); });
        await Wait.Until(() => inside.IsSet, "the look through the version");
        await cut.InvokeAsync(() => Session.MarkAsync([Item("b.png")], true));
        if (isPageLeft) await DisposeComponentsAsync();

        hold.Set();

        if (!isPageLeft) End(cut)!.Problems.Should().Equal("2 files are in the dataset and still in your gallery.");
        await Wait.Until(() => Version("Tree", 1).IsNsfw, "the mark");
        In("Tree", 1).Should().Equal("a.png", "b.png");
        InTheGallery("a.png", "b.png");
    }

    // The one thing that tells the user of a version that holds an NSFW file and shows in SFW mode.
    [Theory]
    [InlineData(ContentMode.Nsfw)]
    [InlineData(ContentMode.Sfw)]
    public async Task ALateMarkThatCannotBeWritten_IsSaid(ContentMode mode)
    {
        Seed();
        _sets.Settings("Tree", "{}");
        _mode.Mode = mode;
        var cut = await OpenAsync("a.png", "b.png");
        Choose(cut, ".ad-dataset", "Tree");
        Move(cut);
        _sets.Bin.Gate = new SemaphoreSlim(0);
        Do(cut, () => { _ = cut.Find(".dlg-go").ClickAsync(new()); });
        await Wait.Until(() => _sets.Bin.Asked.Count == 1, "the first file");
        await cut.InvokeAsync(() => Session.MarkAsync([Item("b.png")], true));
        using var held = new FileStream(_sets.PathOf("Tree", ".dataset", "config.json"), FileMode.Open, FileAccess.Read, FileShare.Read);
        _sets.Bin.Gate.Release(5);

        var end = End(cut)!;
        end.Message.Should().Be("2 added · 2 moved to the Recycle Bin");
        var problem = end.Problems.Should().ContainSingle().Subject;
        if (mode == ContentMode.Sfw) problem.Should().Be("The version holds an NSFW file and could not be marked NSFW.");
        else problem.Should().StartWith("The version holds an NSFW file and could not be marked NSFW. The settings of this dataset could not be saved: ");
        Version("Tree", 1).IsNsfw.Should().BeFalse();
    }

    // Review round 2: the file was away for a look, and has another item since: marks go to that one.
    [Fact]
    public async Task AFileThatWasAwayForALook_IsJudgedAsItIsListedNow()
    {
        Seed();
        var cut = await OpenAsync("a.png", "old.png");
        AskAboutNames(cut);
        var (path, before) = (Path.Combine(_gallery.Root, "a.png"), Item("a.png"));
        var bytes = File.ReadAllBytes(path);
        var list = Services.GetRequiredService<IGalleryList>();
        File.Delete(path);
        await list.RefreshAsync();
        File.WriteAllBytes(path, bytes);
        await list.RefreshAsync();
        Item("a.png").Should().NotBeSameAs(before);
        await cut.InvokeAsync(() => Session.MarkAsync([Item("a.png")], true));

        Add(cut);

        End(cut)!.Message.Should().Be("2 added");
        Version("Robot", 1).IsNsfw.Should().BeTrue();
    }

    [Fact]
    public async Task ASwitchToSfwMode_TakesTheQuestionAway_AlsoForAFileThatWasAwayForALook()
    {
        Seed();
        var cut = await OpenAsync("a.png", "old.png");
        AskAboutNames(cut);
        var path = Path.Combine(_gallery.Root, "a.png");
        var bytes = File.ReadAllBytes(path);
        var list = Services.GetRequiredService<IGalleryList>();
        File.Delete(path);
        await list.RefreshAsync();
        File.WriteAllBytes(path, bytes);
        await list.RefreshAsync();
        await cut.InvokeAsync(() => Session.MarkAsync([Item("a.png")], true));

        Switch(cut, ContentMode.Sfw);

        cut.FindAll(".dlg").Should().BeEmpty();
        End(cut).Should().BeNull();
    }

    // Marked at "Add", and the mark on the picture taken back while it is added: it counts as it was, the safe way round.
    [Fact]
    public async Task AFileThatWasNsfwAtAdd_CountsAsSuch_WhateverIsSaidOfItLater()
    {
        Seed();
        var cut = await OpenAsync("night.png", "old.png");
        AskAboutNames(cut);

        await cut.InvokeAsync(() => Session.MarkAsync([Item("night.png")], null));
        Add(cut);

        End(cut)!.Message.Should().Be("2 added");
        Version("Robot", 1).IsNsfw.Should().BeTrue();
    }

    /// <summary>The settings of Robot can be read by all, and written by nobody.</summary>
    private FileStream SettingsHeld() => new(_sets.PathOf("Robot", ".dataset", "config.json"), FileMode.Open, FileAccess.Read, FileShare.Read);

    [Theory]
    [InlineData(ContentMode.Nsfw)]
    [InlineData(ContentMode.Sfw)]
    public async Task AVersionThatCannotBeMarkedAfterwards_IsSaid_InSfwModeWithoutThePlace(ContentMode mode)
    {
        Seed();
        var cut = await OpenAsync("a.png", "old.png");
        AskAboutNames(cut);
        await OverrideUpToTheBinAsync(cut);
        await cut.InvokeAsync(() => Session.MarkAsync([Item("a.png")], true));
        using var held = SettingsHeld();
        if (mode == ContentMode.Sfw) Switch(cut, mode);
        _sets.Bin.Gate!.Release(5);

        var problem = End(cut)!.Problems.Should().ContainSingle().Subject;
        if (mode == ContentMode.Sfw) problem.Should().Be("The version holds an NSFW file and could not be marked NSFW.");
        else problem.Should().StartWith("The version holds an NSFW file and could not be marked NSFW. The settings of this dataset could not be saved: ");
        In("Robot", 1).Should().Contain("a.png");
    }

    [Theory]
    [InlineData(ContentMode.Nsfw)]
    [InlineData(ContentMode.Sfw)]
    public async Task AMarkThatCannotBeTakenBack_IsSaid_InSfwModeWithoutThePlace(ContentMode mode)
    {
        Seed();
        var cut = await OpenAsync("night.png", "old.png");
        AskAboutNames(cut);
        using var held = SettingsHeld();

        if (mode == ContentMode.Sfw) Switch(cut, mode);
        else Do(cut, () => cut.Find(".dlg-cancel").Click());

        var end = End(cut)!;
        end.Message.Should().Be("Nothing added");
        var problem = end.Problems.Should().ContainSingle().Subject;
        if (mode == ContentMode.Sfw) problem.Should().Be("The version is still marked NSFW.");
        else problem.Should().StartWith("The version is still marked NSFW. The settings of this dataset could not be saved: ");
        Version("Robot", 1).IsNsfw.Should().BeTrue();
    }

    // Nothing is on screen of it yet, and nobody would hear of the switch any more.
    [Fact]
    public async Task ASwitchToSfwMode_WhileItPrepares_AddsNothing_AndLeavesNoMark()
    {
        Seed();
        var cut = await OpenAsync("a.png", "night.png");
        Choose(cut, ".ad-dataset", "Robot");
        Choose(cut, ".ad-version", "1");
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _datasets.Holds.Enqueue(gate.Task);
        Do(cut, () => { _ = cut.Find(".dlg-go").ClickAsync(new()); });
        Switch(cut, ContentMode.Sfw);

        gate.SetResult();

        End(cut).Should().BeNull();
        In("Robot", 1).Should().Equal("old.png");
        Version("Robot", 1).IsNsfw.Should().BeFalse();
    }

    // The page is left, and the import has one file on its way: what becomes of the mark is known when that one has arrived.
    [Fact]
    public async Task ThePageIsLeft_WhileAnNsfwFileIsAdded_TheMarkStays()
    {
        Seed();
        _marks.Mark(_gallery.Picture("old.png", width: 9, height: 9), true);
        var cut = await OpenOnWhatIsThereAsync();
        AskAboutNames(cut);
        await OverrideUpToTheBinAsync(cut);

        await DisposeComponentsAsync();
        _sets.Bin.Gate!.Release(5);

        var (arrived, original) = (new FileInfo(_sets.PathOf("Robot", "V1", "old.png")), new FileInfo(Path.Combine(_gallery.Root, "old.png")));
        await Wait.Until(() => { arrived.Refresh(); return arrived.Exists && arrived.Length == original.Length; }, "the picture");

        // One change of a dataset at a time: after this one, whatever was asked for before is done.
        await Services.GetRequiredService<DatasetEditor>().ChangeSettingsAsync(_sets.Read("Robot"), _ => { });
        Version("Robot", 1).IsNsfw.Should().BeTrue();
    }

    // The adding is under way: what has arrived stays and is counted, and nothing of it is named.
    [Fact]
    public async Task ASwitchToSfwMode_WhileItAdds_StopsIt_AndSaysHowMuchArrived()
    {
        Seed();
        var cut = await OpenAsync("a.png", "night.png", "old.png", "x.png");
        Choose(cut, ".ad-dataset", "Robot");
        Add(cut);
        Eventually(cut, () => cut.FindAll(".clash").Should().HaveCount(1));
        Do(cut, () => cut.FindAll(".clash-all button").Single(b => b.TextContent == "Override").Click());
        _sets.Bin.Gate = new SemaphoreSlim(0);
        Do(cut, () => { _ = cut.Find(".dlg-go").ClickAsync(new()); });
        await Wait.Until(() => _sets.Bin.Asked.Count == 1, "the picture that is replaced");

        Switch(cut, ContentMode.Sfw);

        cut.FindAll(".dlg").Should().BeEmpty();
        _sets.Bin.Refused.Add("x.png");
        _sets.Bin.Gate.Release(5);
        var end = End(cut)!;
        end.Message.Should().Be("3 added");
        end.Problems.Should().Equal("1 file could not be added.");
        end.Address.Should().BeNull("SFW mode hides V2");
        Version("Robot", 2).IsNsfw.Should().BeTrue();
    }

    // Nobody knows by then which files are NSFW, and that is said instead of being taken for "safe".
    [Fact]
    public async Task WhileTheLibraryCannotBeAsked_ItSaysThatNobodyKnows()
    {
        Seed();
        _database.Status = DatabaseStatus.Opening;
        var cut = await OpenAsync("night.png");
        Choose(cut, ".ad-dataset", "Tree");

        cut.FindAll(".ad-will-mark").Should().BeEmpty();
        Text(cut, ".ad-not-known").Should().Be(
            "Studio's library is still opening. So nobody can tell whether these files are NSFW, and the version is not marked for them.");
    }

    // ---------- moving ----------

    private static void Move(IRenderedComponent<IComponent> cut) => Do(cut, () => cut.Find("input[value=move]").Change("move"));

    [Fact]
    public async Task Move_TakesAwayExactlyWhatArrived()
    {
        Seed();
        var cut = await OpenAsync("a.png", "clip.mp4", "held.png", "ignored.png", "old.png");
        _sets.Picture(@"Robot\V1\ignored.png");
        Choose(cut, ".ad-dataset", "Robot");
        Choose(cut, ".ad-version", "1");
        Move(cut);
        Add(cut);
        Eventually(cut, () => cut.FindAll(".clash").Should().HaveCount(2));
        Do(cut, () => cut.FindAll(".clash").Single(c => c.QuerySelector(".clash-name")!.TextContent == "ignored.png").QuerySelector("input[value=Ignore]")!.Change("Ignore"));
        using var held = new FileStream(Path.Combine(_gallery.Root, "held.png"), FileMode.Open, FileAccess.Read, FileShare.None);
        Add(cut);

        var end = End(cut)!;
        end.Message.Should().Be("3 added · 1 ignored · 3 moved to the Recycle Bin");
        end.Problems.Should().ContainSingle().Which.Should().StartWith("1 file could not be added: held.png:");
        (end.Arrived, end.WasMove).Should().Be((3, true));
        InTheGallery("held.png", "ignored.png");
        In("Robot", 1).Should().BeEquivalentTo("a.png", "clip.mp4", "ignored.png", "old.png", "old_1.png");
        _sets.Bin.Taken.Select(Path.GetFileName).Should().BeEquivalentTo("a.png", "clip.mp4", "old.png");
        Session.View!.Items.Select(i => i.Title).Should().BeEquivalentTo("held.png", "ignored.png");
    }

    [Fact]
    public async Task Move_WhatTheRecycleBinRefuses_Stays_AndIsNamed()
    {
        Seed();
        _sets.Bin.Refused.Add("b.png");
        var cut = await OpenAsync("a.png", "b.png");
        Choose(cut, ".ad-dataset", "Tree");
        Move(cut);

        Add(cut);

        var end = End(cut)!;
        end.Message.Should().Be("2 added · 1 moved to the Recycle Bin");
        end.Problems.Should().Equal("1 file could not be moved to the Recycle Bin and is still in your gallery: b.png");
        InTheGallery("b.png");
        In("Tree", 1).Should().Equal("a.png", "b.png");
    }

    [Fact]
    public async Task Move_WhatTheRecycleBinRefuses_IsNotNamedInSfwMode_WhenThatHidesIt()
    {
        Seed();
        _sets.Bin.Refused.UnionWith(["a.png", "night.png"]);
        var cut = await OpenAsync("a.png", "night.png");
        Choose(cut, ".ad-dataset", "Robot");
        Move(cut);
        _sets.Bin.Gate = new SemaphoreSlim(0);
        Do(cut, () => { _ = cut.Find(".dlg-go").ClickAsync(new()); });
        await Wait.Until(() => _sets.Bin.Asked.Count == 1, "the first file");

        Switch(cut, ContentMode.Sfw);
        _sets.Bin.Gate.Release(5);

        End(cut)!.Problems.Should().Equal("2 files could not be moved to the Recycle Bin and are still in your gallery: a.png and 1 more");
    }

    // The gallery may hold the dataset folder itself. The "original" is the version's own picture then.
    [Fact]
    public async Task Move_OfAFileThatIsInThatVersionAlready_TouchesNothing()
    {
        Seed();
        _settings.Settings = _settings.Settings with
        {
            Imported = _settings.Settings.Imported with { GalleryFolders = [new FolderSetting(_gallery.Root, true), new FolderSetting(_sets.PathOf("Robot", "V1"), true)] }
        };
        var cut = await OpenAsync("a.png");
        Choose(cut, ".ad-dataset", "Robot");
        Choose(cut, ".ad-version", "1");
        Text(cut, ".dlg-sum").Should().Be("2 pictures");
        Move(cut);

        Add(cut);

        End(cut)!.Message.Should().Be("1 added · 1 moved to the Recycle Bin · 1 in this version already");
        In("Robot", 1).Should().Equal("a.png", "old.png");
        _sets.Bin.Asked.Should().ContainSingle();
    }

    /// <summary>The gallery shows Robot's V1, with old.png in it, also as its folder "sets"; other.png is in both, two pictures of one name.</summary>
    private async Task<IRenderedComponent<AddToDatasetDialog>> OpenOnAVersionBehindALinkAsync()
    {
        Seed();
        _sets.Picture(@"Robot\V1\old.png", 3, 3);
        _sets.Picture(@"Robot\V1\other.png", 5, 5);
        _junction = Links.Junction(Path.Combine(_gallery.Root, "sets"), _sets.PathOf("Robot", "V1"));
        _gallery.Picture("other.png", width: 7, height: 7);
        var cut = await OpenOnWhatIsThereAsync(i => i.Title != "other.png" || Path.GetDirectoryName(i.Key) == _gallery.Root);
        Choose(cut, ".ad-dataset", "Robot");
        Choose(cut, ".ad-version", "1");
        Text(cut, ".dlg-sum").Should().Be("2 pictures");
        return cut;
    }

    // Removed first at the end: whoever deletes the gallery's folder must not go through it.
    private string? _junction;

    private byte[] Bytes(string file) => File.ReadAllBytes(_sets.PathOf("Robot", "V1", file));

    // Review round 1: the picture took its own place, and the copy that had just been written was deleted as the original.
    [Theory]
    [InlineData("Override", "1 replaced · 1 moved to the Recycle Bin · 1 in this version already", new[] { "old.png", "other.png" })]
    [InlineData("Rename", "1 added · 1 moved to the Recycle Bin · 1 in this version already", new[] { "old.png", "other.png", "other_1.png" })]
    public async Task Move_OfAFileThatIsInThatVersionByAnotherPath_TouchesNothing(string choice, string message, string[] files)
    {
        var cut = await OpenOnAVersionBehindALinkAsync();
        var old = Bytes("old.png");
        Move(cut);
        Add(cut);
        Eventually(cut, () => cut.FindAll(".clash-name").Select(c => c.TextContent).Should().Equal("other.png"));
        Do(cut, () => cut.FindAll(".clash-all button").Single(b => b.TextContent == choice).Click());

        Add(cut);

        End(cut)!.Message.Should().Be(message);
        In("Robot", 1).Should().Equal(files);
        Bytes("old.png").Should().Equal(old);
        _sets.Bin.Asked.Should().NotContain(p => Path.GetFileName(p) == "old.png");
    }

    [Fact]
    public async Task Move_OfOnlyAFileThatIsInThatVersionByAnotherPath_AsksNothing()
    {
        Seed();
        _junction = Links.Junction(Path.Combine(_gallery.Root, "sets"), _sets.PathOf("Robot", "V1"));
        var cut = await OpenOnWhatIsThereAsync();
        Choose(cut, ".ad-dataset", "Robot");
        Choose(cut, ".ad-version", "1");
        Move(cut);

        Add(cut);

        var end = End(cut)!;
        (end.Message, end.Problems.Count).Should().Be(("Nothing to add · 1 in this version already", 0));
        In("Robot", 1).Should().Equal("old.png");
        _sets.Bin.Asked.Should().BeEmpty();
    }

    [Fact]
    public async Task ACopyOverItself_ByAnotherPath_IsIgnored()
    {
        var cut = await OpenOnAVersionBehindALinkAsync();
        var old = Bytes("old.png");
        Add(cut);
        Eventually(cut, () => cut.FindAll(".clash").Should().HaveCount(2));
        Do(cut, () => cut.FindAll(".clash-all button").Single(b => b.TextContent == "Override").Click());

        Add(cut);

        End(cut)!.Message.Should().Be("1 replaced · 1 ignored");
        In("Robot", 1).Should().Equal("old.png", "other.png");
        Bytes("old.png").Should().Equal(old);
        _sets.Bin.Asked.Select(Path.GetFileName).Should().Equal("other.png");
    }

    // The last guard: whatever was handed over, a file of the version is never the original that goes. Here one under two names.
    [Fact]
    public async Task Move_OfAFileOfTheVersionUnderAnotherName_LeavesIt()
    {
        Seed();
        var second = Links.HardLink(Path.Combine(_gallery.Root, "second.png"), _sets.PathOf("Robot", "V1", "old.png"));
        _gallery.Picture("a.png");
        var cut = await OpenOnWhatIsThereAsync();
        Choose(cut, ".ad-dataset", "Robot");
        Choose(cut, ".ad-version", "1");
        Move(cut);

        Add(cut);

        var end = End(cut)!;
        end.Message.Should().Be("2 added · 1 moved to the Recycle Bin");
        end.Problems.Should().Equal("1 file is in the dataset and still in your gallery.");
        File.Exists(second).Should().BeTrue();
        In("Robot", 1).Should().Equal("a.png", "old.png", "second.png");
        _sets.Bin.Asked.Select(Path.GetFileName).Should().Equal("a.png");
    }

    [Fact]
    public async Task Move_SaysHowFarItIs_AndCancelLeavesTheRestInTheGallery()
    {
        Seed();
        var cut = await OpenAsync("a.png", "b.png", "c.png");
        Choose(cut, ".ad-dataset", "Tree");
        Move(cut);
        _sets.Bin.Gate = new SemaphoreSlim(0);
        Do(cut, () => { _ = cut.Find(".dlg-go").ClickAsync(new()); });

        Eventually(cut, () => Text(cut, ".dlg-busy").Should().Be("Moving 0 of 3…"));
        cut.Find(".dlg-body p").TextContent.Should().Be("The files are in the dataset. Their originals go to the Recycle Bin now. What is left when you cancel stays in your gallery.");
        _sets.Bin.Gate.Release();
        Eventually(cut, () => Text(cut, ".dlg-busy").Should().Be("Moving 1 of 3…"));
        await Wait.Until(() => _sets.Bin.Asked.Count == 2, "the second file");
        Do(cut, () => cut.Find(".dlg-cancel").Click());
        _sets.Bin.Gate.Release(5);

        var end = End(cut)!;
        end.Message.Should().Be("3 added · 2 moved to the Recycle Bin");
        end.Problems.Should().Equal("1 file is in the dataset and still in your gallery.");
        Directory.EnumerateFiles(_gallery.Root).Should().ContainSingle();
    }

    [Fact]
    public async Task Move_StoppedWhileItAdds_TakesAwayOnlyWhatHadArrived()
    {
        Seed();
        var cut = await OpenAsync("x.png", "y.png");
        Choose(cut, ".ad-dataset", "Robot");
        Move(cut);
        Add(cut);
        Eventually(cut, () => cut.FindAll(".clash").Should().HaveCount(2));
        Do(cut, () => cut.FindAll(".clash-all button").Single(b => b.TextContent == "Override").Click());
        _sets.Bin.Gate = new SemaphoreSlim(0);
        Do(cut, () => { _ = cut.Find(".dlg-go").ClickAsync(new()); });
        await Wait.Until(() => _sets.Bin.Asked.Count == 1, "the picture that is replaced");
        Eventually(cut, () => Text(cut, ".dlg-busy").Should().Be("Adding"));

        Do(cut, () => cut.Find(".dlg-cancel").Click());
        _sets.Bin.Gate.Release(5);

        var end = End(cut)!;
        (end.Message, end.Arrived).Should().Be(("1 replaced · stopped · 1 moved to the Recycle Bin", 1));
        end.Problems.Should().BeEmpty();
        InTheGallery("y.png");
    }

    [Theory]
    [InlineData(1, "1 file changed while it was added and is still in your gallery.")]
    [InlineData(1200, "1,200 files changed while they were added and are still in your gallery.")]
    public void FilesThatChangedMeanwhile_AreCounted(int count, string text) => GalleryWords.ChangedText(count).Should().Be(text);

    // Review round 1: the newer picture went to the Recycle Bin, and the dataset had the one before.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Move_OfAFileThatIsSavedOverMeanwhile_LeavesTheNewOne(bool isSameSize)
    {
        Seed();
        var cut = await OpenAsync("a.png", "b.png", "old.png");
        var path = Path.Combine(_gallery.Root, "a.png");
        var (before, time) = (File.ReadAllBytes(path), File.GetLastWriteTimeUtc(path));
        byte[] after = isSameSize ? [.. before.Reverse()] : [.. before, 1, 2, 3];
        Choose(cut, ".ad-dataset", "Robot");
        Choose(cut, ".ad-version", "1");
        Move(cut);
        Add(cut);
        Eventually(cut, () => cut.FindAll(".clash").Should().HaveCount(1));
        await OverrideUpToTheBinAsync(cut);
        In("Robot", 1).Should().Contain("a.png", "it is copied");

        File.WriteAllBytes(path, after);
        File.SetLastWriteTimeUtc(path, isSameSize ? time.AddSeconds(2) : time);
        _sets.Bin.Gate!.Release(5);

        var end = End(cut)!;
        end.Message.Should().Be("2 added · 1 replaced · 2 moved to the Recycle Bin");
        end.Problems.Should().Equal("1 file changed while it was added and is still in your gallery.");
        InTheGallery("a.png");
        File.ReadAllBytes(path).Should().Equal(after);
        File.ReadAllBytes(_sets.PathOf("Robot", "V1", "a.png")).Should().Equal(before);
    }

    /// <summary>A move of a.png and b.png into an empty version, up to "Add".</summary>
    private async Task<IRenderedComponent<AddToDatasetDialog>> OpenForAMoveAsync()
    {
        Seed();
        var cut = await OpenAsync("a.png", "b.png");
        Choose(cut, ".ad-dataset", "Tree");
        Move(cut);
        return cut;
    }

    // Nobody can say then which files are the version's own.
    [Theory]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(IOException))]
    public async Task Move_WhenTheVersionCannotBeLookedThrough_EveryOriginalStays(Type error)
    {
        var cut = await OpenForAMoveAsync();
        cut.Instance.FilesIn = _ => throw (Exception)Activator.CreateInstance(error)!;

        Add(cut);

        var end = End(cut)!;
        end.Message.Should().Be("2 added");
        end.Problems.Should().Equal("2 files are in the dataset and still in your gallery.");
        InTheGallery("a.png", "b.png");
        _sets.Bin.Asked.Should().BeEmpty();
    }

    // Review round 2: "cannot tell" was taken for "another file".
    [Fact]
    public async Task Move_OfAFileNobodyCanIdentify_LeavesIt()
    {
        var cut = await OpenForAMoveAsync();
        cut.Instance.IdentityOf = path => path.EndsWith("b.png", StringComparison.Ordinal) ? null : DiffusionNexus.Studio.Core.Files.FileIdentity.Of(path);

        Add(cut);

        var end = End(cut)!;
        end.Message.Should().Be("2 added · 1 moved to the Recycle Bin");
        end.Problems.Should().Equal("1 file is in the dataset and still in your gallery.");
        InTheGallery("b.png");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Move_OfAFileWhoseSizeAndTimeCouldNotBeRead_LeavesIt(bool atAdd)
    {
        var cut = await OpenForAMoveAsync();
        var asked = 0;
        cut.Instance.StampOf = path => path.EndsWith("b.png", StringComparison.Ordinal) && (++asked == 1) == atAdd ? null : AddToDatasetDialog.Stamp.Of(path);

        Add(cut);

        var end = End(cut)!;
        end.Message.Should().Be("2 added · 1 moved to the Recycle Bin");
        end.Problems.Should().Equal("1 file changed while it was added and is still in your gallery.");
        InTheGallery("b.png");
    }

    // Looking through a big version on a slow drive takes a while, and nothing was on screen.
    [Fact]
    public async Task Move_IsOnScreen_WhileTheVersionIsLookedThrough()
    {
        var cut = await OpenForAMoveAsync();
        using var hold = new ManualResetEventSlim();
        cut.Instance.FilesIn = folder => { hold.Wait(TimeSpan.FromSeconds(20)); return Directory.EnumerateFiles(folder); };

        Do(cut, () => { _ = cut.Find(".dlg-go").ClickAsync(new()); });

        Eventually(cut, () => Text(cut, ".dlg-busy").Should().Be("Moving…", "nobody knows yet how many go"));
        _sets.Bin.Asked.Should().BeEmpty();
        hold.Set();
        End(cut)!.Message.Should().Be("2 added · 2 moved to the Recycle Bin");
    }

    // Review round 1: "1 file is in the dataset and still in your gallery" was said of a file that was not there any more.
    [Fact]
    public async Task Move_OfAFileThatSomebodyElseDeletedMeanwhile_SaysNothingOfIt()
    {
        Seed();
        var cut = await OpenAsync("a.png", "b.png");
        Choose(cut, ".ad-dataset", "Tree");
        Move(cut);
        _sets.Bin.Gate = new SemaphoreSlim(0);
        Do(cut, () => { _ = cut.Find(".dlg-go").ClickAsync(new()); });
        await Wait.Until(() => _sets.Bin.Asked.Count == 1, "the first file");
        File.Delete(_sets.Bin.Asked[0] == Item("a.png").Key ? Item("b.png").Key : Item("a.png").Key);

        // The look that follows waits, so the list is as the move left it.
        _settings.LoadGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _sets.Bin.Gate.Release(5);

        var end = End(cut)!;
        _settings.LoadGate.SetResult();
        (end.Message, end.Problems.Count).Should().Be(("2 added · 1 moved to the Recycle Bin", 0));
        In("Tree", 1).Should().Equal("a.png", "b.png");
    }

    // Review round 2: whoever comes back to the window starts a look, and everything that had left the list by then was "moved to the Recycle Bin".
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Move_WhatLeavesTheListForAnotherReason_IsNotCountedAsMoved(bool isFolderAway)
    {
        Seed();
        var second = Path.Combine(_sets.Other, "g2");
        _settings.Settings = _settings.Settings with
        {
            Imported = _settings.Settings.Imported with { GalleryFolders = [new FolderSetting(_gallery.Root, true), new FolderSetting(second, true)] }
        };
        Directory.CreateDirectory(second);
        File.SetCreationTimeUtc(_gallery.Picture("a.png"), new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc));
        foreach (var name in new[] { "b.png", "c.png" }) File.Copy(Path.Combine(_gallery.Root, "a.png"), Path.Combine(second, name));
        var cut = await OpenOnWhatIsThereAsync();
        Choose(cut, ".ad-dataset", "Tree");
        Move(cut);
        _sets.Bin.Gate = new SemaphoreSlim(0);
        Do(cut, () => { _ = cut.Find(".dlg-go").ClickAsync(new()); });
        await Wait.Until(() => _sets.Bin.Asked.Count == 1, "the first file");
        _sets.Bin.Asked.Single().Should().EndWith("a.png");

        if (isFolderAway) Directory.Move(second, second + "-away");
        else File.Move(Path.Combine(second, "c.png"), Path.Combine(second, "renamed.png"));
        await Services.GetRequiredService<IGalleryList>().RefreshAsync();
        _sets.Bin.Gate.Release(5);

        var end = End(cut)!;
        end.Message.Should().Be($"3 added · {(isFolderAway ? 1 : 2)} moved to the Recycle Bin");
        end.Problems.Should().BeEmpty();
        _sets.Bin.Taken.Should().HaveCount(isFolderAway ? 1 : 2);
        In("Tree", 1).Should().Equal("a.png", "b.png", "c.png");
    }

    // What SFW mode hides is never deleted, also when it was shown at "Add".
    [Fact]
    public async Task Move_WhatIsHiddenBeforeItsTurn_StaysInTheGallery()
    {
        Seed();
        var cut = await OpenAsync("a.png", "x.png");
        Choose(cut, ".ad-dataset", "Robot");
        Move(cut);
        Add(cut);
        Eventually(cut, () => cut.FindAll(".clash").Should().HaveCount(1));
        Do(cut, () => cut.FindAll(".clash-all button").Single(b => b.TextContent == "Override").Click());
        _sets.Bin.Gate = new SemaphoreSlim(0);
        Do(cut, () => { _ = cut.Find(".dlg-go").ClickAsync(new()); });
        await Wait.Until(() => _sets.Bin.Asked.Count == 1, "the picture that is replaced");

        await cut.InvokeAsync(() => Session.MarkAsync([Session.View!.Items.Single(i => i.Title == "a.png")], true));
        Switch(cut, ContentMode.Sfw);
        _sets.Bin.Gate.Release(5);

        var end = End(cut)!;
        end.Message.Should().Be("1 added · 1 replaced · 1 moved to the Recycle Bin");
        end.Problems.Should().Equal("1 file is in the dataset and still in your gallery.");
        InTheGallery("a.png");
    }

    /// <summary>The real list, whose next looks each wait for what a test puts here.</summary>
    private sealed class HeldList(IDatasetList inner) : IDatasetList
    {
        public Queue<Task> Holds { get; } = [];

        public DatasetListState Current => inner.Current;

        public event Action? Changed
        {
            add => inner.Changed += value;
            remove => inner.Changed -= value;
        }

        public async Task<DatasetListState> RefreshAsync(CancellationToken ct = default)
        {
            if (Holds.TryDequeue(out var hold)) await hold;
            return await inner.RefreshAsync(ct);
        }
    }
}
