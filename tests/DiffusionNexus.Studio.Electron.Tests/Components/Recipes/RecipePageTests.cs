using System.Text.RegularExpressions;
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
using DiffusionNexus.Studio.Electron.Components.Layout;
using DiffusionNexus.Studio.Electron.Components.Pages.Recipes;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Downloads;
using DiffusionNexus.Studio.Electron.Services.Recipes;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Sections;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Recipes;

/// <summary>
/// The recipe page (#48, mockup "7 Recipe"): a picture's prompt, settings and the LoRAs and models it used, judged by the
/// real offers on a fake library and queue; the recipes come from a fake. Nothing here calls Civitai.
/// </summary>
public sealed class RecipePageTests : BunitContext
{
    private const string Root = @"X:\Fixture\Loras";
    private const long Id = 143992601;

    private readonly FakeRecipes _recipes = new();
    private readonly FakeLoraLibrary _library = new();
    private readonly FakeStudioDatabase _database = new();
    private readonly FakeDownloads _downloads = new();
    private readonly FakeWaitlist _waitlist = new();
    private readonly FakeContentModeService _mode = new() { Mode = ContentMode.Nsfw };
    private readonly FakeStudioSettingsStore _settings = new();
    private readonly FakeDesktopShell _shell = new();
    private readonly FakeClipboard _clipboard = new();

    public RecipePageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _settings.Settings = new StudioSettings(UpdateChannel.Stable,
            Imported: ImportedSettings.None with { LoraFolders = [new(Root, true)] }, LoraSortByCategory: false);

        var keys = new Mock<IApiKeys>();
        var offers = new CivitaiOffers(new Mock<ICivitaiClient>(MockBehavior.Strict).Object, _library, _downloads, _settings, keys.Object);

        Services.AddSingleton<IRecipes>(_recipes);
        Services.AddSingleton<ILoraLibrary>(_library);
        Services.AddSingleton<IStudioDatabase>(_database);
        Services.AddSingleton<IDownloads>(_downloads);
        Services.AddSingleton<DiffusionNexus.Studio.Downloads.Waitlist.IWaitlist>(_waitlist);
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<IContentModeService>(_mode);
        Services.AddSingleton<IStudioSettingsStore>(_settings);
        Services.AddSingleton<IDesktopShell>(_shell);
        Services.AddSingleton<IClipboard>(_clipboard);
        Services.AddSingleton<ICivitaiOffers>(offers);
        Services.AddScoped<DownloadPrompt>();
        Services.AddScoped<DownloadsPanelState>();
        Services.AddScoped<RecipesSession>();
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    // ---------- helpers ----------

    private static readonly DateTimeOffset Future = DateTimeOffset.UtcNow.AddDays(7);

    /// <summary>A model with one version (id × 10) and one file of 2 MB (id × 100).</summary>
    private static CivitaiModel Model(
        int id, CivitaiModelType type = CivitaiModelType.LORA, bool earlyAccess = false, bool paid = false, string? sha256 = null, bool nsfw = false) =>
        new()
        {
            Id = id,
            Name = $"Model {id}",
            Type = type,
            Nsfw = nsfw,
            Creator = new CivitaiCreator { Username = "maker" },
            ModelVersions =
            [
                new CivitaiModelVersion
                {
                    Id = id * 10,
                    ModelId = id,
                    Name = $"v{id}",
                    BaseModel = "Krea 2",
                    PublishedAt = DateTimeOffset.Parse("2026-11-01T00:00:00Z"),
                    EarlyAccessDeadline = earlyAccess ? Future : null,
                    PaidAccess = paid ? new CivitaiPaidAccess { Permanent = true } : null,
                    Files =
                    [
                        new CivitaiModelFile
                        {
                            Id = id * 100, Name = $"model-{id}.safetensors", SizeKB = 2048, Primary = true,
                            DownloadUrl = $"https://civitai.com/api/download/models/{id * 10}",
                            Hashes = sha256 is null ? null : new CivitaiFileHashes { SHA256 = sha256 },
                        },
                    ],
                    Images = [new CivitaiModelImage { Id = id, Url = $"https://image.civitai.com/x/{id}.jpeg", NsfwLevel = nsfw ? 8 : 1, Width = 512, Height = 512 }],
                },
            ],
        };

    private static CivitaiRecipeResource Uses(CivitaiModel model, double? weight = 1, IReadOnlyList<double?>? all = null) =>
        new(model.ModelVersions[0].Id, model.ModelVersions[0], model,
            weight is null && all is null ? new RecipeLoraUse(model.Name, null, null, null) : new RecipeLoraUse(model.Name, null, weight, null, null, all), null);

    private static CivitaiRecipeResource Plain(CivitaiModel model) =>
        new(model.ModelVersions[0].Id, model.ModelVersions[0], model, null, null);

    private static readonly ImageRecipeData Data = new()
    {
        Format = RecipeFileFormat.Png,
        Source = RecipeDataSource.SettingsText,
        SourceNote = "Read from the original image file (settings text; LoRA weights from the ComfyUI workflow)",
        Prompt = "a cat on a roof at night",
        NegativePrompt = "blurry",
        Steps = 8,
        Cfg = 1,
        Sampler = "euler",
        Scheduler = "beta",
        Seed = 832350830334358,
        Checkpoint = "krea2.safetensors",
        Vae = "ae.safetensors",
    };

    private static CivitaiImageRecipe Recipe(
        IReadOnlyList<CivitaiRecipeResource>? resources = null,
        ImageRecipeData? data = null,
        int? rating = 1,
        IReadOnlyList<RecipeLoraUse>? unlinked = null,
        bool hasKey = false,
        long id = Id,
        string type = "image") =>
        new(id,
            new CivitaiModelImage
            {
                Id = id, Url = $"https://image.civitai.com/x/original=true/{id}.jpeg", Type = type, BrowsingLevel = rating,
                Width = 1256, Height = 1672, Username = "purplelady", BaseModel = "Krea 2",
            },
            rating, null, data ?? Data, resources ?? [], unlinked ?? [], hasKey);

    private void Opens(CivitaiImageRecipe recipe) =>
        _recipes.Answers[recipe.ImageId] = new RecipeOpened(recipe, RecipeOpenProblem.None, null, false);

    private IRenderedComponent<IComponent> RenderPage(long id = Id) =>
        Render(b =>
        {
            b.OpenComponent<SectionOutlet>(0);
            b.AddAttribute(1, nameof(SectionOutlet.SectionName), MainLayout.HeaderSection);
            b.CloseComponent();
            b.OpenComponent<RecipePage>(2);
            b.AddAttribute(3, nameof(RecipePage.ImageId), id);
            b.CloseComponent();
        });

    private IRenderedComponent<RecipePage> Open(CivitaiImageRecipe recipe)
    {
        Opens(recipe);
        var cut = Render<RecipePage>(p => p.Add(c => c.ImageId, recipe.ImageId));
        cut.WaitForAssertion(() => cut.FindAll(".recipe").Should().ContainSingle(), Patience);
        return cut;
    }

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private static IReadOnlyList<AngleSharp.Dom.IElement> Rows(IRenderedComponent<RecipePage> cut) => cut.FindAll(".res");

    private static AngleSharp.Dom.IElement Row(IRenderedComponent<RecipePage> cut, string name) =>
        Rows(cut).Single(r => r.QuerySelector(".nm")!.TextContent.Trim() == name);

    private static string Fact(IRenderedComponent<RecipePage> cut, string label)
    {
        var fact = cut.FindAll(".facts > div").Single(d => d.QuerySelector("small")!.TextContent == label);
        return fact.TextContent[label.Length..].Trim();
    }

    private static string Foot(IRenderedComponent<RecipePage> cut) => cut.Find(".resfoot span").TextContent.Trim();

    private static AngleSharp.Dom.IElement FootButton(IRenderedComponent<RecipePage> cut) => cut.Find(".resfoot button");

    private static InstalledLoras Installed(int[] versionIds, params string[] sha256) =>
        new(versionIds.ToHashSet(), sha256.ToHashSet(StringComparer.Ordinal));

    // ---------- what it shows ----------

    [Fact]
    public void ShowsThePromptSettingsAndTheSourceNote()
    {
        Opens(Recipe([Uses(Model(1), 0.65)]));
        var page = RenderPage();
        page.WaitForAssertion(() => page.FindAll(".recipe").Should().ContainSingle());

        page.Find(".crumb").TextContent.Should().Be("Recipe");
        page.Find(".rc-field.rc-prompt .rc-text").TextContent.Should().Be("a cat on a roof at night");
        page.Find(".rc-field.rc-negative .rc-text").TextContent.Should().Be("blurry");
        page.Find(".rc-source").TextContent.Should().Be("✓ Read from the original image file (settings text; LoRA weights from the ComfyUI workflow)");
        page.Find(".rc-by").TextContent.Should().Be("by purplelady · SFW · PG");
        page.Find(".rc-size").TextContent.Should().Be("1256 × 1672 · Krea 2");
        page.FindAll(".facts > div small").Select(s => s.TextContent).Should().Equal("Steps", "CFG", "Sampler", "Scheduler", "Seed", "Size", "Checkpoint", "VAE");
        page.Find(".facts").TextContent.Should().Contain("832350830334358").And.Contain("krea2.safetensors").And.Contain("1256 × 1672");
        page.Find(".res .w").TextContent.Should().Be("weight 0.65");
    }

    [Fact]
    public void FluxGuidance_ShowsOnlyWhenSet()
    {
        var cut = Open(Recipe(data: Data with { Guidance = 3.5 }));

        Fact(cut, "Flux guidance").Should().Be("3.5");
    }

    [Theory]
    [InlineData("Steps")]
    [InlineData("CFG")]
    [InlineData("Sampler")]
    [InlineData("Scheduler")]
    [InlineData("Seed")]
    [InlineData("Size")]
    [InlineData("Checkpoint")]
    [InlineData("VAE")]
    public void UnknownValues_ReadUnknown(string label)
    {
        var data = new ImageRecipeData
        {
            Format = RecipeFileFormat.Png, Source = RecipeDataSource.ComfyUiWorkflow, SourceNote = "Read from the original image file (ComfyUI workflow embedded)",
        };
        var recipe = Recipe(data: data) with { Image = Recipe().Image with { Width = null, Height = null } };

        var cut = Open(recipe);

        Fact(cut, label).Should().Be("unknown");
        cut.FindAll(".facts small").Select(s => s.TextContent).Should().NotContain("Flux guidance");
        cut.Find(".rc-field.rc-prompt .rc-text").TextContent.Should().Be("unknown");
        cut.Find(".rc-field.rc-prompt .rc-copy").HasAttribute("disabled").Should().BeTrue("there is nothing to copy");
    }

    [Fact]
    public void SettingsTextWithoutANegative_SaysNoneGiven_AndAZeroedOneSaysSo()
    {
        var cut = Open(Recipe(data: Data with { NegativePrompt = null }));
        cut.Find(".rc-field.rc-negative .rc-text").TextContent.Should().Be("none given");

        var zeroed = Open(Recipe(data: Data with { NegativePrompt = null, NegativeZeroedOut = true }, id: 7));
        zeroed.Find(".rc-field.rc-negative .rc-text").TextContent.Should().Be("none (the workflow zeroes out the negative prompt)");
    }

