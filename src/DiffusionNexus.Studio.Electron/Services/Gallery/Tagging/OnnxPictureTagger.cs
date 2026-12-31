using DiffusionNexus.Studio.Core.Gallery;
using Microsoft.ML.OnnxRuntime;

namespace DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;

/// <summary>The tagger on Microsoft's ONNX Runtime, on the processor alone (#82).</summary>
/// <remarks>Whatever it does runs off the caller's thread, one thing at a time, so the model never goes while a picture is being looked at.</remarks>
internal sealed class OnnxPictureTagger : IPictureTagger, IDisposable
{
    // Guards all of it: the model, how many use it, and that one picture is looked at after the other.
    private readonly SemaphoreSlim _turn = new(1, 1);
    private Loaded? _loaded;
    private int _uses;

    /// <summary>How often a model was opened.</summary>
    internal int Opened { get; private set; }

    internal bool IsLoaded => Volatile.Read(ref _loaded) is not null;

    public Task<ITaggerUse> UseAsync(string modelFile, string wordsFile, int threads, CancellationToken ct) => InTurnAsync<ITaggerUse>(() =>
    {
        if (_loaded is null)
        {
            using var words = new StreamReader(wordsFile);
            _loaded = Loaded.From(modelFile, TaggerWords.Read(words), threads);
            Opened++;
        }

        _uses++;
        return new Use(this, _loaded);
    }, ct);

    /// <summary>At the app's end; the runs have given it back by then, or are cut off with the process.</summary>
    public void Dispose()
    {
        if (!_turn.Wait(0)) return;
        _loaded?.Dispose();
        _loaded = null;
        _turn.Release();
    }

    private Task GiveBackAsync() => InTurnAsync(() =>
    {
        if (--_uses > 0) return true;
        _loaded?.Dispose();
        _loaded = null;
        return true;
    }, CancellationToken.None);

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

    private sealed class Use(OnnxPictureTagger tagger, Loaded loaded) : ITaggerUse
    {
        private int _isOver;

        public IReadOnlyList<string> Words => loaded.Words;

        public Task<PictureTags> TagAsync(string path, CancellationToken ct) => AskAsync(() => loaded.Tag(path, ct), ct);

        public Task<Half[]> ScoreAsync(string path, CancellationToken ct) => AskAsync(() => loaded.Score(path, ct), ct);

        public ValueTask DisposeAsync() => Interlocked.Exchange(ref _isOver, 1) == 0 ? new ValueTask(tagger.GiveBackAsync()) : ValueTask.CompletedTask;

        // Asked when it is its turn: by then it may have been given back, and the model with it.
        private Task<T> AskAsync<T>(Func<T> work, CancellationToken ct) => tagger.InTurnAsync(() =>
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _isOver) != 0, this);
            return work();
        }, ct);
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

        public IReadOnlyList<string> Words => _words.General;

        public static Loaded From(string modelFile, TaggerWords words, int threads)
        {
            var session = TaggerRuntime.Instance.Open(modelFile, threads);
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

        public PictureTags Tag(string path, CancellationToken ct) => Ask(path, _words.Choose, ct);

        public Half[] Score(string path, CancellationToken ct) => Ask(path, _words.GeneralScores, ct);

        private T Ask<T>(string path, Func<ReadOnlySpan<float>, T> answer, CancellationToken ct)
        {
            TaggerPicture.Read(path, _size, _numbers);
            ct.ThrowIfCancellationRequested();

            using var picture = OrtValue.CreateTensorValueFromMemory(_numbers, [1, _size, _size, 3]);
            using var answers = _session.Run(_run, [_input], [picture], [_output]);
            return answer(answers[0].GetTensorDataAsSpan<float>());
        }

        public void Dispose()
        {
            _run.Dispose();
            _session.Dispose();
        }
    }
}
