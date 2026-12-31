using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Electron.Services.Installs;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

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
