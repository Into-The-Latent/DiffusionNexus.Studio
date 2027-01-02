using DiffusionNexus.Installer.SDK.Models.Configuration;
using DiffusionNexus.Installer.SDK.Models.Installation;
using DiffusionNexus.Installer.SDK.Services;
using DiffusionNexus.Studio.Engine.Programs;
using SdkLogLevel = DiffusionNexus.Installer.SDK.Models.Enums.LogLevel;

namespace DiffusionNexus.Studio.Engine.Tests.Support;

/// <summary>The SDK without an installation: it writes the few files that make a folder a program, and the test says where it stops or fails.</summary>
internal sealed class FakeProgramSdk : IProgramSdk
{
    public static readonly Guid Toolkit = new("11111111-0000-0000-0000-000000000001"), Comfy = new("11111111-0000-0000-0000-000000000002"), Classic = new("11111111-0000-0000-0000-000000000003");

    /// <summary>The steps of every program here.</summary>
    public static readonly InstallationStep[] Order =
        [InstallationStep.GitSetup, InstallationStep.NodeJsSetup, InstallationStep.CloneMainRepository, InstallationStep.InstallTorch, InstallationStep.PostInstall];

    public List<ProgramEntry> Entries { get; } =
    [
        Entry(Toolkit, RepositoryType.AIToolkit, "AI-Toolkit", "12.8"), Entry(Comfy, RepositoryType.ComfyUI, "Blank ComfyUI", "13.0"), Entry(Classic, RepositoryType.A1111, "Stable Diffusion web UI", "12.8")
    ];

    public bool HasGit { get; set; } = true;

    public bool HasNode { get; set; } = true;

    public bool NeedsVcRuntime { get; set; }

    public bool HasPython { get; set; } = true;

    public List<(Guid Id, string Folder, bool IsForProcessor)> Installs { get; } = [];

    public List<string> Forgotten { get; } = [];

    /// <summary>What happens at a step, before it is done.</summary>
    public Func<InstallationStep, string, CancellationToken, Task>? At { get; set; }

    public InstallationStep? Fails { get; set; }

    /// <summary>It says that all went well, and the program is not there.</summary>
    public bool WritesNothing { get; set; }

    public List<InstallReportEntry> Rows { get; } = [];

    public static ProgramEntry Entry(Guid id, RepositoryType type, string name, string cuda) =>
        new(new InstallationConfiguration { Id = id, Name = name, Repository = new() { Type = type, RepositoryUrl = "https://x/y" }, Torch = new() { CudaVersion = cuda }, Python = new() { PythonVersion = type == RepositoryType.A1111 ? "3.10" : "3.12" } }, ProgramKind.Of(type)!, "catalog v11 (0123456)");

    public Task<IReadOnlyList<ProgramEntry>> ProgramsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<ProgramEntry>>([.. Entries]);

    public Task<bool> HasPythonAsync(string version, CancellationToken ct) => Task.FromResult(HasPython);

    public async Task<InstallationResult> InstallProgramAsync(
        ProgramEntry entry, string folder, bool isForProcessor, Action<InstallationProgress> step, Action<InstallReportEntry> row, Action<SdkLogLevel, string> line, CancellationToken ct)
    {
        Installs.Add((entry.Configuration.Id, folder, isForProcessor));
        for (var i = 0; i < Order.Length; i++)
        {
            if (ct.IsCancellationRequested) return InstallationResult.Cancelled("cancelled");
            step(new InstallationProgress { CurrentStep = Order[i], StepIndex = i, TotalSteps = Order.Length, Message = "" });
            line(SdkLogLevel.Info, $"at {Order[i]}");
            try
            {
                if (At is not null) await At(Order[i], folder, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return InstallationResult.Cancelled("cancelled");
            }

            if (Fails == Order[i])
            {
                row(new() { PlannedOperation = $"The SDK's {Order[i]}", Category = InstallReportCategory.Step, Outcome = InstallReportOutcome.Failed, Comment = "no connection" });
                return InstallationResult.Failure("no connection");
            }

            if (Order[i] == InstallationStep.CloneMainRepository && !WritesNothing) Write(entry.Kind.Kind, Path.Combine(folder, entry.Kind.Repository));
        }

        foreach (var one in Rows) row(one);
        step(new InstallationProgress { CurrentStep = InstallationStep.PostInstall, StepIndex = Order.Length, TotalSteps = Order.Length, Message = "Installation complete" });
        return InstallationResult.Success("done", report: Rows);
    }

    public Task ForgetSafeDirectoryAsync(string folder, CancellationToken ct)
    {
        Forgotten.Add(folder);
        return Task.CompletedTask;
    }

    private static void Write(Core.Installations.InstallationKind kind, string folder)
    {
        string[] files = kind switch
        {
            Core.Installations.InstallationKind.AiToolkit => ["run.py", @"toolkit\x.py", @"ui\package.json"],
            Core.Installations.InstallationKind.ComfyUi => ["main.py", @"comfy\x.py", "run_nvidia.bat"],
            _ => ["webui.py", @"modules\x.py", "webui-user.bat"]
        };
        foreach (var file in files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, file))!);
            File.WriteAllText(Path.Combine(folder, file), "x");
        }
    }
}
