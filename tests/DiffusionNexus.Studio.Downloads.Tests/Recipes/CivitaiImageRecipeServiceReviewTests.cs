using System.Net;
using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Downloads.Recipes;
using DiffusionNexus.Studio.Downloads.Tests.Support;
using FluentAssertions;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests.Recipes;

/// <summary>
/// Review round 1 of #48, point 5, through the loading service: a picture over the limit is cut off, said inside "Could not
/// download the original image file (…)", and leaves nothing in the cache. (A small limit stands in for the 200 MB.)
/// </summary>
public sealed class CivitaiImageRecipeServiceReviewTests : IDisposable
{
    private const long Limit = 64 * 1024;

    private readonly Mock<ICivitaiClient> _client = new();
    private readonly string _cache = Directory.CreateTempSubdirectory("dn-recipe-limit").FullName;

    public CivitaiImageRecipeServiceReviewTests() =>
        _client.Setup(c => c.GetImagesAsync(It.IsAny<CivitaiImagesQuery>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CivitaiPagedResponse<CivitaiModelImage>
            {
                Items = [new CivitaiModelImage { Id = 5, Url = "https://image.civitai.com/x/original=true/5.jpeg", Type = "image", BrowsingLevel = 1 }],
            });

    public void Dispose()
    {
        try { Directory.Delete(_cache, recursive: true); } catch { /* best-effort */ }
    }

    private sealed class Answer(Func<HttpContent> content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content() });
    }

    private sealed class Endless : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            // A PNG's first bytes, then zeros for ever.
            byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
            Array.Clear(buffer, offset, count);
            png.AsSpan(0, Math.Min(png.Length, count)).CopyTo(buffer.AsSpan(offset));
            return count;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private CivitaiImageRecipeService Service(Func<HttpContent> content) =>
        new(_client.Object, new CivitaiSiteClient(new HttpClient(new Answer(content)), Limit), new FakeKeys(), _cache);

    [Fact]
    public async Task AnEndlessPicture_IsCutOff_AndLeavesNoFile()
    {
        var recipe = (await Service(() => new StreamContent(new Endless())).LoadAsync(5, default)).Recipe!;

        recipe.Data.ReadError.Should().Be("Could not download the original image file (the picture is larger than 200 MB).");
        recipe.OriginalFilePath.Should().BeNull();
        Directory.GetFiles(_cache, "*", SearchOption.AllDirectories).Should().BeEmpty();
        (Directory.Exists(Path.Combine(_cache, ".staging")) ? Directory.GetDirectories(Path.Combine(_cache, ".staging")) : []).Should().BeEmpty();
    }

    [Fact]
    public async Task AnAnnouncedOversize_IsRefused_AndLeavesNoFile()
    {
        var recipe = (await Service(() =>
        {
            var content = new StreamContent(new Endless());
            content.Headers.ContentLength = Limit + 1;
            return content;
        }).LoadAsync(5, default)).Recipe!;

        recipe.Data.ReadError.Should().Be("Could not download the original image file (the picture is larger than 200 MB).");
        Directory.GetFiles(_cache, "*", SearchOption.AllDirectories).Should().BeEmpty();
    }

    [Fact]
    public async Task APictureUnderTheLimit_IsKept()
    {
        var bytes = RecipeTestFiles.PngWithText(("parameters", "a cat\nSteps: 20"));

        var recipe = (await Service(() => new ByteArrayContent(bytes)).LoadAsync(5, default)).Recipe!;

        recipe.Data.Prompt.Should().Be("a cat");
        File.ReadAllBytes(recipe.OriginalFilePath!).Should().Equal(bytes);
    }
}
