using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Engine.Machine;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Engine.Running;

public enum EnginePower
{
    Off,
    Starting,
    On,
    Stopping
}

internal enum StopReason
{
    ByUser,
    Idle,
    AppEnd,
    Hung,

    /// <summary>It runs, and the installation found that it is no good.</summary>
    NotGood,

    /// <summary>Its folder is about to be deleted, or a part of it.</summary>
    Uninstall
}

/// <summary>Where the engine is and with which card it works.</summary>
/// <param name="Python">Of its own environment, by its full path.</param>
/// <param name="InputFolder">Studio's own folder for the pictures the engine looks at. Its files are deleted at every start.</param>
internal sealed record EngineStart(string Python, string ComfyFolder, string InputFolder, int CardIndex, int CardCount);

/// <summary>The engine as a program: started when it is needed, stopped when nobody needs it (#117). One for the whole app.</summary>
internal interface IEngineProcess
{
    EnginePower Power { get; }

    /// <summary>Why the last start failed, in a sentence; null when it did not.</summary>
    string? Problem { get; }

    int? ProcessId { get; }

    /// <summary>The engine that answers now; null: it is not on. Unlike <see cref="NeedAsync"/> this never starts it.</summary>
    IComfyClient? Running { get; }

    /// <summary>Why it was stopped last; null: it was not since its last start, or it ended by itself.</summary>
    StopReason? StoppedFor { get; }

    /// <summary>What the engine printed last, fifty lines at most, also after it ended; null: nothing.</summary>
    string? LastLines { get; }

    /// <summary>Somebody holds a <see cref="Work"/>.</summary>
    bool HasWork { get; }

    /// <summary><see cref="Power"/> changed. Raised on any thread.</summary>
    event Action? Changed;

    /// <summary>Which engine is meant from now on; null: there is none. What runs goes on running.</summary>
    void Use(EngineStart? start);

    /// <summary>
    /// Waits until it answers, and starts it when it does not run. Many may call; it is started once. Throws <see cref="EngineProblemException"/> when it
    /// does not start, and a cancel when somebody stopped it meanwhile. <paramref name="ct"/> ends the caller's waiting, not the start.
    /// </summary>
    Task<IComfyClient> NeedAsync(CancellationToken ct);

    /// <summary>There is work for it: it is not stopped for having nothing to do until this is disposed, and for ten minutes after the last one.</summary>
    IDisposable Work();

    /// <summary>Stops it, also in the middle of a start. Done when it has ended.</summary>
    Task StopAsync(StopReason reason);
}

/// <inheritdoc />
internal sealed class EngineProcess : IEngineProcess, IDisposable
{
    internal const string FolderGone = "The engine's folder is not there any more.";
    internal const string NotInstalled = "The engine is not installed.";

    private const int UsersOwnComfyUI = 8188;

    private static readonly TimeSpan MostToStart = TimeSpan.FromMinutes(2), BetweenLooks = TimeSpan.FromSeconds(0.5), Idle = TimeSpan.FromMinutes(10),
        MostToStop = TimeSpan.FromSeconds(10);

    // One look and one wait count this much at most: a PC that slept meanwhile has not waited for the engine.
    private static readonly TimeSpan MostOfOneLook = TimeSpan.FromSeconds(30), MostOfOneWait = TimeSpan.FromSeconds(2);

    private readonly Func<ProcessStartInfo, Action<string>, IRunningProgram> _startProgram;
    private readonly Func<int, IComfyClient> _clientFor;
    private readonly Func<int> _freePort;
    private readonly TimeProvider _clock;
    private readonly ILogger _log;

    private readonly Lock _gate = new();
    private EngineStart? _start;
    private Run? _run;
    private int _works;
    private ITimer? _idle;
    private EngineOutput? _output;

    public EngineProcess(ChildProcesses children, TimeProvider clock, ILogger<EngineProcess> logger)
        : this((info, line) => RunningProgram.Start(children, info, line), ClientFactory(), FreePort, clock, logger)
    {
    }

