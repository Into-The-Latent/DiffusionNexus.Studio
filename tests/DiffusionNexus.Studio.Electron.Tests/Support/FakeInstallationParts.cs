using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Core.Installations.Updating;
using DiffusionNexus.Studio.Electron.Services.Installs;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>What is new is what a test says, and an update goes as it wants.</summary>
internal sealed class FakeUpdater : IInstallationUpdater
{
    /// <summary>By the installation's name.</summary>
    public Dictionary<string, UpdateFinding> News { get; } = [];

    public Exception? LookError { get; set; }

    /// <summary>A look is over when this is, or when it is stopped.</summary>
    public Task LookUntil { get; set; } = Task.CompletedTask;

    public List<(string Name, bool IsFetched)> Looks { get; } = [];

    public List<(string Name, string? Agreed)> Updates { get; } = [];

    public Func<Action<string>, CancellationToken, Task<string>> Run { get; set; } = (_, _) => Task.FromResult("It is up to date now: main @ 1a2b3c4.");

    public async Task<UpdateFinding?> LookAsync(Installation installation, bool isFetched, CancellationToken cancellationToken)
    {
        lock (Looks) Looks.Add((installation.Name, isFetched));
        await LookUntil.WaitAsync(cancellationToken);
        if (LookError is not null) throw LookError;

        lock (News) return News.GetValueOrDefault(installation.Name);
    }

    public async Task<string> UpdateAsync(Installation installation, string? agreed, string output, Action<string> onStep, CancellationToken cancellationToken)
    {
        lock (Updates) Updates.Add((installation.Name, agreed));
        File.WriteAllText(output, "git says\n");
        var said = await Run(onStep, cancellationToken);
        lock (News) News.Remove(installation.Name);
        return said;
    }
}

/// <summary>Programs that run because a test says so.</summary>
internal sealed class FakeStartedPrograms : IStartedPrograms
{
    public HashSet<string> Running { get; } = [];

    public HashSet<string> Elsewhere { get; } = [];

    public List<(string Id, LaunchCommand Command, string OutputFile)> Starts { get; } = [];

    public InstallationException? StartError { get; set; }

    public bool EndsAtOnce { get; set; }

    public bool CannotEnd { get; set; }

    /// <summary>Its page goes with it.</summary>
    public Action? Ended { get; set; }

    /// <summary>What the next start writes at once.</summary>
    public string Writes { get; set; } = "";

    public bool Start(string id, LaunchCommand command, string outputFile)
    {
        if (StartError is not null) throw StartError;
        if (!Running.Add(id)) return false;

        if (EndsAtOnce) Running.Remove(id);
        Starts.Add((id, command, outputFile));
        Directory.CreateDirectory(Path.GetDirectoryName(outputFile)!);
        File.WriteAllText(outputFile, Writes);
        return true;
    }

    public Task<int> RunAsync(string id, string program, ToolCall call, string outputFile, CancellationToken cancellationToken) => throw new NotSupportedException();

    public bool IsRunning(string id) => Running.Contains(id);

    public bool End(string id)
    {
        if (CannotEnd) return false;

        Running.Remove(id);
        Ended?.Invoke();
        return true;
    }

    public IReadOnlySet<string> RunningFrom(IReadOnlyList<string> folders) => folders.Where(Elsewhere.Contains).ToHashSet();
}

/// <summary>Pages on this PC that answer.</summary>
internal sealed class FakeLocalPages : ILocalPages
{
    public HashSet<string> Answering { get; } = [];

    public List<string> Asked { get; } = [];

    /// <summary>Somebody has the port, and does not answer.</summary>
    public HashSet<string> Silent { get; } = [];

    public bool IsTaken(string address) => Silent.Contains(address) || Answering.Contains(address);

    /// <summary>It answers when this is over.</summary>
    public Task Until { get; set; } = Task.CompletedTask;

    public async Task<bool> AnswersAsync(string address)
    {
        lock (Asked) Asked.Add(address);
        await Until;
        return Answering.Contains(address);
    }
}
