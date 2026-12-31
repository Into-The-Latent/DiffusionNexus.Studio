using DiffusionNexus.Installer.SDK.Models.Installation;
using DiffusionNexus.Installer.SDK.Services;
using DiffusionNexus.Studio.Downloads;
using DiffusionNexus.Studio.Engine.Catalog;
using DiffusionNexus.Studio.Engine.Installing;
using DiffusionNexus.Studio.Engine.Machine;
using DiffusionNexus.Studio.Engine.Running;
using SdkLogLevel = DiffusionNexus.Installer.SDK.Models.Enums.LogLevel;

namespace DiffusionNexus.Studio.Engine.Tests.Support;

/// <summary>The SDK's installation without one: it makes the folders the real one makes, and the test says where it stops or fails.</summary>
internal sealed class FakeSdk : IEngineSdk
{
    /// <summary>The SDK's own order for a ComfyUI (ComfyUIInstallationFlow, 2.8.1).</summary>
    public static readonly InstallationStep[] Order =
    [
        InstallationStep.GitSetup, InstallationStep.PythonCheck, InstallationStep.CloneMainRepository, InstallationStep.CreateVirtualEnvironment,
        InstallationStep.VcRuntimeSetup, InstallationStep.InstallTorch, InstallationStep.InstallTriton, InstallationStep.InstallSageAttention,
        InstallationStep.InstallRequirements, InstallationStep.InstallLlamaCpp, InstallationStep.CloneAdditionalRepositories, InstallationStep.PostInstall
    ];

    public EngineEntry? Entry { get; set; } = new(
        new() { Id = EngineSdk.EntryId, Name = "Studio Engine: Captions", GitRepositories = [new() { Url = "https://github.com/KLL535/ComfyUI_Simple_Qwen3-VL-gguf" }] }, "https://x/llama.whl", "cu130", 11, "0123456789abcdef", []);

    public bool HasGit { get; set; } = true;

    public bool NeedsVcRuntime { get; set; }

    public List<string> Installs { get; } = [];

    public List<string> Forgotten { get; } = [];

    /// <summary>What happens at a step, before it is done.</summary>
    public Func<InstallationStep, string, CancellationToken, Task>? At { get; set; }

    /// <summary>The step that fails, and what the SDK says of it.</summary>
    public (InstallationStep Step, string Message)? Fails { get; set; }

    public List<InstallReportEntry> Rows { get; } = [];

    /// <summary>What a program prints at every step, beside the step's name.</summary>
    public string? Line { get; set; }

    /// <summary>What was in the folder when an installation began.</summary>
    public List<string[]> FoundAtStart { get; } = [];

    public Task<EngineEntry?> EntryAsync(CancellationToken ct) => Task.FromResult(Entry);

    public async Task<InstallationResult> InstallAsync(
        EngineEntry entry, string root, Action<InstallationProgress> step, Action<InstallReportEntry> row, Action<SdkLogLevel, string> line, CancellationToken ct)
    {
        Installs.Add(root);
        FoundAtStart.Add([.. Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(root, f)).Where(f => f != EngineNote.FileName)]);
        for (var i = 0; i < Order.Length; i++)
        {
            if (ct.IsCancellationRequested) return InstallationResult.Cancelled("Installation cancelled.");
            step(new InstallationProgress { CurrentStep = Order[i], StepIndex = i, TotalSteps = Order.Length, Message = "" });
            line(SdkLogLevel.Info, $"at {Order[i]}");
            if (Line is not null) line(SdkLogLevel.Info, Line);
            try
            {
                if (At is not null) await At(Order[i], root, ct);
            }
            catch (OperationCanceledException)
            {
                return InstallationResult.Cancelled("Installation cancelled.");
            }

            if (Fails is { } fails && fails.Step == Order[i])
            {
                row(new() { PlannedOperation = $"The SDK's {Order[i]}", Category = InstallReportCategory.Step, Outcome = InstallReportOutcome.Failed, Comment = fails.Message });
                return InstallationResult.Failure($"Installation failed at step {Order[i]}: {fails.Message}");
            }
            if (Order[i] == InstallationStep.CloneMainRepository)
            {
                Write(root, @"ComfyUI\main.py");
                Write(root, @"ComfyUI\.git\objects\ab\pack", readOnly: true);
                Write(root, @"ComfyUI\comfyui_version.py", "# generated\n__version__ = \"0.42.0\"\n");
                Write(root, @"ComfyUI\models\loras\put_loras_here", "");
                Write(root, @"ComfyUI\custom_nodes\websocket_image_save.py");
            }

            if (Order[i] == InstallationStep.CreateVirtualEnvironment) Write(root, @"ComfyUI\venv\Scripts\python.exe");
            if (Order[i] == InstallationStep.InstallLlamaCpp) Write(root, @"ComfyUI\models\wheels\llama_cpp_python-0.4.10-cp312-win_amd64.whl");
            if (Order[i] == InstallationStep.CloneAdditionalRepositories) Write(root, @"ComfyUI\custom_nodes\ComfyUI_Simple_Qwen3-VL-gguf\__init__.py");
        }