    [Fact]
    public void AComfyPrompt_ReadButEmpty_ReadsNoneGiven_AndCopiesNothing()
    {
        var cut = Open(Recipe(data: Data with { Source = RecipeDataSource.ComfyUiWorkflow, Prompt = "", NegativePrompt = " " }));

        cut.Find(".rc-field.rc-prompt .rc-text").TextContent.Should().Be("none given");
        cut.Find(".rc-field.rc-prompt .rc-copy").HasAttribute("disabled").Should().BeTrue();
        cut.Find(".rc-field.rc-negative .rc-text").TextContent.Should().Be("none given");
    }

    [Fact]
    public void AComfyPrompt_NotRead_ReadsUnknown()
    {
        var cut = Open(Recipe(data: Data with { Source = RecipeDataSource.ComfyUiWorkflow, Prompt = null, NegativePrompt = null }));

        cut.Find(".rc-field.rc-prompt .rc-text").TextContent.Should().Be("unknown");
        cut.Find(".rc-field.rc-negative .rc-text").TextContent.Should().Be("unknown");
    }

    [Fact]
    public void AnEmptyNegative_ReadsNoneGiven_AndCopiesNothing()
    {
        // "Negative prompt: " with nothing after it (Civitai image 65653762): the parser keeps the empty text.
        var cut = Open(Recipe(data: Data with { NegativePrompt = "" }));

        cut.Find(".rc-field.rc-negative .rc-text").TextContent.Should().Be("none given");
        cut.Find(".rc-field.rc-negative .rc-copy").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void NoData_SaysSo_AndStillListsTheLoras()
    {
        var data = ImageRecipeData.Empty(RecipeFileFormat.Png) with { SavedBy = "Topaz Gigapixel 1.3.0" };

        var cut = Open(Recipe([Uses(Model(1), null), Uses(Model(2), null)], data));

        cut.Find(".rc-nodata p").TextContent.Should().Be(
            "This image's file carries no generation data, and Civitai does not publish it either. The prompt, settings and LoRA " +
            "weights are unknown. The file was last saved by Topaz Gigapixel 1.3.0, which may have removed it. The list of " +
            "resources below still comes from Civitai, so the LoRAs can be downloaded.");
        cut.FindAll(".rc-source").Should().BeEmpty();
        cut.FindAll(".facts").Should().BeEmpty();
        Rows(cut).Select(r => r.QuerySelector(".nm")!.TextContent).Should().Equal("Model 1", "Model 2");
        Rows(cut).Select(r => r.QuerySelector(".w")!.TextContent).Should().AllBe("weight unknown");
    }

    [Fact]
    public void NoData_WithAReadError_SaysIt_AndWithoutResources_LeavesThatSentenceOut()
    {
        var data = ImageRecipeData.Empty(RecipeFileFormat.Unknown, "Could not download the original image file (404).");

        var cut = Open(Recipe([], data));

        cut.Find(".rc-nodata p").TextContent.Should().Be(
            "This image's file carries no generation data, and Civitai does not publish it either. The prompt, settings and LoRA weights are unknown.");
        cut.Find(".rc-readerror").TextContent.Should().Be("Could not download the original image file (404).");
    }

    [Fact]
    public void NoResources_WithoutAKey_PointsToTheKey()
    {
        var cut = Open(Recipe([], hasKey: false));

        cut.Find(".rc-nores").TextContent.Should().Be(
            "Civitai's public API lists no resources for this image. With your Civitai key (Settings) Studio can read the list the " +
            "image page shows. Until then, open the image on Civitai to see it.");
        cut.FindAll(".resbox").Should().BeEmpty("nothing claims there are no LoRAs");

        var withKey = Open(Recipe([], hasKey: true, id: 8));
        withKey.Find(".rc-nores").TextContent.Should().Be("Civitai lists no resources for this image.");
    }

    public static TheoryData<string, string, string?> States => new()
    {
        { "installed", "Installed", null },
        { "missing", "Missing", null },
        { "downloading", "Downloading", null },
        { "early", "Early access", "Wait 7 days" },
        { "paid", "Paid", "Open on Civitai" },
    };

    [Theory]
    [MemberData(nameof(States))]
    public void ARow_PerState_ShowsItsChipAndWeight(string state, string chip, string? button)
    {
        var model = Model(1, earlyAccess: state == "early", paid: state == "paid");
        if (state == "installed") _library.Installed = Installed([10]);
        if (state == "downloading")
            _downloads.Current = _downloads.Current with { Jobs = [FakeDownloads.Job(FakeDownloads.Request(key: "civitai:file:100"))] };

        var cut = Open(Recipe([Uses(model, 0.8)]));

        var row = Row(cut, "Model 1");
        cut.WaitForAssertion(() => row.QuerySelector(".rc-state .chip")!.TextContent.Should().Be(chip));
        row = Row(cut, "Model 1");
        row.QuerySelector(".w")!.TextContent.Should().Be("weight 0.8");
        row.QuerySelector(".mm")!.TextContent.Should().Be("v1 · Krea 2 · 2.0 MB");
        if (button is not null)
            row.QuerySelector(".rc-state button")!.TextContent.Should().StartWith(button);
        row.QuerySelector("input[type=checkbox]")!.HasAttribute("disabled").Should().Be(state != "missing", "only a free LoRA can be ticked");
    }

    [Fact]
    public void APaidRow_OpensItsPageOnCivitai()
    {
        var cut = Open(Recipe([Uses(Model(1, paid: true))]));

        cut.WaitForAssertion(() => Row(cut, "Model 1").QuerySelector(".rc-page-open")!.Click());

        _shell.OpenedUrls.Should().Equal("https://civitai.com/models/1?modelVersionId=10");
    }

    [Fact]
    public void ALoraUsedTwice_ShowsBothWeights()
    {
        var cut = Open(Recipe([Uses(Model(1), 1, [1, 0.8])]));

        Row(cut, "Model 1").QuerySelector(".w")!.TextContent.Should().Be("weight 1 / 0.8");
    }

    [Fact]
    public void AWeightThatWasNotRead_ReadsUnknown()
    {
        var cut = Open(Recipe([Uses(Model(1), null), Uses(Model(2), 1, [1, null])], unlinked: [new RecipeLoraUse("private", null, null, null)]));

        Row(cut, "Model 1").QuerySelector(".w")!.TextContent.Should().Be("weight unknown");
        Row(cut, "Model 2").QuerySelector(".w")!.TextContent.Should().Be("weight 1 / unknown");
        Row(cut, "private").QuerySelector(".w")!.TextContent.Should().Be("weight unknown");
        cut.Markup.Should().NotContain("weight 1<", "a weight that was not read is never 1");
    }

    [Fact]
    public void AnUnlinkedLora_IsListed_NotTickable_AndInstalledByItsHash()
    {
        _library.Installed = Installed([], "abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789");

        var cut = Open(Recipe([], unlinked:
        [
            new RecipeLoraUse("mine", "Krea2\\mine.safetensors", 0.5, "ABCDEF0123"),
            new RecipeLoraUse("theirs", null, 0.3, "ffffffffff"),
            new RecipeLoraUse("short", null, 1, "abcdef"),
        ]));

        cut.WaitForAssertion(() => Row(cut, "mine").QuerySelector(".chip.have")!.TextContent.Should().Be("Installed"));
        foreach (var name in new[] { "mine", "theirs", "short" })
        {
            var row = Row(cut, name);
            row.QuerySelector(".rc-note")!.TextContent.Should().Be("not linked on Civitai");
            row.QuerySelector("input[type=checkbox]").Should().BeNull("a LoRA Civitai does not list cannot be downloaded");
        }

        Row(cut, "theirs").QuerySelector(".chip.have").Should().BeNull();
        Row(cut, "short").QuerySelector(".chip.have").Should().BeNull("a hash shorter than 10 characters says nothing");
        Row(cut, "mine").QuerySelector(".w")!.TextContent.Should().Be("weight 0.5");
    }

    [Fact]
    public void AFailedResource_SaysWhy_AndTryAgainAsksOnce()
    {
        var model = Model(2);
        var recipe = Recipe(
        [
            new CivitaiRecipeResource(10, null, null, null, "429 Too Many Requests"),
            new CivitaiRecipeResource(20, null, null, null, "not found on Civitai"),
            new CivitaiRecipeResource(30, model.ModelVersions[0], null, null, "model no longer available on Civitai"),
        ]);
        _recipes.RetryGate = new TaskCompletionSource();
        _recipes.RetryAnswer = r => r with { Resources = [Plain(Model(1)), r.Resources[1], r.Resources[2]] };

        var cut = Open(recipe);

        Row(cut, "Version 10").QuerySelector(".rc-note")!.TextContent.Should().Be("429 Too Many Requests");
        Row(cut, "Version 20").QuerySelector(".rc-note")!.TextContent.Should().Be("not found on Civitai");
        Row(cut, "Version 30").QuerySelector(".rc-note")!.TextContent.Should().Be("model no longer available on Civitai");
        Row(cut, "Version 20").QuerySelector(".rc-retry").Should().BeNull("a definite answer is not asked again");
        Row(cut, "Version 30").QuerySelector(".rc-retry").Should().BeNull();

        Row(cut, "Version 10").QuerySelector(".rc-retry")!.Click();
        Row(cut, "Version 10").QuerySelector(".rc-retry")?.Click();
        cut.InvokeAsync(() => _recipes.RetryGate.SetResult());

        cut.WaitForAssertion(() => Row(cut, "Model 1").QuerySelector(".rc-state .chip")!.TextContent.Should().Be("Missing"));
        _recipes.Retries.Should().ContainSingle();
    }

    [Fact]
    public void TheCheckpoint_HasItsOwnButton_AndIsNeverInTheMissingOnes()
    {
        var checkpoint = Model(5, CivitaiModelType.Checkpoint);
        var cut = Open(Recipe([Uses(Model(1)), Plain(checkpoint)]));

        cut.WaitForAssertion(() => Foot(cut).Should().Be("1 LoRA · 2.0 MB"));
        var row = Row(cut, "Model 5");
        row.QuerySelector(".chip.type")!.TextContent.Should().Be("Checkpoint");
        row.QuerySelector(".w")!.TextContent.Should().BeEmpty("a model that is not a LoRA has no weight");
        row.QuerySelector("input[type=checkbox]").Should().BeNull();
        FootButton(cut).TextContent.Should().Be("Download the missing one");

        row.QuerySelector(".rc-model-dl")!.Click();
        var prompt = Services.GetRequiredService<DownloadPrompt>();
        prompt.Current!.Offer!.ModelId.Should().Be(5);
        prompt.Current.Offer.LinkedVersionId.Should().Be(50);
        prompt.Current.AskedBy.Should().Be("Recipe");

        FootButton(cut).Click();
        cut.WaitForAssertion(() => _downloads.Added.Should().ContainSingle());
        _downloads.Added[0].Select(r => r.Key).Should().Equal("civitai:file:100");
    }

    [Fact]
    public void ATextualInversion_IsListed_ButNotOffered()
    {
        var cut = Open(Recipe([Plain(Model(6, CivitaiModelType.TextualInversion))]));

        var row = Row(cut, "Model 6");
        row.QuerySelector(".chip.type")!.TextContent.Should().Be("Embedding");
        cut.WaitForAssertion(() => Row(cut, "Model 6").QuerySelector(".rc-note")!.TextContent.Should().Be("This is a textual inversion. Studio does not download these yet."));
        Row(cut, "Model 6").QuerySelector("input[type=checkbox]").Should().BeNull();
    }

    // ---------- downloading ----------

    [Fact]
    public void DownloadTheMissing_AddsTheTickedLoras_AndToasts()
    {
        var cut = Open(Recipe([Uses(Model(1)), Uses(Model(2)), Uses(Model(3))]));
        cut.WaitForAssertion(() => FootButton(cut).TextContent.Should().Be("Download the 3 missing"));

        Row(cut, "Model 2").QuerySelector("input[type=checkbox]")!.Change(false);
        Foot(cut).Should().Be("2 LoRAs · 4.0 MB");
        FootButton(cut).Click();

        cut.WaitForAssertion(() => _downloads.Added.Should().ContainSingle());
        _downloads.Added[0].Select(r => r.Key).Should().Equal("civitai:file:100", "civitai:file:300");
        // As the settings say (#71, review round 1): the LoRA folder with the base model's subfolder, the category tick being off here.
        _downloads.Added[0].Should().OnlyContain(r => r.AskedBy == "Recipe" && r.TargetDirectory == Root + @"\Krea 2");
        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Contain("2 downloads added"));
        cut.Find(".toast .text-button").Click();
        Services.GetRequiredService<DownloadsPanelState>().IsOpen.Should().BeTrue();
    }

