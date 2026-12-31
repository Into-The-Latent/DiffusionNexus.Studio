using DiffusionNexus.Studio.Core.Logging;
using ElectronNET.API.Entities;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Electron.Services;

/// <summary>
/// The desktop actions the pages ask for: show a file or folder in Explorer, open a web page, the
/// file and folder dialogs. The seam
/// tests and non-Electron runs replace. No method throws: a failed action does nothing.
/// </summary>
public interface IDesktopShell
{
    /// <summary>Whether the file and folder dialogs can open at all: not in a browser during development, and not without a window.</summary>
    bool HasDialogs => true;

    /// <summary>Opens Explorer with the file selected. Does nothing for an empty or relative path.</summary>
    Task ShowItemInFolderAsync(string path);

    /// <summary>Opens the URL in the default browser. Only absolute <c>https://</c> URLs; anything else does nothing.</summary>
    Task OpenExternalAsync(string url);

    /// <summary>Opens the page of a program that runs on this PC in the default browser (#166). Any other address does nothing.</summary>
    Task OpenLocalPageAsync(string address);

    /// <summary>The open-file dialog for a database (<c>*.db</c>); null when it was cancelled.</summary>
    Task<string?> PickDatabaseFileAsync();

    /// <summary>Opens a folder in Explorer. Does nothing for an empty or relative path.</summary>
    Task OpenFolderAsync(string path);

    /// <summary>Opens a text file with the program Windows uses for <c>.txt</c>. Any other kind of file does nothing: it could be a program.</summary>
    /// <returns>False: it was not opened.</returns>
    Task<bool> OpenTextFileAsync(string path);

    /// <summary>The choose-folder dialog; null when it was cancelled.</summary>
    /// <param name="start">The folder it opens in; null leaves that to Windows.</param>
    Task<string?> PickFolderAsync(string title, string? start = null);

    /// <summary>The open-file dialog for one or more files; empty when it was cancelled.</summary>
    /// <param name="filterName">What the files are called in the dialog ("Pictures and videos").</param>
    /// <param name="extensions">Without the dot ("png").</param>
    Task<IReadOnlyList<string>> PickFilesAsync(string title, string filterName, IReadOnlyList<string> extensions);

    /// <summary>The save dialog with a proposed file name; null when it was cancelled.</summary>
    /// <param name="extension">Without the dot ("zip").</param>
    Task<string?> PickSaveFileAsync(string title, string fileName, string extension);

    /// <summary>Brings the main window to the front: it asks something the user started in the viewer's window.</summary>
    Task FocusMainWindowAsync();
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

    /// <summary>Only a web page of this PC, by one of its own names, without a user part.</summary>
    public static bool IsLocalPage(string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && uri.Host is "localhost" or "127.0.0.1" or "[::1]" && uri.UserInfo.Length == 0;

    /// <summary>Only full paths: a relative one would resolve against whatever the working folder is.</summary>
    public static bool IsShowablePath(string? path) =>
        !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path);

