using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Core.Training;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Training;

/// <summary>The calls to AI-Toolkit (#147). The answers have the form its code gives them (35b1cde).</summary>
public sealed class AiToolkitClientTests
{
    private const string Token = "hf_thisIsNobodysToken";

    private readonly List<string> _asked = [];
    private Func<HttpRequestMessage, HttpResponseMessage> _answer = _ => Json("{}");
    private string? _sent;

    private AiToolkitClient Client => new(new HttpClient(new Handler(this)));

    private static HttpResponseMessage Json(string text, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };

    private static string Job(string id = "1-a", string status = "running", string config = """{\"config\":{\"name\":\"x\"}}""", string extra = "") =>
        $$"""{"id":"{{id}}","name":"my lora","gpu_ids":"0","job_config":"{{config}}","created_at":"2026-12-30T18:20:01.123Z","updated_at":"2026-12-30T19:20:01.123Z","status":"{{status}}","stop":false,"return_to_queue":false,"step":1250,"info":"Training","speed_string":"1.23 s/it","queue_position":3000{{extra}}}""";

    [Fact]
    public async Task Jobs_AreReadWithTheirSettings()
    {
        _answer = _ => Json($$"""{"jobs":[{{Job()}},{{Job("2-b", "stopped")}}]}""");

        var jobs = await Client.JobsAsync();

        _asked.Should().Equal("GET http://127.0.0.1:8675/api/jobs");
        jobs.Select(j => j.Id).Should().Equal("1-a", "2-b");
        jobs[0].Should().BeEquivalentTo(
            new { Name = "my lora", Card = "0", Status = ToolkitStatus.Running, Step = 1250, Info = "Training", Speed = "1.23 s/it", Created = new DateTimeOffset(2026, 12, 30, 18, 20, 1, 123, TimeSpan.Zero) });
        ((string?)jobs[0].Config!["config"]!["name"]).Should().Be("x");
    }

    [Theory]
    [InlineData("stopped", ToolkitStatus.Stopped)]
    [InlineData("queued", ToolkitStatus.Queued)]
    [InlineData("running", ToolkitStatus.Running)]
    [InlineData("stopping", ToolkitStatus.Stopping)]
    [InlineData("completed", ToolkitStatus.Completed)]
    [InlineData("error", ToolkitStatus.Error)]
    [InlineData("dreaming", ToolkitStatus.Unknown)]
    [InlineData("3", ToolkitStatus.Unknown)]
    public async Task TheStatus_IsItsWord(string word, ToolkitStatus status)
    {
        _answer = _ => Json(Job(status: word));

        (await Client.JobAsync("1-a"))!.Status.Should().Be(status);
    }

    // The mark is there at once, the word only when the training has noticed it.
    [Fact]
    public async Task ARunningOneThatWasAskedToStop_IsStopping()
    {
        _answer = _ => Json(Job().Replace("\"stop\":false", "\"stop\":true"));
        (await Client.JobAsync("1-a"))!.Status.Should().Be(ToolkitStatus.Stopping);

        _answer = _ => Json(Job(status: "completed").Replace("\"stop\":false", "\"stop\":true"));
        (await Client.JobAsync("1-a"))!.Status.Should().Be(ToolkitStatus.Completed);
    }

    // Its queue was stopped while it ran. Only AI-Toolkit's own start takes the mark away: without it the job is put back again and again, and nothing behind it ever starts.
    [Theory]
    [InlineData("queued", true, true)]
    [InlineData("queued", false, false)]
    [InlineData("stopped", true, false)]
    public async Task AWaitingOneThatWasPutBack_IsKnown(string status, bool mark, bool isPutBack)
    {
        _answer = _ => Json(Job(status: status).Replace("\"return_to_queue\":false", $"\"return_to_queue\":{(mark ? "true" : "false")}"));

        (await Client.JobAsync("1-a"))!.IsPutBack.Should().Be(isPutBack);
    }

    // Half a character somewhere in the template: .NET cannot write it, and whoever waits for an answer has to know that nothing was sent.
    [Fact]
    public async Task SettingsThatCannotBeWritten_AreAProblem_AndNothingIsSent()
    {
        var config = JsonNode.Parse("""{ "neg": "a \ud83d" }""")!.AsObject();

        await Fails(c => c.CreateAsync("x", "0", config), ToolkitProblem.Unsendable);

        _asked.Should().BeEmpty();
    }

