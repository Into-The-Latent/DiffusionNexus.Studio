namespace DiffusionNexus.Studio.Core.Settings;

/// <summary>
/// The signal "the LoRA folder list changed" (#42). A singleton: whoever changes the LoRA folder list raises it after the save
/// (the Settings page), and the card list listens, because the folders decide which cards there are.
/// </summary>
public sealed class LoraFolderChanges
{
    /// <summary>On the thread that raised it.</summary>
    public event Action? Changed;

    public void Raise() => Changed?.Invoke();
}
