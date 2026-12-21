using System.Net;
using DiffusionNexus.Studio.Downloads.Recipes;
using DiffusionNexus.Studio.Electron.Services.Recipes;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Recipes;

/// <summary>A saved recipe's picture over HTTP (#48): only the file the recipes name for an id, never a path from the request.</summary>
public sealed class RecipePictureEndpointTests : IAsyncLifetime
{
    private readonly FakeRecipes _recipes = new();
    private readonly string _dir = Directory.CreateTempSubdirectory("dn-recipe-pictures").FullName;
    private WebApplication _app = null!;
    private HttpClient _http = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton<IRecipes>(_recipes);
        _app = builder.Build();
        RecipePictureEndpoint.Map(_app);
        await _app.StartAsync();
        _http = new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.DisposeAsync();
        try { Directory.Delete(_dir, recursive: true); } catch { /* best-effort */ }
    }

    private string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public async Task ServesTheSavedPicture()
    {
        var bytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4 };
        _recipes.Pictures[143992601] = Write("original.png", bytes);

        using var answer = await _http.GetAsync(RecipePictureEndpoint.Url(143992601));

        answer.StatusCode.Should().Be(HttpStatusCode.OK);
        answer.Content.Headers.ContentType!.MediaType.Should().Be("image/png");
        (await answer.Content.ReadAsByteArrayAsync()).Should().Equal(bytes);
        answer.Headers.CacheControl!.NoCache.Should().BeTrue("a later paste may bring another original");
        answer.Headers.GetValues("X-Content-Type-Options").Should().Equal("nosniff");
        RecipePictureEndpoint.Url(143992601).Should().Be("/recipes/pictures/143992601");
    }

    [Theory]
    [InlineData("original.jpg", "image/jpeg")]
    [InlineData("original.webp", "image/webp")]
    public async Task ServesEachKind_WithItsType(string name, string type)
    {
        _recipes.Pictures[7] = Write(name, [1, 2, 3]);

        using var answer = await _http.GetAsync(RecipePictureEndpoint.Url(7));

        answer.Content.Headers.ContentType!.MediaType.Should().Be(type);
    }

    [Fact]
    public async Task UnknownId_Is404()
    {
        (await _http.GetAsync(RecipePictureEndpoint.Url(5))).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Named, but gone from the disk since.
        _recipes.Pictures[6] = Path.Combine(_dir, "gone.png");
        (await _http.GetAsync(RecipePictureEndpoint.Url(6))).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task NeverServesAPathFromTheRequest()
    {
        var secret = Write("secret.png", [9, 9, 9]);
        _recipes.Pictures[1] = Write("original.png", [1]);

        foreach (var url in new[]
                 {
                     "recipes/pictures/" + Uri.EscapeDataString(secret),
                     "recipes/pictures/..%2F..%2Fsecret.png",
                     "recipes/pictures/abc",
                     "recipes/pictures/1/../2",
                 })
        {
            using var answer = await _http.GetAsync(url);
            answer.StatusCode.Should().Be(HttpStatusCode.NotFound, url);
        }

        using var withQuery = await _http.GetAsync($"recipes/pictures/1?path={Uri.EscapeDataString(secret)}&file={Uri.EscapeDataString(secret)}");
        (await withQuery.Content.ReadAsByteArrayAsync()).Should().Equal([1], "the id alone names the file");
    }

    [Fact]
    public async Task AFileOfAnotherType_IsNotServed()
    {
        // The recipes only ever name original.png, .jpg or .webp; anything else is refused all the same.
        _recipes.Pictures[2] = Write("recipe.json", [1]);

        (await _http.GetAsync(RecipePictureEndpoint.Url(2))).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
