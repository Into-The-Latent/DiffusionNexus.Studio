using System.Net;
using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Downloads.Recipes;
using DiffusionNexus.Studio.Downloads.Tests.Support;
using FluentAssertions;
using Moq;
using Xunit;
using RecipesService = DiffusionNexus.Studio.Downloads.Recipes.Recipes;

namespace DiffusionNexus.Studio.Downloads.Tests.Recipes;

/// <summary>
/// <see cref="IRecipes"/> (#48): the old browser's steps for a pasted picture link, on a fake Civitai client and a stub
/// handler for the site and the picture, in a temp folder.
/// </summary>
public sealed class RecipesTests : IDisposable
{
    private const string Key = "secret-key-abcdef0123456789";

    private readonly Mock<ICivitaiClient> _client = new();
    private readonly string _root = Path.Combine(Directory.CreateTempSubdirectory("dn-recipes").FullName, "Recipes");
    private readonly Stub _http = new();
    private readonly FakeKeys _keys = new();
    private readonly FakeClock _clock = new();
    private readonly DiffusionNexus.Studio.Tests.Support.TestLog _log = new();

    public void Dispose()
    {
        try { Directory.Delete(Path.GetDirectoryName(_root)!, recursive: true); } catch { /* best-effort */ }
    }

    private RecipesService NewRecipes(HttpMessageHandler? handler = null, Func<CancellationToken, Task<string?>>? oldAppRoot = null,
        RecipeStore? store = null) => new(
        new CivitaiImageRecipeService(_client.Object, new CivitaiSiteClient(new HttpClient(handler ?? _http)), _keys, _root),
        store ?? new RecipeStore(_root),
        _clock,
        oldAppRoot,
        _log.For<RecipesService>());

