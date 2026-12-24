using Microsoft.ML.OnnxRuntime;

namespace DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;

/// <summary>
/// ONNX Runtime with its telemetry off (#82). <b>A session is made here and nowhere else,</b> and only by an instance, which cannot be had without
/// the telemetry having been switched off: a session made without it would send events to Microsoft (<c>Privacy.md</c> in the package: "ON by default
/// in the official builds").
/// </summary>
/// <remarks>
/// ONNX Runtime does not say whether its telemetry is on, so no test can hold that: only that the variable is set before its environment is made. The rest
/// is held by the shape of this class.
/// </remarks>
internal sealed class TaggerRuntime
{
    internal const string NoTelemetry = "ORT_DISABLE_TELEMETRY";

    private static readonly Lazy<TaggerRuntime> Lazy = new(() => Begin(OrtEnv.Instance));

    private readonly OrtEnv _environment;

    private TaggerRuntime(OrtEnv environment) => _environment = environment;

    public static TaggerRuntime Instance => Lazy.Value;

    public string Version => _environment.GetVersionString();

    /// <summary>
    /// What a session is told beside its number of threads. A thread that waits for the others sleeps instead of turning in circles. That leaves the PC
    /// more, and while other programs work it is faster too: 0.5 to 0.8 s for a picture in place of 0.7 to 2.1 s (measured on a processor with cores of
    /// two speeds).
    /// </summary>
    internal static IReadOnlyDictionary<string, string> Settings { get; } = new Dictionary<string, string>
    {
        ["session.intra_op.allow_spinning"] = "0",
    };

    /// <param name="makeEnvironment"><see cref="OrtEnv.Instance"/>; the first call of ONNX Runtime there is.</param>
    internal static TaggerRuntime Begin(Func<OrtEnv> makeEnvironment)
    {
        // Before the first call: the package's own words are that an event may already be out when the method below can be called. The DLL of
        // 1.32.0 for Windows holds only the part that writes to Windows' event tracing, which does not read this; another version may hold the
        // one that sends by itself.
        Environment.SetEnvironmentVariable(NoTelemetry, "1");
        var environment = makeEnvironment();
        environment.DisableTelemetryEvents();
        return new TaggerRuntime(environment);
    }

    /// <summary>The model on the processor alone, with so many threads. The caller disposes it.</summary>
    public InferenceSession Open(string modelFile, int threads)
    {
        using var options = Options(threads);
        return new InferenceSession(modelFile, options);
    }

    internal static Microsoft.ML.OnnxRuntime.SessionOptions Options(int threads)
    {
        var options = new Microsoft.ML.OnnxRuntime.SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
            IntraOpNumThreads = threads,
        };
        foreach (var (name, value) in Settings) options.AddSessionConfigEntry(name, value);
        return options;
    }
}