    // One odd job must not hide the others.
    [Theory]
    [InlineData("no json")]
    [InlineData("[]")]
    [InlineData("""{\"a\":1,\"a\":2}""")]
    [InlineData("")]
    public async Task SettingsThatCannotBeRead_AreNone(string config)
    {
        _answer = _ => Json($$"""{"jobs":[{{Job(config: config)}},{"id":7},null,{"name":"without id"},{{Job("2-b")}}]}""");

        var jobs = await Client.JobsAsync();

        jobs.Select(j => (j.Id, j.Config is null)).Should().Equal(("1-a", true), ("2-b", false));
    }

    [Fact]
    public async Task AJobThatIsGone_IsNull()
    {
        _answer = _ => Json("null");

        (await Client.JobAsync("1 & a")).Should().BeNull();
        _asked.Should().Equal("GET http://127.0.0.1:8675/api/jobs?id=1%20%26%20a");
    }

    [Fact]
    public async Task TheFolders_AreAllThatIsTakenOfTheSettings()
    {
        _answer = _ => Json($$"""{"HF_TOKEN":"{{Token}}","OTHER":{"TRAINING_FOLDER":"no"},"TRAINING_FOLDER":"E:\\AI\\out","DATASETS_FOLDER":"E:\\AI\\T\u00f6pfe"}""");

        (await Client.FoldersAsync()).Should().Be(new ToolkitFolders(@"E:\AI\out", @"E:\AI\Töpfe"));
        _asked.Should().Equal("GET http://127.0.0.1:8675/api/settings");
    }

    // Whatever goes wrong there: the token is in no text that could be shown or logged.
    [Theory]
    [InlineData("""{"HF_TOKEN":"TOKEN","TRAINING_FOLDER":"E:\\out"}""", 200)]
    [InlineData("""{"HF_TOKEN":"TOKEN","TRAINING_FOLDER":"","DATASETS_FOLDER":"E:\\d"}""", 200)]
    [InlineData("""{"HF_TOKEN":"TOKEN","TRAINING_FOLDER":"out","DATASETS_FOLDER":"E:\\d"}""", 200)]
    [InlineData("""{"HF_TOKEN":"TOKEN","TRAINING_FOLDER":5,"DATASETS_FOLDER":"E:\\d"}""", 200)]
    [InlineData("""{"HF_TOKEN":"TOKEN""", 200)]
    [InlineData("""TOKEN""", 200)]
    [InlineData("""["TOKEN"]""", 200)]
    [InlineData("""{"error":"TOKEN"}""", 500)]
    public async Task FoldersThatCannotBeTold_AreAProblemWithoutTheAnswer(string answer, int status)
    {
        _answer = _ => Json(answer.Replace("TOKEN", Token), (HttpStatusCode)status);

        var thrown = (await FluentActions.Awaiting(() => Client.FoldersAsync()).Should().ThrowAsync<ToolkitException>()).Which;

        thrown.Problem.Should().Be(ToolkitProblem.Refused);
        thrown.ToString().Should().NotContain(Token);
    }

    [Fact]
    public async Task TheQueue_IsOnOrOff()
    {
        _answer = _ => Json("""{"queues":[{"id":1,"gpu_ids":"0","is_running":true},{"id":2,"gpu_ids":"1","is_running":false}]}""");

        (await Client.IsQueueOnAsync("0"), await Client.IsQueueOnAsync("1"), await Client.IsQueueOnAsync("0,1")).Should().Be((true, false, false));
        _asked.Distinct().Should().Equal("GET http://127.0.0.1:8675/api/queue");
    }

    [Fact]
    public async Task ANewJob_IsSentWithItsSettings()
    {
        _answer = _ => Json(Job("new-id", "stopped"));

        (await Client.CreateAsync("Töpfe_V1", "0", new JsonObject { ["job"] = "extension" })).Should().Be("new-id");

        _asked.Should().Equal("POST http://127.0.0.1:8675/api/jobs");
        JsonNode.DeepEquals(JsonNode.Parse(_sent!), JsonNode.Parse("""{"name":"Töpfe_V1","gpu_ids":"0","job_config":{"job":"extension"}}""")).Should().BeTrue();
    }

    [Fact]
    public async Task ANameThatIsTaken_IsAProblemOfItsOwn()
    {
        _answer = _ => Json("""{"error":"Job name already exists"}""", HttpStatusCode.Conflict);

        await Fails(c => c.CreateAsync("x", "0", []), ToolkitProblem.NameTaken);
    }

