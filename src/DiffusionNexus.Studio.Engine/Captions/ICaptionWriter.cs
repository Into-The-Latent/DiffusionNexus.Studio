using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Engine.Captions;

/// <summary>
/// Writes captions for the pictures of a dataset with Studio's engine (#117), one run at a time for the whole app. It goes on whatever page is open. Each
/// text is saved at once, and never over one the user wrote meanwhile.
/// </summary>
public interface ICaptionWriter
{
    /// <summary>The run that goes on, or the last one, until <see cref="Dismiss"/> or the next one.</summary>
    CaptionRun? Current { get; }

    /// <summary><see cref="Current"/> is another one. Raised on any thread.</summary>
    event Action? Changed;

    bool IsRunning { get; }

    /// <summary>Whether the card has too little memory free. Null: enough, or nobody knows, or <see cref="WriteAnyway"/> was said.</summary>
    Task<CardIsFull?> TooFullAsync(CancellationToken ct = default);

    /// <summary>The user knows and wants it all the same. Holds until Studio is closed.</summary>
    void WriteAnyway();

    /// <returns>False: one is running already, or there is nothing to write.</returns>
    bool Start(CaptionOrder order);

    /// <summary>Ends the picture that is being written, and keeps every text that is saved.</summary>
    void Stop();

    /// <summary>What the engine would write for a picture. Saves nothing. Throws <see cref="CaptionException"/> when it does not work.</summary>
    Task<string> TryAsync(DatasetMedia media, CaptionWish wish, CancellationToken ct);

    /// <summary>No more tries: the card gets its memory back. Not needed before <see cref="Start"/>.</summary>
    void DoneTrying();

    /// <summary>
    /// Puts back what each caption of the last run was before, unless it was changed since. What could not be written now can be taken back by another call,
    /// until <see cref="Dismiss"/>.
    /// </summary>
    Task<TakenBack> TakeBackAsync(CancellationToken ct = default);

    /// <summary>
    /// What was written in a version's folder since Studio was started, the oldest first, and not taken back: also by runs that are forgotten. The same list as long as nothing changes.
    /// </summary>
    IReadOnlyList<WrittenText> WrittenIn(string folder);

    /// <summary>Puts back what the captions of a version were before "Fix all", however many runs that took, unless they were changed since (#220).</summary>
    Task<TakenBack> TakeFixesBackAsync(string folder, CancellationToken ct = default);

    /// <summary>The user wants nothing written for these any more. What the run has not saved yet stays as it is.</summary>
    void Leave(IEnumerable<string> mediaPaths);

    /// <summary>Forgets a run that has ended.</summary>
    void Dismiss();

    /// <summary>The cursor is in this picture's caption, in any window: until this is disposed nothing is written there.</summary>
    IDisposable Typing(string mediaPath);
}

/// <summary>Makes the copies of pictures the engine looks at. The app has the library that can.</summary>
public interface IEnginePictures
{
    /// <summary>Saves a copy as PNG, the right way up, its longer side <paramref name="longSide"/> pixels at most.</summary>
    /// <returns>
    /// False: it cannot be read as a picture. Throws <see cref="EngineProblemException"/> when the copy cannot be written: that is not the picture's fault.
    /// </returns>
    Task<bool> CopyAsync(DatasetMedia media, string target, int longSide, CancellationToken ct);
}
