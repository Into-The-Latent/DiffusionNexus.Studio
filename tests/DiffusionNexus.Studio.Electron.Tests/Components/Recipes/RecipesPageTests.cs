using AngleSharp.Dom;
using Bunit;
using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Downloads;
using DiffusionNexus.Studio.Downloads.Civitai;
using DiffusionNexus.Studio.Downloads.Recipes;
using DiffusionNexus.Studio.Electron.Components.Pages.Recipes;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Downloads;
using DiffusionNexus.Studio.Electron.Services.Recipes;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Recipes;

/// <summary>
/// The Recipes page (#49, mockup "8 Recipes"): History and Kept in day groups on the shared grid, a status per card that
/// follows the library, the selection's actions, the search, and the way back from a recipe. The recipes come from a fake
/// store, the library and the queue are fakes, the offers are the real ones. Nothing here calls Civitai.
/// </summary>
public sealed class RecipesPageTests : BunitContext
{
    private const string Root = @"X:\Fixture\Loras";

    // Wednesday 2026-10-28, noon; Monday of that week is the 26th.
    private static readonly DateTimeOffset Now = Local(2026, 10, 28, 12);
    private static readonly DateTimeOffset Today = Local(2026, 10, 28, 9);
    private static readonly DateTimeOffset ThisWeek = Local(2026, 10, 27, 9);
    private static readonly DateTimeOffset EarlierOctober = Local(2026, 10, 5, 9);

    private readonly FakeRecipes _recipes = new();
    private readonly FakeLoraLibrary _library = new();
    private readonly FakeStudioDatabase _database = new();
    private readonly FakeDownloads _downloads = new();
    private readonly FakeContentModeService _mode = new() { Mode = ContentMode.Nsfw };
    private readonly FakeStudioSettingsStore _settings = new();
    private readonly ManualClock _clock = new(Now);

    public RecipesPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _settings.Settings = new StudioSettings(UpdateChannel.Stable,
            Imported: ImportedSettings.None with { LoraFolders = [new(Root, true)] }, LoraSortByCategory: false);

        var offers = new CivitaiOffers(new Mock<ICivitaiClient>(MockBehavior.Strict).Object, _library, _downloads, _settings, new Mock<IApiKeys>().Object);

