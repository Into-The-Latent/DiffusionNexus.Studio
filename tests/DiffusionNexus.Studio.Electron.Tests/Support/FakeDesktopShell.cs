using DiffusionNexus.Studio.Electron.Services;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>A desktop shell that remembers what it was asked to show or open, and picks the file the test sets.</summary>
internal sealed class FakeDesktopShell : IDesktopShell
{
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

    public Task<string?> PickDatabaseFileAsync()
    {
        PickCalls++;
        return Task.FromResult(PickedFile);
    }
}