    /// <summary>Only a full path to a <c>.txt</c>.</summary>
    public static bool IsOpenableText(string? path) =>
        IsShowablePath(path) && Path.GetExtension(path)!.Equals(".txt", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Electron's shell and dialog, through Electron.NET's bridge. An action that fails does nothing on the screen, and is in the log.</summary>
public sealed class ElectronDesktopShell : IDesktopShell
{
    private readonly Func<string, Task<string>> _openPath;
    private readonly TimeSpan _openLimit;
    private readonly ILogger _log;

    // One at a time, folders and files alike: Electron.NET's answer does not say what it is for, and only the newest question gets one. Two at
    // once, and the first would wait for ever (review of #25).
    private readonly SemaphoreSlim _opening = new(1, 1);

    public ElectronDesktopShell(ILogger<ElectronDesktopShell>? logger = null)
        : this(path => ElectronNET.API.Electron.Shell.OpenPathAsync(path), TimeSpan.FromSeconds(30), logger)
    {
    }

    /// <param name="openLimit">After this an answer that never came holds up nobody any more.</param>
    internal ElectronDesktopShell(Func<string, Task<string>> openPath, TimeSpan openLimit, ILogger<ElectronDesktopShell>? logger = null) =>
        (_openPath, _openLimit, _log) = (openPath, openLimit, logger ?? NullLogger<ElectronDesktopShell>.Instance);

    public bool HasDialogs => ElectronDetection.HasWindow;

    public async Task ShowItemInFolderAsync(string path)
    {
        if (!DesktopShellRules.IsShowablePath(path))
            return;

        try
        {
            await ElectronNET.API.Electron.Shell.ShowItemInFolderAsync(path);
        }
        catch (Exception ex)
        {
            // A button that does nothing beats an error in the page.
            _log.Warning("Explorer could not show a file.", path, ex);
        }
    }

    public Task OpenExternalAsync(string url) => DesktopShellRules.IsOpenableUrl(url) ? OpenPageAsync(url) : Task.CompletedTask;

    public Task OpenLocalPageAsync(string address) => DesktopShellRules.IsLocalPage(address) ? OpenPageAsync(address) : Task.CompletedTask;

    private async Task OpenPageAsync(string url)
    {
        try
        {
            // Electron answers with an error text, empty on success.
            LogRefusal("A web page could not be opened.", url, await ElectronNET.API.Electron.Shell.OpenExternalAsync(new Uri(url).AbsoluteUri));
        }
        catch (Exception ex)
        {
            _log.Warning("A web page could not be opened.", url, ex);
        }
    }

    public async Task<string?> PickDatabaseFileAsync()
    {
        var paths = await OpenAsync(new OpenDialogOptions
        {
            Title = "Choose the DiffusionNexus database",
            Properties = [OpenDialogProperty.openFile],
            Filters =
            [
                new FileFilter { Name = "Database", Extensions = ["db"] },
                new FileFilter { Name = "All files", Extensions = ["*"] },
            ],
        });
        return paths.Count > 0 ? paths[0] : null;
    }

    public async Task OpenFolderAsync(string path)
    {
        if (!DesktopShellRules.IsShowablePath(path))
            return;

        try
        {
            LogRefusal("A folder could not be opened.", path, await OpenPathAsync(path));
        }
        catch (Exception ex)
        {
            _log.Warning("A folder could not be opened.", path, ex);
        }
    }

    public async Task<bool> OpenTextFileAsync(string path)
    {
        if (!DesktopShellRules.IsOpenableText(path))
            return false;

        const string failed = "A text file could not be opened.";
        try
        {
            var answer = await OpenPathAsync(path);
            LogRefusal(failed, path, answer);
            return string.IsNullOrEmpty(answer);
        }
        catch (Exception ex)
        {
            _log.Warning(failed, path, ex);
            return false;
        }
    }

    private async Task<string> OpenPathAsync(string path)
    {
        await _opening.WaitAsync();
        try
        {
            return await _openPath(path).WaitAsync(_openLimit);
        }
        finally
        {
            _opening.Release();
        }
    }

    // Electron's answer: an error text, or nothing.
    private void LogRefusal(string message, string what, string? answer)
    {
        if (!string.IsNullOrEmpty(answer)) _log.Warning(message, $"{what}\n{answer}");
    }

    public async Task<string?> PickFolderAsync(string title, string? start = null)
    {
        var options = new OpenDialogOptions { Title = title, Properties = [OpenDialogProperty.openDirectory] };
        if (DesktopShellRules.IsShowablePath(start))
            options.DefaultPath = start;

        var paths = await OpenAsync(options);
        return paths.Count > 0 ? paths[0] : null;
    }

    public Task<IReadOnlyList<string>> PickFilesAsync(string title, string filterName, IReadOnlyList<string> extensions) =>
        OpenAsync(new OpenDialogOptions
        {
            Title = title,
            Properties = [OpenDialogProperty.openFile, OpenDialogProperty.multiSelections],
            Filters = [new FileFilter { Name = filterName, Extensions = [.. extensions] }],
        });

    public async Task<string?> PickSaveFileAsync(string title, string fileName, string extension)
    {
        try
        {
            if (MainWindow() is not { } window)
                return null;

            var path = await ElectronNET.API.Electron.Dialog.ShowSaveDialogAsync(window, new ElectronNET.API.SaveDialogOptions
            {
                Title = title,
                DefaultPath = fileName,
                Filters = [new FileFilter { Name = extension.ToUpperInvariant(), Extensions = [extension] }],
            });
            return string.IsNullOrEmpty(path) ? null : path;
        }
        catch (Exception ex)
        {
            // Treated like a cancelled dialog.
            _log.Warning("The save dialog could not be opened.", exception: ex);
            return null;
        }
    }

    public Task FocusMainWindowAsync()
    {
        try
        {
            MainWindow()?.Focus();
        }
        catch (Exception ex)
        {
            _log.Warning("Studio's window could not be brought to the front.", exception: ex);
        }

        return Task.CompletedTask;
    }

    // The main window is created first; the dialogs are modal to it.
    private static ElectronNET.API.BrowserWindow? MainWindow() =>
        ElectronNET.API.Electron.WindowManager.BrowserWindows.FirstOrDefault();

    private async Task<IReadOnlyList<string>> OpenAsync(OpenDialogOptions options)
    {
        try
        {
            if (MainWindow() is not { } window)
                return [];

            var paths = await ElectronNET.API.Electron.Dialog.ShowOpenDialogAsync(window, options);
            return [.. (paths ?? []).Where(p => !string.IsNullOrEmpty(p))];
        }
        catch (Exception ex)
        {
            // Treated like a cancelled dialog.
            _log.Warning("The dialog for a file or a folder could not be opened.", exception: ex);
            return [];
        }
    }
}

/// <summary>Outside Electron (a browser during development, tests): every action does nothing.</summary>
public sealed class NullDesktopShell : IDesktopShell
{
    public bool HasDialogs => false;

    public Task ShowItemInFolderAsync(string path) => Task.CompletedTask;

    public Task OpenExternalAsync(string url) => Task.CompletedTask;

    public Task OpenLocalPageAsync(string address) => Task.CompletedTask;

    public Task<string?> PickDatabaseFileAsync() => Task.FromResult<string?>(null);

    public Task OpenFolderAsync(string path) => Task.CompletedTask;

    public Task<bool> OpenTextFileAsync(string path) => Task.FromResult(false);

    public Task<string?> PickFolderAsync(string title, string? start = null) => Task.FromResult<string?>(null);

    public Task<IReadOnlyList<string>> PickFilesAsync(string title, string filterName, IReadOnlyList<string> extensions) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    public Task<string?> PickSaveFileAsync(string title, string fileName, string extension) => Task.FromResult<string?>(null);

    public Task FocusMainWindowAsync() => Task.CompletedTask;
}
