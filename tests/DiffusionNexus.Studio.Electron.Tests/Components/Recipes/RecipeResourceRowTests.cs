using Bunit;
using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Downloads.Civitai;
using DiffusionNexus.Studio.Downloads.Recipes;
using DiffusionNexus.Studio.Electron.Components.Pages.Recipes;
using DiffusionNexus.Studio.Electron.Services.Downloads;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Recipes;

/// <summary>
/// One row of a recipe's "LoRAs and models used", alone (#69): masked, it shows the masked name and the "NSFW" badge, and
/// nothing else that names the model (no version's name, no file name, no load error's text); not masked, it is the row
/// of #66, unchanged. The rows are made by the real <see cref="RecipeRows.Of"/> on the real offers with a fake library.
/// </summary>
public sealed class RecipeResourceRowTests : BunitContext
{
    // Words no fixed text of the row uses: none of them may be in a masked row's markup, case ignored.
    private const string ModelName = "Mihaila Krea";
    private const string VersionName = "Secret Cut v3";
    private const string FileName = "mihaila-secret-file.safetensors";
    private static readonly string[] Names = ["mihaila", "secret cut", "secret-file", "krea2\\"];

    private readonly FakeLoraLibrary _library = new();
    private readonly FakeDownloads _downloads = new();
    private readonly FakeStudioSettingsStore _settings = new();
    private readonly CivitaiOffers _offers;

    public RecipeResourceRowTests()
    {
        _settings.Settings = new StudioSettings(UpdateChannel.Stable,
            Imported: ImportedSettings.None with { LoraFolders = [new(@"X:\Fixture\Loras", true)] }, LoraSortByCategory: false);
        _offers = new CivitaiOffers(new Mock<ICivitaiClient>(MockBehavior.Strict).Object, _library, _downloads, _settings, new Mock<IApiKeys>().Object);
    }

    /// <summary>An NSFW LoRA (or a checkpoint) with one version and one file of 2 MB, and no safe picture.</summary>
    private static CivitaiModel Model(CivitaiModelType type = CivitaiModelType.LORA, bool nsfw = true) =>
        new()
        {
            Id = 7,
            Name = ModelName,
            Type = type,
            Nsfw = nsfw,
            Creator = new CivitaiCreator { Username = "maker" },
            ModelVersions =
            [
                new CivitaiModelVersion
                {
                    Id = 70,
                    ModelId = 7,
                    Name = VersionName,
                    BaseModel = "Krea 2",
                    PublishedAt = DateTimeOffset.Parse("2026-11-01T00:00:00Z"),
                    Files =
                    [
                        new CivitaiModelFile
                        {
                            Id = 700, Name = FileName, SizeKB = 2048, Primary = true,
                            DownloadUrl = "https://civitai.com/api/download/models/70",
                        },
                    ],
                    Images = [new CivitaiModelImage { Id = 7, Url = "https://image.civitai.com/x/7.jpeg", NsfwLevel = nsfw ? 8 : 1, Width = 512, Height = 512 }],
                },
            ],
        };

    private static CivitaiImageRecipe Recipe(IReadOnlyList<CivitaiRecipeResource>? resources = null, IReadOnlyList<RecipeLoraUse>? unlinked = null) =>
        new(1,
            new CivitaiModelImage { Id = 1, Url = "https://image.civitai.com/x/original=true/1.jpeg", Type = "image", BrowsingLevel = 8 },
            8, null, ImageRecipeData.Empty(RecipeFileFormat.Png), resources ?? [], unlinked ?? [], false);

    private static CivitaiRecipeResource Uses(CivitaiModel model, double? weight = 0.8) =>
        new(model.ModelVersions[0].Id, model.ModelVersions[0], model, new RecipeLoraUse(model.Name, FileName, weight, null), null);

    private RecipeRow RowOf(CivitaiImageRecipe recipe, ContentMode mode = ContentMode.Sfw) =>
        RecipeRows.Of(recipe, InstalledAnswer.Known(InstalledLoras.None), _offers, mode).Single();

    private IRenderedComponent<RecipeResourceRow> RenderRow(RecipeRow row, bool masked, bool safeOnly = true, Action<bool>? onTick = null) =>
        Render<RecipeResourceRow>(p => p
            .Add(c => c.Row, row)
            .Add(c => c.Ticked, true)
            .Add(c => c.SafeOnly, safeOnly)
            .Add(c => c.Masked, masked)
            .Add(c => c.OnTick, value => onTick?.Invoke(value)));

