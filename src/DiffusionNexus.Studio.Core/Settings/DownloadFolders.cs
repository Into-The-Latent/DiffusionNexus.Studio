using DiffusionNexus.Studio.Core.Library;

namespace DiffusionNexus.Studio.Core.Settings;

/// <summary>
/// Which folder downloads go to (#42), from the settings alone. A choice that no longer fits (switched off, removed)
/// falls to the first enabled folder by itself, so the page never has to repair the setting. An entry with a blank path
/// (an older file may hold one) is never a download folder, neither chosen nor as the fallback: a download would land
/// relative to the process's working folder.
/// </summary>
public static class DownloadFolders
{
    /// <summary>
    /// The LoRA folder downloads go to: <see cref="StudioSettings.LoraDownloadFolder"/> when it is a listed, enabled
    /// folder (as the list spells it); else the first enabled; else null.
    /// </summary>
    public static string? ForLoras(StudioSettings settings) =>
        ForLorasAt(settings) is var at and >= 0 ? settings.Imported.LoraFolders![at].Path : null;

    /// <summary>The model folder downloads go to: the first enabled one marked IsDefault; else the first enabled; else null.</summary>
    public static string? ForModels(StudioSettings settings) =>
        ForModelsAt(settings) is var at and >= 0 ? settings.Imported.BaseModelFolders![at].Path : null;

    /// <summary>
    /// <see cref="ForLoras"/> as a place in the list; -1 for none. The sections mark the row by it: a list may hold one
    /// folder twice.
    /// </summary>
    public static int ForLorasAt(StudioSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.Imported.LoraFolders is not { } folders) return -1;

        var list = folders.ToList();
        var chosen = settings.LoraDownloadFolder is { } path && !string.IsNullOrWhiteSpace(path)
            ? list.FindIndex(f => Usable(f.Enabled, f.Path) && FolderPaths.Same(f.Path, path))
            : -1;
        return chosen >= 0 ? chosen : list.FindIndex(f => Usable(f.Enabled, f.Path));
    }

    /// <summary><see cref="ForModels"/> as a place in the list; -1 for none.</summary>
    public static int ForModelsAt(StudioSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.Imported.BaseModelFolders is not { } folders) return -1;

        var list = folders.ToList();
        var marked = list.FindIndex(f => Usable(f.Enabled, f.Path) && f.IsDefault);
        return marked >= 0 ? marked : list.FindIndex(f => Usable(f.Enabled, f.Path));
    }

    private static bool Usable(bool enabled, string? path) => enabled && !string.IsNullOrWhiteSpace(path);
}
