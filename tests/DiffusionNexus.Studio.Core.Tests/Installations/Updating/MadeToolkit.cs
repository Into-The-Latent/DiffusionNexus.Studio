using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Core.Installations.Updating;

namespace DiffusionNexus.Studio.Core.Tests.Installations.Updating;

/// <summary>A made-up AI-Toolkit for one test.</summary>
public abstract class MadeToolkit : IDisposable
{
    private static readonly Lazy<MadeRepository> Made = new(Make);
    private protected readonly MadeRepository _git = new(Made.Value);
    private protected readonly StandInTools _tools = new();

    private static MadeRepository Make()
    {
        var git = new MadeRepository();
        MadeRepository.Write(git.There, "toolkit/x", "");
        MadeRepository.Write(git.There, ".gitignore", "venv/\n.venv/\n.uv/\n");
        MadeRepository.Write(git.There, "requirements.txt", "torch\n");
        git.Publish("run.py", "one");
        git.Install();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => git.Dispose();
        return git;
    }

    public void Dispose() => _git.Dispose();

    private protected Task<UpdateFinding?> Look(bool isFetched = false) => ToolkitUpdate.LookAsync(_git.Here, _tools, isFetched, CancellationToken.None);

    private protected Task<string> Update(string? folder = null) => ToolkitUpdate.UpdateAsync(folder ?? _git.Here, _tools, CancellationToken.None);

    private protected string Environment(string name = "venv", bool hasUv = false)
    {
        MadeRepository.Write(_git.Here, $@"{name}\Scripts\python.exe", "");
        if (hasUv) MadeRepository.Write(_git.Here, $@"{name}\Scripts\uv.exe", "");
        return Path.Combine(_git.Here, name);
    }

    private protected FileStream Hold(string file) => File.Open(Path.Combine(_git.Here, file), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

    private protected void PublishSome()
    {
        MadeRepository.Write(_git.There, "a.py", "new");
        MadeRepository.Write(_git.There, "toolkit/x", "two");
        MadeRepository.Write(_git.There, "zz.py", "new");
        _git.Publish("run.py", "two");
    }

    private protected Installation Installed => new("1", "x", _git.Here, InstallationKind.AiToolkit, null, false);
}
