using ElectronNET.API.Entities;

namespace DiffusionNexus.Studio.Electron.Services;

/// <summary>
/// The desktop actions the pages ask for: show a file in Explorer, open a web page, pick a database file. The seam
/// tests and non-Electron runs replace. No method throws: a failed action does nothing.
/// </summary>
public interface IDesktopShell
{
    /// <summary>Opens Explorer with the file selected. Does nothing for an empty or relative path.</summary>
    Task ShowItemInFolderAsync(string path);

    /// <summary>Opens the URL in the default browser. Only absolute <c>https://</c> URLs; anything else does nothing.</summary>
    Task OpenExternalAsync(string url);

    /// <summary>The open-file dialog for a database (<c>*.db</c>); null when it was cancelled.</summary>
    Task<string?> PickDatabaseFileAsync();
}

/// <summary>What the shell may hand to Windows. Pure, so it is tested without Electron.</summary>
public static class DesktopShellRules
{
    /// <summary>
    /// Only absolute https URLs. Another scheme (file:, javascript:, ms-settings:, …) would let a stored link start a
    /// program or open a local file.
    /// </summary>
    public static bool IsOpenableUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

    /// <summary>Only full paths: a relative one would resolve against whatever the working folder is.</summary>
    public static bool IsShowablePath(string? path) =>
        !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path);
}

/// <summary>Electron's shell and dialog, through Electron.NET's bridge.</summary>
public sealed class ElectronDesktopShell : IDesktopShell
{
    public async Task ShowItemInFolderAsync(string path)
    {
        if (!DesktopShellRules.IsShowablePath(path))
            return;

        try
        {
            await ElectronNET.API.Electron.Shell.ShowItemInFolderAsync(path);
        }
        catch (Exception)
        {
            // A button that does nothing beats an error in the page. The app has no logging yet.
        }
    }

    public async Task OpenExternalAsync(string url)
    {
        if (!DesktopShellRules.IsOpenableUrl(url))
            return;

        try
        {
            // Electron answers with an error text, empty on success; there is nothing to show it in yet.
            await ElectronNET.API.Electron.Shell.OpenExternalAsync(new Uri(url).AbsoluteUri);
        }
        catch (Exception)
        {
            // As above: no logging yet.
        }
    }

    public async Task<string?> PickDatabaseFileAsync()
    {
        try
        {
            // The main window is created first; the dialog is modal to it.
            var window = ElectronNET.API.Electron.WindowManager.BrowserWindows.FirstOrDefault();
            if (window is null)
                return null;

            var options = new OpenDialogOptions
            {
                Title = "Choose the DiffusionNexus database",
                Properties = [OpenDialogProperty.openFile],
                Filters =
                [
                    new FileFilter { Name = "Database", Extensions = ["db"] },
                    new FileFilter { Name = "All files", Extensions = ["*"] },
                ],
            };

            var paths = await ElectronNET.API.Electron.Dialog.ShowOpenDialogAsync(window, options);
            return paths is { Length: > 0 } && !string.IsNullOrEmpty(paths[0]) ? paths[0] : null;
        }
        catch (Exception)
        {
            // As above: no logging yet. Treated like a cancelled dialog.
            return null;
        }
    }
}

/// <summary>Outside Electron (a browser during development, tests): every action does nothing.</summary>
public sealed class NullDesktopShell : IDesktopShell
{
    public Task ShowItemInFolderAsync(string path) => Task.CompletedTask;

    public Task OpenExternalAsync(string url) => Task.CompletedTask;

    public Task<string?> PickDatabaseFileAsync() => Task.FromResult<string?>(null);
}
