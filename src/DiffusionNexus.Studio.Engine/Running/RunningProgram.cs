using System.Diagnostics;
using DiffusionNexus.Studio.Engine.Machine;

namespace DiffusionNexus.Studio.Engine.Running;

/// <summary>A program that runs beside Studio. An interface so the engine's tests start none.</summary>
internal interface IRunningProgram
{
    int Id { get; }

    /// <summary>Completes with its exit code when it has ended, for whatever reason.</summary>
    Task<int> Exited { get; }

    /// <summary>Completes when its last line was handed over, or when that has taken too long.</summary>
    Task AllSaid { get; }

    /// <summary>Ends it and what it started. <see cref="Exited"/> says when it has.</summary>
    void End();
}

/// <inheritdoc />
internal sealed class RunningProgram : IRunningProgram
{
    private readonly Process _process;

    private RunningProgram(Process process, TimeSpan mostToHear)
    {
        _process = process;
        Id = process.Id;
        Exited = WaitAsync(process);
        AllSaid = HearOutAsync(process, Exited, mostToHear);
    }

    public int Id { get; }

    public Task<int> Exited { get; }

    public Task AllSaid { get; }

    /// <param name="line">Gets every line it prints, on any thread.</param>
    /// <param name="mostToHear">How long its output is waited for when it has ended.</param>
    public static RunningProgram Start(ChildProcesses children, ProcessStartInfo info, Action<string> line, TimeSpan? mostToHear = null)
    {
        var process = new Process { StartInfo = info };
        process.OutputDataReceived += (_, e) => { if (e.Data is { } text) line(text); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is { } text) line(text); };
        process.Start();
        children.Add(process);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return new RunningProgram(process, mostToHear ?? TimeSpan.FromSeconds(5));
    }

    // At once: whoever asks it something has to know that nobody is there any more.
    private static async Task<int> WaitAsync(Process process)
    {
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) => ended.TrySetResult();
        if (process.HasExited) ended.TrySetResult();
        await ended.Task.ConfigureAwait(false);
        return process.ExitCode;
    }

    // Why it ended is in its last lines, and a busy PC takes its time to hand them over (#178). With a limit: a program it has left behind may hold its output for as long as it runs.
    private static async Task HearOutAsync(Process process, Task exited, TimeSpan most)
    {
        await exited.ConfigureAwait(false);
        await Task.WhenAny(process.WaitForExitAsync(), Task.Delay(most)).ConfigureAwait(false);
        process.Dispose();
    }

    public void End()
    {
        try
        {
            _process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException)
        {
            // It has ended by itself.
        }
    }
}
