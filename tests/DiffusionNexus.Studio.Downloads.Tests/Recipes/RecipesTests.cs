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

    public void Dispose()
    {
        try { Directory.Delete(Path.GetDirectoryName(_root)!, recursive: true); } catch { /* best-effort */ }
    }

    private RecipesService NewRecipes(HttpMessageHandler? handler = null) => new(
        new CivitaiImageRecipeService(_client.Object, new CivitaiSiteClient(new HttpClient(handler ?? _http)), _keys, _root),
        new RecipeStore(_root),
        _clock);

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
