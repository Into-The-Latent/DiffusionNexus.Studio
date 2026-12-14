using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Datasets;

namespace DiffusionNexus.Studio.Electron.Components.Pages.Datasets;

/// <summary>Choosing the folder the datasets are in: the same on the Datasets page and in Settings.</summary>
internal static class DatasetFolderChoice
{
    /// <returns>Why it could not be saved; null when it was, or when the dialog was cancelled.</returns>
    public static async Task<string?> AskAsync(IDesktopShell desktop, IStudioSettingsStore settings, IDatasetList list)
    {
        if (await desktop.PickFolderAsync("Choose the folder your datasets are in", list.Current.Root) is not { } folder) return null;

        try
        {
            await settings.SaveDatasetFolderAsync(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return $"The folder could not be saved: {ex.Message}";
        }

        await list.RefreshAsync();
        return null;
    }
}
