using DiffusionNexus.Studio.Core.Gallery;

namespace DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;

/// <summary>
/// Looks at pictures and says what is in them (#82). The one door to ONNX Runtime: the runs and their tests know only this. The Gallery and the check of a
/// dataset (#141) may use it at the same time: there is one loaded model for all of them.
/// </summary>
public interface IPictureTagger
{
    /// <summary>
    /// Loads the model for the first who asks, which takes seconds and about a gigabyte of memory; whoever asks meanwhile gets the same. Throws when it cannot be
    /// loaded; then nothing is.
    /// </summary>
    /// <param name="modelFile">The model.</param>
    /// <param name="wordsFile">Its list of words.</param>
    /// <param name="threads">How many threads it may use, if it has to be loaded.</param>
    /// <returns>To be disposed when the work is done: the last one gives the memory back.</returns>
    Task<ITaggerUse> UseAsync(string modelFile, string wordsFile, int threads, CancellationToken ct);
}

/// <summary>The loaded tagger, for as long as somebody works with it. Pictures of two who do are looked at in turn.</summary>
public interface ITaggerUse : IAsyncDisposable
{
    /// <summary>The words <see cref="ScoreAsync"/> answers for; the same instance for as long as the model is loaded.</summary>
    IReadOnlyList<string> Words { get; }

    /// <summary>
    /// What is in the picture. Throws for a file that cannot be read or is no picture; the next one can be asked for all the same.
    /// </summary>
    Task<PictureTags> TagAsync(string path, CancellationToken ct);

    /// <summary>How sure the tagger is of each of its general words, from 0 to 1. Throws as <see cref="TagAsync"/> does.</summary>
    Task<Half[]> ScoreAsync(string path, CancellationToken ct);
}