        Services.AddSingleton<IRecipes>(_recipes);
        Services.AddSingleton<ILoraLibrary>(_library);
        Services.AddSingleton<IStudioDatabase>(_database);
        Services.AddSingleton<IDownloads>(_downloads);
        Services.AddSingleton<TimeProvider>(_clock);
        Services.AddSingleton<IContentModeService>(_mode);
        Services.AddSingleton<IStudioSettingsStore>(_settings);
        Services.AddSingleton<ICivitaiOffers>(offers);
        Services.AddScoped<PageSearch>();
        Services.AddScoped<DownloadsPanelState>();
        Services.AddScoped<RecipesSession>();
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));

        Session.SearchWait = (_, _) => Task.CompletedTask;
        Session.RetryWait = (_, _) => Task.CompletedTask;
    }

    private RecipesSession Session => Services.GetRequiredService<RecipesSession>();

    private PageSearch Search => Services.GetRequiredService<PageSearch>();

    private NavigationManager Navigation => Services.GetRequiredService<NavigationManager>();

    // ---------- helpers ----------

    private static DateTimeOffset Local(int y, int m, int d, int h, int min = 0) =>
        new(new DateTime(y, m, d, h, min, 0, DateTimeKind.Local));

    /// <summary>A LoRA page with one version (id × 10) and one free file of 2 MB.</summary>
    private static CivitaiModel Model(int id, bool earlyAccess = false) => new()
    {
        Id = id,
        Name = $"Model {id}",
        Type = CivitaiModelType.LORA,
        Creator = new CivitaiCreator { Username = "maker" },
        ModelVersions =
        [
            new CivitaiModelVersion
            {
                Id = id * 10,
                ModelId = id,
                Name = $"v{id}",
                BaseModel = "Krea 2",
                PublishedAt = DateTimeOffset.Parse("2026-10-01T00:00:00Z"),
                EarlyAccessDeadline = earlyAccess ? Now.AddDays(7) : null,
                Files =
                [
                    new CivitaiModelFile
                    {
                        Id = id * 100, Name = $"model-{id}.safetensors", SizeKB = 2048, Primary = true,
                        DownloadUrl = $"https://civitai.com/api/download/models/{id * 10}",
                    },
                ],
            },
        ],
    };

    private static CivitaiRecipeResource Uses(CivitaiModel model) =>
        new(model.ModelVersions[0].Id, model.ModelVersions[0], model, new RecipeLoraUse(model.Name, null, 1, null), null);

    private static CivitaiImageRecipe Recipe(long id, int? rating = 1, string? prompt = "a cat", string creator = "someone",
        IReadOnlyList<CivitaiRecipeResource>? resources = null, IReadOnlyList<RecipeLoraUse>? unlinked = null,
        bool picture = true, RecipeFileFormat format = RecipeFileFormat.Png) =>
        new(id,
            new CivitaiModelImage { Id = id, Url = $"https://image.civitai.com/x/{id}.jpeg", Type = "image", BrowsingLevel = rating, Username = creator, BaseModel = "Krea 2" },
            rating,
            picture ? $@"X:\Recipes\{id}\original.png" : null,
            new ImageRecipeData { Format = format, Source = RecipeDataSource.SettingsText, Prompt = prompt },
            resources ?? [],
            unlinked ?? []);

    private void Add(CivitaiImageRecipe recipe, DateTimeOffset pastedAt, bool kept = false, long size = 1024 * 1024) =>
        _recipes.Put(new StoredRecipe(recipe.ImageId, $@"X:\Recipes\{recipe.ImageId}",
            new SavedRecipe(SavedRecipe.CurrentFormat, pastedAt, kept, recipe), size, null));

    private void Broken(long id, long size = 512 * 1024) =>
        _recipes.Put(new StoredRecipe(id, $@"X:\Recipes\{id}", null, size, "recipe.json holds no recipe."));

    private void Newer(long id) =>
        _recipes.Put(new StoredRecipe(id, $@"X:\Recipes\{id}", null, 2048, RecipeStore.NewerFormatText, IsNewerFormat: true));

    private static InstalledLoras Installed(params int[] versionIds) =>
        new(versionIds.ToHashSet(), new HashSet<string>(StringComparer.Ordinal));

    private IRenderedComponent<RecipesPage> RenderPage()
    {
        var cut = Render<RecipesPage>();
        cut.WaitForAssertion(() => cut.FindAll(".rp-tools").Should().ContainSingle());
        return cut;
    }

    private static List<long> Ids(IRenderedComponent<RecipesPage> cut) =>
        [.. cut.FindAll(".rp-card").Select(c => long.Parse(c.GetAttribute("data-id")!, System.Globalization.CultureInfo.InvariantCulture))];

    private static List<string> Headings(IRenderedComponent<RecipesPage> cut) =>
        [.. cut.FindAll(".sgrid-heading").Select(h => h.TextContent)];

    private static IElement Card(IRenderedComponent<RecipesPage> cut, long id) => cut.Find($".rp-card[data-id='{id}']");

    private static IElement Tile(IRenderedComponent<RecipesPage> cut, long id) =>
        cut.FindAll(".sgrid-tile").Single(t => t.QuerySelector($".rp-card[data-id='{id}']") is not null);

    private static void Select(IRenderedComponent<RecipesPage> cut, params long[] ids)
    {
        Tile(cut, ids[0]).Click();
        foreach (var id in ids.Skip(1))
            Tile(cut, id).Click(new MouseEventArgs { CtrlKey = true });
    }

    private static string Status(IRenderedComponent<RecipesPage> cut, long id) => Card(cut, id).QuerySelector(".rp-status")!.TextContent;

    private static IElement Button(IRenderedComponent<RecipesPage> cut, string selector) => cut.Find(selector);

    // ---------- the sidebar ----------

    [Fact]
    public void TheSidebar_HasRecipes_FirstUnderCreate()
    {
        NavItems.All.Where(i => i.Group == NavGroup.Create).Select(i => (i.Title, i.Href, i.Planned))
            .Should().Equal(("Recipes", "recipes", false), ("Image Editor", "image-editor", false), ("Workflows", "workflows", false));
        typeof(RecipesPage).GetCustomAttributes(typeof(RouteAttribute), false).Cast<RouteAttribute>().Single().Template.Should().Be("/recipes");
        SearchKinds.Placeholder(SearchKind.Recipes).Should().Be("Search recipes, or paste a link…");
    }

    // ---------- what it shows ----------

    [Fact]
    public void History_GroupsByDay_NewestFirst()
    {
        Add(Recipe(1), Today);
        Add(Recipe(2), Today.AddHours(1));
        Add(Recipe(3), ThisWeek);
        Add(Recipe(4), EarlierOctober);
        Add(Recipe(5), Local(2025, 12, 24, 10));

        var cut = RenderPage();

        cut.WaitForAssertion(() => Headings(cut).Should().Equal(
            "Today · 2 recipes", "This week · 1 recipe", "October · 1 recipe", "December 2025 · 1 recipe"));
        Ids(cut).Should().Equal(2, 1, 3, 4, 5);
        cut.FindAll(".sgrid-group").Should().HaveCount(4).And.OnlyContain(g => g.GetAttribute("role") == "group");
    }

    [Fact]
    public void Kept_ShowsOnlyKept_AndTheCountsAgree()
    {
        Add(Recipe(1), Today);
        Add(Recipe(2), Today);
        Add(Recipe(3), Today);
        Add(Recipe(4), Today, kept: true);
        Add(Recipe(5, rating: 8), Today, kept: true);

        var cut = RenderPage();
        cut.WaitForAssertion(() => Ids(cut).Should().BeEquivalentTo([1L, 2L, 3L]));
        Button(cut, ".rp-history").TextContent.Should().Be("History 3");
        Button(cut, ".rp-kept").TextContent.Should().Be("★ Kept 2");

        Button(cut, ".rp-kept").Click();

        Ids(cut).Should().BeEquivalentTo([4L, 5L]);
        Button(cut, ".rp-kept").GetAttribute("aria-pressed").Should().Be("true");
        cut.FindAll(".rp-clear").Should().BeEmpty("Clear history is History's");

        // The counts are of what the content mode shows.
        _mode.SetModeAsync(ContentMode.Sfw);
        cut.WaitForAssertion(() => Button(cut, ".rp-kept").TextContent.Should().Be("★ Kept 1"));
        Ids(cut).Should().Equal(4);
    }

    [Fact]
    public void TheCounter_NamesAllRecipesAndTheirSize()
    {
        Add(Recipe(1), Today, size: 1024 * 1024);
        Add(Recipe(2, rating: 8), Today, kept: true, size: 512 * 1024);
        Broken(3, size: 512 * 1024);
        _mode.Mode = ContentMode.Sfw;

        var cut = RenderPage();

        cut.WaitForAssertion(() => cut.Find(".rp-counter").TextContent.Should().Be("3 recipes · 2.0 MB on disk · 1 hidden by SFW mode"));
        _recipes.Put(new StoredRecipe(3, @"X:\Recipes\3", null, 0, "gone"));
        _recipes.SetKeptNow(2, false);
        cut.WaitForAssertion(() => cut.Find(".rp-counter").TextContent.Should().Be("3 recipes · 1.5 MB on disk · 1 hidden by SFW mode"), TimeSpan.FromSeconds(3));
    }

    // Review round 1: History + Kept + hidden is the counter's number, in both views, with or without a search.
    [Theory]
    [InlineData("History", "")]
    [InlineData("Kept", "")]
    [InlineData("History", "cat")]
    [InlineData("Kept", "dog")]
    public async Task SfwMode_TheNumbersAddUp(string view, string search)
    {
        Add(Recipe(1, prompt: "a cat"), Today);
        Add(Recipe(2, rating: 8, prompt: "a dog"), Today, kept: true);
        Add(Recipe(3, rating: 8, prompt: "a bird"), Today);
        Add(Recipe(4, prompt: "a fish"), Today, kept: true);
        Broken(5, size: 1024 * 1024);
        _mode.Mode = ContentMode.Sfw;
        var cut = RenderPage();
        if (view == "Kept")
            Button(cut, ".rp-kept").Click();
        if (search.Length > 0)
            await cut.InvokeAsync(() => Search.SetText(search));

        cut.WaitForAssertion(() => cut.Find(".rp-counter").TextContent.Should().Be("5 recipes · 5.0 MB on disk · 2 hidden by SFW mode"));
        Button(cut, ".rp-history").TextContent.Should().Be("History 2");
        Button(cut, ".rp-kept").TextContent.Should().Be("★ Kept 1");

        await _mode.SetModeAsync(ContentMode.Nsfw);
        cut.WaitForAssertion(() => cut.Find(".rp-counter").TextContent.Should().Be("5 recipes · 5.0 MB on disk"));
        Button(cut, ".rp-history").TextContent.Should().Be("History 3");
        Button(cut, ".rp-kept").TextContent.Should().Be("★ Kept 2");
    }

    // Review round 2: the counter names what the mode hides in both views, the note under it names its view.
    [Theory]
    [InlineData("History", "1 NSFW recipe in History hidden by SFW mode")]
    [InlineData("Kept", "2 NSFW recipes in Kept hidden by SFW mode")]
    public void SfwMode_TheNoteNamesItsView(string view, string note)
    {
        Add(Recipe(1, prompt: "a cat"), Today);
        Add(Recipe(2, rating: 8, prompt: "a dog"), Today, kept: true);
        Add(Recipe(3, rating: 8, prompt: "a bird"), Today);
        Add(Recipe(4, rating: 8, prompt: "a fish"), Today, kept: true);
        _mode.Mode = ContentMode.Sfw;
        var cut = RenderPage();
        if (view == "Kept")
            Button(cut, ".rp-kept").Click();

        cut.WaitForAssertion(() => cut.Find(".rp-hidden").TextContent.Should().Be(note));
        cut.Find(".rp-counter").TextContent.Should().Be("4 recipes · 4.0 MB on disk · 3 hidden by SFW mode");
    }

    [Fact]
    public void TheCounter_SaysRecipeForOne()
    {
        Add(Recipe(1), Today, size: 2048);

        var cut = RenderPage();

        cut.WaitForAssertion(() => cut.Find(".rp-counter").TextContent.Should().Be("1 recipe · 2 KB on disk"));
    }

    [Fact]
    public void ACard_ShowsTitleBylineBadgeAndStatus()
    {
        var installed = Model(10);
        var missing = Model(20);
        Add(Recipe(1, prompt: "a red dragon\nsecond line", resources: [Uses(installed)]), Today);
        Add(Recipe(2, rating: 8, resources: [Uses(missing)]), Today);
        Add(Recipe(3, picture: false), Today);
        Add(Recipe(4, format: RecipeFileFormat.Video, picture: false), Today);
        _library.Installed = Installed(100);

        var cut = RenderPage();

        cut.WaitForAssertion(() => Status(cut, 1).Should().Be("Ready: all LoRAs are here"));
        var card = Card(cut, 1);
        card.QuerySelector(".rp-title")!.TextContent.Should().Be("a red dragon");
        card.QuerySelector(".rp-by")!.TextContent.Should().Be("someone · 09:00");
        card.QuerySelector(".rp-base")!.TextContent.Should().Be("Krea 2");
        card.QuerySelector(".rp-rating")!.TextContent.Should().Be("SFW · PG");
        card.QuerySelector(".rp-status")!.ClassList.Should().Contain("ok");
        card.QuerySelector(".rp-img")!.GetAttribute("src").Should().Be("/recipes/pictures/1?size=thumb", "a card never loads the original");
        card.QuerySelector(".rp-star")!.TextContent.Should().Be("☆");
        card.QuerySelector(".rp-star")!.GetAttribute("title").Should().Be("Keep this recipe: clearing the history leaves it alone");

        Status(cut, 2).Should().Be("1 of 1 LoRAs missing");
        Card(cut, 2).QuerySelector(".rp-status")!.ClassList.Should().Contain("miss");
        Card(cut, 2).QuerySelector(".rp-rating")!.TextContent.Should().Be("NSFW · X");
        Status(cut, 3).Should().Be("No LoRAs");
        Card(cut, 3).QuerySelector(".rp-nopic")!.TextContent.Should().Be("No picture");
        Card(cut, 4).QuerySelector(".rp-nopic")!.TextContent.Should().Be("Video post");
    }

    [Fact]
    public void AFailedResource_IsRed()
    {
        Add(Recipe(1, resources: [new CivitaiRecipeResource(7, null, null, null, "429 Too Many Requests")]), Today);

        var cut = RenderPage();

        cut.WaitForAssertion(() => Status(cut, 1).Should().Be("1 resource could not be loaded"));
        Card(cut, 1).QuerySelector(".rp-status")!.ClassList.Should().Contain("fail");
    }

    // ---------- what is installed ----------

    [Fact]
    public void BeforeTheLibraryIsKnown_CardsSayChecking_AndNothingCanBeDownloaded()
    {
        Add(Recipe(1, resources: [Uses(Model(10))]), Today);
        var gate = new TaskCompletionSource();
        _library.InstalledGate = gate.Task;

        var cut = RenderPage();
        cut.WaitForAssertion(() => Status(cut, 1).Should().Be("Checking your library"));
        Select(cut, 1);

        var download = Button(cut, ".rp-download");
        download.HasAttribute("disabled").Should().BeTrue();
        download.TextContent.Should().Be("Download missing LoRAs");

        gate.SetResult();
        cut.WaitForAssertion(() => Status(cut, 1).Should().Be("1 of 1 LoRAs missing"));
        Button(cut, ".rp-download").TextContent.Should().Be("Download missing LoRAs (1)");
        Button(cut, ".rp-download").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void ALoraThatArrives_TurnsItsCardToReady_WithoutReadingTheStore()
    {
        Add(Recipe(1, resources: [Uses(Model(10)), Uses(Model(20))]), Today);
        _library.Installed = Installed(100);
        var cut = RenderPage();
        cut.WaitForAssertion(() => Status(cut, 1).Should().Be("1 of 2 LoRAs missing"));
        var reads = _recipes.ListCalls;

        // Its last LoRA arrived: the queue's job is done, the library has it.
        _library.Installed = Installed(100, 200);
        _downloads.RaiseChanged();

        cut.WaitForAssertion(() => Status(cut, 1).Should().Be("Ready: all LoRAs are here"));
        _recipes.ListCalls.Should().Be(reads, "the cards are judged again from memory");

        _library.Installed = Installed(100);
        _library.RaiseCardsChanged();
        cut.WaitForAssertion(() => Status(cut, 1).Should().Be("1 of 2 LoRAs missing"));
        _recipes.ListCalls.Should().Be(reads);
    }

    [Fact]
    public void ACardRendersAgain_OnlyWhenItsValuesOrItsStatusChanged()
    {
        Add(Recipe(1, resources: [Uses(Model(10))]), Today);
        Add(Recipe(2, resources: [Uses(Model(20))]), Today);
        var cut = RenderPage();
        cut.WaitForAssertion(() => Status(cut, 1).Should().Be("1 of 1 LoRAs missing"));
        IRenderedComponent<RecipeCard> CardOf(long id) => cut.FindComponents<RecipeCard>().Single(c => c.Instance.Item.ImageId == id);
        var one = CardOf(1).RenderCount;
        var two = CardOf(2).RenderCount;

        Select(cut, 1, 2);
        _library.Installed = Installed(100);
        _library.RaiseCardsChanged();

        cut.WaitForAssertion(() => Status(cut, 1).Should().Be("Ready: all LoRAs are here"));
        CardOf(1).RenderCount.Should().Be(one + 1);
        CardOf(2).RenderCount.Should().Be(two, "neither a selection click nor another card's status renders it");
    }

    // Review round 2: a day group keeps its element when only its count changes, so the cards in it keep their components
    // (and their pictures): a star or a search renders the cards it touches, not every card of the group.
    private Dictionary<long, RecipeCard> CardComponents(IRenderedComponent<RecipesPage> cut) =>
        cut.FindComponents<RecipeCard>().ToDictionary(c => c.Instance.Item.ImageId, c => c.Instance);

    [Fact]
    public void AStarOnOneCard_DoesNotRebuildTheOtherCardsOfItsGroup()
    {
        Add(Recipe(1), Today);
        Add(Recipe(2), Today.AddMinutes(1));
        Add(Recipe(3), Today.AddMinutes(2));
        var cut = RenderPage();
        cut.WaitForAssertion(() => Ids(cut).Should().HaveCount(3));
        var before = CardComponents(cut);

        Card(cut, 1).QuerySelector(".rp-star")!.Click();
        cut.WaitForAssertion(() => Headings(cut).Should().Equal("Today · 2 recipes"));

        var after = CardComponents(cut);
        after.Keys.Should().BeEquivalentTo([2L, 3L]);
        after.Where(a => !ReferenceEquals(before[a.Key], a.Value)).Should().BeEmpty("cards 2 and 3 did not change");
    }

    [Fact]
    public async Task ASearch_DoesNotRebuildTheCardsItKeeps()
    {
        Add(Recipe(1, prompt: "a cat"), Today);
        Add(Recipe(2, prompt: "a cat too"), Today.AddMinutes(1));
        Add(Recipe(3, prompt: "a dog"), Today.AddMinutes(2));
        var cut = RenderPage();
        cut.WaitForAssertion(() => Ids(cut).Should().HaveCount(3));
        var before = CardComponents(cut);

        await cut.InvokeAsync(() => Search.SetText("cat"));
        cut.WaitForAssertion(() => Headings(cut).Should().Equal("Today · 2 recipes"));

        var after = CardComponents(cut);
        after.Keys.Should().BeEquivalentTo([1L, 2L]);
        after.Where(a => !ReferenceEquals(before[a.Key], a.Value)).Should().BeEmpty();
    }

    // ---------- keeping ----------

    [Fact]
    public void TheStar_KeepsOneCard_AndDoesNotOpenIt()
    {
        Add(Recipe(1), Today);
        Add(Recipe(2), Today);
        Navigation.NavigateTo("recipes");
        var cut = RenderPage();
        cut.WaitForAssertion(() => Ids(cut).Should().HaveCount(2));
        // The store's read waits, so the card is still in this view when the selection is looked at: a kept card leaves
        // History, and the selection with it, which would hide a star that selects (review round 1, mutation M16).
        var read = new TaskCompletionSource();
        _recipes.ListGate = read;

        Card(cut, 1).QuerySelector(".rp-star")!.Click();

        // A click waits only when the renderer is free: one of the first reads' renders may still be on its way (review
        // round 2), so every look after a click waits for what the click did.
        cut.WaitForAssertion(() => _recipes.KeptCalls.Should().ContainSingle().Which.Should().BeEquivalentTo((new long[] { 1 }, true)));
        Ids(cut).Should().Equal([1, 2], "the store has not been read again yet");
        Session.Selection.Count.Should().Be(0, "the star never selects");
        Tile(cut, 1).ClassList.Should().NotContain("sel");
        Navigation.Uri.Should().EndWith("/recipes", "the star never opens");

        _recipes.ListGate = null;
        read.SetResult();
        cut.WaitForAssertion(() => Ids(cut).Should().Equal(2));
        Session.Selection.Count.Should().Be(0);
        Button(cut, ".rp-kept").TextContent.Should().Be("★ Kept 1");

        Button(cut, ".rp-kept").Click();
        cut.WaitForAssertion(() => Card(cut, 1).QuerySelector(".rp-star")!.TextContent.Should().Be("★"));
        Card(cut, 1).QuerySelector(".rp-star")!.Click();
        cut.WaitForAssertion(() => Ids(cut).Should().BeEmpty());
        _recipes.KeptCalls[^1].Kept.Should().BeFalse();
    }

    // Review round 1: a star click while another action runs is never lost without a word: the star is off meanwhile.
    [Fact]
    public void WhileADeleteRuns_TheStarIsOff_AndAfterwardsItWorks()
    {
        Add(Recipe(1), Today);
        Add(Recipe(2), Today, kept: true);
        Add(Recipe(3), Today);
        var cut = RenderPage();
        cut.WaitForAssertion(() => Ids(cut).Should().HaveCount(2));
        Button(cut, ".rp-clear").Click();
        // "Clear history…" reads the store again after Yes; that read waits.
        var read = new TaskCompletionSource();
        _recipes.ListGate = read;

        cut.WaitForAssertion(() => cut.FindAll(".dlg-go").Should().ContainSingle());
        cut.Find(".dlg-go").Click();

        cut.WaitForAssertion(() => Card(cut, 1).QuerySelector(".rp-star")!.HasAttribute("disabled").Should().BeTrue());
        Card(cut, 3).QuerySelector(".rp-star")!.HasAttribute("disabled").Should().BeTrue();

        _recipes.ListGate = null;
        read.SetResult();
        cut.WaitForAssertion(() => Ids(cut).Should().BeEmpty());
        Button(cut, ".rp-kept").Click();
        cut.WaitForAssertion(() => Card(cut, 2).QuerySelector(".rp-star")!.HasAttribute("disabled").Should().BeFalse());
        Card(cut, 2).QuerySelector(".rp-star")!.Click();
        cut.WaitForAssertion(() => _recipes.KeptCalls.Should().ContainSingle().Which.Should().BeEquivalentTo((new long[] { 2 }, false)));
    }

    [Fact]
    public void KeepSelected_MovesThemToKept()
    {
        Add(Recipe(1), Today);
        Add(Recipe(2), Today);
        Add(Recipe(3), Today);
        var cut = RenderPage();
        cut.WaitForAssertion(() => Ids(cut).Should().HaveCount(3));
        Select(cut, 1, 2);

        Button(cut, ".rp-keep").Click();

        cut.WaitForAssertion(() => Ids(cut).Should().Equal(3));
        _recipes.KeptCalls.Single().Ids.Should().BeEquivalentTo([1L, 2L]);
        _recipes.KeptCalls.Single().Kept.Should().BeTrue();
        Button(cut, ".rp-history").TextContent.Should().Be("History 1");
        Button(cut, ".rp-kept").TextContent.Should().Be("★ Kept 2");
    }

    [Fact]
    public void MoveBackToHistory_DoesSo()
    {
        Add(Recipe(1), Today, kept: true);
        Add(Recipe(2), Today, kept: true);
        var cut = RenderPage();
        Button(cut, ".rp-kept").Click();
        cut.WaitForAssertion(() => Ids(cut).Should().HaveCount(2));
        cut.FindAll(".rp-keep").Should().BeEmpty();
        Select(cut, 1);

        Button(cut, ".rp-unkeep").Click();

        cut.WaitForAssertion(() => Ids(cut).Should().Equal(2));
        _recipes.KeptCalls.Single().Should().BeEquivalentTo((new long[] { 1 }, false));
        Button(cut, ".rp-history").TextContent.Should().Be("History 1");
    }

    [Fact]
    public void AFileLockedWhileKeeping_SaysSo()
    {
        Add(Recipe(1), Today);
        Add(Recipe(2), Today);
        _recipes.Locked.Add(2);
        var cut = RenderPage();
        cut.WaitForAssertion(() => Ids(cut).Should().HaveCount(2));
        Select(cut, 1, 2);

        Button(cut, ".rp-keep").Click();

        cut.WaitForAssertion(() => Ids(cut).Should().Equal(2));
        cut.Find(".rp-problem").TextContent.Should().StartWith("Could not change the recipe: ").And.Contain("being used by another process");

        // The next action starts without the old sentence.
        Button(cut, ".rp-kept").Click();
        cut.FindAll(".rp-problem").Should().BeEmpty();
    }

    // ---------- downloading ----------

    [Fact]
    public void DownloadMissing_AsksEachLoraOnce_AndToasts()
    {
        var foo = Model(10);
        var bar = Model(20);
        Add(Recipe(1, resources: [Uses(foo), Uses(bar)]), Today);
        Add(Recipe(2, resources: [Uses(foo)]), Today);
        var cut = RenderPage();
        cut.WaitForAssertion(() => Status(cut, 2).Should().Be("1 of 1 LoRAs missing"));
        Select(cut, 1, 2);
        Button(cut, ".rp-download").TextContent.Should().Be("Download missing LoRAs (2)");
        Button(cut, ".rp-download").GetAttribute("title").Should().Be("Downloads the LoRAs these recipes are missing, each once.");

        Button(cut, ".rp-download").Click();

        cut.WaitForAssertion(() => _downloads.Added.Should().ContainSingle());
        _downloads.Added[0].Select(r => r.Url).Should().BeEquivalentTo(
            ["https://civitai.com/api/download/models/100", "https://civitai.com/api/download/models/200"]);
        // As the settings say (#71, review round 1): the LoRA folder with the base model's subfolder, the category tick being off here.
        _downloads.Added[0].Should().OnlyContain(r => r.AskedBy == "Recipes" && r.TargetDirectory == Root + @"\Krea 2");
        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Contain("2 downloads added").And.Contain("Show"));
        Session.Selection.Count.Should().Be(2, "the selection stays");
    }

    // Review round 1: two recipes need two versions of one LoRA; the older recipe's saved model lists only the older version.
    [Fact]
    public void DownloadMissing_TwoSnapshotsOfOneModel_AddsWhatTheButtonSays()
    {
        var old = Model(10);
        var v2 = old.ModelVersions[0] with
        {
            Id = 101,
            Name = "v2",
            Files = [old.ModelVersions[0].Files[0] with { Id = 1001, Name = "model-10-v2.safetensors", DownloadUrl = "https://civitai.com/api/download/models/101" }],
        };
        var newer = old with { ModelVersions = [v2, old.ModelVersions[0]] };
        Add(Recipe(1, resources: [Uses(old)]), Today);
        Add(Recipe(2, resources: [new CivitaiRecipeResource(101, v2, newer, new RecipeLoraUse("Model 10", null, 1, null), null)]), Today.AddHours(-2));
        var cut = RenderPage();
        cut.WaitForAssertion(() => Status(cut, 2).Should().Be("1 of 1 LoRAs missing"));
        Select(cut, 1, 2);
        cut.WaitForAssertion(() => Button(cut, ".rp-download").TextContent.Should().Be("Download missing LoRAs (2)"));

        Button(cut, ".rp-download").Click();

        cut.WaitForAssertion(() => _downloads.Added.Should().ContainSingle());
        _downloads.Added[0].Select(r => r.Url).Should().BeEquivalentTo(
            ["https://civitai.com/api/download/models/100", "https://civitai.com/api/download/models/101"]);
        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Contain("2 downloads added"));
    }

    [Fact]
    public void DownloadMissing_NamesWhatIsLeftOut()
    {
        Add(Recipe(1, resources: [Uses(Model(30, earlyAccess: true))], unlinked: [new RecipeLoraUse("private", "private.safetensors", 1, null)]), Today);
        Add(Recipe(2, resources: [new CivitaiRecipeResource(7, null, null, null, "429 Too Many Requests")]), Today);
        Add(Recipe(3, resources: [Uses(Model(10))]), Today);
        var cut = RenderPage();
        cut.WaitForAssertion(() => Status(cut, 3).Should().Be("1 of 1 LoRAs missing"));

        Select(cut, 1, 2);

        var download = Button(cut, ".rp-download");
        download.TextContent.Should().Be("Download missing LoRAs (0)");
        download.HasAttribute("disabled").Should().BeTrue();
        download.GetAttribute("title").Should().Be("1 not on Civitai, 1 could not be loaded, 1 in early access or paid");

        Select(cut, 2, 3);
        Button(cut, ".rp-download").TextContent.Should().Be("Download missing LoRAs (1)");
        Button(cut, ".rp-download").GetAttribute("title").Should().Be("1 could not be loaded");
    }

    // ---------- deleting ----------

    [Fact]
    public void Delete_AsksFirst_AndNoMeansNo()
    {
        Add(Recipe(1), Today, size: 2 * 1024 * 1024);
        var cut = RenderPage();
        cut.WaitForAssertion(() => Ids(cut).Should().HaveCount(1));
        Select(cut, 1);

        Button(cut, ".rp-delete").Click();

        cut.Find(".dlg h3").TextContent.Should().Be("Delete recipes");
        cut.Find(".rp-question").TextContent.Should().Be("Delete 1 recipe? This frees 2.0 MB. The pictures are removed from disk.");
        cut.Find(".dlg-cancel").Click();

        cut.FindAll(".dlg").Should().BeEmpty();
        _recipes.DeleteCalls.Should().BeEmpty();
        Ids(cut).Should().Equal(1);
    }

    [Fact]
    public void Delete_Yes_Deletes_AndSaysWhatFailed()
    {
        Add(Recipe(1), Today);
        Add(Recipe(2), Today);
        Add(Recipe(3), Today);
        _recipes.Locked.Add(2);
        var cut = RenderPage();
        cut.WaitForAssertion(() => Ids(cut).Should().HaveCount(3));
        Select(cut, 1, 2);

        Button(cut, ".rp-delete").Click();
        cut.Find(".rp-question").TextContent.Should().Be("Delete 2 recipes? This frees 2.0 MB. The pictures are removed from disk.");
        cut.Find(".dlg-go").Click();

        cut.WaitForAssertion(() => Ids(cut).Should().BeEquivalentTo([2L, 3L]));
        _recipes.DeleteCalls.Single().Should().BeEquivalentTo([1L, 2L]);
        cut.Find(".rp-problem").TextContent.Should().Be("Could not delete 1 recipe: The file is in use.");
    }

    // Review round 3 of #49: no sentence of a delete names a path, also when the service fails as nobody foresaw.
    [Fact]
    public void Delete_ThatThrows_SaysSoPlainly_WithoutTheErrorsText()
    {
        Add(Recipe(1), Today);
        Add(Recipe(2), Today);
        _recipes.DeleteThrows = new IOException(@"Could not find a part of the path 'C:\Users\x\Recipes\1'.");
        var cut = RenderPage();
        cut.WaitForAssertion(() => Ids(cut).Should().HaveCount(2));
        Select(cut, 1, 2);

        Button(cut, ".rp-delete").Click();
        cut.Find(".dlg-go").Click();

        cut.WaitForAssertion(() => cut.Find(".rp-problem").TextContent.Should()
            .Be("Could not delete 2 recipes: they could not be removed from disk. Try again in a moment."));
    }

    [Fact]
    public void ClearHistory_LeavesKeptAndUnreadable()
    {
        Add(Recipe(1), Today);
        Add(Recipe(2), Today);
        Add(Recipe(3), Today, kept: true);
        Broken(4);
        var cut = RenderPage();
        cut.WaitForAssertion(() => Ids(cut).Should().HaveCount(3));

        Button(cut, ".rp-clear").Click();

        cut.Find(".dlg h3").TextContent.Should().Be("Clear history");
        cut.Find(".rp-question").TextContent.Should().Be(
            "Delete all 2 recipes in History? This frees 2.0 MB. Kept recipes are not touched. 1 unreadable recipe is not touched.");
        cut.Find(".dlg-go").Click();

        cut.WaitForAssertion(() => Ids(cut).Should().Equal(4));
        _recipes.DeleteCalls.Single().Should().BeEquivalentTo([1L, 2L]);
        _recipes.Stored.Select(r => r.ImageId).Should().BeEquivalentTo([3L, 4L]);
        Button(cut, ".rp-history").TextContent.Should().Be("History 1");
        Button(cut, ".rp-clear").HasAttribute("disabled").Should().BeTrue("only the unreadable one is left");
    }

    [Fact]
    public void ClearHistory_SaysHowManyUnreadable_InThePlural()
    {
        Add(Recipe(1), Today);
        Broken(4);
        Broken(5);
        var cut = RenderPage();
        cut.WaitForAssertion(() => Ids(cut).Should().HaveCount(3));

        Button(cut, ".rp-clear").Click();

        cut.Find(".rp-question").TextContent.Should().EndWith("Kept recipes are not touched. 2 unreadable recipes are not touched.");
    }

    [Fact]
    public void ClearHistory_NamesTheHiddenNsfwOnes()
    {
        Add(Recipe(1), Today);
        Add(Recipe(2, rating: 8), Today);
        Add(Recipe(3, rating: null), Today);
        _mode.Mode = ContentMode.Sfw;
        var cut = RenderPage();
        cut.WaitForAssertion(() => Ids(cut).Should().Equal(1));

        Button(cut, ".rp-clear").Click();

        cut.Find(".rp-question").TextContent.Should().Be(
            "Delete all 3 recipes in History? This frees 3.0 MB. Kept recipes are not touched. 2 of them are NSFW recipes that SFW mode hides.");
        cut.Find(".dlg-go").Click();

        cut.WaitForAssertion(() => _recipes.DeleteCalls.Single().Should().BeEquivalentTo([1L, 2L, 3L]));
    }

    [Fact]
    public void ClearHistory_ARecipeKeptWhileTheQuestionIsOpen_Survives()
    {
        Add(Recipe(1), Today);
        Add(Recipe(2), Today);
        var cut = RenderPage();
        cut.WaitForAssertion(() => Ids(cut).Should().HaveCount(2));
        Button(cut, ".rp-clear").Click();

        // Kept meanwhile (the recipe's own page in another window, say).
        _recipes.SetKeptNow(2, true);
        cut.Find(".dlg-go").Click();

        cut.WaitForAssertion(() => _recipes.DeleteCalls.Should().ContainSingle());
        _recipes.DeleteCalls.Single().Should().Equal(1);
        _recipes.Stored.Select(r => r.ImageId).Should().Equal(2);
    }

    [Fact]
    public void ABrokenCard_SaysSo_HasNoStar_AndCanBeDeleted()
    {
        Add(Recipe(1), Today);
        Broken(9);
        var cut = RenderPage();
        cut.WaitForAssertion(() => Ids(cut).Should().Contain(9));

        var card = Card(cut, 9);
        card.QuerySelector(".rp-title")!.TextContent.Should().Be("Recipe could not be read");
        card.QuerySelector(".rp-by")!.TextContent.Should().Be("recipe.json holds no recipe.");
        card.QuerySelector(".rp-star").Should().BeNull();
        card.QuerySelector(".rp-status").Should().BeNull();
        card.QuerySelector("button").Should().BeNull("it cannot be opened or kept");

        Select(cut, 9);
        Button(cut, ".rp-keep").HasAttribute("disabled").Should().BeTrue();
        Button(cut, ".rp-delete").Click();
        cut.Find(".dlg-go").Click();

        cut.WaitForAssertion(() => Ids(cut).Should().Equal(1));
        _recipes.DeleteCalls.Single().Should().Equal(9);
    }

    [Fact]
    public void ANewerFormatRecipe_IsLeftAlone_AndTheLineSaysSo()
    {
        Add(Recipe(1), Today);
        Add(Recipe(2), Today);
        Newer(9);
        var cut = RenderPage();
        cut.WaitForAssertion(() => Ids(cut).Should().Contain(9));

        Card(cut, 9).QuerySelector(".rp-by")!.TextContent.Should().Be("Made by a newer version of DiffusionNexus Studio");
        Card(cut, 9).QuerySelector(".rp-star").Should().BeNull();

        Select(cut, 1, 9);
        Button(cut, ".rp-keep").Click();

        cut.WaitForAssertion(() => _recipes.KeptCalls.Should().ContainSingle());
        _recipes.KeptCalls.Single().Ids.Should().Equal(1);
        Button(cut, ".rp-clear").Click();
        cut.Find(".rp-question").TextContent.Should().Contain("1 unreadable recipe is not touched.");
    }

    // ---------- the content mode ----------

    [Fact]
    public void SfwMode_HidesAndCounts()
    {
        Add(Recipe(1), Today);
        Add(Recipe(2, rating: 8), Today);
        Add(Recipe(3, rating: null), Today);
        Broken(4);
        _mode.Mode = ContentMode.Sfw;

        var cut = RenderPage();

        cut.WaitForAssertion(() => Ids(cut).Should().BeEquivalentTo([1L, 4L]));
        cut.Find(".rp-hidden").TextContent.Should().Be("2 NSFW recipes in History hidden by SFW mode");
        Button(cut, ".rp-history").TextContent.Should().Be("History 2");

        _mode.SetModeAsync(ContentMode.Nsfw);
        cut.WaitForAssertion(() => Ids(cut).Should().HaveCount(4));
        cut.FindAll(".rp-hidden").Should().BeEmpty();

        _recipes.Put(new StoredRecipe(3, @"X:\Recipes\3", new SavedRecipe(1, Today, false, Recipe(3, rating: 1)), 10, null));
        _mode.SetModeAsync(ContentMode.Sfw);
        _recipes.RaiseChanged(3);
        cut.WaitForAssertion(() => cut.Find(".rp-hidden").TextContent.Should().Be("1 NSFW recipe in History hidden by SFW mode"));
    }

    // ---------- the search ----------

    [Fact]
    public async Task Typing_FiltersAfterThePause_WithoutReadingTheStore()
    {
        Add(Recipe(1, prompt: "A Red Dragon", creator: "alice"), Today);
        Add(Recipe(2, prompt: "forest", creator: "Bob"), Today);
        Add(Recipe(3, prompt: "city", resources: [Uses(Model(10))]), Today);
        var pause = new TaskCompletionSource();
        var asked = new List<TimeSpan>();
        Session.SearchWait = (wait, ct) =>
        {
            asked.Add(wait);
            return pause.Task.WaitAsync(ct);
        };
        var cut = RenderPage();
        cut.WaitForAssertion(() => Ids(cut).Should().HaveCount(3));
        var reads = _recipes.ListCalls;

        await cut.InvokeAsync(() => Search.SetText("dragon"));

        Ids(cut).Should().HaveCount(3, "the page waits for the typing to pause");
        pause.SetResult();
        cut.WaitForAssertion(() => Ids(cut).Should().Equal(1));
        asked.Should().Equal(TimeSpan.FromMilliseconds(250));
        cut.Find(".search-note").TextContent.Should().StartWith("1 of 3 recipes matches \"dragon\"");

        await cut.InvokeAsync(() => Search.SetText("model 10"));
        cut.WaitForAssertion(() => Ids(cut).Should().Equal(3));
        await cut.InvokeAsync(() => Search.SetText("BOB"));
        cut.WaitForAssertion(() => Ids(cut).Should().Equal(2));
        await cut.InvokeAsync(() => Search.Clear());
        cut.WaitForAssertion(() => Ids(cut).Should().HaveCount(3));
        cut.FindAll(".search-note").Should().BeEmpty();
        _recipes.ListCalls.Should().Be(reads, "typing never reads the store");
    }

    [Theory]
    [InlineData("history", "No recipes yet. Paste the link of a Civitai picture into the search box and it lands here.", null)]
    [InlineData("kept", "Nothing kept yet. Use ★ on a recipe to keep it.", null)]
    [InlineData("no match", "No recipe matches.", null)]
    [InlineData("no match, hidden", "No recipe matches.", "1 NSFW recipe in History hidden by SFW mode")]
    public async Task EmptyStates_SayWhy(string state, string empty, string? hidden)
    {
        switch (state)
        {
            case "kept":
                Add(Recipe(1), Today);
                break;
            case "no match":
                Add(Recipe(1, prompt: "forest"), Today);
                break;
            case "no match, hidden":
                Add(Recipe(1, prompt: "forest"), Today);
                Add(Recipe(2, prompt: "a dragon", rating: 8), Today);
                _mode.Mode = ContentMode.Sfw;
                break;
        }

        var cut = RenderPage();
        if (state == "kept")
            Button(cut, ".rp-kept").Click();
        if (state.StartsWith("no match", StringComparison.Ordinal))
            await cut.InvokeAsync(() => Search.SetText("dragon"));

        cut.WaitForAssertion(() => cut.Find(".rp-empty").TextContent.Should().Be(empty));
        if (hidden is null)
            cut.FindAll(".rp-hidden").Should().BeEmpty();
        else
            cut.Find(".rp-hidden").TextContent.Should().Be(hidden);
    }

    // ---------- the store changes ----------

    [Fact]
    public void ANewRecipe_AppearsUnderToday()
    {
        Add(Recipe(1), ThisWeek);
        Add(Recipe(2), EarlierOctober);
        var cut = RenderPage();
        cut.WaitForAssertion(() => Headings(cut).Should().Equal("This week · 1 recipe", "October · 1 recipe"));

        Add(Recipe(3), Today);
        _recipes.RaiseChanged(3);
        cut.WaitForAssertion(() => Headings(cut).Should().Equal("Today · 1 recipe", "This week · 1 recipe", "October · 1 recipe"));

        // A re-paste moves its date.
        Add(Recipe(2), Today.AddHours(1));
        _recipes.RaiseChanged(2);
        cut.WaitForAssertion(() => Headings(cut).Should().Equal("Today · 2 recipes", "This week · 1 recipe"));
        Ids(cut).Should().Equal(2, 3, 1);
    }

    [Fact]
    public void QuickChanges_AreReadAtMostTwice()
    {
        Add(Recipe(1), Today);
        var cut = RenderPage();
        cut.WaitForAssertion(() => Ids(cut).Should().HaveCount(1));
        var before = _recipes.ListCalls;
        var gate = new TaskCompletionSource();
        _recipes.ListGate = gate;

        for (var i = 0; i < 20; i++)
        {
            Add(Recipe(100 + i), Today);
            _recipes.RaiseChanged(100 + i);
        }

        _recipes.ListGate = null;
        gate.SetResult();

        cut.WaitForAssertion(() => Ids(cut).Should().HaveCount(21));
        (_recipes.ListCalls - before).Should().BeInRange(1, 2);
    }

    // Review round 1: a failed read is never "No recipes yet".
    [Fact]
    public void AFailedFirstRead_SaysWhy_AndTryAgainReads()
    {
        Add(Recipe(1), Today);
        var gate = new TaskCompletionSource();
        gate.SetException(new UnauthorizedAccessException("Access to the path 'Recipes' is denied."));
        _recipes.ListGate = gate;

        var cut = Render<RecipesPage>();

        cut.WaitForAssertion(() => cut.Find(".rp-unreadable").TextContent.Should()
            .Be("The recipes could not be read: Access to the path 'Recipes' is denied. Try again"));
        cut.FindAll(".rp-empty").Should().BeEmpty();
        cut.FindAll(".rp-card").Should().BeEmpty();
        cut.FindAll(".rp-counter").Should().BeEmpty("no counter of zeros");
        cut.FindAll(".rp-history").Should().BeEmpty();
        cut.FindAll(".rp-loading").Should().BeEmpty();

        _recipes.ListGate = null;
        cut.Find(".rp-unreadable .text-button").Click();

        cut.WaitForAssertion(() => Ids(cut).Should().Equal(1));
        cut.FindAll(".rp-unreadable").Should().BeEmpty();
    }

    [Fact]
    public void ALaterFailedRead_KeepsTheLastGoodList_AndSaysWhy()
    {
        Add(Recipe(1), Today);
        var cut = RenderPage();
        cut.WaitForAssertion(() => Ids(cut).Should().Equal(1));
        var gate = new TaskCompletionSource();
        gate.SetException(new IOException("The network path was not found."));
        _recipes.ListGate = gate;

        _recipes.RaiseChanged(2);

        cut.WaitForAssertion(() => cut.Find(".rp-unreadable").TextContent.Should().StartWith("The recipes could not be read: The network path was not found."));
        Ids(cut).Should().Equal(1);
        cut.Find(".rp-counter").TextContent.Should().Be("1 recipe · 1.0 MB on disk");
    }

    // Review round 1: while the old app's recipes come over, the page says so and does not say "No recipes yet".
    [Fact]
    public void WhileTheOldRecipesComeOver_TheLineSaysSo_AndThePageGrows()
    {
        _recipes.SetBringingOver(true);

        var cut = RenderPage();

        cut.WaitForAssertion(() => cut.Find(".rp-bringing").TextContent.Should().Be("Bringing over the recipes of the old DiffusionNexus…"));
        cut.FindAll(".rp-empty").Should().BeEmpty("not \"No recipes yet\" while they come over");

        Add(Recipe(1), Today);
        _recipes.RaiseChanged(1);
        cut.WaitForAssertion(() => Ids(cut).Should().Equal(1));
        cut.FindAll(".rp-bringing").Should().ContainSingle();

        _recipes.SetBringingOver(false);
        cut.WaitForAssertion(() => cut.FindAll(".rp-bringing").Should().BeEmpty());
    }

    // Review round 2: the last recipe's read is on its way when the import ends; until a read that started after the end has
    // landed, the page still says it brings them over, never "No recipes yet".
    [Fact]
    public void TheEndOfTheImport_KeepsTheLine_UntilItsLastReadLands()
    {
        _recipes.SetBringingOver(true);
        var cut = RenderPage();
        cut.WaitForAssertion(() => cut.FindAll(".rp-bringing").Should().ContainSingle());
        var read = new TaskCompletionSource();
        _recipes.ListGate = read;

        Add(Recipe(1), Today);
        _recipes.RaiseChanged(1);
        _recipes.SetBringingOver(false);

        Session.IsBringingOldRecipesOver.Should().BeTrue("the read of the last recipe has not landed");
        cut.Render();
        cut.FindAll(".rp-bringing").Should().ContainSingle();
        cut.FindAll(".rp-empty").Should().BeEmpty();

        _recipes.ListGate = null;
        read.SetResult();
        cut.WaitForAssertion(() => cut.FindAll(".rp-bringing").Should().BeEmpty());
        Ids(cut).Should().Equal(1);
        cut.FindAll(".rp-empty").Should().BeEmpty();
    }

    [Fact]
    public void WhenNothingCameOver_TheEmptyHistorySaysSo()
    {
        _recipes.SetBringingOver(true);
        var cut = RenderPage();
        cut.WaitForAssertion(() => cut.FindAll(".rp-bringing").Should().ContainSingle());

        _recipes.SetBringingOver(false);

        cut.WaitForAssertion(() => cut.Find(".rp-empty").TextContent.Should().StartWith("No recipes yet."));
        cut.FindAll(".rp-bringing").Should().BeEmpty();
    }

    [Fact]
    public void AtMidnight_TodayBecomesThisWeek_WithoutReadingTheStore()
    {
        Add(Recipe(1), Today);
        var cut = RenderPage();
        cut.WaitForAssertion(() => Headings(cut).Should().Equal("Today · 1 recipe"));
        Card(cut, 1).QuerySelector(".rp-by")!.TextContent.Should().Be("someone · 09:00");
        var reads = _recipes.ListCalls;

        _clock.Advance(TimeSpan.FromHours(12) + TimeSpan.FromMinutes(1));

        cut.WaitForAssertion(() => Headings(cut).Should().Equal("This week · 1 recipe"));
        Card(cut, 1).QuerySelector(".rp-by")!.TextContent.Should().Be("someone · Wed");
        _recipes.ListCalls.Should().Be(reads);
        _clock.Timers.Should().Be(1, "the timer is set again for the next midnight");
    }

    // ---------- the way back ----------

    [Fact]
    public async Task OpeningARecipe_AndBack_KeepsViewSearchSelectionAndPlace()
    {
        Add(Recipe(1, prompt: "a cat"), Today, kept: true);
        Add(Recipe(2, prompt: "a cat too"), Today, kept: true);
        Add(Recipe(3, prompt: "a dog"), Today, kept: true);
        Navigation.NavigateTo("recipes");
        var cut = RenderPage();
        Button(cut, ".rp-kept").Click();
        await cut.InvokeAsync(() => Search.SetText("cat"));
        cut.WaitForAssertion(() => Ids(cut).Should().HaveCount(2));
        Select(cut, 2);

        Card(cut, 1).QuerySelector(".rp-title")!.Click();

        Navigation.Uri.Should().EndWith("/recipe/1");
        Session.OpenedFromList.Should().Be(1);
        await DisposeComponentsAsync();
        Search.Text.Should().BeEmpty("another page empties the box");

        Navigation.NavigateTo("recipes");
        var back = RenderPage();

        Search.Text.Should().Be("cat");
        back.WaitForAssertion(() => Ids(back).Should().HaveCount(2));
        Button(back, ".rp-kept").GetAttribute("aria-pressed").Should().Be("true");
        Session.Selection.Selected.Select(i => i.ImageId).Should().Equal(2);
        Tile(back, 2).ClassList.Should().Contain("sel");
        JSInterop.Invocations.Where(i => i.Identifier == "dnShell.keepScroll").Select(i => (string)i.Arguments[1]!)
            .Should().EndWith("recipes-Kept", "the Kept view's place is put back");
    }

    // Review round 1: each view keeps its own place (keepScroll's key is the place), on an element of its own, so the
    // other view's content never scrolls or clamps the place being kept.
    [Fact]
    public void EachView_KeepsItsOwnScrollPlace()
    {
        Add(Recipe(1), Today);
        Add(Recipe(2), Today, kept: true);
        var cut = RenderPage();
        cut.WaitForAssertion(() => Ids(cut).Should().Equal(1));

        Button(cut, ".rp-kept").Click();
        cut.WaitForAssertion(() => Ids(cut).Should().Equal(2));
        Button(cut, ".rp-history").Click();
        cut.WaitForAssertion(() => Ids(cut).Should().Equal(1));

        var calls = JSInterop.Invocations.Where(i => i.Identifier == "dnShell.keepScroll").ToList();
        calls.Select(i => ((string)i.Arguments[1]!, (string)i.Arguments[2]!)).Should().Equal(
            ("recipes-History", "History"), ("recipes-Kept", "Kept"), ("recipes-History", "History"));
        var elements = calls.Select(i => ((ElementReference)i.Arguments[0]!).Id).ToList();
        elements[1].Should().NotBe(elements[0], "Kept scrolls an element of its own");
        elements[2].Should().NotBe(elements[1]);
    }

    [Fact]
    public void ADoubleClickOpens_AndABrokenCardOpensNothing()
    {
        Add(Recipe(1), Today);
        Broken(9);
        var cut = RenderPage();
        cut.WaitForAssertion(() => Ids(cut).Should().HaveCount(2));

        Tile(cut, 9).DoubleClick();
        Navigation.Uri.Should().NotContain("/recipe/");

        Tile(cut, 1).DoubleClick();
        Navigation.Uri.Should().EndWith("/recipe/1");
    }

    // ---------- the static prerender ----------

    [Fact]
    public void NoRead_InThePrerender()
    {
        Add(Recipe(1), Today);
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));

        var cut = Render<RecipesPage>();

        cut.FindAll(".rp-loading").Should().ContainSingle();
        _recipes.ListCalls.Should().Be(0);
        _library.InstalledReads.Should().Be(0);
        _recipes.Starts.Should().Be(0);
    }
}
