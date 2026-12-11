using DiffusionNexus.Studio.Electron.Services;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>A desktop shell that remembers what it was asked to show or open.</summary>
internal sealed class FakeDesktopShell : IDesktopShell
{
    public List<string> ShownItems { get; } = [];

    public List<string> OpenedUrls { get; } = [];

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

    public Task<string?> PickDatabaseFileAsync() => Task.FromResult<string?>(null);
}
