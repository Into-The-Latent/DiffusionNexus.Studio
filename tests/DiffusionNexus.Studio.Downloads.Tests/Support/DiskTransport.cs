namespace DiffusionNexus.Studio.Downloads.Tests.Support;

/// <summary>
/// A transport that keeps its parts on the disk as the SDK does (ported from the round 4 review): "&lt;dest&gt;.part" and
/// "&lt;dest&gt;.part.json"; a cancel keeps them; a completion moves the part to its name (never over a file) and THEN deletes
/// the state (the SDK's order); a delete is refused while a fetch of that name is open. Every disk change happens under
/// <see cref="Disk"/> and is followed by <c>moment</c>, a point where Studio could be killed. Its files outlive it.
/// </summary>
internal sealed class DiskTransport(object disk, Action moment) : IFileTransport
{
    private readonly List<DiskFetch> _fetches = [];
    private volatile bool _cut;

    public object Disk { get; } = disk;

    public List<DiskFetch> Fetches
    {
        get { lock (_fetches) return [.. _fetches]; }
    }

    public List<DiskFetch> Open => [.. Fetches.Where(f => !f.Task.IsCompleted)];

    /// <summary>How many more deletes are refused (another program holds the part).</summary>
    public int DeleteFailures;

    /// <summary>When set, a cancelled fetch ends only once this has ended (a transfer that takes a moment to unwind).</summary>
    public volatile Task? CancelsWaitFor;

    /// <summary>The process ended (a kill): this transport writes and deletes nothing from now on, and its fetches never end.</summary>
    public bool IsCut => _cut;

    /// <summary>Kills it. Call under <see cref="Disk"/>, so no change of it lands after the moment the kill was taken.</summary>
    public void Cut() => _cut = true;

    public Task<TransportResult> FetchAsync(TransportRequest request, IProgress<TransportProgress> progress, CancellationToken ct)
    {
        var destination = request.DestinationPath;
        if (Open.Any(f => string.Equals(f.Destination, destination, StringComparison.OrdinalIgnoreCase)))
            return Task.FromResult(new TransportResult(TransportOutcome.Failed, null, null, null, true, "This file is already being downloaded."));

        var fetch = new DiskFetch(this, request, progress, ct);
        lock (Disk)
        {
            if (_cut)
                return new TaskCompletionSource<TransportResult>().Task;

            fetch.FromZero = !File.Exists(destination + ".part") || new FileInfo(destination + ".part").Length == 0;
            if (!File.Exists(destination + ".part"))
            {
                File.WriteAllText(destination + ".part", "");
                File.WriteAllText(destination + ".part.json", "{}");
            }

            moment();
        }

        lock (_fetches)
            _fetches.Add(fetch);
        ct.Register(fetch.Cancelled);
        return fetch.Task;
    }

    public void DeletePartial(string destinationPath)
    {
        if (Open.Any(f => string.Equals(f.Destination, destinationPath, StringComparison.OrdinalIgnoreCase)))
            throw new IOException("This file is still being downloaded.");
        if (Interlocked.Decrement(ref DeleteFailures) >= 0)
            throw new IOException("Another program holds the part.");
        Interlocked.Exchange(ref DeleteFailures, 0);

        lock (Disk)
        {
            if (_cut)
                throw new IOException("The process has ended.");

            if (File.Exists(destinationPath + ".part"))
            {
                File.Delete(destinationPath + ".part");
                moment();
            }

            if (File.Exists(destinationPath + ".part.json"))
            {
                File.Delete(destinationPath + ".part.json");
                moment();
            }
        }
    }

    public long PartialBytes(string destinationPath)
    {
        lock (Disk)
        {
            var part = new FileInfo(destinationPath + ".part");
            return part.Exists && File.Exists(destinationPath + ".part.json") ? part.Length : 0;
        }
    }

    internal void Moment() => moment();
}

internal sealed class DiskFetch(DiskTransport transport, TransportRequest request, IProgress<TransportProgress> progress, CancellationToken ct)
{
    private readonly TaskCompletionSource<TransportResult> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TransportRequest Request { get; } = request;

    public string Destination => Request.DestinationPath;

    public CancellationToken Token { get; } = ct;

    public Task<TransportResult> Task => _result.Task;

    /// <summary>Whether it began with an empty part (everything fetched again).</summary>
    public bool FromZero { get; set; }

    public void Cancelled()
    {
        // A killed process ends no fetch.
        if (transport.CancelsWaitFor is { } unwinding)
        {
            unwinding.ContinueWith(_ => Unwound(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            return;
        }

        Unwound();
    }

    private void Unwound()
    {
        if (!transport.IsCut)
            _result.TrySetCanceled(Token);
    }

    /// <summary>Some more of the content goes into the part; then it is reported (outside the disk's lock).</summary>
    public void Some(string content, int bytes)
    {
        if (Task.IsCompleted)
            return;

        long now;
        lock (transport.Disk)
        {
            if (transport.IsCut || !File.Exists(Destination + ".part"))
                return;

            var have = new FileInfo(Destination + ".part").Length;
            var upTo = (int)Math.Min(content.Length, have + bytes);
            File.WriteAllText(Destination + ".part", content[..upTo]);
            now = upTo;
            transport.Moment();
        }

        progress.Report(new TransportProgress(now, content.Length, 100));
    }

    /// <summary>The whole content; checked when a hash was asked; renamed, then the state deleted (a kill point between).</summary>
    public void Complete(string content)
    {
        if (Task.IsCompleted)
            return;

        lock (transport.Disk)
        {
            if (transport.IsCut)
                return;

            if (File.Exists(Destination))
            {
                _result.TrySetResult(new TransportResult(TransportOutcome.Failed, null, null, null, true, "A file is already there."));
                return;
            }

            File.WriteAllText(Destination + ".part", content);
            transport.Moment();
            if (Request.ExpectedSha256 is { } expected && !string.Equals(expected, Wait.Sha256(content), StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(Destination + ".part");
                File.Delete(Destination + ".part.json");
                transport.Moment();
                _result.TrySetResult(new TransportResult(TransportOutcome.HashMismatch, null, null, null, false, "The hash is not the expected one."));
                return;
            }

            File.Move(Destination + ".part", Destination);
            transport.Moment(); // the SDK's window between its rename and its state delete
            File.Delete(Destination + ".part.json");
            transport.Moment();
        }

        _result.TrySetResult(new TransportResult(TransportOutcome.Completed, Destination,
            Request.ExpectedSha256 is null ? null : Wait.Sha256(content), null, false, null));
    }

    public void Fail()
    {
        if (!transport.IsCut)
            _result.TrySetResult(new TransportResult(TransportOutcome.Failed, null, null, null, true, "The connection was reset."));
    }

    public void Throw()
    {
        if (!transport.IsCut)
            _result.TrySetException(new IOException("The disk went away."));
    }
}