    /// <summary>Not one of the names, anywhere: text, title, aria-label, style.</summary>
    private static void NamesNothing(IRenderedComponent<RecipeResourceRow> cut)
    {
        var markup = cut.Markup.ToLowerInvariant();
        foreach (var name in Names)
            markup.Should().NotContain(name);
    }

    // ---------- masked ----------

    [Fact]
    public void AMaskedLinkedLora_ShowsTheMaskAndTheFacts_AndNamesNothing()
    {
        var ticks = new List<bool>();
        var row = RowOf(Recipe([Uses(Model())]));

        var cut = RenderRow(row, masked: true, onTick: ticks.Add);

        NamesNothing(cut);
        var name = cut.Find(".nm");
        name.TextContent.Should().Be("Mi…");
        name.GetAttribute("title").Should().Be("Mi…");
        cut.FindAll(".rc-name-line .chip").Select(c => c.TextContent).Should().Equal("NSFW");
        cut.Find(".mm").TextContent.Should().Be("Krea 2 · 2.0 MB");
        cut.Find(".w").TextContent.Should().Be("weight 0.8");
        cut.Find(".rc-state .chip").TextContent.Should().Be("Missing");
        cut.Find(".th").GetAttribute("style").Should().BeNullOrEmpty("SFW mode shows its safe picture, and it has none");

        var tick = cut.Find("input[type=checkbox]");
        tick.GetAttribute("aria-label").Should().Be("Download this LoRA");
        tick.HasAttribute("checked").Should().BeTrue();
        tick.HasAttribute("disabled").Should().BeFalse();
        tick.Change(false);
        ticks.Should().Equal(false);
    }

    [Fact]
    public void AMaskedModel_KeepsItsTypeChip_AndItsDownloadButton()
    {
        var row = RowOf(Recipe([new CivitaiRecipeResource(70, Model(CivitaiModelType.Checkpoint).ModelVersions[0], Model(CivitaiModelType.Checkpoint), null, null)]));

        var cut = RenderRow(row, masked: true);

        NamesNothing(cut);
        cut.FindAll(".rc-name-line .chip").Select(c => c.TextContent).Should().Equal("Checkpoint", "NSFW");
        cut.Find(".rc-model-dl").TextContent.Should().Be("Download…");
        cut.Find(".mm").TextContent.Should().Be("Krea 2 · 2.0 MB");
    }

    [Fact]
    public void AMaskedUnlinkedLora_HasNoMetaLine_AndKeepsItsFixedNote()
    {
        var row = RowOf(Recipe(unlinked: [new RecipeLoraUse("mihaila_private", @"Krea2\mihaila-secret-file.safetensors", 0.5, null)]));

        var cut = RenderRow(row, masked: true);

        NamesNothing(cut);
        cut.Find(".nm").TextContent.Should().Be("mi…");
        cut.FindAll(".mm").Should().BeEmpty("an unlinked row's meta line is its file name");
        cut.Find(".rc-note").TextContent.Should().Be("not linked on Civitai");
        cut.Find(".rc-name-line .chip.nsfw").TextContent.Should().Be("NSFW");
        cut.Find(".w").TextContent.Should().Be("weight 0.5");
    }

    [Fact]
    public void AMaskedRowWithALoadError_SaysCouldNotBeLoaded_NeverTheErrorsText()
    {
        var version = Model().ModelVersions[0];
        var row = RowOf(Recipe([new CivitaiRecipeResource(70, version with { Model = new CivitaiVersionModelInfo { Name = ModelName } }, null, null,
            "Mihaila Krea answered 429 Too Many Requests")]));

        var cut = RenderRow(row, masked: true);

        NamesNothing(cut);
        cut.Markup.Should().NotContain("429");
        cut.Find(".rc-note").TextContent.Should().Be("Could not be loaded");
        cut.Find(".rc-retry").TextContent.Should().Be("Try again");
        cut.Find(".mm").TextContent.Should().Be("Krea 2", "a failed row knows the base model from the picture's data");
    }

    [Fact]
    public void AMaskedRowThatIsNotOffered_KeepsTheFixedSentence()
    {
        var model = Model(CivitaiModelType.TextualInversion);
        var row = RowOf(Recipe([new CivitaiRecipeResource(70, model.ModelVersions[0], model, null, null)]));

        var cut = RenderRow(row, masked: true);

        NamesNothing(cut);
        cut.Find(".rc-note").TextContent.Should().Be("This is a textual inversion. Studio does not download these yet.");
    }

