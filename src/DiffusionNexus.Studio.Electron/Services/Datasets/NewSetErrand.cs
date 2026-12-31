using DiffusionNexus.Studio.Engine.Captions;

namespace DiffusionNexus.Studio.Electron.Services.Datasets;

/// <summary>What is still to be done with a dataset that was just made of dropped pictures (#157).</summary>
/// <param name="Said">What was added, for the notice.</param>
/// <param name="Problem">What could not be added, as a sentence.</param>
/// <param name="Wish">Write a caption for every picture without one, like this; null: do not.</param>
/// <param name="ThenCheck">And check the set after that, or at once when nothing is to be written.</param>
public sealed record NewSetTask(string Said, string? Problem, CaptionWish? Wish, bool ThenCheck)
{
    /// <summary>The page was left while this run of captions went on: the check is still to come, after it.</summary>
    public int? AfterRun { get; init; }
}

/// <summary>
/// Hands that from the Datasets page to the page of the new dataset. Not in the address: a reload would write the captions again. One per window.
/// </summary>
public sealed class NewSetErrand
{
    private readonly Dictionary<string, NewSetTask> _tasks = new(StringComparer.OrdinalIgnoreCase);

    public void Leave(string versionFolder, NewSetTask task)
    {
        ArgumentNullException.ThrowIfNull(task);
        _tasks[Path.TrimEndingDirectorySeparator(versionFolder)] = task;
        Left?.Invoke(versionFolder);
    }

    /// <summary>For this version's folder: its page may be open already.</summary>
    public event Action<string>? Left;

    /// <summary>What is to be done with this version. Only once; null: nothing.</summary>
    public NewSetTask? Take(string versionFolder) => _tasks.Remove(Path.TrimEndingDirectorySeparator(versionFolder), out var task) ? task : null;
}
