using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Engine.Running;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Engine.Tests.Running;

/// <summary>ComfyUI's interface, with answers in the form ComfyUI gives them.</summary>
public sealed class ComfyClientTests
{
    private sealed class Stub(Func<HttpRequestMessage, string, (HttpStatusCode, string)> answer) : HttpMessageHandler
    {
        public List<(string Line, string Body)> Asked { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Asked.Add(($"{request.Method} {request.RequestUri}", body));
            var (status, text) = answer(request, body);
            return new HttpResponseMessage(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
        }
    }

    private static (ComfyClient Client, Stub Stub) Client(string answer, HttpStatusCode status = HttpStatusCode.OK)
    {
        var stub = new Stub((_, _) => (status, answer));
        return (new ComfyClient(new HttpClient(stub), 50123), stub);
    }

    [Fact]
    public async Task It_is_ready_when_its_system_answers()
    {
        var (client, stub) = Client("""{"system":{"comfyui_version":"0.4.0"},"devices":[]}""");

        (await client.IsReadyAsync(default)).Should().BeTrue();
        stub.Asked.Should().ContainSingle().Which.Line.Should().Be("GET http://127.0.0.1:50123/system_stats");

        (await Client("", HttpStatusCode.ServiceUnavailable).Client.IsReadyAsync(default)).Should().BeFalse();
        var silent = new ComfyClient(new HttpClient(new Stub((_, _) => throw new HttpRequestException("refused"))), 50123);
        (await silent.IsReadyAsync(default)).Should().BeFalse();
    }

    [Fact]
    public async Task A_node_is_known_when_its_description_comes()
    {
        (await Client("""{"PreviewAny":{"input":{}}}""").Client.KnowsNodeAsync("PreviewAny", default)).Should().BeTrue();
        (await Client("{}").Client.KnowsNodeAsync("PreviewAny", default)).Should().BeFalse();
    }

    [Fact]
    public async Task A_job_is_handed_over_and_gets_a_number()
    {
        var (client, stub) = Client("""{"prompt_id":"b1f6","number":3,"node_errors":{}}""");

        (await client.QueueAsync(new JsonObject { ["1"] = new JsonObject() }, default)).Should().Be("b1f6");

        stub.Asked[0].Line.Should().Be("POST http://127.0.0.1:50123/prompt");
        JsonNode.Parse(stub.Asked[0].Body)!["prompt"]!["1"].Should().NotBeNull();
    }

    [Fact]
    public async Task A_job_it_refuses_is_an_error_with_its_reasons()
    {
        var (client, _) = Client(
            """
            {"error":{"type":"prompt_outputs_failed_validation","message":"Prompt outputs failed validation","details":""},
             "node_errors":{"1":{"errors":[{"type":"custom_validation_failed","message":"Custom validation failed for node","details":"image - Invalid image file: studio-1.png"}],"class_type":"LoadImage"}}}
            """, HttpStatusCode.BadRequest);

        (await client.Invoking(c => c.QueueAsync([], default)).Should().ThrowAsync<ComfyException>())
            .WithMessage("Prompt outputs failed validation*LoadImage: Custom validation failed for node: image - Invalid image file: studio-1.png");
    }

    [Fact]
    public async Task There_is_no_answer_until_the_job_is_done()
    {
        (await Client("{}").Client.AnswerAsync("b1f6", default)).Should().BeNull();
    }

    [Fact]
    public async Task The_answer_is_the_text_that_is_shown()
    {
        var (client, stub) = Client(
            """{"b1f6":{"outputs":{"3":{"text":["A red house. \"Home\""]}},"status":{"status_str":"success","completed":true,"messages":[]}}}""");

        (await client.AnswerAsync("b1f6", default)).Should().Be(new ComfyAnswer("A red house. \"Home\"", null));
        stub.Asked[0].Line.Should().Be("GET http://127.0.0.1:50123/history/b1f6");
    }

    [Fact]
    public async Task A_job_that_failed_says_why()
    {
        var (client, _) = Client(
            """
            {"b1f6":{"outputs":{},"status":{"status_str":"error","completed":false,"messages":[["execution_start",{"prompt_id":"b1f6"}],
             ["execution_error",{"node_type":"LoadImage","exception_type":"PIL.UnidentifiedImageError","exception_message":"cannot identify image file\n"}]]}}}
            """);

        (await client.AnswerAsync("b1f6", default)).Should().Be(new ComfyAnswer(null, "LoadImage: cannot identify image file"));
    }

    [Fact]
    public async Task A_job_that_was_interrupted_has_no_text()
    {
        var (client, _) = Client(
            """{"b1f6":{"outputs":{},"status":{"status_str":"error","completed":false,"messages":[["execution_interrupted",{"node_type":"SimpleQwenVLggufV2"}]]}}}""");

        (await client.AnswerAsync("b1f6", default)).Should().Be(new ComfyAnswer(null, "It was interrupted."));
    }

    [Fact]
    public async Task Interrupting_names_the_job()
    {
        var (client, stub) = Client("");

        await client.InterruptAsync("b1f6", default);

        stub.Asked.Should().Equal(("POST http://127.0.0.1:50123/interrupt", """{"prompt_id":"b1f6"}"""));
    }
}
