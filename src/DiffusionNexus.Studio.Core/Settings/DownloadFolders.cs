using DiffusionNexus.Studio.Core.Library;

namespace DiffusionNexus.Studio.Core.Settings;

/// <summary>
/// Which folder downloads go to (#42), from the settings alone. A choice that no longer fits (switched off, removed)
/// falls to the first enabled folder by itself, so the page never has to repair the setting.
/// </summary>
public static class DownloadFolders
{
    /// <summary>
    /// The LoRA folder downloads go to: <see cref="StudioSettings.LoraDownloadFolder"/> when it is a listed, enabled
    /// folder (as the list spells it); else the first enabled; else null.
    /// </summary>
    public static string? ForLoras(StudioSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var folders = settings.Imported.LoraFolders;
        if (folders is null) return null;

        var chosen = settings.LoraDownloadFolder is { } path
            ? folders.FirstOrDefault(folder => folder.Enabled && FolderPaths.Same(folder.Path, path))
            : null;
        return (chosen ?? folders.FirstOrDefault(folder => folder.Enabled))?.Path;
    }

    /// <summary>The model folder downloads go to: the first enabled one marked IsDefault; else the first enabled; else null.</summary>
    public static string? ForModels(StudioSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var folders = settings.Imported.BaseModelFolders;
        if (folders is null) return null;

        return (folders.FirstOrDefault(folder => folder.Enabled && folder.IsDefault)
            ?? folders.FirstOrDefault(folder => folder.Enabled))?.Path;
    }
}