    [Fact]
    public void AMaskedRowWhoseVersionIsNotListed_KeepsTheFixedSentence()
    {
        var model = Model();
        var row = RowOf(Recipe([new CivitaiRecipeResource(71, model.ModelVersions[0] with { Id = 71 }, model, null, null)]));

        var cut = RenderRow(row, masked: true);

        NamesNothing(cut);
        cut.Find(".rc-note").TextContent.Should().Be("version not listed on the model page");
        cut.Find(".mm").TextContent.Should().Be("Krea 2");
    }

    // ---------- what a row knows for its mask ----------

    [Fact]
    public void TheRowsOwnValues_AreMadeWithIt_NeverParsedFromItsMeta()
    {
        var linked = RowOf(Recipe([Uses(Model())]));
        linked.MaskedMeta.Should().Be("Krea 2 · 2.0 MB");
        linked.HasFixedNote.Should().BeFalse();
        linked.HasOwnRating.Should().BeTrue();

        var unlinked = RowOf(Recipe(unlinked: [new RecipeLoraUse("x", "x.safetensors", 1, null)]));
        unlinked.MaskedMeta.Should().BeEmpty();
        unlinked.HasFixedNote.Should().BeTrue();
        unlinked.HasOwnRating.Should().BeFalse();

        var failed = RowOf(Recipe([new CivitaiRecipeResource(70, null, null, null, "not found on Civitai")]));
        failed.MaskedMeta.Should().BeEmpty();
        failed.HasFixedNote.Should().BeFalse("a load error is the client's or Civitai's text");
        failed.HasOwnRating.Should().BeFalse();
    }

    // ---------- not masked: the row of #66, unchanged ----------

    [Fact]
    public void NotMasked_InSfwMode_IsTheRowOf66()
    {
        var row = RowOf(Recipe([Uses(Model())]));

        var cut = RenderRow(row, masked: false);

        cut.MarkupMatches(
            """
            <div class="res">
              <input type="checkbox" aria-label="Download Mihaila Krea" checked>
              <div class="th"></div>
              <div class="rc-name">
                <div class="rc-name-line">
                  <span class="nm" title="Mihaila Krea">Mihaila Krea</span>
                  <span class="chip nsfw">NSFW</span>
                </div>
                <div class="mm">Secret Cut v3 · Krea 2 · 2.0 MB</div>
              </div>
              <div class="rc-state"><span class="chip grey">Missing</span></div>
              <span class="w">weight 0.8</span>
            </div>
            """);
    }

    [Fact]
    public void NotMasked_InNsfwMode_IsTheRowOf66()
    {
        var row = RowOf(Recipe([Uses(Model())]), ContentMode.Nsfw);

        var cut = RenderRow(row, masked: false, safeOnly: false);

        cut.MarkupMatches(
            """
            <div class="res">
              <input type="checkbox" aria-label="Download Mihaila Krea" checked>
              <div class="th" style="background-image:url('https://image.civitai.com/x/width=450/7.jpeg')"></div>
              <div class="rc-name">
                <div class="rc-name-line">
                  <span class="nm" title="Mihaila Krea">Mihaila Krea</span>
                </div>
                <div class="mm">Secret Cut v3 · Krea 2 · 2.0 MB</div>
              </div>
              <div class="rc-state"><span class="chip grey">Missing</span></div>
              <span class="w">weight 0.8</span>
            </div>
            """);
    }

    [Fact]
    public void NotMasked_AnUnlinkedRowAndALoadError_AreShownAsBefore()
    {
        var unlinked = RenderRow(RowOf(Recipe(unlinked: [new RecipeLoraUse("mihaila_private", @"Krea2\mihaila-secret-file.safetensors", 0.5, null)])), masked: false);
        unlinked.Find(".nm").TextContent.Should().Be("mihaila_private");
        unlinked.Find(".mm").TextContent.Should().Be(@"Krea2\mihaila-secret-file.safetensors");
        unlinked.FindAll(".chip.nsfw").Should().BeEmpty("an unlinked row has no rating of its own");

        var failed = RenderRow(RowOf(Recipe([new CivitaiRecipeResource(70, null, null, null, "429 Too Many Requests")])), masked: false);
        failed.Find(".rc-note").TextContent.Should().Be("429 Too Many Requests");
        failed.Find(".rc-retry").TextContent.Should().Be("Try again");
    }
}
