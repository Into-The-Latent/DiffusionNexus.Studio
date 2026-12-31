using DiffusionNexus.Studio.Electron.Services;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>A desktop shell that remembers what it was asked to show or open, and picks the file the test sets.</summary>
internal sealed class FakeDesktopShell : IDesktopShell
{
    /// <summary>False: a browser during development, where no dialog can open.</summary>
    public bool HasDialogs { get; set; } = true;

    public List<string> ShownItems { get; } = [];

    public List<string> OpenedUrls { get; } = [];

    /// <summary>What the open-file dialog answers; null: it was cancelled.</summary>
    public string? PickedFile { get; set; }

    public int PickCalls { get; private set; }

    public Task ShowItemInFolderAsync(string path)
    {
        ShownItems.Add(path);
        return Task.CompletedTask;
    }

    public Task OpenExternalAsync(string url)
    {
        OpenedUrls.Add(url);
        return Task.CompletedTask;
    }

    public List<string> OpenedLocalPages { get; } = [];

    public Task OpenLocalPageAsync(string address)
    {
        OpenedLocalPages.Add(address);
        return Task.CompletedTask;
    }

    public Task<string?> PickDatabaseFileAsync()
    {
        PickCalls++;
        return Task.FromResult(PickedFile);
    }

    public List<string> OpenedFolders { get; } = [];

    /// <summary>What the folder dialog answers; null: it was cancelled.</summary>
    public string? PickedFolder { get; set; }

    /// <summary>What the dialog for several files answers; empty: it was cancelled.</summary>
    public IReadOnlyList<string> PickedFiles { get; set; } = [];

    /// <summary>What the save dialog answers; null: it was cancelled.</summary>
    public string? PickedSaveFile { get; set; }

    /// <summary>The file names the save dialog was opened with.</summary>
    public List<string> ProposedFileNames { get; } = [];

    public int FolderPickCalls { get; private set; }

    public Task OpenFolderAsync(string path)
    {
        OpenedFolders.Add(path);
        return Task.CompletedTask;
    }

    public List<string> OpenedTexts { get; } = [];

    /// <summary>Windows refuses to open a text file.</summary>
    public bool CannotOpenTexts { get; set; }

    public Task<bool> OpenTextFileAsync(string path)
    {
        OpenedTexts.Add(path);
        return Task.FromResult(!CannotOpenTexts);
    }

    public Task<string?> PickFolderAsync(string title, string? start = null)
    {
        FolderPickCalls++;
        return Task.FromResult(PickedFolder);
    }

    public Task<IReadOnlyList<string>> PickFilesAsync(string title, string filterName, IReadOnlyList<string> extensions) =>
        Task.FromResult(PickedFiles);

    public Task<string?> PickSaveFileAsync(string title, string fileName, string extension)
    {
        ProposedFileNames.Add(fileName);
        return Task.FromResult(PickedSaveFile);
    }

    public int MainWindowFocused { get; private set; }

    public Task FocusMainWindowAsync()
    {
        MainWindowFocused++;
        return Task.CompletedTask;
    }
}