        foreach (var one in Rows) row(one);
        step(new InstallationProgress { CurrentStep = InstallationStep.PostInstall, StepIndex = Order.Length, TotalSteps = Order.Length, Message = "Installation complete" });
        return InstallationResult.Success("Installation completed successfully.", report: Rows);
    }

    /// <summary>What happens in the middle of a removal.</summary>
    public Action? WhileForgetting { get; set; }

    public Task ForgetSafeDirectoryAsync(string comfyFolder, CancellationToken ct)
    {
        Forgotten.Add(comfyFolder);
        WhileForgetting?.Invoke();
        return Task.CompletedTask;
    }

    private static void Write(string root, string path, string text = "x", bool readOnly = false)
    {
        var full = Path.Combine(root, path);
        if (File.Exists(full)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
        if (readOnly) File.SetAttributes(full, FileAttributes.ReadOnly);
    }
}

/// <summary>An engine that is on when it is needed. The test says whether it can.</summary>
internal sealed class FakeEngineProcess : IEngineProcess
{
    public FakeComfy Comfy { get; } = new() { IsReady = true };

    public EnginePower Power { get; private set; }

    public string? Problem { get; private set; }

    public int? ProcessId => Power == EnginePower.On ? 4711 : null;

    public string? LastLines { get; set; } = "the last line";

    public bool HasWork => Works > 0;

    public int Works { get; private set; }

    public EngineStart? Start { get; private set; }

    public int Starts { get; private set; }

    public List<StopReason> Stops { get; } = [];

    public StopReason? StoppedFor { get; private set; }

    /// <summary>Why it does not start.</summary>
    public string? Fails { get; set; }

    /// <summary>A start waits for it.</summary>
    public TaskCompletionSource? Gate { get; set; }

    public event Action? Changed;

    public IComfyClient? Running => Power == EnginePower.On ? Comfy : null;

    public void Use(EngineStart? start) => Start = start;

    public async Task<IComfyClient> NeedAsync(CancellationToken ct)
    {
        if (Power == EnginePower.On) return Comfy;
        if (Start is null) throw new EngineProblemException(EngineProcess.NotInstalled);
        Starts++;
        StoppedFor = null;
        Set(EnginePower.Starting, null);
        if (Gate is { } gate) await gate.Task.WaitAsync(ct);
        if (Fails is { } why)
        {
            Set(EnginePower.Off, why);
            throw new EngineProblemException(why, LastLines) { IsInLog = true };
        }

        Set(EnginePower.On, null);
        return Comfy;
    }

    public IDisposable Work()
    {
        Works++;
        return new Item(this);
    }

    public Task StopAsync(StopReason reason)
    {
        if (Power == EnginePower.Off) return Task.CompletedTask;
        Stops.Add(reason);
        StoppedFor = reason;
        Set(EnginePower.Off, null);
        return Task.CompletedTask;
    }

    /// <summary>It ends by itself.</summary>
    public void Die() => Set(EnginePower.Off, null);

    private void Set(EnginePower power, string? problem)
    {
        (Power, Problem) = (power, problem);
        Changed?.Invoke();
    }

    private sealed class Item(FakeEngineProcess engine) : IDisposable
    {
        private bool _isOver;

        public void Dispose()
        {
            if (_isOver) return;
            _isOver = true;
            if (--engine.Works == 0) engine.Changed?.Invoke();
        }
    }
}

internal sealed class FakeCards : IGraphicsCards
{
    public static readonly GraphicsCard Rtx5090 = new(0, "NVIDIA GeForce RTX 5090", 32L << 30, "617.14", new Version(12, 0));

    public CardAnswer Answer { get; set; } = new([Rtx5090], [], false);

    public int Looks { get; private set; }

    /// <summary>The driver takes its time: an answer waits for it.</summary>
    public TaskCompletionSource? Gate { get; set; }

