using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using DiffusionNexus.Studio.Core.Settings;
using FluentAssertions;

namespace DiffusionNexus.Studio.Downloads.Tests.Support;

/// <summary>
/// A transport the test holds: every fetch waits until the test completes, fails or the queue cancels it. It writes no
/// part; <see cref="Partials"/> says what a part would hold.
/// </summary>
internal sealed class FakeTransport : IFileTransport
{
    private readonly object _gate = new();
    private readonly List<FakeFetch> _fetches = [];

    /// <summary>The bytes a part holds, by destination path.</summary>
    public ConcurrentDictionary<string, long> Partials { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every <see cref="DeletePartial"/> call, in order.</summary>
    public ConcurrentQueue<string> Deleted { get; } = new();

    public IReadOnlyList<FakeFetch> Fetches
    {
        get { lock (_gate) return [.. _fetches]; }
    }

    /// <summary>The fetches that have neither ended nor been cancelled.</summary>
    public IReadOnlyList<FakeFetch> Open => [.. Fetches.Where(f => !f.Task.IsCompleted)];

    public Task<TransportResult> FetchAsync(TransportRequest request, IProgress<TransportProgress> progress, CancellationToken ct)
    {
        var fetch = new FakeFetch(request, progress, ct, CancelsWaitFor);
        lock (_gate) _fetches.Add(fetch);
        return fetch.Task;
    }

    /// <summary>When set, a cancelled fetch ends only once this has ended (a transfer that takes a moment to unwind).</summary>
    public Task? CancelsWaitFor { get; set; }

    /// <summary>How many more deletes throw an IOException, as the SDK's does while a transfer still holds the part.</summary>
    public int DeleteFailures { get; set; }

    /// <summary>When set, every disk call waits for it: a drive that does not answer (a network share waking up).</summary>
    public ManualResetEventSlim? DiskGate { get; set; }

    private int _diskCallsWaiting;

    /// <summary>How many disk calls wait at <see cref="DiskGate"/> right now.</summary>
    public int DiskCallsWaiting => Volatile.Read(ref _diskCallsWaiting);

    private void Disk()
    {
        if (DiskGate is not { } gate)
            return;

        Interlocked.Increment(ref _diskCallsWaiting);
        try { gate.Wait(); }
        finally { Interlocked.Decrement(ref _diskCallsWaiting); }
    }

    public void DeletePartial(string destinationPath)
    {
        Disk();
        if (DeleteFailures > 0)
        {
            DeleteFailures--;
            throw new IOException("This file is still being downloaded.");
        }

        Deleted.Enqueue(destinationPath);
        Partials.TryRemove(destinationPath, out _);
    }

    public long PartialBytes(string destinationPath)
    {
        Disk();
        return Partials.GetValueOrDefault(destinationPath);
    }

    /// <summary>Waits until there are <paramref name="count"/> fetches in all, and returns the last of them.</summary>
    public async Task<FakeFetch> FetchNumberAsync(int count)
    {
        await Wait.Until(() => Fetches.Count >= count, $"fetch number {count} to start");
        return Fetches[count - 1];
    }
}

internal sealed class FakeFetch
{
    private readonly TaskCompletionSource<TransportResult> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public FakeFetch(TransportRequest request, IProgress<TransportProgress> progress, CancellationToken ct, Task? cancelsWaitFor = null)
    {
        Request = request;
        Progress = progress;
        Token = ct;
        ct.Register(() =>
        {
            if (cancelsWaitFor is null)
                _result.TrySetCanceled(ct);
            else
                cancelsWaitFor.ContinueWith(_ => _result.TrySetCanceled(ct), TaskScheduler.Default);
        });
    }

    public TransportRequest Request { get; }

    public IProgress<TransportProgress> Progress { get; }

    public CancellationToken Token { get; }

    public Task<TransportResult> Task => _result.Task;

    /// <summary>Writes the file under its final name, as the real transport does once every byte is in.</summary>
    public void Complete(string content = "the bytes")
    {
        File.WriteAllText(Request.DestinationPath, content);
        _result.TrySetResult(new TransportResult(TransportOutcome.Completed, Request.DestinationPath, Wait.Sha256(content), null, false, null));
    }

    public void Fail(TransportOutcome outcome = TransportOutcome.Failed, int? status = null, bool partialKept = true, string? error = "The connection was reset.") =>
        _result.TrySetResult(new TransportResult(outcome, null, null, status, partialKept, error));

    public void Throw(Exception ex) => _result.TrySetException(ex);

    /// <summary>Ends with a result as the SDK transport makes it (<c>SdkFileTransport.Map</c>).</summary>
    public void Finish(TransportResult result)
    {
        if (result.Outcome == TransportOutcome.Completed)
            File.WriteAllText(Request.DestinationPath, "the bytes");
        _result.TrySetResult(result);
    }
}

/// <summary>A clock the test moves.</summary>
internal sealed class FakeClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

/// <summary>The keys, as the test sets them.</summary>
internal sealed class FakeKeys : IApiKeys
{
    public event Action? Changed;

    public string? Civitai { get; set; }

    public string? HuggingFace { get; set; }

    public Task<ApiKeyState> GetStateAsync(ApiKeyKind kind, CancellationToken ct = default) =>
        System.Threading.Tasks.Task.FromResult(Key(kind) is null ? ApiKeyState.None : ApiKeyState.Saved);

    public Task<string?> GetAsync(ApiKeyKind kind, CancellationToken ct = default) => System.Threading.Tasks.Task.FromResult(Key(kind));

    public Task SaveAsync(ApiKeyKind kind, string plain, CancellationToken ct = default)
    {
        if (kind == ApiKeyKind.Civitai) Civitai = plain; else HuggingFace = plain;
        Changed?.Invoke();
        return System.Threading.Tasks.Task.CompletedTask;
    }

    public Task RemoveAsync(ApiKeyKind kind, CancellationToken ct = default) => SaveAsync(kind, null!, ct);

    private string? Key(ApiKeyKind kind) => kind == ApiKeyKind.Civitai ? Civitai : HuggingFace;
}

/// <summary>A handler that records what arrived; it can throw or answer a sentence.</summary>
internal sealed class FakeHandler(DownloadKind kind = DownloadKind.Lora) : IDownloadKindHandler
{
    public DownloadKind Kind => kind;

    public ConcurrentQueue<(DownloadJob Job, string FinalPath, bool FileWasThere, string? Sha256)> Arrived { get; } = new();

    public Exception? Throws { get; set; }

    public string? Answer { get; set; }

    /// <summary>When set, the handler waits for it after recording the call (Studio closing while it runs).</summary>
    public Task? Gate { get; set; }

    public async Task<string?> ArrivedAsync(DownloadJob job, string finalPath, string? sha256, CancellationToken ct)
    {
        Arrived.Enqueue((job, finalPath, File.Exists(finalPath), sha256));
        if (Gate is { } gate)
            await gate;
        if (Throws is not null) throw Throws;
        return Answer;
    }
}

internal static class Wait
{
    /// <summary>How long a wait goes on before it fails its test: it only ends a test that hangs.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromMinutes(1);

    /// <summary>Polls until the condition holds; fails the test after <see cref="Limit"/>. A busy PC must not fail it (#99).</summary>
    public static async Task Until(Func<bool> condition, string what)
    {
        var until = DateTime.UtcNow + Limit;
        while (!condition())
        {
            if (DateTime.UtcNow > until)
                condition().Should().BeTrue($"the test waited for {what}");
            await Task.Delay(10);
        }
    }

    public static string Sha256(string content) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
}
