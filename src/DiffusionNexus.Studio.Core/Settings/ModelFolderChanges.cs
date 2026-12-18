namespace DiffusionNexus.Studio.Core.Settings;

/// <summary>
/// The signal "the model folder list changed" (#42, review round 2), the model folders' <see cref="LoraFolderChanges"/>. A
/// singleton: the model folder section raises it after every change of the list, also after the page was left, so a section
/// opened again meanwhile reads the file again.
/// </summary>
public sealed class ModelFolderChanges
{
    /// <summary>On the thread that raised it.</summary>
    public event Action? Changed;

    public void Raise() => Changed?.Invoke();
}
