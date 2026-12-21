using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Downloads.Recipes;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests.Recipes;

/// <summary>
/// #49: the Recipes page's cards as plain code (<see cref="RecipeList"/>), the cases of the old <c>RecipesTabViewModelTests</c>
/// rewritten for the new types.
/// </summary>
public sealed class RecipeListTests
{
    // Wednesday 2026-10-28; Monday of that week is the 26th.
    private static readonly DateTimeOffset Now = new(new DateTime(2026, 10, 28, 12, 0, 0, DateTimeKind.Local));
    private static readonly DateTimeOffset Today = new(new DateTime(2026, 10, 28, 9, 0, 0, DateTimeKind.Local));
    private static readonly DateTimeOffset ThisWeek = new(new DateTime(2026, 10, 27, 9, 0, 0, DateTimeKind.Local));

    private static CivitaiRecipeResource Lora(int versionId, int modelId, string name, Func<CivitaiModelVersion, CivitaiModelVersion>? edit = null)
    {
        var version = new CivitaiModelVersion { Id = versionId, ModelId = modelId, Name = "v1", BaseModel = "Krea 2" };
        version = edit?.Invoke(version) ?? version;
        var model = new CivitaiModel { Id = modelId, Name = name, Type = CivitaiModelType.LORA, ModelVersions = [version] };
        return new CivitaiRecipeResource(versionId, version, model, null, null);
    }

    private static CivitaiRecipeResource Failed(int versionId) => new(versionId, null, null, null, "429 Too Many Requests");

    private static CivitaiImageRecipe Recipe(long id, int rating = 1, string? prompt = "a cat", string creator = "someone",
        IReadOnlyList<CivitaiRecipeResource>? resources = null, IReadOnlyList<RecipeLoraUse>? unlinked = null,
        string? originalPath = null) =>
        new(id,
            new CivitaiModelImage { Id = id, Url = $"https://image.civitai.com/x/{id}.jpeg", Type = "image", BrowsingLevel = rating, Username = creator },
            rating, originalPath,
            new ImageRecipeData { Format = RecipeFileFormat.Png, Source = RecipeDataSource.SettingsText, Prompt = prompt },
            resources ?? [], unlinked ?? []);