    public async Task<CardAnswer> LookAsync(CancellationToken ct)
    {
        Looks++;
        if (Gate is { } gate) await gate.Task.WaitAsync(ct);
        return Answer;
    }
}

/// <summary>The caption model without a download: the test says whether it is there and how fetching it goes.</summary>
internal sealed class FakeModel : ICaptionModel
{
    public const long Size = 9L << 30;

    /// <summary>What Hugging Face says of the model's size.</summary>
    public long Bytes { get; set; } = Size;

    /// <summary>Where it is already; null: it has to be fetched.</summary>
    public ModelFiles? There { get; set; }

    public string? Problem { get; set; }

    public int Fetches { get; private set; }

    /// <summary>What is fetched.</summary>
    public (byte[] Model, byte[] Projector) Content { get; set; } = ("model"u8.ToArray(), "projector"u8.ToArray());

    /// <summary>What the list of downloads says has arrived in the engine's folder.</summary>
    public List<string> Arrived { get; } = [];

    /// <summary>What happens while it is fetched.</summary>
    public Func<Action<long, long>, CancellationToken, Task>? While { get; set; }

    /// <summary>What became of the downloads into an engine's folder, in order, and whether the folder was still there then.</summary>
    public List<(string What, string Folder, bool WasThere)> Downloads { get; } = [];

    /// <summary>The download queue cannot do it.</summary>
    public Exception? PauseFails { get; set; }

    public Exception? ForgetFails { get; set; }

    public Task<IReadOnlyList<string>> ArrivedAsync(string engineFolder, CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>([.. Arrived]);

    public Task PauseAsync(string engineFolder, CancellationToken ct) => Did("paused", engineFolder, PauseFails);

    /// <summary>The queue takes its time to forget.</summary>
    public TaskCompletionSource? Forgetting { get; set; }

    public async Task ForgetAsync(string engineFolder, CancellationToken ct)
    {
        if (ForgetFails is null) Arrived.Clear();
        await Did("forgotten", engineFolder, ForgetFails);
        if (Forgetting is { } slow) await slow.Task;
    }

    private Task Did(string what, string engineFolder, Exception? fails)
    {
        Downloads.Add((what, engineFolder, Directory.Exists(engineFolder)));
        return fails is null ? Task.CompletedTask : Task.FromException(fails);
    }

    public Task<ModelAnswer> LookAsync(EngineEntry entry, long cardBytes, string engineFolder, CancellationToken ct)
    {
        var llm = Path.Combine(engineFolder, "ComfyUI", "models", "LLM");
        if (There is null && File.Exists(Path.Combine(llm, "model.gguf"))) There = new ModelFiles(Path.Combine(llm, "model.gguf"), Path.Combine(llm, "mmproj.gguf"));
        return Task.FromResult(There is { } there
            ? new ModelAnswer(there.Model, there.Projector, null, null, Size, "Qwen3-VL-8B.Q8_0", null)
            : new ModelAnswer(null, null, Problem is null ? Request("model.gguf", llm, Bytes) : null, Problem is null ? Request("mmproj.gguf", llm, 0) : null, Bytes, "Qwen3-VL-8B.Q8_0", Problem));
    }

    public async Task<ModelFiles> FetchAsync(ModelAnswer answer, Action<long, long> progress, CancellationToken ct)
    {
        if (answer.There is { } there) return there;
        Fetches++;
        if (While is not null) await While(progress, ct);
        ct.ThrowIfCancellationRequested();
        var folder = answer.ToFetch[0].TargetDirectory;
        Directory.CreateDirectory(folder);
        var files = new ModelFiles(Path.Combine(folder, "model.gguf"), Path.Combine(folder, "mmproj.gguf"));
        File.WriteAllBytes(files.Model, Content.Model);
        File.WriteAllBytes(files.Projector, Content.Projector);
        Arrived.AddRange([files.Model, files.Projector]);
        return files;
    }

    private static DownloadRequest Request(string file, string folder, long bytes) => new()
    {
        Key = file, Title = file, Detail = "", Kind = DownloadKind.StudioTool, Url = $"https://huggingface.co/{file}", FileName = file, TargetDirectory = folder,
        SizeBytes = bytes, AskedBy = "Engine",
    };
}

/// <summary>Free space by the drive's letter; every other drive cannot be asked.</summary>
internal sealed class FakeSpace : IFreeSpace
{
    public Func<string, long?> Answer { get; set; } = _ => 105L << 30;

    public long? FreeBytes(string folder) => Answer(folder);
}
