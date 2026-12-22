namespace DiffusionNexus.Studio.Core.Settings;

/// <summary>
/// The signal "the gallery folder list changed" (#73). A singleton: whoever changes the gallery folder list raises it after
/// the save; the Gallery's list (#74) looks at the folders again.
/// </summary>
public sealed class GalleryFolderChanges
{
    /// <summary>On the thread that raised it.</summary>
    public event Action? Changed;

    public void Raise() => Changed?.Invoke();
}
