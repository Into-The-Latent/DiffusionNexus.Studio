using DiffusionNexus.Studio.Core.Files;
using DiffusionNexus.Studio.Engine.Programs;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>Installs a folder with a script in it, when a test says so. Nothing is fetched or started.</summary>
internal sealed class FakeInstaller : IProgramInstaller
{
    public List<Run> Runs { get; } = [];

    /// <summary>What the next one waits for before its own work begins.</summary>
    public string? WaitsFor { get; set; }

    /// <summary>What somebody has put into the folder since.</summary>
    public IReadOnlyList<string> Newer { get; set; } = [];

    /// <summary>Why nobody can tell what is there.</summary>
    public string? Unknown { get; set; }

    /// <summary>An error nobody thought of, when it looks or deletes.</summary>
    public Exception? Error { get; set; }

    /// <summary>How often it was to delete something.</summary>
    public int Tries { get; private set; }

    public Task LookUntil { get; set; } = Task.CompletedTask;

    /// <summary>False: a setup program of Windows is under way, which is not cut off.</summary>
    public bool EndsOnStop { get; set; } = true;

    public long Bytes { get; set; } = 1_500_000_000;

    public string? RemoveProblem { get; set; }

    public Exception? RemoveError { get; set; }

    public Task RemoveUntil { get; set; } = Task.CompletedTask;

    public List<string> Removed { get; } = [];

    public DateTimeOffset? LookedFor { get; private set; }

    public Run Last => Runs[^1];

    public async Task<ProgramEnd> RunAsync(ProgramOrder order, ProgramReports reports, CancellationToken ct)
    {
        var run = new Run(order, reports);
        lock (Runs) Runs.Add(run);
        using var stop = ct.Register(() =>
        {
            if (EndsOnStop || reports.IsAppEnding()) run.Stop();
        });
        if (WaitsFor is { } other) reports.WaitsFor(other);
        else run.Begin();
        return await run.End.Task;
    }

    public async Task<ProgramLeftover?> LookAsync(string folder, FileIdentity identity, DateTimeOffset end, CancellationToken ct = default)
    {
        LookedFor = end;
        await LookUntil;
        if (Error is not null) throw Error;
        if (Unknown is not null) return new ProgramLeftover(folder, 0, 0, [], Unknown: Unknown);
        return FileIdentity.OfFolder(folder) == identity ? new ProgramLeftover(folder, Bytes, Newer.Count, Newer) : null;
    }

    public async Task<string?> RemoveAsync(string folder, FileIdentity identity, Action<string>? line = null)
    {
        await RemoveUntil;
        lock (Removed) Tries++;
        if (Error is not null) throw Error;
        if (RemoveError is not null) throw RemoveError;
        if (RemoveProblem is not null)
        {
            line?.Invoke("In use: model.bin");
            return RemoveProblem;
        }

        if (FileIdentity.OfFolder(folder) != identity) return null;

        Directory.Delete(folder, recursive: true);
        lock (Removed) Removed.Add(folder);
        return null;
    }

    internal sealed class Run(ProgramOrder order, ProgramReports reports)
    {
        public ProgramOrder Order => order;

        public ProgramReports Reports => reports;

        public TaskCompletionSource<ProgramEnd> End { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Its turn has come.</summary>
        public void Begin()
        {
            Directory.CreateDirectory(order.Folder);
            reports.Made(FileIdentity.OfFolder(order.Folder));
            reports.Step(new ProgramStep("Getting the program", 1, 8));
        }

        public void Finish(params string[] missing)
        {
            var program = Directory.CreateDirectory(Path.Combine(order.Folder, "program", "comfy")).Parent!.FullName;
            File.WriteAllText(Path.Combine(program, "main.py"), "");
            File.WriteAllText(Path.Combine(program, "run.bat"), "");
            End.SetResult(new ProgramEnd(ProgramOutcome.Done, null, missing));
        }

        public void Stop() => End.TrySetResult(new ProgramEnd(reports.IsAppEnding() ? ProgramOutcome.Cut : ProgramOutcome.Stopped, null, []));

        public void Fail(string reason) => End.SetResult(new ProgramEnd(ProgramOutcome.Failed, reason, []));
    }
}