    private static StoredRecipe Stored(CivitaiImageRecipe recipe, DateTimeOffset pastedAt, bool kept = false, long size = 1000) =>
        new(recipe.ImageId, @"C:\nowhere\" + recipe.ImageId, new SavedRecipe(SavedRecipe.CurrentFormat, pastedAt, kept, recipe), size, null);

    private static RecipeCardInfo Card(CivitaiImageRecipe recipe, DateTimeOffset? pastedAt = null) =>
        RecipeList.Card(Stored(recipe, pastedAt ?? Today), Now);

    private static InstalledLoras Installed(int[] versionIds, string[]? sha256 = null) =>
        new(versionIds.ToHashSet(), (sha256 ?? []).ToHashSet(StringComparer.Ordinal));

    // ---------- the card ----------

    [Fact]
    public void Title_Byline_AndRatingBadge()
    {
        var first = Card(Recipe(1, rating: 8, prompt: "\n  first line  \nsecond"));
        var second = Card(Recipe(2, prompt: null), ThisWeek);
        var third = Card(Recipe(3, prompt: new string('x', 90)), Today.AddMinutes(-1));

        first.Title.Should().Be("first line");
        first.Byline.Should().Be("someone · 09:00");
        first.RatingBadge.Should().Be("NSFW · X");
        first.IsNsfw.Should().BeTrue();
        second.Title.Should().Be("Image 2");
        second.Byline.Should().Be("someone · Tue · no prompt");
        second.IsNsfw.Should().BeFalse();
        second.RatingBadge.Should().Be("SFW · PG");
        third.Title.Should().HaveLength(60);
    }

    [Fact]
    public void Card_CarriesWhatThePageShows()
    {
        var recipe = Recipe(7, creator: null!, originalPath: @"C:\nowhere\7\original.png") with
        {
            Image = new CivitaiModelImage { Id = 7, Url = "https://image.civitai.com/x/7.jpeg", Type = "image", BrowsingLevel = 1 },
        };
        var card = RecipeList.Card(Stored(recipe, Today, kept: true, size: 4321), Now);

        card.ImageId.Should().Be(7);
        card.IsKept.Should().BeTrue();
        card.IsBroken.Should().BeFalse();
        card.IsNewerFormat.Should().BeFalse();
        card.Byline.Should().Be("unknown creator · 09:00");
        card.PastedAt.Should().Be(Today);
        card.SizeBytes.Should().Be(4321);
        card.HasPicture.Should().BeTrue();
        card.Recipe.Should().BeSameAs(recipe);
        Card(Recipe(8)).HasPicture.Should().BeFalse();
    }

    [Fact]
    public void BaseModel_IsThePicturesElseACheckpointsElseAnyResources()
    {
        var checkpointVersion = new CivitaiModelVersion { Id = 900, ModelId = 90, Name = "v1", BaseModel = "SDXL 1.0" };
        var checkpoint = new CivitaiRecipeResource(900, checkpointVersion,
            new CivitaiModel { Id = 90, Name = "Base", Type = CivitaiModelType.Checkpoint, ModelVersions = [checkpointVersion] }, null, null);

        var own = Recipe(1, resources: [Lora(100, 10, "Foo"), checkpoint]);
        own = own with { Image = own.Image with { BaseModel = "Flux.1 D" } };

        Card(own).BaseModel.Should().Be("Flux.1 D");
        Card(Recipe(2, resources: [Lora(100, 10, "Foo"), checkpoint])).BaseModel.Should().Be("SDXL 1.0");
        Card(Recipe(3, resources: [Lora(100, 10, "Foo")])).BaseModel.Should().Be("Krea 2");
        Card(Recipe(4)).BaseModel.Should().BeNull();
    }

    [Fact]
    public void Search_MatchesPromptCreatorIdAndLoraName()
    {
        var cards = new[]
        {
            Card(Recipe(1001, prompt: "A Red Dragon", creator: "alice")),
            Card(Recipe(2002, prompt: "forest", creator: "Bob")),
            Card(Recipe(3003, prompt: "city", resources: [Lora(100, 10, "Pixel Style")])),
            Card(Recipe(4004, prompt: "sea", unlinked: [new RecipeLoraUse("hidden_gem", "hidden_gem.safetensors", 1, null)])),
        };

        Ids(cards, "dragon").Should().Equal(1001);
        Ids(cards, "BOB").Should().Equal(2002);
        Ids(cards, "3003").Should().Equal(3003);
        Ids(cards, "pixel").Should().Equal(3003);
        Ids(cards, "  hidden_GEM ").Should().Equal(4004);
        Ids(cards, "nothing like this").Should().BeEmpty();
        Ids(cards, "").Should().HaveCount(4);
        Ids(cards, "   ").Should().HaveCount(4);
    }

    private static List<long> Ids(IEnumerable<RecipeCardInfo> cards, string search) =>
        [.. cards.Where(c => RecipeList.Matches(c, search)).Select(c => c.ImageId)];

    [Fact]
    public void ABrokenRecipe_IsACardThatSaysSo()
    {
        var stored = new StoredRecipe(9, @"C:\nowhere\9", null, 512, "recipe.json holds no recipe.");

        var card = RecipeList.Card(stored, Now);

        card.IsBroken.Should().BeTrue();
        card.IsNewerFormat.Should().BeFalse();
        card.Title.Should().Be("Recipe could not be read");
        card.Byline.Should().Be("recipe.json holds no recipe.");
        card.RatingBadge.Should().BeEmpty();
        card.IsNsfw.Should().BeFalse("an unreadable card is always shown");
        card.IsKept.Should().BeFalse();
        card.Recipe.Should().BeNull();
        card.SizeBytes.Should().Be(512);
        card.HasPicture.Should().BeFalse();
        RecipeList.Matches(card, "9").Should().BeTrue();
    }

    [Fact]
    public void ANewerFormat_SaysSo()
    {
        var stored = new StoredRecipe(9, @"C:\nowhere\9", null, 512, RecipeStore.NewerFormatText, IsNewerFormat: true);

        var card = RecipeList.Card(stored, Now);

        card.IsBroken.Should().BeTrue();
        card.IsNewerFormat.Should().BeTrue();
        card.Byline.Should().Be("Made by a newer version of DiffusionNexus Studio");
    }

    // ---------- what a card needs (the old RecipeStatusTests run against RecipeStatus; three of them here) ----------

    [Fact]
    public void Needs_AllLorasInstalled_IsReady()
    {
        var needs = RecipeList.Needs(Card(Recipe(1, resources: [Lora(1, 10, "a"), Lora(2, 20, "b")])), Installed([1, 2]));

        needs.IsReady.Should().BeTrue();
        needs.Text.Should().Be("Ready: all LoRAs are here");
        needs.Loras.Should().Be(2);
    }

    [Fact]
    public void Needs_FailedAndMissing_JoinsBoth()
    {
        var needs = RecipeList.Needs(Card(Recipe(1, resources: [Lora(1, 10, "a"), Lora(2, 20, "b"), Failed(8), Failed(9)])), Installed([1]));

        needs.IsReady.Should().BeFalse();
        needs.Missing.Should().Be(1);
        needs.Failed.Should().Be(2);
        needs.Text.Should().Be("1 of 2 LoRAs missing · 2 resources could not be loaded");
    }

    [Fact]
    public void Needs_UnlinkedWithoutHash_IsMissingNotOnCivitai_AndNoLorasSaysSo()
    {
        var needs = RecipeList.Needs(Card(Recipe(1, unlinked: [new RecipeLoraUse("x", "x.safetensors", 1, null)])), InstalledLoras.None);

        needs.NotOnCivitai.Should().Be(1);
        needs.Text.Should().Be("1 of 1 LoRAs missing (1 not on Civitai)");
        RecipeList.Needs(Card(Recipe(2)), InstalledLoras.None).Text.Should().Be("No LoRAs");
        RecipeList.Needs(Card(Recipe(3, unlinked: [new RecipeLoraUse("x", "x.safetensors", 1, "ABCDEF0123")])), Installed([], ["abcdef0123456789"]))
            .IsReady.Should().BeTrue("an unlinked LoRA counts as installed when a file's SHA-256 begins with its hash");
    }

    // ---------- what a selection misses ----------

    [Fact]
    public void Missing_AsksEachVersionOnce_AcrossRecipes()
    {
        var cards = new[]
        {
            Card(Recipe(1, resources: [Lora(100, 10, "Foo"), Lora(200, 20, "Bar")])),
            Card(Recipe(2, resources: [Lora(100, 10, "Foo"), Lora(300, 30, "Baz")])),
        };

        var missing = RecipeList.Missing(cards, Installed([300]), Now);

        missing.ToAsk.Select(a => a.VersionId).Should().BeEquivalentTo([100, 200]);
        missing.ToAsk.Single(a => a.VersionId == 100).Model.Id.Should().Be(10);
        missing.NotOnCivitai.Should().Be(0);
        missing.Failed.Should().Be(0);
        missing.EarlyAccessOrPaid.Should().Be(0);
    }

    [Fact]
    public void Missing_LeavesOutAndCounts_NotOnCivitai_Failed_EarlyAccess_Paid()
    {
        var early = Lora(400, 40, "Early", v => v with { EarlyAccessDeadline = Now.AddDays(3) });
        var paid = Lora(500, 50, "Paid", v => v with { PaidAccess = new CivitaiPaidAccess { Permanent = true } });
        var lapsed = Lora(600, 60, "Lapsed", v => v with { EarlyAccessDeadline = Now.AddDays(-1) });
        var same = new RecipeLoraUse("x", "x.safetensors", 1, null);
        var cards = new[]
        {
            Card(Recipe(1, resources: [Lora(100, 10, "Foo"), early, paid, lapsed], unlinked: [same, new RecipeLoraUse("y", null, 1, "ABCDEF0123")])),
            Card(Recipe(2, resources: [Failed(700)], unlinked: [same])),
            Card(Recipe(3, resources: [Failed(700), Failed(701)])),
        };

        var missing = RecipeList.Missing(cards, Installed([], ["abcdef0123456789"]), Now);

        missing.ToAsk.Select(a => a.VersionId).Should().BeEquivalentTo([100, 600]);
        // Each LoRA once: "x" in two recipes is one; while a recipe has a failed resource its unlinked entry may be that LoRA.
        missing.NotOnCivitai.Should().Be(1);
        missing.Failed.Should().Be(2);
        missing.EarlyAccessOrPaid.Should().Be(2);
    }

    [Fact]
    public void Missing_AModelThatDoesNotListTheVersion_IsNeitherCountedNorAsked()
    {
        var version = new CivitaiModelVersion { Id = 100, ModelId = 10, Name = "v1", BaseModel = "Krea 2" };
        var model = new CivitaiModel { Id = 10, Name = "Foo", Type = CivitaiModelType.LORA, ModelVersions = [new CivitaiModelVersion { Id = 101, ModelId = 10, Name = "v2" }] };
        var cards = new[] { Card(Recipe(1, resources: [new CivitaiRecipeResource(100, version, model, null, null), Lora(200, 20, "Bar")])) };

        var missing = RecipeList.Missing(cards, InstalledLoras.None, Now);

        missing.ToAsk.Select(a => a.VersionId).Should().Equal(200);
        missing.NotOnCivitai.Should().Be(0);
        missing.Failed.Should().Be(0);
        missing.EarlyAccessOrPaid.Should().Be(0);
    }

    // Review round 1: two recipes hold different snapshots of one model; the older one does not list the newer version.
    [Fact]
    public void Picks_OneModelFromTwoSnapshots_CarriesEveryVersionAsked()
    {
        var v1 = new CivitaiModelVersion { Id = 100, ModelId = 10, Name = "v1", BaseModel = "Krea 2" };
        var v2 = new CivitaiModelVersion { Id = 101, ModelId = 10, Name = "v2", BaseModel = "Krea 2" };
        var v3 = new CivitaiModelVersion { Id = 102, ModelId = 10, Name = "v3", BaseModel = "Krea 2" };
        var old = new CivitaiModel { Id = 10, Name = "Foo", Type = CivitaiModelType.LORA, ModelVersions = [v1, v3] };
        var newer = new CivitaiModel { Id = 10, Name = "Foo", Type = CivitaiModelType.LORA, ModelVersions = [v2, v1] };
        var other = new CivitaiModel { Id = 20, Name = "Bar", Type = CivitaiModelType.LORA, ModelVersions = [new CivitaiModelVersion { Id = 200, ModelId = 20 }] };
        var cards = new[]
        {
            Card(Recipe(1, resources: [new CivitaiRecipeResource(100, v1, old, null, null), new CivitaiRecipeResource(102, v3, old, null, null)])),
            Card(Recipe(2, resources: [new CivitaiRecipeResource(101, v2, newer, null, null), new CivitaiRecipeResource(200, other.ModelVersions[0], other, null, null)])),
        };
        var missing = RecipeList.Missing(cards, InstalledLoras.None, Now);

        var picks = RecipeList.Picks(missing);

        picks.Select(p => p.Model.Id).Should().Equal(10, 20);
        var foo = picks[0];
        foo.VersionIds.Should().Equal(100, 102, 101);
        foo.Model.ModelVersions.Select(v => v.Id).Should().BeEquivalentTo([100, 101, 102], "one model that lists every version asked");
        picks[1].VersionIds.Should().Equal(200);
        picks.Sum(p => p.VersionIds.Count).Should().Be(missing.ToAsk.Count, "the button's number is what is asked");
    }

    [Fact]
    public void Missing_LeavesOutBrokenCards_AndModelsThatAreNotLoras()
    {
        var checkpointVersion = new CivitaiModelVersion { Id = 900, ModelId = 90, Name = "v1" };
        var checkpoint = new CivitaiRecipeResource(900, checkpointVersion,
            new CivitaiModel { Id = 90, Name = "Base", Type = CivitaiModelType.Checkpoint, ModelVersions = [checkpointVersion] }, null, null);
        var cards = new[]
        {
            Card(Recipe(1, resources: [checkpoint])),
            RecipeList.Card(new StoredRecipe(9, @"C:\nowhere\9", null, 1, "broken"), Now),
        };

        var missing = RecipeList.Missing(cards, InstalledLoras.None, Now);

        missing.ToAsk.Should().BeEmpty();
    }
}