    private void HasImage(long id, params int[] versionIds) =>
        _client.Setup(c => c.GetImagesAsync(It.Is<CivitaiImagesQuery>(q => q.ImageId == id), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CivitaiPagedResponse<CivitaiModelImage>
            {
                Items =
                [
                    new CivitaiModelImage
                    {
                        Id = id, Url = $"https://image.civitai.com/x/original=true/{id}.jpeg", Type = "image",
                        BrowsingLevel = 1, Width = 1256, Height = 1672, Username = "someone", BaseModel = "Krea 2",
                        ModelVersionIds = versionIds,
                    },
                ],
            });

    private void HasLora(int versionId, int modelId, string file)
    {
        var version = new CivitaiModelVersion
        {
            Id = versionId, ModelId = modelId, Name = $"v{versionId}", BaseModel = "Krea 2",
            Files = [new CivitaiModelFile { Name = file, Primary = true }],
        };
        _client.Setup(c => c.GetModelVersionAsync(versionId, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(version);
        _client.Setup(c => c.GetModelAsync(modelId, It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CivitaiModel { Id = modelId, Name = $"Model {modelId}", Type = CivitaiModelType.LORA, ModelVersions = [version] });
    }

    private void Fails(Exception ex) =>
        _client.Setup(c => c.GetImagesAsync(It.IsAny<CivitaiImagesQuery>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(ex);

    private static HttpResponseMessage Png(params (string Key, string Value)[] texts) =>
        new(HttpStatusCode.OK) { Content = new ByteArrayContent(RecipeTestFiles.PngWithText(texts)) };

    private static bool IsSiteCall(HttpRequestMessage r) => r.RequestUri!.AbsolutePath.StartsWith("/api/trpc/image.getGenerationData");

    private string Staging => Path.Combine(_root, ".staging");

    private string[] StagedFolders() => Directory.Exists(Staging) ? Directory.GetDirectories(Staging) : [];

    [Fact]
    public async Task Open_LoadsSavesAndReturns()
    {
        HasImage(1, 100);
        HasLora(100, 10, "style.safetensors");
        _http.Respond = _ => Png(("parameters", "a cat <lora:style:0.65>\nSteps: 20"));
        var recipes = NewRecipes();
        var changed = new List<long>();
        recipes.Changed += changed.Add;

        var opened = await recipes.OpenAsync(1);

        opened.Problem.Should().Be(RecipeOpenProblem.None);
        opened.Notice.Should().BeNull();
        opened.FromSavedCopy.Should().BeFalse();
        opened.Recipe!.Data.Prompt.Should().Be("a cat");
        opened.Recipe.Resources.Single().Use!.Weight.Should().Be(0.65);
        changed.Should().Equal(1L);
        recipes.PictureFile(1).Should().Be(Path.Combine(_root, "1", "original.png"));
        var saved = new RecipeStore(_root).TryLoad(1)!.Saved!;
        saved.PastedAt.Should().Be(_clock.GetLocalNow());
        saved.FormatVersion.Should().Be(1);
        (await recipes.SavedAsync(1))!.Data.Prompt.Should().Be("a cat");
    }

    [Fact]
    public async Task Open_AgainLater_MovesTheDate()
    {
        HasImage(1);
        _http.Respond = _ => Png(("parameters", "a cat\nSteps: 20"));
        var recipes = NewRecipes();
        await recipes.OpenAsync(1);
        _clock.Advance(TimeSpan.FromDays(1));

        await recipes.OpenAsync(1);

        new RecipeStore(_root).TryLoad(1)!.Saved!.PastedAt.Should().Be(_clock.GetLocalNow());
    }

    [Fact]
    public async Task Open_TheSamePictureTwiceAtOnce_LoadsOnce()
    {
        HasImage(2);
        var release = new TaskCompletionSource();
        var gated = new Stub { Gate = release.Task, Respond = _ => Png(("parameters", "a cat\nSteps: 20")) };
        var recipes = NewRecipes(gated);

        var first = recipes.OpenAsync(2);
        await Wait.Until(() => gated.Calls == 1, "the picture to be asked for");
        var second = recipes.OpenAsync(2);
        release.SetResult();
        var answers = await Task.WhenAll(first, second);

        answers[0].Should().BeSameAs(answers[1]);
        answers[0].Recipe!.Data.Prompt.Should().Be("a cat");
        gated.Calls.Should().Be(1);
        _client.Verify(c => c.GetImagesAsync(It.IsAny<CivitaiImagesQuery>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Open_OneCallerGivingUp_DoesNotStopTheOthersLoad()
    {
        HasImage(3);
        var release = new TaskCompletionSource();
        var gated = new Stub { Gate = release.Task, Respond = _ => Png(("parameters", "a cat\nSteps: 20")) };
        var recipes = NewRecipes(gated);
        using var cts = new CancellationTokenSource();

        var first = recipes.OpenAsync(3, cts.Token);
        var second = recipes.OpenAsync(3);
        await Wait.Until(() => gated.Calls == 1, "the picture to be asked for");
        cts.Cancel();
        release.SetResult();

        await FluentActions.Awaiting(() => first).Should().ThrowAsync<OperationCanceledException>();
        (await second).Recipe!.Data.Prompt.Should().Be("a cat");
    }

    [Fact]
    public async Task Open_WhenCivitaiFails_ShowsTheSavedCopy_WithTheNotice()
    {
        HasImage(4);
        _http.Respond = _ => Png(("parameters", "a cat\nSteps: 20"));
        var recipes = NewRecipes();
        await recipes.OpenAsync(4);
        Fails(new HttpRequestException("no route to host"));

        var opened = await recipes.OpenAsync(4);

        opened.FromSavedCopy.Should().BeTrue();
        opened.Problem.Should().Be(RecipeOpenProblem.Failed);
        opened.Notice.Should().Be("Could not refresh this recipe from Civitai (Civitai could not be reached). Showing the saved copy.");
        opened.Recipe!.Data.Prompt.Should().Be("a cat");
    }

    [Fact]
    public async Task Open_WhenCivitaiFails_WithoutASavedCopy_SaysWhy()
    {
        Fails(new HttpRequestException("no route to host"));

        var opened = await NewRecipes().OpenAsync(4);

        opened.Should().Be(new RecipeOpened(null, RecipeOpenProblem.Failed, "Civitai could not be reached.", false));
    }

    [Fact]
    public async Task Open_UnknownPicture_IsNotFound()
    {
        _client.Setup(c => c.GetImagesAsync(It.IsAny<CivitaiImagesQuery>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CivitaiPagedResponse<CivitaiModelImage>());

        var opened = await NewRecipes().OpenAsync(5);

        opened.Should().Be(new RecipeOpened(null, RecipeOpenProblem.NotFound, "Civitai has no public image with ID 5.", false));
        Directory.Exists(Path.Combine(_root, "5")).Should().BeFalse();
    }

    [Fact]
    public async Task Open_TooManyRequests_IsTryLater()
    {
        Fails(new CivitaiRateLimitedException("429", TimeSpan.FromSeconds(30)));

        var opened = await NewRecipes().OpenAsync(6);

        opened.Should().Be(new RecipeOpened(null, RecipeOpenProblem.TryLater, "Civitai asks to wait a moment.", false));
    }

    [Fact]
    public async Task Open_TooManyRequests_FromAPlainHttpFailure_IsTryLater()
    {
        Fails(new HttpRequestException("429", null, HttpStatusCode.TooManyRequests));

        (await NewRecipes().OpenAsync(6)).Problem.Should().Be(RecipeOpenProblem.TryLater);
    }

    [Fact]
    public async Task Open_WithoutAKey_DoesNotAskTheSite()
    {
        HasImage(7);
        _http.Respond = r => IsSiteCall(r) ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") } : Png();

        await NewRecipes().OpenAsync(7);
        _http.Requests.Should().NotContain(r => IsSiteCall(r));

        _keys.Civitai = Key;
        await NewRecipes().OpenAsync(7);
        _http.Requests.Should().ContainSingle(r => IsSiteCall(r), "with a key the page data is asked for");
    }

    [Fact]
    public async Task Open_ASaveThatFails_StillReturnsTheRecipe()
    {
        HasImage(8);
        _http.Respond = _ => Png(("parameters", "a cat\nSteps: 20"));
        // A file where the recipe's folder must go: the save cannot write.
        Directory.CreateDirectory(_root);
        await File.WriteAllTextAsync(Path.Combine(_root, "8"), "in the way");
        var recipes = NewRecipes();
        var changed = 0;
        recipes.Changed += _ => changed++;

        var opened = await recipes.OpenAsync(8);

        opened.Problem.Should().Be(RecipeOpenProblem.None);
        opened.FromSavedCopy.Should().BeFalse();
        opened.Recipe!.Data.Prompt.Should().Be("a cat");
        opened.Notice.Should().StartWith("The recipe could not be saved: ");
        changed.Should().Be(0);
        StagedFolders().Should().BeEmpty();
    }

    [Fact]
    public async Task Open_LeavesNoStaging()
    {
        // After success.
        HasImage(9);
        _http.Respond = _ => Png(("parameters", "a cat\nSteps: 20"));
        await NewRecipes().OpenAsync(9);
        StagedFolders().Should().BeEmpty();

        // After a failure: the picture landed, the save failed.
        HasImage(10);
        await File.WriteAllTextAsync(Path.Combine(_root, "10"), "in the way");
        await NewRecipes().OpenAsync(10);
        StagedFolders().Should().BeEmpty();

        // After the caller gave up while a resource loaded and the picture had landed.
        HasImage(11, 100);
        using var cts = new CancellationTokenSource();
        _client.Setup(c => c.GetModelVersionAsync(100, It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Returns<int, string?, CancellationToken>(async (_, _, ct) =>
            {
                var deadline = DateTime.UtcNow.AddSeconds(10);
                while (!StagedFolders().Any(f => File.Exists(Path.Combine(f, "original.png"))) && DateTime.UtcNow < deadline)
                    await Task.Delay(10, CancellationToken.None);
                cts.Cancel();
                await Task.Delay(Timeout.Infinite, ct);
                return null;
            });
        var recipes = NewRecipes();

        var act = () => recipes.OpenAsync(11, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        await Wait.Until(() => StagedFolders().Length == 0, "the cancelled load to drop its picture");
        Directory.Exists(Path.Combine(_root, "11")).Should().BeFalse();
    }

    [Fact]
    public async Task Retry_AsksOnlyTheFailedOnes_AndSaves()
    {
        HasImage(12, 100, 200);
        HasLora(100, 10, "a.safetensors");
        _client.Setup(c => c.GetModelVersionAsync(200, It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("429 Too Many Requests"));
        _http.Respond = _ => Png(("parameters", "a cat <lora:b:0.4>\nSteps: 20"));
        var recipes = NewRecipes();
        var recipe = (await recipes.OpenAsync(12)).Recipe!;
        recipe.Resources.Single(r => r.VersionId == 200).LoadError.Should().Be("429 Too Many Requests");
        HasLora(200, 20, "b.safetensors");
        var changed = new List<long>();
        recipes.Changed += changed.Add;

        var retried = await recipes.RetryFailedAsync(recipe);

        _client.Verify(c => c.GetModelVersionAsync(100, It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
        _client.Verify(c => c.GetModelVersionAsync(200, It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        var b = retried.Resources.Single(r => r.VersionId == 200);
        b.LoadError.Should().BeNull();
        b.Use!.Weight.Should().Be(0.4);
        retried.UnlinkedLoras.Should().BeEmpty();
        changed.Should().Equal(12L);
        (await recipes.SavedAsync(12))!.Resources.Single(r => r.VersionId == 200).LoadError.Should().BeNull();
    }

    [Fact]
    public async Task TheSavedFile_HoldsNoKey()
    {
        _keys.Civitai = Key;
        HasImage(13, 100);
        HasLora(100, 10, "foo.safetensors");
        _http.Respond = r => IsSiteCall(r)
            ? new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"result":{"data":{"json":{"meta":{"prompt":"a fox"},"resources":[{"modelVersionId":100,"strength":0.7}]}}}}
                    """),
            }
            : Png(("Software", "an editor"));

        var opened = await NewRecipes().OpenAsync(13);

        opened.Recipe!.HasApiKey.Should().BeTrue();
        foreach (var file in Directory.GetFiles(_root, "*", SearchOption.AllDirectories))
            (await File.ReadAllBytesAsync(file)).AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(Key)).Should().Be(-1, file);
        _http.Requests.Where(r => !IsSiteCall(r)).Should().OnlyContain(r => r.Headers.Authorization == null);
    }

    [Fact]
    public async Task PictureFile_WithoutAPicture_IsNull()
    {
        HasImage(14);
        _http.Respond = _ => new HttpResponseMessage(HttpStatusCode.InternalServerError);
        var recipes = NewRecipes();

        await recipes.OpenAsync(14);

        recipes.PictureFile(14).Should().BeNull();
        recipes.PictureFile(999).Should().BeNull();
    }

    // ---------- the list, keep, delete and the old app's recipes (#49) ----------

    private static CivitaiImageRecipe Plain(long id) => new(
        id,
        new CivitaiModelImage { Id = id, Url = $"https://image.civitai.com/x/{id}.jpeg", Type = "image", BrowsingLevel = 1, Username = "someone" },
        1,
        null,
        new ImageRecipeData { Format = RecipeFileFormat.Png, Source = RecipeDataSource.SettingsText, Prompt = "a cat" },
        [],
        []);

    private void SaveDirectly(params long[] ids)
    {
        var store = new RecipeStore(_root);
        foreach (var id in ids) store.Save(Plain(id), _clock.GetLocalNow());
    }

    /// <summary>Rewrites a saved recipe's file as a newer Studio would: a format this one does not know.</summary>
    private void MakeNewerFormat(long id)
    {
        var path = Path.Combine(_root, id.ToString(System.Globalization.CultureInfo.InvariantCulture), "recipe.json");
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        json["FormatVersion"] = SavedRecipe.CurrentFormat + 1;
        File.WriteAllText(path, json.ToJsonString());
    }

    [Fact]
    public async Task List_ReusesUnchangedRecipes()
    {
        SaveDirectly(1, 2);
        var recipes = NewRecipes();
        var first = await recipes.ListAsync();

        recipes.Changed += _ => { };
        var second = await recipes.ListAsync();

        first.Select(r => r.ImageId).Should().BeEquivalentTo([1L, 2L]);
        second.Should().HaveCount(2);
        foreach (var stored in second)
            stored.Should().BeSameAs(first.Single(r => r.ImageId == stored.ImageId), "an unchanged recipe.json is not parsed again");

        await recipes.SetKeptAsync([1], true);
        var third = await recipes.ListAsync();
        third.Single(r => r.ImageId == 1).Saved!.Kept.Should().BeTrue();
        third.Single(r => r.ImageId == 2).Should().BeSameAs(first.Single(r => r.ImageId == 2));
    }

    [Fact]
    public async Task SetKept_OneLocked_SaysSo_AndDoesTheOthers()
    {
        SaveDirectly(1, 2, 3);
        var recipes = NewRecipes();
        await recipes.ListAsync();
        var changed = new List<long>();
        recipes.Changed += id => { lock (changed) changed.Add(id); };

        RecipeChange change;
        // Another program holds recipe 2's file for a moment (a backup, a virus scanner).
        using (new FileStream(Path.Combine(_root, "2", "recipe.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            change = await recipes.SetKeptAsync([1, 2, 3], kept: true);
        }

        change.Done.Should().Be(2);
        change.NewerFormatLeft.Should().Be(0);
        change.Problem.Should().StartWith("Could not change the recipe: ");
        var store = new RecipeStore(_root);
        store.TryLoad(1)!.Saved!.Kept.Should().BeTrue();
        store.TryLoad(2)!.Saved!.Kept.Should().BeFalse();
        store.TryLoad(3)!.Saved!.Kept.Should().BeTrue();
        changed.Should().BeEquivalentTo([1L, 3L]);
    }

    [Fact]
    public async Task SetKept_LeavesNewerFormatAlone_AndCountsIt()
    {
        SaveDirectly(1, 2);
        MakeNewerFormat(2);
        var before = File.ReadAllText(Path.Combine(_root, "2", "recipe.json"));
        var recipes = NewRecipes();

        var change = await recipes.SetKeptAsync([1, 2], kept: true);

        change.Should().Be(new RecipeChange(Done: 1, NewerFormatLeft: 1, Problem: null));
        File.ReadAllText(Path.Combine(_root, "2", "recipe.json")).Should().Be(before);
        new RecipeStore(_root).TryLoad(1)!.Saved!.Kept.Should().BeTrue();

        (await recipes.SetKeptAsync([1], kept: true)).Should().Be(new RecipeChange(0, 0, null), "it is kept already");
    }

    [Fact]
    public async Task Delete_ReturnsWhatWasFreed()
    {
        SaveDirectly(1, 2, 3);
        File.WriteAllBytes(Path.Combine(_root, "1", "original.png"), new byte[1000]);
        var broken = Path.Combine(_root, "9");
        Directory.CreateDirectory(broken);
        File.WriteAllText(Path.Combine(broken, "recipe.json"), "{ not json");
        var recipes = NewRecipes();
        var sizes = (await recipes.ListAsync()).ToDictionary(r => r.ImageId, r => r.SizeBytes);
        var changed = new List<long>();
        recipes.Changed += id => { lock (changed) changed.Add(id); };

        var deleted = await recipes.DeleteAsync([1, 9, 77]);

        deleted.Should().Be(new RecipeDelete(Deleted: 2, BytesFreed: sizes[1] + sizes[9], Problem: null));
        sizes[1].Should().BeGreaterThan(1000);
        Directory.Exists(Path.Combine(_root, "1")).Should().BeFalse();
        Directory.Exists(broken).Should().BeFalse("an unreadable recipe can be deleted");
        Directory.Exists(Path.Combine(_root, "2")).Should().BeTrue();
        changed.Should().BeEquivalentTo([1L, 9L]);
    }

    [Fact]
    public async Task Delete_OneLocked_SaysSo_AndDoesTheOthers()
    {
        SaveDirectly(1, 2);
        var recipes = NewRecipes();

        RecipeDelete deleted;
        using (new FileStream(Path.Combine(_root, "2", "recipe.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            deleted = await recipes.DeleteAsync([1, 2]);
        }

        deleted.Deleted.Should().Be(1);
        deleted.Problem.Should().Be("Could not delete 1 recipe: a file of it is open in another program. Try again in a moment.");
        Directory.Exists(Path.Combine(_root, "1")).Should().BeFalse();
    }

    // Review round 2 of #49: no path in the sentence, and the plural for several.
    [Fact]
    public async Task Delete_SeveralLocked_SaysSoPlainly()
    {
        SaveDirectly(1, 2, 3);
        var recipes = NewRecipes();

        RecipeDelete deleted;
        using (new FileStream(Path.Combine(_root, "2", "recipe.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
        using (new FileStream(Path.Combine(_root, "3", "recipe.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            deleted = await recipes.DeleteAsync([1, 2, 3]);
        }

        deleted.Deleted.Should().Be(1);
        deleted.Problem.Should().Be("Could not delete 2 recipes: a file of them is open in another program. Try again in a moment.");
    }

    /// <summary>Nothing of the old app's is to bring over (an empty marker): a save or a delete writes no list.</summary>
    private void NothingToBringOver()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, OldAppRecipes.MarkerName), "");
    }

    // Review round 3 of #49: one sentence per reason, each with its number, the open files first; never a path.
    [Fact]
    public async Task Delete_MixedReasons_OneSentenceEach_TheOpenFilesFirst()
    {
        NothingToBringOver();
        SaveDirectly(1, 2, 3);
        var store = new RecipeStore(_root);
        // Recipe 1's first try meets another error of the disk (its text holds a path).
        var attempts = 0;
        store.MovingAside = id =>
        {
            if (id == 1 && ++attempts == 1) throw new IOException($"Could not find a part of the path '{store.FolderFor(1)}'.");
        };
        var recipes = NewRecipes(store: store);

        RecipeDelete deleted;
        using (new FileStream(Path.Combine(_root, "2", "recipe.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            deleted = await recipes.DeleteAsync([1, 2, 3]);
        }

        deleted.Deleted.Should().Be(1);
        deleted.Problem.Should().Be("Could not delete 1 recipe: a file of it is open in another program. Try again in a moment. "
            + "Could not delete 1 recipe: it could not be removed from disk. Try again in a moment.");
        deleted.Problem.Should().NotContain(_root);
    }

    [Fact]
    public async Task Delete_NoneHeld_SaysTheOtherReasonForAll()
    {
        NothingToBringOver();
        SaveDirectly(1, 2);
        var store = new RecipeStore(_root) { MovingAside = _ => throw new IOException("The disk is full.") };
        var recipes = NewRecipes(store: store);

        var deleted = await recipes.DeleteAsync([1, 2]);

        deleted.Should().Be(new RecipeDelete(0, 0, "Could not delete 2 recipes: they could not be removed from disk. Try again in a moment."));
    }

    // Review round 3 of #49: another Studio deleted it meanwhile. Gone, as asked: no problem, and not counted by this delete.
    [Fact]
    public async Task Delete_ARecipeAnotherStudioDeletedMeanwhile_IsNoProblem_AndNotCounted()
    {
        NothingToBringOver();
        SaveDirectly(1, 2);
        var store = new RecipeStore(_root);
        store.MovingAside = id =>
        {
            if (id == 1 && Directory.Exists(store.FolderFor(1))) Directory.Delete(store.FolderFor(1), recursive: true);
        };
        var recipes = NewRecipes(store: store);

        var deleted = await recipes.DeleteAsync([1, 2]);

        deleted.Deleted.Should().Be(1);
        deleted.Problem.Should().BeNull();
        Directory.Exists(Path.Combine(_root, "2")).Should().BeFalse();
    }

    [Fact]
    public async Task Start_BringsTheOldRecipesOver_Once()
    {
        var old = Path.Combine(Path.GetDirectoryName(_root)!, "old", "Recipes");
        var oldStore = new RecipeStore(old);
        oldStore.Save(Plain(1), _clock.GetLocalNow());
        oldStore.Save(Plain(2), _clock.GetLocalNow());
        oldStore.SetKept([2], true);
        var asked = 0;
        var recipes = NewRecipes(oldAppRoot: _ =>
        {
            Interlocked.Increment(ref asked);
            return Task.FromResult<string?>(old);
        });
        var changed = new List<long>();
        recipes.Changed += id => { lock (changed) changed.Add(id); };

        await Task.WhenAll(recipes.StartAsync(), recipes.StartAsync());

        var listed = await recipes.ListAsync();
        listed.Select(r => r.ImageId).Should().BeEquivalentTo([1L, 2L]);
        listed.Single(r => r.ImageId == 2).Saved!.Kept.Should().BeTrue();
        changed.Should().BeEquivalentTo([1L, 2L]);
        asked.Should().Be(1);
        _client.Invocations.Should().BeEmpty("the start asks Civitai nothing");
        _http.Calls.Should().Be(0);

        // A later start (the next run) finds the marker: a recipe the user deleted does not come back.
        await recipes.DeleteAsync([1]);
        await NewRecipes(oldAppRoot: _ => Task.FromResult<string?>(old)).StartAsync();
        (await recipes.ListAsync()).Select(r => r.ImageId).Should().Equal(2L);
    }

    // Review round 1 of #49: each recipe is announced as it lands, and the service says while it brings them over.
    [Fact]
    public async Task Start_AnnouncesEachRecipeAsItLands_AndSaysWhileItRuns()
    {
        var old = Path.Combine(Path.GetDirectoryName(_root)!, "old", "Recipes");
        var oldStore = new RecipeStore(old);
        oldStore.Save(Plain(1), _clock.GetLocalNow());
        oldStore.Save(Plain(2), _clock.GetLocalNow());
        var recipes = NewRecipes(oldAppRoot: _ => Task.FromResult<string?>(old));
        var seen = new List<(long Id, bool SecondThere, bool Running)>();
        var flags = new List<bool>();
        recipes.Changed += id => seen.Add((id, Directory.Exists(Path.Combine(_root, "2")), recipes.IsBringingOldRecipesOver));
        recipes.BringingOldRecipesOverChanged += () => flags.Add(recipes.IsBringingOldRecipesOver);
        recipes.IsBringingOldRecipesOver.Should().BeFalse();

        await recipes.StartAsync();

        seen.Should().Equal((1L, false, true), (2L, true, true));
        flags.Should().Equal(true, false);
        recipes.IsBringingOldRecipesOver.Should().BeFalse();
    }

    [Fact]
    public async Task Start_WithNothingToBringOver_NeverSaysItRuns()
    {
        var recipes = NewRecipes(oldAppRoot: _ => Task.FromResult<string?>(Path.Combine(Path.GetDirectoryName(_root)!, "none")));
        var flags = new List<bool>();
        recipes.BringingOldRecipesOverChanged += () => flags.Add(recipes.IsBringingOldRecipesOver);

        await recipes.StartAsync();

        flags.Should().BeEmpty("the line must not flash for a start that has nothing to copy");
        File.Exists(Path.Combine(_root, OldAppRecipes.MarkerName)).Should().BeTrue();
    }

    [Fact]
    public async Task Start_ThatStopsHalfWay_SaysItEnded()
    {
        var old = Path.Combine(Path.GetDirectoryName(_root)!, "old", "Recipes");
        var oldStore = new RecipeStore(old);
        oldStore.Save(Plain(1), _clock.GetLocalNow());
        oldStore.Save(Plain(2), _clock.GetLocalNow());
        var recipes = NewRecipes(oldAppRoot: _ => Task.FromResult<string?>(old));
        using var stop = new CancellationTokenSource();
        var flags = new List<bool>();
        recipes.Changed += _ => stop.Cancel();
        recipes.BringingOldRecipesOverChanged += () => flags.Add(recipes.IsBringingOldRecipesOver);

        await recipes.StartAsync(stop.Token);

        flags.Should().Equal(true, false);
        File.ReadAllText(Path.Combine(_root, OldAppRecipes.MarkerName)).Should().Be("2\n", "the next start brings the rest");
        _log.Messages.Should().BeEmpty("a cancel is no failure");
    }

    [Fact]
    public async Task Start_WhenTheOldPlaceCannotBeAsked_ReadsNothing_AndTriesAgainNextTime()
    {
        var recipes = NewRecipes(oldAppRoot: _ => throw new IOException("the settings could not be read"));

        await recipes.StartAsync();

        File.Exists(Path.Combine(_root, OldAppRecipes.MarkerName)).Should().BeFalse();

        // #99: the start's line says "finished" either way.
        _log.Line("The old app's recipes could not be brought over. The next start tries again.").Should().Match<DiffusionNexus.Studio.Core.Logging.LogLine>(
            l => l.Level == DiffusionNexus.Studio.Core.Logging.LineLevel.Warning && l.Detail!.Contains("the settings could not be read"));
    }

    [Fact]
    public async Task Log_ARecipeThatIsHeld_IsAWarning_WithItsReasonAsDetail()
    {
        var old = Path.Combine(Path.GetDirectoryName(_root)!, "old", "Recipes");
        var oldStore = new RecipeStore(old);
        oldStore.Save(Plain(1), _clock.GetLocalNow());
        oldStore.Save(Plain(2), _clock.GetLocalNow());
        using (new FileStream(Path.Combine(old, "2", "recipe.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            await NewRecipes(oldAppRoot: _ => Task.FromResult<string?>(old)).StartAsync();

        _log.Line("1 recipe of the old app brought over").Level.Should().Be(DiffusionNexus.Studio.Core.Logging.LineLevel.Info);
        var line = _log.Line("1 recipe of the old app could not be brought over yet. The next start tries again.");
        line.Level.Should().Be(DiffusionNexus.Studio.Core.Logging.LineLevel.Warning);
        line.Detail.Should().StartWith("2: ").And.Contain("recipe.json");
        _log.NoMessageHolds("recipe.json");
    }

    private sealed class Stub : HttpMessageHandler
    {
        private int _calls;

        public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

        public Task? Gate { get; init; }

        public int Calls => Volatile.Read(ref _calls);

        public List<HttpRequestMessage> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Requests) Requests.Add(request);
            Interlocked.Increment(ref _calls);
            if (Gate is { } gate) await gate.WaitAsync(cancellationToken);
            return Respond(request);
        }
    }
}