    [Fact]
    public void DownloadingOne_ToastsInTheSingular()
    {
        var cut = Open(Recipe([Uses(Model(1))]));
        cut.WaitForAssertion(() => FootButton(cut).TextContent.Should().Be("Download the missing one"));

        FootButton(cut).Click();

        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Contain("1 download added"));
    }

    [Fact]
    public void ARefusal_ShowsItsSentence()
    {
        var cut = Open(Recipe([Uses(Model(1))]));
        cut.WaitForAssertion(() => FootButton(cut).HasAttribute("disabled").Should().BeFalse());

        // The library got it a moment ago, without an event the page saw: the offers read it fresh and refuse.
        _library.Installed = Installed([10]);
        FootButton(cut).Click();

        cut.WaitForAssertion(() => cut.Find(".rc-refusal").TextContent.Should().Be("Model 1 v1 is already in your library."));
        cut.WaitForAssertion(() => Row(cut, "Model 1").QuerySelector(".rc-state .chip")!.TextContent.Should().Be("Installed"));
        _downloads.Added.Should().BeEmpty();
        Foot(cut).Should().Be("Nothing left to download");
    }

    [Fact]
    public void SomeOfSeveral_Installed_Meanwhile_AddsNothing_AndSaysWhich()
    {
        var cut = Open(Recipe([Uses(Model(1)), Uses(Model(2))]));
        cut.WaitForAssertion(() => FootButton(cut).TextContent.Should().Be("Download the 2 missing"));

        _library.Installed = Installed([20]);
        FootButton(cut).Click();

        cut.WaitForAssertion(() => cut.Find(".rc-refusal").TextContent.Should().Be("Model 2 v2 is already in your library."));
        _downloads.Added.Should().BeEmpty("a count shown before must equal what is added");
        cut.WaitForAssertion(() => FootButton(cut).TextContent.Should().Be("Download the missing one"));
    }

    [Fact]
    public void ALoraThatArrives_TurnsInstalled_KeepsTheUsersTicks_AndTheFootFollows()
    {
        var cut = Open(Recipe([Uses(Model(1)), Uses(Model(2)), Uses(Model(3))]));
        cut.WaitForAssertion(() => Foot(cut).Should().Be("3 LoRAs · 6.0 MB"));
        Row(cut, "Model 2").QuerySelector("input[type=checkbox]")!.Change(false);

        _library.Installed = Installed([10]);
        cut.InvokeAsync(_library.RaiseCardsChanged);

        cut.WaitForAssertion(() => Row(cut, "Model 1").QuerySelector(".rc-state .chip")!.TextContent.Should().Be("Installed"));
        Row(cut, "Model 2").QuerySelector("input[type=checkbox]")!.HasAttribute("checked").Should().BeFalse("the user's tick stays");
        Row(cut, "Model 3").QuerySelector("input[type=checkbox]")!.HasAttribute("checked").Should().BeTrue();
        Foot(cut).Should().Be("1 LoRA · 2.0 MB");
        FootButton(cut).TextContent.Should().Be("Download the missing one");
    }

    [Fact]
    public void AQueuedLora_TurnsDownloading_OnTheQueuesEvent()
    {
        var cut = Open(Recipe([Uses(Model(1))]));
        cut.WaitForAssertion(() => Row(cut, "Model 1").QuerySelector(".rc-state .chip")!.TextContent.Should().Be("Missing"));

        _downloads.Current = _downloads.Current with { Jobs = [FakeDownloads.Job(FakeDownloads.Request(key: "civitai:file:100"))] };
        cut.InvokeAsync(_downloads.RaiseChanged);

        cut.WaitForAssertion(() => Row(cut, "Model 1").QuerySelector(".rc-state .chip")!.TextContent.Should().Be("Downloading"));
        Foot(cut).Should().Be("Nothing left to download");
        FootButton(cut).HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void ManyEvents_AreReadAtMostTwice()
    {
        var cut = Open(Recipe([Uses(Model(1))]));
        cut.WaitForAssertion(() => _library.InstalledReads.Should().Be(1));

        var gate = new TaskCompletionSource();
        _library.InstalledGate = gate.Task;
        for (var i = 0; i < 20; i++)
        {
            cut.InvokeAsync(_library.RaiseCardsChanged);
            cut.InvokeAsync(_downloads.RaiseChanged);
        }

        cut.WaitForAssertion(() => _library.InstalledReads.Should().Be(2));
        _library.InstalledGate = null;
        gate.SetResult();
        cut.WaitForAssertion(() => _library.InstalledReads.Should().Be(3));
        Thread.Sleep(50);
        _library.InstalledReads.Should().Be(3, "one read for the events during the first, however many there were");
    }

    // ---------- review round 1: a model never waits for the library ----------

    [Fact]
    public void ACheckpoint_WhileTheLibraryOpens_IsJudgedAtOnce_AndHasItsDownloadButton()
    {
        _database.Status = DatabaseStatus.Opening;
        _library.InstalledError = new InvalidOperationException("Studio's library is still opening.");
        // A second checkpoint whose download the queue holds finished: installed, as the offers judge a model.
        _downloads.Current = _downloads.Current with
        {
            Jobs = [FakeDownloads.Job(FakeDownloads.Request(key: "civitai:file:600"), DownloadState.Done, finishedAt: DateTimeOffset.UtcNow)],
        };

        var cut = Open(Recipe([Uses(Model(1)), Plain(Model(5, CivitaiModelType.Checkpoint)), Plain(Model(6, CivitaiModelType.Checkpoint))]));

        cut.WaitForAssertion(() => Row(cut, "Model 5").QuerySelector(".rc-model-dl").Should().NotBeNull());
        Row(cut, "Model 5").QuerySelector(".rc-state .chip")!.TextContent.Should().Be("Missing");
        Row(cut, "Model 6").QuerySelector(".rc-state .chip")!.TextContent.Should().Be("Installed");
        Row(cut, "Model 1").QuerySelector(".rc-state")!.TextContent.Trim().Should().Be("Checking your library", "a LoRA still waits");
    }

    [Theory]
    [InlineData(DatabaseStatus.Unavailable)]
    [InlineData(DatabaseStatus.Ready)]
    public void ACheckpoint_WhenTheLibraryCannotBeRead_IsJudgedAtOnce(DatabaseStatus status)
    {
        _database.Status = status;
        _library.InstalledError = status == DatabaseStatus.Unavailable
            ? new InvalidOperationException("Studio's library could not be opened: the file is broken.")
            : new IOException("the file is locked");

        var cut = Open(Recipe([Uses(Model(1)), Plain(Model(5, CivitaiModelType.Checkpoint))]));

        cut.WaitForAssertion(() => Row(cut, "Model 5").QuerySelector(".rc-model-dl").Should().NotBeNull());
        Row(cut, "Model 5").QuerySelector(".rc-state .chip")!.TextContent.Should().Be("Missing");
        Row(cut, "Model 1").QuerySelector(".rc-state .chip").Should().BeNull("a LoRA is never judged without the library");
        Row(cut, "Model 1").QuerySelector("input[type=checkbox]")!.HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void BeforeTheLibraryIsKnown_RowsSayChecking_AndNothingCanBeDownloaded()
    {
        _database.Status = DatabaseStatus.Opening;
        _library.InstalledError = new InvalidOperationException("Studio's library is still opening.");

        var cut = Open(Recipe([Uses(Model(1)), Uses(Model(2))]));

        cut.WaitForAssertion(() => Rows(cut).Should().HaveCount(2));
        Rows(cut).Select(r => r.QuerySelector(".rc-state")!.TextContent.Trim()).Should().AllBe("Checking your library");
        Rows(cut).Should().OnlyContain(r => r.QuerySelector("input[type=checkbox]") == null || r.QuerySelector("input[type=checkbox]")!.HasAttribute("disabled"));
        FootButton(cut).HasAttribute("disabled").Should().BeTrue();
        Foot(cut).Should().Be("Checking your library");

        _library.InstalledError = null;
        cut.InvokeAsync(() => _database.SetStatus(DatabaseStatus.Ready));

        cut.WaitForAssertion(() => FootButton(cut).TextContent.Should().Be("Download the 2 missing"));
    }

    // ---------- loading ----------

    [Fact]
    public void ASavedCopy_ShowsAtOnce_ThenTheFreshOne()
    {
        _recipes.Saved[Id] = Recipe(data: Data with { Prompt = "the saved prompt" });
        Opens(Recipe(data: Data with { Prompt = "the fresh prompt" }));
        _recipes.Gates[Id] = new TaskCompletionSource();

        var cut = Render<RecipePage>(p => p.Add(c => c.ImageId, Id));

        cut.WaitForAssertion(() => cut.Find(".rc-prompt .rc-text").TextContent.Should().Be("the saved prompt"));
        cut.Find(".rc-asking").GetAttribute("aria-label").Should().Be("Asking Civitai…");
        cut.InvokeAsync(_recipes.Gates[Id].SetResult);
        cut.WaitForAssertion(() => cut.Find(".rc-prompt .rc-text").TextContent.Should().Be("the fresh prompt"));
        cut.FindAll(".rc-asking").Should().BeEmpty();
        cut.FindAll(".rc-notice").Should().BeEmpty();
    }

    [Fact]
    public void AFailedLoad_WithASavedCopy_ShowsItWithTheNotice()
    {
        const string notice = "Could not refresh this recipe from Civitai (Civitai could not be reached). Showing the saved copy.";
        _recipes.Answers[Id] = new RecipeOpened(Recipe(data: Data with { Prompt = "the saved prompt" }), RecipeOpenProblem.Failed, notice, true);

        var cut = Render<RecipePage>(p => p.Add(c => c.ImageId, Id));

        cut.WaitForAssertion(() => cut.Find(".rc-notice").TextContent.Should().Be(notice));
        cut.Find(".rc-prompt .rc-text").TextContent.Should().Be("the saved prompt");
    }

    [Fact]
    public void ASaveThatFailed_SaysSo()
    {
        _recipes.Answers[Id] = new RecipeOpened(Recipe(), RecipeOpenProblem.None, "The recipe could not be saved: the disk is full", false);

        var cut = Render<RecipePage>(p => p.Add(c => c.ImageId, Id));

        cut.WaitForAssertion(() => cut.Find(".rc-notice").TextContent.Should().Be("The recipe could not be saved: the disk is full"));
    }

    [Fact]
    public void AFailedLoad_WithoutOne_SaysWhy_AndTryAgain()
    {
        _recipes.Answers[Id] = new RecipeOpened(null, RecipeOpenProblem.Failed, "Civitai could not be reached.", false);

        var cut = Render<RecipePage>(p => p.Add(c => c.ImageId, Id));

        cut.WaitForAssertion(() => cut.Find(".rc-problem").TextContent.Should().Contain("Civitai could not be reached."));
        cut.FindAll(".recipe").Should().BeEmpty();
        Opens(Recipe());
        cut.Find(".rc-problem button").Click();

        cut.WaitForAssertion(() => cut.FindAll(".recipe").Should().ContainSingle());
        _recipes.Opens.Should().Equal(Id, Id);
    }

    [Fact]
    public void AnUnknownPicture_SaysSo_WithoutTryAgain()
    {
        var cut = Render<RecipePage>(p => p.Add(c => c.ImageId, 5L));

        cut.WaitForAssertion(() => cut.Find(".rc-problem").TextContent.Trim().Should().Be("Civitai has no public image with ID 5."));
        cut.FindAll(".rc-problem button").Should().BeEmpty();
    }

    [Fact]
    public void WhileLoading_SaysAskingCivitai()
    {
        _recipes.Gates[Id] = new TaskCompletionSource();

        var cut = Render<RecipePage>(p => p.Add(c => c.ImageId, Id));

        cut.Find(".rc-asking").GetAttribute("aria-label").Should().Be("Asking Civitai…");
        cut.FindAll(".recipe").Should().BeEmpty();
    }

    [Fact]
    public void AnotherPicture_DropsTheFirstAnswer()
    {
        Opens(Recipe(data: Data with { Prompt = "the first picture" }, id: 1));
        Opens(Recipe(data: Data with { Prompt = "the second picture" }, id: 2));
        _recipes.Gates[1] = new TaskCompletionSource();
        _recipes.Gates[2] = new TaskCompletionSource();

        var cut = Render<RecipePage>(p => p.Add(c => c.ImageId, 1L));
        cut.Render(p => p.Add(c => c.ImageId, 2L));
        cut.InvokeAsync(_recipes.Gates[2].SetResult);
        cut.WaitForAssertion(() => cut.Find(".rc-prompt .rc-text").TextContent.Should().Be("the second picture"));

        cut.InvokeAsync(_recipes.Gates[1].SetResult);
        Thread.Sleep(50);

        cut.Find(".rc-prompt .rc-text").TextContent.Should().Be("the second picture");
        _recipes.Opens.Should().Equal(1L, 2L);
    }

    // ---------- content mode ----------

    // ---------- #66: an NSFW (or unrated) picture in SFW mode is shown guarded ----------

    // The texts a guarded page must never have in its markup before the click: words no other part of the page uses.
    private const string SecretPrompt = "an explicit prompt text";
    private const string SecretNegative = "an explicit negative text";
    private const string Picture = @"X:\Recipes\143992601\original.png";
    private const string Both = "In SFW mode its picture is blurred and its prompt is closed until you open it.";

    private static readonly ImageRecipeData Secret = Data with { Prompt = SecretPrompt, NegativePrompt = SecretNegative };

    /// <summary>Neither prompt text anywhere in the page: no attribute, no hidden element, no collapsed remainder.</summary>
    private static void NoPromptText(IRenderedComponent<RecipePage> cut, string prompt = SecretPrompt, string negative = SecretNegative) =>
        cut.Markup.Should().NotContain(prompt).And.NotContain(negative);

    /// <summary>The picture is painted once, by the one img in the box, and that box is blurred; the img is never draggable.</summary>
    private static void OnlyBlurred(IRenderedComponent<RecipePage> cut)
    {
        cut.FindAll("img").Should().ContainSingle("nothing else on the page paints the picture");
        cut.Find(".rc-pic").ClassList.Should().Contain("rc-blur");
        cut.Find(".rc-pic img").GetAttribute("draggable").Should().Be("false");
        cut.Markup.Should().NotContain("background-image:url('/recipes/pictures/");
    }

    private object? PictureKey(IRenderedComponent<RecipePage> cut) => RenderedKeys.Of(Renderer, cut.ComponentId, "div", "rc-pic").Single();

    [Fact]
    public void AnNsfwPicture_InSfwMode_IsShownGuarded()
    {
        _mode.Mode = ContentMode.Sfw;
        _recipes.Pictures[Id] = Picture;

        var cut = Open(Recipe([Uses(Model(1))], Secret, rating: 8, unlinked: [new RecipeLoraUse("secret-lora", null, 1, null)]));

        var guard = cut.Find(".rc-guarded");
        guard.TextContent.Should().Be("This picture is rated X. " + Both);
        guard.GetAttribute("role").Should().Be("status");
        cut.FindAll(".rc-withheld").Should().BeEmpty();
        OnlyBlurred(cut);
        cut.Find(".rc-pic img").GetAttribute("src").Should().Be("/recipes/pictures/143992601");

        // The prompts are closed, each with its Copy, without "Show all"; one button opens both.
        NoPromptText(cut);
        cut.Find(".rc-prompt .rc-closed").TextContent.Should().Be("Closed in SFW mode");
        cut.Find(".rc-negative .rc-closed").TextContent.Should().Be("Closed in SFW mode");
        cut.FindAll(".rc-prompt .rc-text, .rc-negative .rc-text").Should().BeEmpty();
        cut.Find(".rc-prompt .rc-copy").HasAttribute("disabled").Should().BeFalse();
        cut.Find(".rc-negative .rc-copy").HasAttribute("disabled").Should().BeFalse();
        cut.FindAll(".rc-more").Should().BeEmpty();
        cut.Find(".rc-show-prompt").TextContent.Should().Be("Show the prompt");

        // Everything else is shown as in NSFW mode, but for the names (#69): the unlinked row nobody rated is masked, and
        // with it the settings' names.
        Fact(cut, "Checkpoint").Should().Be("kr…");
        Fact(cut, "VAE").Should().Be("ae…");
        Fact(cut, "Seed").Should().Be("832350830334358");
        cut.Find(".rc-by").TextContent.Should().Be("by purplelady · NSFW · X");
        cut.Find(".rc-size").TextContent.Should().Be("1256 × 1672 · Krea 2");
        cut.FindAll(".rc-source").Should().ContainSingle();
        cut.Find(".rc-open").TextContent.Should().Be("Open on Civitai");
        Rows(cut).Select(r => r.QuerySelector(".nm")!.TextContent).Should().Equal("Model 1", "se…");
    }

    [Fact]
    public void AGuardedLongPrompt_LeavesNoRemainder()
    {
        _mode.Mode = ContentMode.Sfw;
        var longPrompt = "explicit-" + new string('x', 400);

        var cut = Open(Recipe(data: Secret with { Prompt = longPrompt }, rating: 8));

        NoPromptText(cut, longPrompt);
        cut.Markup.Should().NotContain("explicit-");
        cut.FindAll(".rc-more, .prompt.collapsed").Should().BeEmpty("a closed field has nothing to show all of");
    }

    [Fact]
    public void ShowThePrompt_OpensBoth_AndThePictureStaysBlurred()
    {
        _mode.Mode = ContentMode.Sfw;
        _recipes.Pictures[Id] = Picture;
        var cut = Open(Recipe(data: Secret, rating: 8));

        cut.Find(".rc-show-prompt").Click();

        cut.Find(".rc-prompt .rc-text").TextContent.Should().Be(SecretPrompt);
        cut.Find(".rc-negative .rc-text").TextContent.Should().Be(SecretNegative);
        cut.FindAll(".rc-show-prompt, .rc-closed").Should().BeEmpty();
        OnlyBlurred(cut);
        cut.Find(".rc-guarded").TextContent.Should().Be("This picture is rated X. In SFW mode its picture is blurred. Its prompt is open now.");
    }

    [Fact]
    public async Task Copy_WhileClosed_CopiesTheRealText_AndShowsNothing()
    {
        _mode.Mode = ContentMode.Sfw;
        var cut = Open(Recipe(data: Secret, rating: 8));

        cut.Find(".rc-prompt .rc-copy").Click();
        cut.Find(".rc-negative .rc-copy").Click();

        await Task.Yield();
        _clipboard.Copied.Should().Equal(SecretPrompt, SecretNegative);
        NoPromptText(cut);
        cut.FindAll(".rc-show-prompt").Should().ContainSingle();
    }

    [Fact]
    public void SwitchingTheMode_ShowsIt_AndBackInSfw_ItIsGuardedAgain()
    {
        _mode.Mode = ContentMode.Sfw;
        _recipes.Pictures[Id] = Picture;
        var cut = Open(Recipe(data: Secret, rating: 8));
        var blurredKey = PictureKey(cut);
        cut.Find(".rc-show-prompt").Click();
        cut.Find(".rc-prompt .rc-text").TextContent.Should().Be(SecretPrompt);

        cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));

        cut.WaitForAssertion(() => cut.FindAll(".rc-guarded").Should().BeEmpty(), Patience);
        cut.Find(".rc-pic").ClassList.Should().NotContain("rc-blur");
        cut.Find(".rc-pic img").HasAttribute("draggable").Should().BeFalse("NSFW mode drags the picture out as before #66");
        cut.Find(".rc-prompt .rc-text").TextContent.Should().Be(SecretPrompt);
        cut.FindAll(".rc-show-prompt, .rc-closed").Should().BeEmpty();
        var sharpKey = PictureKey(cut);
        sharpKey.Should().NotBe(blurredKey, "a mode switch makes a new picture element, never the old one rewritten");

        // Back in SFW mode: blurred and closed again, though it was opened before.
        cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() => cut.FindAll(".rc-guarded").Should().ContainSingle(), Patience);
        OnlyBlurred(cut);
        NoPromptText(cut);
        cut.FindAll(".rc-show-prompt").Should().ContainSingle();
        PictureKey(cut).Should().NotBe(sharpKey);
        _recipes.Opens.Should().ContainSingle("a switch asks nothing again");
    }

    [Fact]
    public void AnotherPicture_ClosesThePromptAgain()
    {
        _mode.Mode = ContentMode.Sfw;
        Opens(Recipe(data: Secret, rating: 8, id: 1));
        Opens(Recipe(data: Data with { Prompt = "the second explicit prompt", NegativePrompt = "the second explicit negative" }, rating: 8, id: 2));
        var cut = Render<RecipePage>(p => p.Add(c => c.ImageId, 1L));
        cut.WaitForAssertion(() => cut.FindAll(".rc-show-prompt").Should().ContainSingle(), Patience);
        cut.Find(".rc-show-prompt").Click();
        cut.Find(".rc-prompt .rc-text").TextContent.Should().Be(SecretPrompt);

        cut.Render(p => p.Add(c => c.ImageId, 2L));

        cut.WaitForAssertion(() => cut.FindAll(".rc-show-prompt").Should().ContainSingle(), Patience);
        NoPromptText(cut, "the second explicit prompt", "the second explicit negative");
        cut.Find(".rc-show-prompt").Click();
        cut.Find(".rc-prompt .rc-text").TextContent.Should().Be("the second explicit prompt");
    }

    [Fact]
    public void AnUnratedPicture_InSfwMode_IsGuarded()
    {
        _mode.Mode = ContentMode.Sfw;
        _recipes.Pictures[Id] = Picture;

        var cut = Open(Recipe(data: Secret, rating: null));

        cut.Find(".rc-guarded").TextContent.Should().Be("This picture is not rated. " + Both);
        OnlyBlurred(cut);
        NoPromptText(cut);
    }

    [Fact]
    public void ASafePicture_InSfwMode_IsNotGuarded()
    {
        _mode.Mode = ContentMode.Sfw;
        _recipes.Pictures[Id] = Picture;

        var cut = Open(Recipe(data: Secret, rating: 1));

        cut.FindAll(".rc-guarded, .rc-blur, .rc-show-prompt, .rc-closed").Should().BeEmpty();
        cut.Find(".rc-prompt .rc-text").TextContent.Should().Be(SecretPrompt);
        cut.Find(".rc-negative .rc-text").TextContent.Should().Be(SecretNegative);
        cut.Find(".rc-pic img").HasAttribute("draggable").Should().BeFalse("a safe picture is dragged out as before #66");
    }

    [Fact]
    public void AnNsfwPicture_InNsfwMode_IsShownAsBefore()
    {
        _recipes.Pictures[Id] = Picture;

        var cut = Open(Recipe(data: Secret, rating: 8));

        cut.FindAll(".rc-guarded, .rc-blur, .rc-show-prompt, .rc-closed, .rc-withheld").Should().BeEmpty();
        cut.Find(".rc-prompt .rc-text").TextContent.Should().Be(SecretPrompt);
        cut.Find(".rc-negative .rc-text").TextContent.Should().Be(SecretNegative);
        cut.Find(".rc-pic img").GetAttribute("src").Should().Be("/recipes/pictures/143992601");
        cut.Find(".rc-pic img").HasAttribute("draggable").Should().BeFalse("NSFW mode drags the picture out as before #66");
        cut.Find(".rc-by").TextContent.Should().Be("by purplelady · NSFW · X");
    }

    // Review round 1 of #66, R3: the guard line and a notice are both shown, the guard line first.
    [Fact]
    public void AGuardedRecipe_WithANotice_ShowsBoth_TheGuardLineFirst()
    {
        _mode.Mode = ContentMode.Sfw;
        _recipes.Pictures[Id] = Picture;
        _recipes.Answers[Id] = new RecipeOpened(Recipe(data: Secret, rating: 8), RecipeOpenProblem.None, "The recipe could not be saved: the disk is full", false);

        var cut = Render<RecipePage>(p => p.Add(c => c.ImageId, Id));

        cut.WaitForAssertion(() => cut.FindAll(".rc-notice").Should().ContainSingle(), Patience);
        cut.FindAll("p.rc-guarded, p.rc-notice").Select(p => p.ClassName).Should().Equal("rc-guarded", "rc-notice");
        cut.Find(".rc-guarded").TextContent.Should().Be("This picture is rated X. " + Both);
        cut.Find(".rc-notice").TextContent.Should().Be("The recipe could not be saved: the disk is full");
        NoPromptText(cut);
    }

    public static TheoryData<string, bool, string> WhatIsGuarded => new()
    {
        // The sentence names only what the page really guards: a video post and a recipe without its file show no picture.
        // After "Show the prompt" it says the prompt is open (review round 1 of #66, R5).
        { "picture and prompt", false, "This picture is rated X. " + Both },
        { "picture and prompt", true, "This picture is rated X. In SFW mode its picture is blurred. Its prompt is open now." },
        { "rated 0", false, "This picture is not rated. " + Both },
        { "no picture file", false, "This picture is rated X. In SFW mode its prompt is closed until you open it." },
        { "no picture file", true, "This picture is rated X. Its prompt is open now." },
        { "video post", false, "This picture is rated X. In SFW mode its prompt is closed until you open it." },
        { "video post", true, "This picture is rated X. Its prompt is open now." },
        { "no prompt", false, "This picture is rated X. In SFW mode its picture is blurred." },
        { "neither", false, "This picture is rated X." },
    };

    [Theory]
    [MemberData(nameof(WhatIsGuarded))]
    public void TheGuardLine_NamesWhatThePageGuards(string kind, bool open, string sentence)
    {
        _mode.Mode = ContentMode.Sfw;
        if (kind is "picture and prompt" or "rated 0" or "video post" or "no prompt")
            _recipes.Pictures[Id] = Picture;
        var data = kind switch
        {
            "video post" => Secret with { Format = RecipeFileFormat.Video },
            "no prompt" or "neither" => Data with { Source = RecipeDataSource.ComfyUiWorkflow, Prompt = null, NegativePrompt = null },
            _ => Secret,
        };

        var cut = Open(Recipe(data: data, rating: kind == "rated 0" ? 0 : 8, type: kind == "video post" ? "video" : "image"));
        if (open)
            cut.Find(".rc-show-prompt").Click();

        cut.Find(".rc-guarded").TextContent.Should().Be(sentence);
        if (!open)
            NoPromptText(cut);
        if (kind == "video post")
            cut.FindAll(".rc-pic img").Should().BeEmpty();
    }

    [Fact]
    public void NothingToClose_HasNoButton_AndShowsItsWord()
    {
        _mode.Mode = ContentMode.Sfw;

        var cut = Open(Recipe(data: Data with { Prompt = null, NegativePrompt = "" }, rating: 8));

        cut.FindAll(".rc-show-prompt, .rc-closed").Should().BeEmpty("there is nothing to close");
        cut.Find(".rc-prompt .rc-text").TextContent.Should().Be("none given");
        cut.Find(".rc-negative .rc-text").TextContent.Should().Be("none given");
    }

    [Fact]
    public void AZeroedNegative_StaysSaid_WhileThePromptIsClosed()
    {
        _mode.Mode = ContentMode.Sfw;

        var cut = Open(Recipe(data: Secret with { NegativePrompt = null, NegativeZeroedOut = true }, rating: 8));

        cut.Find(".rc-prompt .rc-closed").TextContent.Should().Be("Closed in SFW mode");
        cut.Find(".rc-negative .rc-text").TextContent.Should().Be("none (the workflow zeroes out the negative prompt)");
        cut.FindAll(".rc-show-prompt").Should().ContainSingle();
        NoPromptText(cut);
    }

    [Fact]
    public void TheBlur_IsInTheStyleSheet_AndNothingTakesItAway()
    {
        // Without its comments: a comment's colon is no state.
        var css = Regex.Replace(Css(), @"/\*.*?\*/", "", RegexOptions.Singleline);

        Rule(css, ".rc-pic.rc-blur img").Should().Contain("filter: blur(48px) saturate(.7)").And.Contain("transform: scale(1.2)")
            .And.Contain("-webkit-user-drag: none").And.Contain("user-select: none");
        // The drag guard is the guarded picture's only (review round 1 of #66, R1): NSFW mode drags the picture out as before.
        Rule(css, ".rc-pic img").Should().NotContain("user-drag").And.NotContain("user-select");
        Rule(css, ".rc-pic").Should().Contain("overflow: hidden");
        // No other rule that can reach the recipe's picture sets a filter or a transform (review round 1 of #66, R2): a later
        // ".rc-left img { filter: none !important; }" would make it sharp.
        RulesReachingThePicture(css).Should().NotContain(rule => SetsFilterOrTransform(rule.Body),
            "only .rc-pic.rc-blur img draws the recipe's picture differently");
        // No hover, focus or active state of the picture or its box changes how it is drawn.
        Regex.Matches(css, @"[^{}]*\{")
            .Select(m => m.Value)
            .Where(selector => selector.Contains("rc-pic", StringComparison.Ordinal) || selector.Contains("rc-blur", StringComparison.Ordinal))
            .Should().NotBeEmpty()
            .And.NotContain(selector => selector.Contains(':', StringComparison.Ordinal));
    }

    /// <summary>
    /// Every rule (also inside an at-rule) with a selector that ends in an img and is bare or scoped by the recipe page's
    /// boxes (.recipe, .rc-left, .rc-page, .rc-pic), apart from the blur's own .rc-pic.rc-blur img.
    /// </summary>
    private static List<(string Selector, string Body)> RulesReachingThePicture(string css)
    {
        var rules = new List<(string, string)>();
        foreach (System.Text.RegularExpressions.Match rule in Regex.Matches(css, @"([^{}]+)\{([^{}]*)\}"))
        {
            foreach (var part in rule.Groups[1].Value.Split(','))
            {
                var selector = Regex.Replace(part.Trim(), @"\s+", " ");
                if (selector == ".rc-pic.rc-blur img" || !Regex.IsMatch(selector, @"(^|[\s>+~])img$"))
                    continue;
                if (selector == "img" || Regex.IsMatch(selector, @"\.(recipe|rc-left|rc-page|rc-pic)(?![\w-])"))
                    rules.Add((selector, rule.Groups[2].Value));
            }
        }

        return rules;
    }

    private static bool SetsFilterOrTransform(string body) => Regex.IsMatch(body, @"(^|[;{\s])(-webkit-)?(filter|transform)\s*:");

    private static string Rule(string css, string selector)
    {
        var match = Regex.Match(css, @"(?m)^\s*" + Regex.Escape(selector) + @"\s*\{([^}]*)\}");
        match.Success.Should().BeTrue($"app.css has a rule for {selector}");
        return match.Groups[1].Value;
    }

    private static string Css()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "DiffusionNexus.Studio.slnx"))) root = Path.GetDirectoryName(root)!;
        return File.ReadAllText(Path.Combine(root, "src", "DiffusionNexus.Studio.Electron", "wwwroot", "app.css"));
    }

    [Fact]
    public void InSfwMode_ASafeModelsRow_ShowsItsSafePicture_OrNone()
    {
        _mode.Mode = ContentMode.Sfw;
        var pictureless = Model(3) with { ModelVersions = [Model(3).ModelVersions[0] with { Images = [] }] };

        var cut = Open(Recipe([Uses(Model(1)), Uses(pictureless)]));

        Row(cut, "Model 1").QuerySelector(".th")!.GetAttribute("style").Should().Contain("image.civitai.com/x/width=450/1.jpeg");
        Row(cut, "Model 3").QuerySelector(".th")!.GetAttribute("style").Should().BeNullOrEmpty();
    }

    // ---------- #66: the rows are complete in SFW mode, an NSFW model's with its badge ----------

    /// <summary>The rows with an "NSFW" badge, by name.</summary>
    private static IReadOnlyList<string> Badged(IRenderedComponent<RecipePage> cut) =>
        [.. Rows(cut).Where(r => r.QuerySelector(".chip.nsfw") is not null).Select(r => r.QuerySelector(".nm")!.TextContent)];

    [Theory]
    [InlineData(1)] // a safe picture's recipe
    [InlineData(8)] // a guarded one
    public void AnNsfwModel_InSfwMode_IsListedWithItsBadge_TickedCountedAndDownloaded(int rating)
    {
        _mode.Mode = ContentMode.Sfw;

        var cut = Open(Recipe([Uses(Model(1)), Uses(Model(2, nsfw: true))], rating: rating, unlinked: [new RecipeLoraUse("private", null, 1, null)]));

        cut.WaitForAssertion(() => FootButton(cut).TextContent.Should().Be("Download the 2 missing"), Patience);
        // With the names open (#69): the row of #66. Masked, it is ticked, counted and downloaded the same (the #69 tests).
        cut.Find(".rc-show-names").Click();
        Rows(cut).Select(r => r.QuerySelector(".nm")!.TextContent).Should().Equal("Model 1", "Model 2", "private");
        Badged(cut).Should().Equal("Model 2");
        var row = Row(cut, "Model 2");
        row.QuerySelector(".rc-name-line .chip.nsfw")!.TextContent.Should().Be("NSFW");
        row.QuerySelector(".th")!.GetAttribute("style").Should().BeNullOrEmpty("SFW mode shows its safe picture, and it has none");
        cut.Markup.Should().NotContain("/2.jpeg");
        row.QuerySelector(".rc-state .chip")!.TextContent.Should().Be("Missing");
        var tick = row.QuerySelector("input[type=checkbox]")!;
        tick.HasAttribute("checked").Should().BeTrue("the page ticks every missing LoRA");
        tick.HasAttribute("disabled").Should().BeFalse();
        cut.Markup.Should().NotContain("hidden by SFW mode");
        Foot(cut).Should().Be("2 LoRAs · 4.0 MB");

        // Its tick counts like any other.
        Row(cut, "Model 2").QuerySelector("input[type=checkbox]")!.Change(false);
        Foot(cut).Should().Be("1 LoRA · 2.0 MB");
        FootButton(cut).TextContent.Should().Be("Download the missing one");
        Row(cut, "Model 2").QuerySelector("input[type=checkbox]")!.Change(true);
        Foot(cut).Should().Be("2 LoRAs · 4.0 MB");

        FootButton(cut).Click();
        cut.WaitForAssertion(() => _downloads.Added.Should().ContainSingle(), Patience);
        _downloads.Added[0].Select(r => r.Key).Should().Equal("civitai:file:100", "civitai:file:200");
    }

    [Fact]
    public void OnlyNsfwModels_InSfwMode_AreAllListed_TheBadgeAfterTheType()
    {
        _mode.Mode = ContentMode.Sfw;

        var cut = Open(Recipe([Uses(Model(2, nsfw: true)), Plain(Model(5, CivitaiModelType.Checkpoint, nsfw: true))]));

        cut.WaitForAssertion(() => FootButton(cut).TextContent.Should().Be("Download the missing one"), Patience);
        Badged(cut).Should().Equal("Mo…", "Mo…");
        // With the names open (#69): the rows of #66, the badge after the type.
        cut.Find(".rc-show-names").Click();
        Badged(cut).Should().Equal("Model 2", "Model 5");
        Row(cut, "Model 5").QuerySelectorAll(".rc-name-line .chip").Select(c => c.TextContent).Should().Equal("Checkpoint", "NSFW");
        Row(cut, "Model 5").QuerySelector(".rc-model-dl").Should().NotBeNull("an NSFW model downloads as any other");
        Foot(cut).Should().Be("1 LoRA · 2.0 MB");
        cut.FindAll(".rc-hidden, .rc-nores").Should().BeEmpty();
    }

    [Fact]
    public void AnNsfwModel_WithASafePicture_ShowsIt_InSfwMode()
    {
        _mode.Mode = ContentMode.Sfw;
        var nsfw = Model(2, nsfw: true);
        var version = nsfw.ModelVersions[0];
        var safe = new CivitaiModelImage { Id = 22, Url = "https://image.civitai.com/x/22.jpeg", NsfwLevel = 1, Width = 512, Height = 512 };
        var model = nsfw with { ModelVersions = [version with { Images = [version.Images[0], safe] }] };

        var cut = Open(Recipe([Uses(model)]));

        // Masked (#69), with its safe picture all the same.
        Row(cut, "Mo…").QuerySelector(".th")!.GetAttribute("style").Should().Contain("/22.jpeg");
        cut.Markup.Should().NotContain("/2.jpeg");
        Badged(cut).Should().Equal("Mo…");
    }

    [Fact]
    public void AnNsfwModel_InNsfwMode_IsShown_WithoutABadge()
    {
        var cut = Open(Recipe([Uses(Model(1)), Uses(Model(2, nsfw: true))]));

        cut.WaitForAssertion(() => FootButton(cut).TextContent.Should().Be("Download the 2 missing"), Patience);
        Rows(cut).Select(r => r.QuerySelector(".nm")!.TextContent).Should().Equal("Model 1", "Model 2");
        cut.FindAll(".chip.nsfw, .rc-hidden").Should().BeEmpty();
        Row(cut, "Model 2").QuerySelector(".th")!.GetAttribute("style").Should().Contain("/2.jpeg");
    }

    [Fact]
    public void SwitchingTheMode_KeepsEveryRow_AndTheBadgeAndPictureFollow()
    {
        _mode.Mode = ContentMode.Sfw;
        var cut = Open(Recipe([Uses(Model(1)), Uses(Model(2, nsfw: true))]));
        cut.WaitForAssertion(() => Badged(cut).Should().Equal("Mo…"), Patience);
        Rows(cut).Should().HaveCount(2);

        cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));
        cut.WaitForAssertion(() => Badged(cut).Should().BeEmpty(), Patience);
        Rows(cut).Should().HaveCount(2);
        Row(cut, "Model 2").QuerySelector(".th")!.GetAttribute("style").Should().Contain("/2.jpeg");

        cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));
        cut.WaitForAssertion(() => Badged(cut).Should().Equal("Mo…"), Patience);
        Rows(cut).Should().HaveCount(2);
        cut.Markup.Should().NotContain("/2.jpeg");
    }

    // ---------- #69: in SFW mode the names of NSFW models are masked until opened ----------

    // Words no fixed text of the page uses: none may be in its markup while the names are closed, case ignored.
    private const string NsfwName = "Mihaila Krea";
    private const string NsfwVersion = "Secret Cut v3";
    private const string FailedName = "Failed Secret";
    private const string UnlinkedName = "hidden_lora";
    private const string UnlinkedFile = @"Krea2\hidden_lora_file.safetensors";
    private const string MaskedRefusal = "Some of them could not be added. Show the names to read why.";

    /// <summary>Model(id) with names of its own.</summary>
    private static CivitaiModel Named(int id, string name, string version, bool nsfw = true)
    {
        var model = Model(id, nsfw: nsfw);
        return model with { Name = name, ModelVersions = [model.ModelVersions[0] with { Name = version }] };
    }

    /// <summary>A resource Civitai could not load: its name comes from the picture's own data.</summary>
    private static CivitaiRecipeResource Failed(int versionId, string name, string error = "429 Too Many Requests") =>
        new(versionId, Model(3).ModelVersions[0] with { Id = versionId, Name = "Failed Version", Model = new CivitaiVersionModelInfo { Name = name } },
            null, null, error);

    private static void NamesNothing(IRenderedComponent<RecipePage> cut, params string[] names)
    {
        var markup = cut.Markup.ToLowerInvariant();
        foreach (var name in names)
            markup.Should().NotContain(name.ToLowerInvariant());
    }

    private static IReadOnlyList<string> Names(IRenderedComponent<RecipePage> cut) =>
        [.. Rows(cut).Select(r => r.QuerySelector(".nm")!.TextContent)];

    private static AngleSharp.Dom.IElement FactBox(IRenderedComponent<RecipePage> cut, string label) =>
        cut.FindAll(".facts > div").Single(d => d.QuerySelector("small")!.TextContent == label);

    [Fact]
    public void InSfwMode_AnNsfwModelsRow_IsMasked_ASafeOneIsNamed_AndBothAreDownloaded()
    {
        _mode.Mode = ContentMode.Sfw;

        var cut = Open(Recipe([Uses(Model(1)), Uses(Named(2, NsfwName, NsfwVersion))], rating: 1));

        cut.WaitForAssertion(() => FootButton(cut).TextContent.Should().Be("Download the 2 missing"), Patience);
        Names(cut).Should().Equal("Model 1", "Mi…");
        Badged(cut).Should().Equal("Mi…");
        Row(cut, "Mi…").QuerySelector(".mm")!.TextContent.Should().Be("Krea 2 · 2.0 MB");
        Row(cut, "Model 1").QuerySelector(".mm")!.TextContent.Should().Be("v1 · Krea 2 · 2.0 MB");
        cut.Find(".rc-show-names").TextContent.Should().Be("Show the names");
        NamesNothing(cut, NsfwName, NsfwVersion, "model-2.safetensors");

        // The settings' fields repeat a model's or a file's name: masked while a row is.
        Fact(cut, "Checkpoint").Should().Be("kr…");
        Fact(cut, "VAE").Should().Be("ae…");
        FactBox(cut, "Checkpoint").QuerySelector("[title]")!.GetAttribute("title").Should().Be("kr…");
        NamesNothing(cut, "krea2.safetensors", "ae.safetensors");

        // Ticked, counted and downloaded as any other.
        Row(cut, "Mi…").QuerySelector("input[type=checkbox]")!.GetAttribute("aria-label").Should().Be("Download this LoRA");
        Foot(cut).Should().Be("2 LoRAs · 4.0 MB");
        FootButton(cut).Click();
        cut.WaitForAssertion(() => _downloads.Added.Should().ContainSingle(), Patience);
        _downloads.Added[0].Select(r => r.Key).Should().Equal("civitai:file:100", "civitai:file:200");
    }

    [Fact]
    public void ShowTheNames_ShowsThemWithTheBadge_AndLeavesThePromptClosed()
    {
        _mode.Mode = ContentMode.Sfw;
        var cut = Open(Recipe([Uses(Model(1)), Uses(Named(2, NsfwName, NsfwVersion))], Secret, rating: 8));
        cut.WaitForAssertion(() => cut.FindAll(".rc-show-names").Should().ContainSingle(), Patience);

        cut.Find(".rc-show-names").Click();

        Names(cut).Should().Equal("Model 1", NsfwName);
        Badged(cut).Should().Equal(NsfwName);
        Row(cut, NsfwName).QuerySelector(".mm")!.TextContent.Should().Be("Secret Cut v3 · Krea 2 · 2.0 MB");
        Fact(cut, "Checkpoint").Should().Be("krea2.safetensors");
        cut.FindAll(".rc-show-names").Should().BeEmpty();
        NoPromptText(cut);
        cut.FindAll(".rc-show-prompt").Should().ContainSingle("the smaller click never opens the prompt");
    }

    [Fact]
    public void AGuardedRecipe_MasksItsNsfwAndUnratedRows_NamesASafeModel_AndShowThePromptOpensBoth()
    {
        _mode.Mode = ContentMode.Sfw;
        var cut = Open(Recipe(
            [Uses(Model(1)), Uses(Named(2, NsfwName, NsfwVersion)), Failed(30, FailedName, "429 for Failed Secret")],
            Secret, rating: 8, unlinked: [new RecipeLoraUse(UnlinkedName, UnlinkedFile, 1, null)]));

        cut.WaitForAssertion(() => FootButton(cut).TextContent.Should().Be("Download the 2 missing"), Patience);
        Names(cut).Should().Equal("Model 1", "Mi…", "Fa…", "hi…");
        Badged(cut).Should().Equal("Mi…", "Fa…", "hi…");
        Row(cut, "Fa…").QuerySelector(".rc-note")!.TextContent.Should().Be("Could not be loaded");
        Row(cut, "Fa…").QuerySelector(".rc-retry").Should().NotBeNull();
        Row(cut, "hi…").QuerySelector(".rc-note")!.TextContent.Should().Be("not linked on Civitai");
        Row(cut, "hi…").QuerySelector(".mm").Should().BeNull();
        NamesNothing(cut, NsfwName, NsfwVersion, FailedName, "Failed Version", UnlinkedName, "hidden_lora_file", "429");
        Fact(cut, "Checkpoint").Should().Be("kr…");
        Fact(cut, "VAE").Should().Be("ae…");

        cut.Find(".rc-show-prompt").Click();

        Names(cut).Should().Equal("Model 1", NsfwName, FailedName, UnlinkedName);
        Badged(cut).Should().Equal(NsfwName);
        Row(cut, FailedName).QuerySelector(".rc-note")!.TextContent.Should().Be("429 for Failed Secret");
        Row(cut, UnlinkedName).QuerySelector(".mm")!.TextContent.Should().Be(UnlinkedFile);
        Fact(cut, "Checkpoint").Should().Be("krea2.safetensors");
        Fact(cut, "VAE").Should().Be("ae.safetensors");
        cut.Find(".rc-prompt .rc-text").TextContent.Should().Be(SecretPrompt);
        cut.FindAll(".rc-show-names, .rc-show-prompt").Should().BeEmpty();
    }

    [Fact]
    public void ASafePicturesRecipe_DoesNotMaskAnUnlinkedOrAFailedRow()
    {
        _mode.Mode = ContentMode.Sfw;

        var cut = Open(Recipe([Uses(Model(1)), Failed(30, FailedName)], rating: 1, unlinked: [new RecipeLoraUse(UnlinkedName, UnlinkedFile, 1, null)]));

        Names(cut).Should().Equal("Model 1", FailedName, UnlinkedName);
        cut.FindAll(".rc-show-names, .chip.nsfw").Should().BeEmpty();
        Fact(cut, "Checkpoint").Should().Be("krea2.safetensors");
    }

    public static TheoryData<string> NothingMasked => new() { "sfw, safe models", "nsfw" };

    [Theory]
    [MemberData(nameof(NothingMasked))]
    public void NoMaskedRow_HasNoShowTheNames_AndTheFieldsAsTheyAre(string kind)
    {
        _mode.Mode = kind == "nsfw" ? ContentMode.Nsfw : ContentMode.Sfw;
        var recipe = kind switch
        {
            "sfw, safe models" => Recipe([Uses(Model(1)), Uses(Named(2, "Safe Name", "Safe Version", nsfw: false))], rating: 1),
            _ => Recipe([Uses(Model(1)), Uses(Named(2, NsfwName, NsfwVersion)), Failed(30, FailedName)], Secret, rating: 8,
                unlinked: [new RecipeLoraUse(UnlinkedName, UnlinkedFile, 1, null)]),
        };

        var cut = Open(recipe);

        cut.WaitForAssertion(() => FootButton(cut).TextContent.Should().Be("Download the 2 missing"), Patience);
        cut.FindAll(".rc-show-names, .chip.nsfw").Should().BeEmpty();
        Names(cut).Should().NotContain(n => n.EndsWith('…'));
        Fact(cut, "Checkpoint").Should().Be("krea2.safetensors");
        Fact(cut, "VAE").Should().Be("ae.safetensors");
        FactBox(cut, "Checkpoint").QuerySelector("[title]").Should().BeNull("an unmasked field is as before #69");
        if (kind == "nsfw")
        {
            Names(cut).Should().Equal("Model 1", NsfwName, FailedName, UnlinkedName);
            Row(cut, NsfwName).QuerySelector("input[type=checkbox]")!.GetAttribute("aria-label").Should().Be($"Download {NsfwName}");
            Row(cut, FailedName).QuerySelector(".rc-note")!.TextContent.Should().Be("429 Too Many Requests");
        }
    }

    [Fact]
    public void SwitchingTheMode_ShowsTheNames_AndBackInSfw_TheyAreClosedAgain()
    {
        _mode.Mode = ContentMode.Sfw;
        var cut = Open(Recipe([Uses(Named(2, NsfwName, NsfwVersion))], Secret, rating: 8));
        cut.WaitForAssertion(() => cut.FindAll(".rc-show-names").Should().ContainSingle(), Patience);
        cut.Find(".rc-show-names").Click();
        Names(cut).Should().Equal(NsfwName);

        cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));
        cut.WaitForAssertion(() => cut.FindAll(".rc-guarded").Should().BeEmpty(), Patience);
        Names(cut).Should().Equal(NsfwName);
        cut.FindAll(".rc-show-names, .chip.nsfw").Should().BeEmpty();

        // Back in SFW mode: masked again, though the names were open before.
        cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));
        cut.WaitForAssertion(() => Names(cut).Should().Equal("Mi…"), Patience);
        cut.FindAll(".rc-show-names").Should().ContainSingle();
        NamesNothing(cut, NsfwName, NsfwVersion, "krea2.safetensors");

        // And a switch closes what "Show the prompt" opened too.
        cut.Find(".rc-show-prompt").Click();
        Names(cut).Should().Equal(NsfwName);
        cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));
        cut.WaitForAssertion(() => cut.FindAll(".rc-guarded").Should().BeEmpty(), Patience);
        cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));
        cut.WaitForAssertion(() => Names(cut).Should().Equal("Mi…"), Patience);
        NoPromptText(cut);
    }

    [Fact]
    public void AnotherPicture_ClosesTheNamesAgain()
    {
        _mode.Mode = ContentMode.Sfw;
        Opens(Recipe([Uses(Named(2, NsfwName, NsfwVersion))], rating: 1, id: 1));
        Opens(Recipe([Uses(Named(4, "Velvet Secret", "Hidden Take"))], rating: 1, id: 2));
        var cut = Render<RecipePage>(p => p.Add(c => c.ImageId, 1L));
        cut.WaitForAssertion(() => cut.FindAll(".rc-show-names").Should().ContainSingle(), Patience);
        cut.Find(".rc-show-names").Click();
        Names(cut).Should().Equal(NsfwName);

        cut.Render(p => p.Add(c => c.ImageId, 2L));

        cut.WaitForAssertion(() => Names(cut).Should().Equal("Ve…"), Patience);
        cut.FindAll(".rc-show-names").Should().ContainSingle();
        NamesNothing(cut, "Velvet Secret", "Hidden Take");
    }

    [Fact]
    public void AGuardedRecipe_WithOnlySafeModels_MasksCheckpointAndVae_UntilTheNamesAreOpen()
    {
        // Review round 1 of #69: these two names come from the NSFW picture's own data, as an unrated row's does. No row
        // is masked here (both models are rated safe), and still the fields are, with the one button to open them.
        _mode.Mode = ContentMode.Sfw;
        var cut = Open(Recipe(
            [Uses(Model(1)), Uses(Named(2, "Safe Name", "Safe Version", nsfw: false))],
            Secret with { Checkpoint = "pornmaster_v8.safetensors", Vae = "velvetvae.safetensors" }, rating: 8));

        cut.WaitForAssertion(() => FootButton(cut).TextContent.Should().Be("Download the 2 missing"), Patience);
        Names(cut).Should().Equal("Model 1", "Safe Name");
        cut.FindAll(".chip.nsfw").Should().BeEmpty();
        Fact(cut, "Checkpoint").Should().Be("po…");
        Fact(cut, "VAE").Should().Be("ve…");
        NamesNothing(cut, "pornmaster", "velvetvae");
        cut.FindAll(".rc-show-names").Should().ContainSingle();

        cut.Find(".rc-show-names").Click();

        Fact(cut, "Checkpoint").Should().Be("pornmaster_v8.safetensors");
        Fact(cut, "VAE").Should().Be("velvetvae.safetensors");
        cut.FindAll(".rc-show-names").Should().BeEmpty();
        cut.FindAll(".rc-show-prompt").Should().ContainSingle("the names' button never opens the prompt");
    }

    [Fact]
    public void AGuardedRecipe_WithoutACheckpointOrVae_AndWithoutAMaskedRow_HasNoShowTheNames()
    {
        _mode.Mode = ContentMode.Sfw;
        var cut = Open(Recipe([Uses(Model(1))], Secret with { Checkpoint = null, Vae = null }, rating: 8));

        cut.WaitForAssertion(() => FootButton(cut).TextContent.Should().Be("Download the missing one"), Patience);
        cut.FindAll(".rc-show-names").Should().BeEmpty();
    }

    [Fact]
    public void ARefusalThatNamesNoModel_IsShownAsItIs_AlsoBesideAMaskedRow()
    {
        // Review round 1 of #69: "No LoRA folder is set." names nothing, and the user must read it to act; hiding it
        // behind "Show the names" made him reveal the NSFW names to learn he has to set a folder.
        _mode.Mode = ContentMode.Sfw;
        _settings.Settings = new StudioSettings(UpdateChannel.Stable, LoraSortByCategory: false);
        var cut = Open(Recipe([Uses(Model(1)), Uses(Named(2, NsfwName, NsfwVersion))], rating: 1));
        cut.WaitForAssertion(() => FootButton(cut).TextContent.Should().Be("Download the 2 missing"), Patience);

        FootButton(cut).Click();

        cut.WaitForAssertion(() => cut.Find(".rc-refusal").TextContent.Should().Be("No LoRA folder is set."), Patience);
        NamesNothing(cut, NsfwName, NsfwVersion);
        _downloads.Added.Should().BeEmpty();
    }

    [Fact]
    public void TheRefusal_WithAMaskedRow_IsTheFixedSentence_AndTheNamesOpenIt()
    {
        _mode.Mode = ContentMode.Sfw;
        var cut = Open(Recipe([Uses(Model(1)), Uses(Named(2, NsfwName, NsfwVersion))], rating: 1));
        cut.WaitForAssertion(() => FootButton(cut).TextContent.Should().Be("Download the 2 missing"), Patience);

        // The library got the NSFW one a moment ago: the offers name it in their sentence.
        _library.Installed = Installed([20]);
        FootButton(cut).Click();

        cut.WaitForAssertion(() => cut.Find(".rc-refusal").TextContent.Should().Be(MaskedRefusal), Patience);
        NamesNothing(cut, NsfwName, NsfwVersion);
        _downloads.Added.Should().BeEmpty();

        cut.Find(".rc-show-names").Click();
        cut.Find(".rc-refusal").TextContent.Should().Be($"{NsfwName} {NsfwVersion} is already in your library.");
    }

    // D11: a shown prompt names no LoRA through its tag while a row is masked.
    private const string TaggedPrompt = "a cat <lora:mihaila_krea_v2:0.8> on a roof";
    private const string TaggedNegative = "<LoRA:mihaila_neg> blurry";

    [Fact]
    public async Task ASafePicturesPrompt_WithAMaskedRow_NamesNoLoraByItsTag_UntilTheNamesAreOpen()
    {
        _mode.Mode = ContentMode.Sfw;
        var cut = Open(Recipe([Uses(Named(2, NsfwName, NsfwVersion))], Data with { Prompt = TaggedPrompt, NegativePrompt = TaggedNegative }, rating: 1));
        cut.WaitForAssertion(() => cut.FindAll(".rc-show-names").Should().ContainSingle(), Patience);

        NamesNothing(cut, "mihaila_krea_v2", "mihaila_neg");
        cut.Find(".rc-prompt .rc-text").TextContent.Should().Be("a cat <lora:…:0.8> on a roof");
        cut.Find(".rc-negative .rc-text").TextContent.Should().Be("<LoRA:…> blurry");

        cut.Find(".rc-prompt .rc-copy").Click();
        cut.Find(".rc-negative .rc-copy").Click();
        await Task.Yield();
        _clipboard.Copied.Should().Equal(TaggedPrompt, TaggedNegative);

        cut.Find(".rc-show-names").Click();
        cut.Find(".rc-prompt .rc-text").TextContent.Should().Be(TaggedPrompt);
        cut.Find(".rc-negative .rc-text").TextContent.Should().Be(TaggedNegative);
    }

    [Theory]
    [InlineData(ContentMode.Sfw)]
    [InlineData(ContentMode.Nsfw)]
    public void APromptsTags_WithoutAMaskedRow_AreShownAsTheyAre(ContentMode mode)
    {
        _mode.Mode = mode;
        var model = mode == ContentMode.Sfw ? Named(2, "Safe Name", "Safe Version", nsfw: false) : Named(2, NsfwName, NsfwVersion);

        var cut = Open(Recipe([Uses(model)], Data with { Prompt = TaggedPrompt, NegativePrompt = TaggedNegative }, rating: 1));

        cut.WaitForAssertion(() => FootButton(cut).TextContent.Should().Be("Download the missing one"), Patience);
        cut.FindAll(".rc-show-names").Should().BeEmpty();
        cut.Find(".rc-prompt .rc-text").TextContent.Should().Be(TaggedPrompt);
        cut.Find(".rc-negative .rc-text").TextContent.Should().Be(TaggedNegative);
    }

    [Fact]
    public void AGuardedPrompt_AfterShowThePrompt_ShowsItsRealTags()
    {
        _mode.Mode = ContentMode.Sfw;
        var cut = Open(Recipe([Uses(Named(2, NsfwName, NsfwVersion))], Data with { Prompt = TaggedPrompt, NegativePrompt = TaggedNegative }, rating: 8));
        cut.WaitForAssertion(() => cut.FindAll(".rc-show-prompt").Should().ContainSingle(), Patience);
        NamesNothing(cut, "mihaila_krea_v2", "mihaila_neg");

        cut.Find(".rc-show-prompt").Click();

        cut.Find(".rc-prompt .rc-text").TextContent.Should().Be(TaggedPrompt);
    }

    // ---------- the picture ----------

    [Fact]
    public void ThePicture_ComesFromTheEndpoint()
    {
        _recipes.Pictures[Id] = @"X:\Recipes\143992601\original.png";

        var cut = Open(Recipe());

        cut.Find(".rc-pic img").GetAttribute("src").Should().Be("/recipes/pictures/143992601");
    }

    [Fact]
    public void AVideoPost_SaysVideoPost()
    {
        var cut = Open(Recipe(data: ImageRecipeData.Empty(RecipeFileFormat.Video), type: "video"));

        cut.Find(".rc-pic").TextContent.Should().Contain("Video post");
        cut.FindAll(".rc-pic img").Should().BeEmpty();
    }

    [Fact]
    public void NoPictureFile_ShowsNoPicture_AndAnUnknownCreatorIsSaid()
    {
        var cut = Open(Recipe() with { Image = Recipe().Image with { Username = null, Width = null, Height = null, BaseModel = null } });

        cut.FindAll(".rc-pic img").Should().BeEmpty();
        cut.Find(".rc-by").TextContent.Should().Be("by an unknown creator · SFW · PG");
        cut.FindAll(".rc-size").Should().BeEmpty();
    }

    [Fact]
    public async Task CopyAndOpenOnCivitai_GoThroughTheApp()
    {
        var cut = Open(Recipe());

        cut.Find(".rc-prompt .rc-copy").Click();
        cut.Find(".rc-open").Click();

        await Task.Yield();
        _clipboard.Copied.Should().Equal("a cat on a roof at night");
        _shell.OpenedUrls.Should().Equal("https://civitai.com/images/143992601");
    }

    [Fact]
    public void ALongPrompt_ShowsAllOnRequest()
    {
        var cut = Open(Recipe(data: Data with { Prompt = new string('a', 400) }));

        cut.Find(".rc-prompt .prompt").ClassList.Should().Contain("collapsed");
        cut.Find(".rc-prompt .rc-more").TextContent.Should().Be("Show all");
        cut.Find(".rc-prompt .rc-more").Click();
        cut.Find(".rc-prompt .prompt").ClassList.Should().NotContain("collapsed");
        cut.Find(".rc-prompt .rc-more").TextContent.Should().Be("Show less");
        cut.FindAll(".rc-negative .rc-more").Should().BeEmpty("a short text needs none");
    }

    // ---------- the prerender ----------

    [Fact]
    public void NoRequest_InThePrerender()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));
        Opens(Recipe());

        var cut = RenderPage();

        cut.Find(".crumb").TextContent.Should().Be("Recipe");
        _recipes.Opens.Should().BeEmpty();
        _recipes.SavedReads.Should().BeEmpty();
        _recipes.ListCalls.Should().Be(0);
        _library.InstalledReads.Should().Be(0);
    }

    [Fact]
    public async Task LeavingThePage_LetsGoOfEveryEvent()
    {
        // The window's RecipesSession (#49) lives as long as the window and keeps its own listeners (the store's Changed,
        // the library, the queue, the database): counted with it already started, before the page is rendered. Whatever
        // the page or its components take on top, they give back.
        var session = Services.GetRequiredService<RecipesSession>();
        await session.StartAsync();
        var before = Listeners();
        before.Recipes.Should().Be(1, "the session listens to the store");

        // An early-access LoRA: its row's WaitButton follows the waitlist.
        var cut = Open(Recipe([Uses(Model(1, earlyAccess: true))]));
        cut.WaitForAssertion(() => cut.FindAll(".rc-wait").Should().ContainSingle());
        var open = Listeners();
        open.Mode.Should().BeGreaterThan(before.Mode);
        open.Library.Should().BeGreaterThan(before.Library);
        open.Downloads.Should().BeGreaterThan(before.Downloads);
        open.Database.Should().BeGreaterThan(before.Database);
        open.Waitlist.Should().BeGreaterThan(before.Waitlist);

        await DisposeComponentsAsync();

        Listeners().Should().Be(before, "exactly the session's listeners are left, none of the page's");
    }

    private (int Mode, int Library, int Downloads, int Database, int Waitlist, int Recipes) Listeners() =>
        (_mode.Listeners, _library.CardsChangedListeners, _downloads.ChangedListeners, _database.ChangedSubscribers,
            _waitlist.Listeners, _recipes.Listeners);

    [Fact]
    public void DownloadTheMissing_TwiceQuickly_AddsOnce()
    {
        var gate = new TaskCompletionSource();
        var cut = Open(Recipe([Uses(Model(1)), Uses(Model(2))]));
        cut.WaitForAssertion(() => FootButton(cut).TextContent.Should().Be("Download the 2 missing"));

        // The offers read the library while the first click runs: the clicks after it meet a running one.
        _library.InstalledGate = gate.Task;
        var button = FootButton(cut);
        button.Click();
        button.Click();
        _library.InstalledGate = null;
        cut.InvokeAsync(gate.SetResult);

        cut.WaitForAssertion(() => _downloads.Added.Should().ContainSingle());
        Thread.Sleep(100);
        _downloads.Added.Should().ContainSingle();
    }

    // ---------- the way back and the star (#49) ----------

    [Fact]
    public void OpenedFromTheList_HasBackToThatView_AndTheStar()
    {
        var recipe = Recipe();
        _recipes.Put(new StoredRecipe(Id, @"X:\Recipes\" + Id, new SavedRecipe(SavedRecipe.CurrentFormat, DateTimeOffset.Now, false, recipe), 10, null));
        var session = Services.GetRequiredService<RecipesSession>();
        var navigation = Services.GetRequiredService<NavigationManager>();
        session.View = RecipesView.Kept;
        session.OpenedFromList = Id;

        var cut = Open(recipe);

        cut.Find(".rc-back").TextContent.Should().Be("← Back to Kept");
        cut.WaitForAssertion(() => cut.Find(".rc-star").TextContent.Should().Be("☆"));
        cut.Find(".rc-star").GetAttribute("title").Should().Be("Keep this recipe: clearing the history leaves it alone");

        cut.Find(".rc-star").Click();

        _recipes.KeptCalls.Single().Should().BeEquivalentTo((new long[] { Id }, true));
        cut.WaitForAssertion(() => cut.Find(".rc-star").TextContent.Should().Be("★"));
        session.View = RecipesView.History;
        cut.Render();
        cut.Find(".rc-back").TextContent.Should().Be("← Back to History");

        cut.Find(".rc-back").Click();
        navigation.Uri.Should().EndWith("/recipes");
    }

    [Fact]
    public void OpenedFromAPastedLink_HasBackToRecipes()
    {
        var cut = Open(Recipe());

        cut.Find(".rc-back").TextContent.Should().Be("← Recipes");
        cut.FindAll(".rc-star").Should().BeEmpty("a recipe that is not saved has nothing to keep");
    }
}
