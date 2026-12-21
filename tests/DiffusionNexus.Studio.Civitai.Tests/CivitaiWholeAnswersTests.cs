using System.Net;
using System.Text;
using System.Text.Json;
using DiffusionNexus.Studio.Civitai;
using FluentAssertions;

namespace DiffusionNexus.Studio.Civitai.Tests;

/// <summary>
/// Studio #44, review round 1: the client never hands out a model with a null list, and what it cannot read of a page is
/// counted, never dropped without a word. Shapes found by the review; nothing here calls Civitai.
/// </summary>
public sealed class CivitaiWholeAnswersTests
{
    private const string Good = """{"id":1,"name":"A","type":"LORA","modelVersions":[{"id":10,"modelId":1,"name":"v1","files":[{"id":100,"name":"f.safetensors","primary":true,"downloadUrl":"https://x/y"}]}]}""";

    private sealed class Handler(Func<HttpRequestMessage, string> body) : HttpMessageHandler
    {
        public List<string> Urls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Urls.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body(request), Encoding.UTF8, "application/json"),
            });
        }
    }

    private static CivitaiClient Client(Func<HttpRequestMessage, string> body) =>
        new(new HttpClient(new Handler(body)), disposeHttpClient: true) { RetryDelayOverride = _ => TimeSpan.Zero };

    // ---- Fix 1: no null lists ----

    [Theory]
    [InlineData("""{"id":2,"name":"B","type":"LORA","modelVersions":null,"tags":null}""")]
    [InlineData("""{"id":2,"name":"B","type":"LORA","modelVersions":[{"id":20,"modelId":2,"name":"v1","files":null,"images":null,"trainedWords":null}]}""")]
    [InlineData("""{"id":2,"name":"B","type":"LORA","modelVersions":[null,{"id":20,"modelId":2,"name":"v1","images":[null],"files":[null],"trainedWords":[null,"w"]}]}""")]
    public async Task ANullListInAModel_IsAnEmptyList(string odd)
    {
        using var client = Client(_ => "{\"items\":[" + Good + "," + odd + "]}");

        var page = await client.GetModelsAsync();

        page.Items.Select(m => m.Id).Should().Equal(1, 2);
        var model = page.Items[1];
        model.Tags.Should().NotBeNull();
        model.ModelVersions.Should().NotBeNull().And.NotContainNulls();
        foreach (var version in model.ModelVersions)
        {
            version.Files.Should().NotBeNull().And.NotContainNulls();
            version.Images.Should().NotBeNull().And.NotContainNulls();
            version.TrainedWords.Should().NotBeNull().And.NotContainNulls();
        }
    }

    [Fact]
    public async Task ANullListInAModel_IsAnEmptyList_AlsoForOneModelAndOneVersion()
    {
        using var client = Client(r => r.RequestUri!.AbsolutePath.Contains("model-versions")
            ? """{"id":20,"modelId":2,"name":"v1","files":null,"images":null,"trainedWords":null}"""
            : """{"id":2,"name":"B","type":"LORA","modelVersions":null,"tags":null}""");

        var model = await client.GetModelAsync(2);
        var version = await client.GetModelVersionAsync(20);
        var byHash = await client.GetModelVersionByHashAsync("ABC");

        model!.ModelVersions.Should().NotBeNull();
        model.Tags.Should().NotBeNull();
        foreach (var v in new[] { version!, byHash! })
        {
            v.Files.Should().NotBeNull();
            v.Images.Should().NotBeNull();
            v.TrainedWords.Should().NotBeNull();
        }
    }

    [Fact]
    public async Task ANullEntryInItems_IsCounted()
    {
        using var client = Client(_ => "{\"items\":[" + Good + ",null],\"metadata\":{\"nextCursor\":\"c2\"}}");

        var page = await client.GetModelsAsync();

        page.Items.Select(m => m.Id).Should().Equal(1);
        page.Unreadable.Should().Be(1);
        page.Metadata!.NextCursor.Should().Be("c2");
    }

    [Fact]
    public async Task ItemsNull_IsAnEmptyPage()
    {
        using var client = Client(_ => """{"items":null,"metadata":{"nextCursor":"5"}}""");

        var page = await client.GetModelsAsync();

        page.Items.Should().NotBeNull().And.BeEmpty();
        page.Unreadable.Should().Be(0);
        page.Metadata!.NextCursor.Should().Be("5");
    }

    // ---- Fix 2: the cursor survives metadata that cannot be read ----

    [Theory]
    [InlineData("""{"nextCursor":"2|99","totalItems":"many"}""", "2|99")]
    [InlineData("""{"nextCursor":299,"nextPage":123}""", "299")]
    [InlineData("""{"nextPage":123}""", null)]
    [InlineData("""{"nextCursor":null,"totalItems":"many"}""", null)]
    public async Task UnreadableMetadata_KeepsTheCursor(string metadata, string? cursor)
    {
        using var client = Client(_ => "{\"items\":[" + Good + "],\"metadata\":" + metadata + "}");

        var page = await client.GetModelsAsync();

        page.Items.Select(m => m.Id).Should().Equal(1);
        page.Unreadable.Should().Be(0);
        page.Metadata?.NextCursor.Should().Be(cursor);
        if (cursor is not null) page.Metadata.Should().NotBeNull();
    }

    [Theory]
    [InlineData("""{"nextCursor":{"a":1},"totalItems":"many"}""")]
    [InlineData("""{"nextCursor":[1],"totalItems":"many"}""")]
    [InlineData("\"not an object\"")]
    [InlineData("""{"nextCursor":true}""")]
    [InlineData("""{"nextCursor":false}""")]
    [InlineData("""{"nextCursor":true,"totalItems":"many"}""")]
    public async Task ACursorThatCannotBeRead_IsAFailure_NotTheEnd(string metadata)
    {
        using var client = Client(_ => "{\"items\":[" + Good + "],\"metadata\":" + metadata + "}");

        var act = () => client.GetModelsAsync();

        await act.Should().ThrowAsync<JsonException>("a page whose next page cannot be named is not the last page");
    }

    // ---- Fix 4: an unreadable item says which model it was ----

    [Fact]
    public async Task AnUnreadableItem_GivesItsId_WhenItHasOne()
    {
        using var client = Client(_ => "{\"items\":[" + Good + """,{"id":"nope","name":"bad"},{"id":7,"name":"bad","stats":{"downloadCount":{"x":1}},"modelVersions":"x"},{"name":"no id","modelVersions":"x"},null]}""");

        var page = await client.GetModelsAsync();

        page.Items.Select(m => m.Id).Should().Equal(1);
        page.Unreadable.Should().Be(4);
        page.UnreadableIds.Should().BeEquivalentTo(["nope", "7"]);
    }
}
