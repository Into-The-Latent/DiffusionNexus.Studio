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
    private readonly Func<bool> _hasWindow;
    private readonly Func<IReadOnlyList<string>, Task<bool>> _setFiles;

    public ElectronClipboard()
        : this(HasWindow, SetOnWindowsAsync)
    {
    }

    /// <param name="hasWindow">Whether Studio has a window on the screen.</param>
    /// <param name="setFiles">Puts files on the clipboard. Tests replace it: the real one is the user's.</param>
    internal ElectronClipboard(Func<bool> hasWindow, Func<IReadOnlyList<string>, Task<bool>> setFiles) =>
        (_hasWindow, _setFiles) = (hasWindow, setFiles);

    public Task SetTextAsync(string text)
    {
        ElectronNET.API.Electron.Clipboard.WriteText(text);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Electron has no call for files, so this one goes to Windows itself, and works without Electron too. <b>Therefore it asks for a window
    /// first:</b> <see cref="ElectronDetection"/> only says that the app was built for Electron. Started without it, for a check in a
    /// headless browser, every other call to Electron ends nowhere, and this one wrote over the clipboard of whoever sat at the PC (#79).
    /// </summary>
    public Task<bool> SetFilesAsync(IReadOnlyList<string> paths) => _hasWindow() ? _setFiles(paths) : Task.FromResult(false);

    private static bool HasWindow()
    {
        try
        {
            return ElectronNET.API.Electron.WindowManager.BrowserWindows.Count > 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static Task<bool> SetOnWindowsAsync(IReadOnlyList<string> paths) =>
        OperatingSystem.IsWindows() ? WindowsFileClipboard.SetAsync(paths) : Task.FromResult(false);
}

/// <summary>Outside Electron (a browser during development, tests): copying does nothing, and says so of files.</summary>
public sealed class NullClipboard : IClipboard
{
    public Task SetTextAsync(string text) => Task.CompletedTask;

    public Task<bool> SetFilesAsync(IReadOnlyList<string> paths) => Task.FromResult(false);
}