    internal EngineProcess(
        Func<ProcessStartInfo, Action<string>, IRunningProgram> startProgram, Func<int, IComfyClient> clientFor, Func<int> freePort, TimeProvider clock,
        ILogger<EngineProcess>? logger = null) =>
        (_startProgram, _clientFor, _freePort, _clock, _log) = (startProgram, clientFor, freePort, clock, logger ?? NullLogger<EngineProcess>.Instance);

    public EnginePower Power { get; private set; }

    public string? Problem { get; private set; }

    public StopReason? StoppedFor { get; private set; }

    public int? ProcessId
    {
        get
        {
            lock (_gate) return _run?.Program?.Id;
        }
    }

    public IComfyClient? Running
    {
        get
        {
            lock (_gate) return Power == EnginePower.On ? _run?.Client : null;
        }
    }

    public string? LastLines
    {
        get
        {
            lock (_gate) return _output?.Last;
        }
    }

    public bool HasWork
    {
        get
        {
            lock (_gate) return _works > 0;
        }
    }

    public event Action? Changed;

    public void Use(EngineStart? start)
    {
        lock (_gate) _start = start;
    }

    public async Task<IComfyClient> NeedAsync(CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            Run run;
            bool isNew = false, wasStopping;
            lock (_gate)
            {
                if (_run is null)
                {
                    var start = _start ?? throw new EngineProblemException(NotInstalled);
                    _run = new Run(start);
                    _output = new EngineOutput(_log, "The engine", _clock);
                    _run.Output = _output;
                    (Power, Problem, StoppedFor, isNew) = (EnginePower.Starting, null, null, true);

                    // Under the lock: whoever stops it waits for this.
                    var mine = _run;
                    _run.Starting = Task.Run(() => StartAsync(mine), CancellationToken.None);
                }

                run = _run;
                wasStopping = run.IsStopping;
            }

            if (isNew) Changed?.Invoke();
            if (wasStopping)
            {
                // It was stopped before this call: it is wanted again. A stop from now on is meant for this call too.
                await run.Ended.Task.WaitAsync(ct).ConfigureAwait(false);
                continue;
            }

            return await run.Ready.Task.WaitAsync(ct).ConfigureAwait(false);
        }
    }

    private async Task StartAsync(Run run)
    {
        var step = _log.Step("Starting the engine", run.Start.ComfyFolder, _clock, LogLevel.Information);
        try
        {
            var stop = run.Stop.Token;
            var main = Path.Combine(run.Start.ComfyFolder, "main.py");
            if (!File.Exists(run.Start.Python) || !File.Exists(main))
            {
                // The line first, here and below: whoever waits goes on with the next one.
                step.Failed(detail: run.Start.ComfyFolder, result: "its folder is gone");
                Fail(run, FolderGone);
                return;
            }

            PrepareInput(run.Start.InputFolder);
            var port = _freePort();
            while (port == UsersOwnComfyUI) port = _freePort();

            stop.ThrowIfCancellationRequested();
            var program = _startProgram(StartInfo(run.Start, main, port), run.Output!.Add);
            lock (_gate) run.Program = program;
            var client = _clientFor(port);

            var (waited, since) = (TimeSpan.Zero, _clock.GetTimestamp());
            while (!await client.IsReadyAsync(stop).ConfigureAwait(false))
            {
                Count(MostOfOneLook);
                if (program.Exited.IsCompleted)
                {
                    var code = await program.Exited.ConfigureAwait(false);
                    await program.AllSaid.ConfigureAwait(false);
                    stop.ThrowIfCancellationRequested();
                    step.Failed(detail: run.Output.Last, result: $"it ended by itself, code {code}");
                    Fail(run, "The engine did not start: it ended by itself.", $"Its process ended with code {code}.");
                    return;
                }

                if (waited >= MostToStart)
                {
                    program.End();
                    step.Failed(detail: run.Output.Last, result: "it did not answer");
                    Fail(run, "The engine did not start: it gave no answer for 2 minutes.");
                    return;
                }

                using var next = CancellationTokenSource.CreateLinkedTokenSource(stop);
                await Task.WhenAny(program.Exited, Task.Delay(BetweenLooks, _clock, next.Token)).ConfigureAwait(false);
                next.Cancel();
                stop.ThrowIfCancellationRequested();
                Count(MostOfOneWait);
            }

            void Count(TimeSpan most)
            {
                var now = _clock.GetTimestamp();
                var took = _clock.GetElapsedTime(since, now);
                (waited, since) = (waited + (took < most ? took : most), now);
            }

            lock (_gate)
            {
                stop.ThrowIfCancellationRequested();
                run.Client = client;
                Power = EnginePower.On;
                StartIdling();
            }

            step.Done(detail: LogText.List([run.Start.ComfyFolder, ComfyClient.Address(port), $"process {program.Id}"]));
            _ = WatchAsync(run, program);
            run.Ready.TrySetResult(client);
            Changed?.Invoke();
        }
        catch (OperationCanceledException) when (run.Stop.IsCancellationRequested)
        {
            // Whoever stopped it ends the program and says the rest.
            step.Stopped();
            run.Ready.TrySetCanceled();
        }
        catch (Exception ex)
        {
            run.Program?.End();
            step.Failed(ex);
            Fail(run, "The engine did not start. The Console says why.", ex.Message);
        }
    }

    /// <param name="why">What the sentence does not say, for whoever waits and writes a log of its own: the installation (#131).</param>
    private void Fail(Run run, string sentence, string? why = null)
    {
        run.Output!.Flush();
        Off(run, sentence);
        var detail = string.Join('\n', new[] { why, run.Output.Last }.OfType<string>());
        run.Ready.TrySetException(new EngineProblemException(sentence, detail.Length > 0 ? detail : null) { IsInLog = true });

        // Nobody may be waiting any more: it is said above.
        _ = run.Ready.Task.Exception;
    }

    // It ended although nobody asked for it.
    private async Task WatchAsync(Run run, IRunningProgram program)
    {
        var code = await program.Exited.ConfigureAwait(false);
        lock (_gate)
        {
            if (run.IsStopping) return;
        }

        // First that it is off: whoever needs it gets a new one meanwhile.
        Off(run, null, isHeardOut: false);
        await program.AllSaid.ConfigureAwait(false);
        run.Output!.Dispose();
        _log.Warning("The engine ended by itself", LogText.List([$"code {code}", run.Output.Last ?? "it printed nothing"]));
    }

    /// <param name="isHeardOut">False: its last lines are still to come.</param>
    private void Off(Run run, string? problem, bool isHeardOut = true)
    {
        lock (_gate)
        {
            if (_run != run) return;

            _run = null;
            (Power, Problem) = (EnginePower.Off, problem);
            _idle?.Dispose();
            _idle = null;
        }

        if (isHeardOut) run.Output!.Dispose();
        run.Ended.TrySetResult();
        Changed?.Invoke();
    }

    public async Task StopAsync(StopReason reason)
    {
        Run? run;
        bool isFirst;
        lock (_gate)
        {
            run = _run;
            if (run is null) return;

            isFirst = !run.IsStopping;
            run.IsStopping = true;
            if (isFirst) StoppedFor = reason;
            Power = EnginePower.Stopping;
        }

        if (!isFirst)
        {
            await run.Ended.Task.ConfigureAwait(false);
            return;
        }

        Changed?.Invoke();
        await run.Stop.CancelAsync().ConfigureAwait(false);
        await run.Starting.ConfigureAwait(false);
        if (run.Program is { } program)
        {
            program.End();
            using var enough = new CancellationTokenSource();
            var isGone = await Task.WhenAny(program.Exited, Task.Delay(MostToStop, _clock, enough.Token)).ConfigureAwait(false) == program.Exited;
            await enough.CancelAsync().ConfigureAwait(false);

            // What it has started has the same output: when that is over, it has ended too and holds none of the engine's files.
            if (isGone) await program.AllSaid.ConfigureAwait(false);
            run.Output!.Flush();
            _log.Info($"The engine was stopped ({Why(reason)})", isGone ? $"process {program.Id}" : $"process {program.Id}, which has not ended yet");
        }

        Off(run, null);
    }

    private static string Why(StopReason reason) => reason switch
    {
        StopReason.Idle => "nothing to do for 10 minutes",
        StopReason.AppEnd => "Studio is closing",
        StopReason.Hung => "it did not answer",
        StopReason.NotGood => "it does not work as it should",
        StopReason.Uninstall => "its folder is being changed",
        _ => "by the user"
    };

    public IDisposable Work()
    {
        lock (_gate)
        {
            _works++;
            _idle?.Dispose();
            _idle = null;
        }

        return new WorkItem(this);
    }

    private void WorkEnded()
    {
        bool isLast;
        lock (_gate)
        {
            isLast = --_works == 0;
            StartIdling();
        }

        // Whoever was told that it is at work may want to know.
        if (isLast) Changed?.Invoke();
    }

    // Under the lock.
    private void StartIdling()
    {
        if (_works > 0 || Power != EnginePower.On) return;

        _idle?.Dispose();
        ITimer? mine = null;
        mine = _idle = _clock.CreateTimer(_ =>
        {
            lock (_gate)
            {
                // There was work again since.
                if (_works > 0 || _idle is null || _idle != mine) return;
            }

            _ = StopAsync(StopReason.Idle);
        }, null, Idle, Timeout.InfiniteTimeSpan);
    }

    /// <summary>
    /// The folder is Studio's own: what lies in it are small copies of an earlier run's pictures, also when Studio was ended in the middle of it.
    /// </summary>
    private static void PrepareInput(string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var file in Directory.GetFiles(folder)) File.Delete(file);
        using var picture = CaptionJob.Resource("test.png");
        using var target = File.Create(Path.Combine(folder, CaptionJob.TestPicture));
        picture.CopyTo(target);
    }

    private static ProcessStartInfo StartInfo(EngineStart start, string main, int port)
    {
        // Only this PC can reach it, and no page is opened.
        var info = new ProcessStartInfo(start.Python, [
            main, "--listen", "127.0.0.1", "--port", $"{port}", "--disable-auto-launch", "--input-directory", start.InputFolder])
        {
            WorkingDirectory = start.ComfyFolder, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        info.Environment["PYTHONUTF8"] = "1";

        // A line is there when it is printed, not when a buffer is full.
        info.Environment["PYTHONUNBUFFERED"] = "1";
        info.Environment["HF_HUB_USER_AGENT_ORIGIN"] = "diffusion-nexus-engine";

        // Set for another Python on this PC, they would make this one load foreign packages.
        info.Environment.Remove("PYTHONPATH");
        info.Environment.Remove("PYTHONHOME");
        if (start.CardCount > 1)
        {
            info.Environment["CUDA_DEVICE_ORDER"] = "PCI_BUS_ID";
            info.Environment["CUDA_VISIBLE_DEVICES"] = $"{start.CardIndex}";
        }

        return info;
    }

    private static Func<int, IComfyClient> ClientFactory()
    {
        var http = new Lazy<HttpClient>(ComfyClient.NewHttp);
        return port => new ComfyClient(http.Value, port);
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _idle?.Dispose();
            _idle = null;
        }
    }

    /// <summary>One start and what came of it.</summary>
    private sealed class Run(EngineStart start)
    {
        public EngineStart Start { get; } = start;

        public TaskCompletionSource<IComfyClient> Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Ended { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CancellationTokenSource Stop { get; } = new();

        public Task Starting { get; set; } = Task.CompletedTask;

        public IRunningProgram? Program { get; set; }

        /// <summary>From when it answers.</summary>
        public IComfyClient? Client { get; set; }

        public EngineOutput? Output { get; set; }

        public bool IsStopping { get; set; }
    }

    private sealed class WorkItem(EngineProcess engine) : IDisposable
    {
        private int _isOver;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _isOver, 1) == 0) engine.WorkEnded();
        }
    }
}
