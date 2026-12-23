using ElectronNET.API;

namespace DiffusionNexus.Studio.Electron.Services.Viewer;

/// <summary>Copies text, e.g. a prompt from the viewer's generation panel, and files (#79). No JavaScript involved.</summary>
public interface IClipboard
{
    Task SetTextAsync(string text);

    /// <summary>Copies the files themselves, as Explorer does: pasting them in Explorer copies them there.</summary>
    /// <param name="paths">Full paths, in the order they are to have.</param>
    /// <returns>False: they could not be copied. Never throws for that.</returns>
    Task<bool> SetFilesAsync(IReadOnlyList<string> paths);
}

/// <summary>Electron's own clipboard, through Electron.NET's bridge.</summary>
public sealed class ElectronClipboard : IClipboard
{
    public Task SetTextAsync(string text)
    {
        ElectronNET.API.Electron.Clipboard.WriteText(text);
        return Task.CompletedTask;
    }

    // Electron has no call for files.
    public Task<bool> SetFilesAsync(IReadOnlyList<string> paths) =>
        OperatingSystem.IsWindows() ? WindowsFileClipboard.SetAsync(paths) : Task.FromResult(false);
}

/// <summary>Outside Electron (a browser during development, tests): copying does nothing, and says so of files.</summary>
public sealed class NullClipboard : IClipboard
{
    public Task SetTextAsync(string text) => Task.CompletedTask;

    public Task<bool> SetFilesAsync(IReadOnlyList<string> paths) => Task.FromResult(false);
}