    [Fact]
    public async Task TheOtherCalls_GoWhereAiToolkitHasThem()
    {
        await Client.EnqueueAsync("1-a");
        await Client.TurnQueueOnAsync("0,1");
        await Client.StopAsync("1-a");
        await Client.TakeOutOfQueueAsync("1/a");

        _asked.Should().Equal(
            "GET http://127.0.0.1:8675/api/jobs/1-a/start", "GET http://127.0.0.1:8675/api/queue/0%2C1/start", "GET http://127.0.0.1:8675/api/jobs/1-a/stop",
            "GET http://127.0.0.1:8675/api/jobs/1%2Fa/mark_stopped");
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, ToolkitProblem.Locked)]
    [InlineData(HttpStatusCode.NotFound, ToolkitProblem.Refused)]
    [InlineData(HttpStatusCode.InternalServerError, ToolkitProblem.Refused)]
    [InlineData(HttpStatusCode.Redirect, ToolkitProblem.Refused)]
    public async Task ARefusal_IsASentence(HttpStatusCode status, ToolkitProblem problem)
    {
        _answer = _ => Json("""{"error":"Failed to fetch training data"}""", status);

        await Fails(c => c.JobsAsync(), problem);
        await Fails(c => c.EnqueueAsync("1"), problem);
        await Fails(c => c.FoldersAsync(), problem);
    }

    // Another program may sit there.
    [Theory]
    [InlineData("<!DOCTYPE html>")]
    [InlineData("[1,2]")]
    [InlineData("{}")]
    [InlineData("""{"jobs":5}""")]
    [InlineData("")]
    public async Task WhatIsNotAiToolkit_IsSaid(string answer)
    {
        _answer = _ => Json(answer);

        await Fails(c => c.JobsAsync(), ToolkitProblem.Refused);
        await Fails(c => c.IsQueueOnAsync("0"), ToolkitProblem.Refused);
        await Fails(c => c.CreateAsync("x", "0", []), ToolkitProblem.Refused);
    }

    [Fact]
    public async Task NobodyThere_IsNotRunning()
    {
        _answer = _ => throw new HttpRequestException("refused", new SocketException((int)SocketError.ConnectionRefused));

        await Fails(c => c.JobsAsync(), ToolkitProblem.NotThere);
        await Fails(c => c.FoldersAsync(), ToolkitProblem.NotThere);
        await Fails(c => c.CreateAsync("x", "0", []), ToolkitProblem.NotThere);
    }

    // The head of an answer comes at once, and the rest never: that is a limit too.
    [Fact]
    public async Task AnAnswerThatNeverComes_IsNotWaitedFor_AndTheCallersCancelIsACancel()
    {
        _answer = _ => new HttpResponseMessage { Content = new StreamContent(new NeverStream()) };
        var client = new AiToolkitClient(new HttpClient(new Handler(this))) { Most = TimeSpan.FromMilliseconds(50) };

        (await FluentActions.Awaiting(() => client.JobsAsync()).Should().ThrowAsync<ToolkitException>()).Which.Problem.Should().Be(ToolkitProblem.NotThere);
        (await FluentActions.Awaiting(() => client.FoldersAsync()).Should().ThrowAsync<ToolkitException>()).Which.Problem.Should().Be(ToolkitProblem.NotThere);

        using var cancel = new CancellationTokenSource();
        var asking = Client.JobsAsync(cancel.Token);
        await cancel.CancelAsync();
        await FluentActions.Awaiting(() => asking).Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task AnAnswerWithoutEnd_IsCutOff()
    {
        _answer = _ => new HttpResponseMessage { Content = new StreamContent(new EndlessStream()) };

        await Fails(c => c.JobsAsync(), ToolkitProblem.Refused);
        await Fails(c => c.FoldersAsync(), ToolkitProblem.Refused);
    }

    private async Task Fails(Func<AiToolkitClient, Task> call, ToolkitProblem problem)
    {
        var thrown = (await FluentActions.Awaiting(() => call(Client)).Should().ThrowAsync<ToolkitException>()).Which;

        thrown.Problem.Should().Be(problem);
        thrown.Message.Should().EndWith(".").And.Contain("AI-Toolkit");
    }

    private sealed class Handler(AiToolkitClientTests test) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            test._asked.Add($"{request.Method} {request.RequestUri!.AbsoluteUri}");
            test._sent = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return test._answer(request);
        }
    }

    private abstract class Unread : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class NeverStream : Unread
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            await Task.Delay(Timeout.Infinite, ct);
            return 0;
        }
    }

    private sealed class EndlessStream : Unread
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            buffer.Span.Fill((byte)' ');
            return ValueTask.FromResult(buffer.Length);
        }
    }
}
