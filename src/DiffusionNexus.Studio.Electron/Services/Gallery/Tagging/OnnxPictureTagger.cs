using DiffusionNexus.Studio.Core.Gallery;
using Microsoft.ML.OnnxRuntime;

namespace DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;

/// <summary>The tagger on Microsoft's ONNX Runtime, on the processor alone (#82).</summary>
/// <remarks>Whatever it does runs off the caller's thread, one thing at a time, so the model never goes while a picture is being looked at.</remarks>
internal sealed class OnnxPictureTagger : IPictureTagger, IDisposable
{
    private readonly SemaphoreSlim _turn = new(1, 1);
    private Loaded? _loaded;

    /// <summary>
    /// ONNX Runtime's one environment, made with its telemetry off. <b>Everything here gets it from this property:</b> the first session made
    /// without it would send events to Microsoft (<c>Privacy.md</c> in the package: "ON by default in the official builds").
    /// </summary>
    internal static OrtEnv Environment => LazyEnvironment.Value;

    private static readonly Lazy<OrtEnv> LazyEnvironment = new(() =>
    {
        // Before the first call: the package's own words are that an event may already be out when the method below can be called. The DLL of
        // 1.32.0 for Windows holds only the part that writes to Windows' event tracing, which does not read this; another version may hold the
        // one that sends by itself.
        System.Environment.SetEnvironmentVariable("ORT_DISABLE_TELEMETRY", "1");
        var environment = OrtEnv.Instance();
        environment.DisableTelemetryEvents();
        return environment;
    });

    public Task LoadAsync(string modelFile, string wordsFile, int threads, CancellationToken ct) => InTurnAsync(() =>
    {
        _loaded?.Dispose();
        _loaded = null;

        using var words = new StreamReader(wordsFile);
        _loaded = Loaded.From(modelFile, TaggerWords.Read(words), threads);
        return true;
    }, ct);

    public Task<PictureTags> TagAsync(string path, CancellationToken ct) => InTurnAsync(
        () => (_loaded ?? throw new InvalidOperationException("The tagger is not loaded.")).Tag(path, ct), ct);

    public Task UnloadAsync() => InTurnAsync(() =>
    {
        _loaded?.Dispose();
        _loaded = null;
        return true;
    }, CancellationToken.None);

    /// <summary>At the app's end; the run has unloaded it by then, or is cut off with the process.</summary>
    public void Dispose()
    {
        if (!_turn.Wait(0)) return;
        _loaded?.Dispose();
        _loaded = null;
        _turn.Release();
    }

    private async Task<T> InTurnAsync<T>(Func<T> work, CancellationToken ct)
    {
        await _turn.WaitAsync(ct);
        try
        {
            return await Task.Run(work, ct);
        }
        finally
        {
            _turn.Release();
        }
    }

    private sealed class Loaded : IDisposable
    {
        private readonly InferenceSession _session;
        private readonly RunOptions _run = new();
        private readonly TaggerWords _words;
        private readonly string _input;
        private readonly string _output;
        private readonly int _size;
        private readonly float[] _numbers;

        private Loaded(InferenceSession session, TaggerWords words)
        {
            (_session, _words) = (session, words);
            _input = session.InputNames.Count > 0 ? session.InputNames[0] : throw new InvalidDataException("The tagger's model takes nothing in.");
            _output = session.OutputNames.Count > 0 ? session.OutputNames[0] : throw new InvalidDataException("The tagger's model gives nothing out.");

            // Batch, height, width, colours: the side of the square is the one that is neither of the other two.
            var shape = session.InputMetadata[_input].Dimensions;
            _size = shape.Length == 4 && shape[3] == 3 ? shape[1] : 0;
            if (_size <= 0) throw new InvalidDataException("The tagger's model does not take a square picture.");

            // Found out here and not at every single picture.
            var said = session.OutputMetadata[_output].Dimensions;
            if (said.Length > 0 && said[^1] > 0 && said[^1] != words.Count)
                throw new InvalidDataException($"The tagger's model knows {said[^1]} words and its list {words.Count}.");

            _numbers = new float[_size * _size * 3];
        }

        public static Loaded From(string modelFile, TaggerWords words, int threads)
        {
            _ = Environment;
            using var options = new Microsoft.ML.OnnxRuntime.SessionOptions
            {
                GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
                ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
                IntraOpNumThreads = threads,
            };

            // A thread that waits for the others sleeps instead of turning in circles. That leaves the PC more, and while other programs work it
            // is faster too: 0.5 to 0.8 s for a picture in place of 0.7 to 2.1 s (measured on a processor with cores of two speeds, #82).
            options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
            var session = new InferenceSession(modelFile, options);
            try
            {
                return new Loaded(session, words);
            }
            catch
            {
                session.Dispose();
                throw;
            }
        }

        public PictureTags Tag(string path, CancellationToken ct)
        {
            TaggerPicture.Read(path, _size, _numbers);
            ct.ThrowIfCancellationRequested();

            using var picture = OrtValue.CreateTensorValueFromMemory(_numbers, [1, _size, _size, 3]);
            using var answers = _session.Run(_run, [_input], [picture], [_output]);
            return _words.Choose(answers[0].GetTensorDataAsSpan<float>());
        }

        public void Dispose()
        {
            _run.Dispose();
            _session.Dispose();
        }
    }
}
