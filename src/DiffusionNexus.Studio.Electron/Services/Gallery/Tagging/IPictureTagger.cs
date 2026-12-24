using DiffusionNexus.Studio.Core.Gallery;

namespace DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;

/// <summary>
/// Looks at one picture after the other and says what is in it (#82). The one door to ONNX Runtime: the run and
/// its tests know only this.
/// </summary>
public interface IPictureTagger
{
    /// <summary>
    /// Loads the model, which takes seconds and about a gigabyte of memory. Throws when it cannot be loaded; then nothing is.
    /// </summary>
    /// <param name="modelFile">The model.</param>
    /// <param name="wordsFile">Its list of words.</param>
    /// <param name="threads">How many threads it may use.</param>
    Task LoadAsync(string modelFile, string wordsFile, int threads, CancellationToken ct);

    /// <summary>
    /// What is in the picture. Throws for a file that cannot be read or is no picture; the next one can be asked for all the same. One call at a time.
    /// </summary>
    Task<PictureTags> TagAsync(string path, CancellationToken ct);

    /// <summary>Gives the model's memory back. Waits for a picture that is being looked at. Nothing when none is loaded.</summary>
    Task UnloadAsync();
}
