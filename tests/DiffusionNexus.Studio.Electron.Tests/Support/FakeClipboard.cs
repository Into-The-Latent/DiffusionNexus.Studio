using DiffusionNexus.Studio.Electron.Services.Viewer;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>A clipboard that remembers what was copied.</summary>
internal sealed class FakeClipboard : IClipboard
{
    public List<string> Copied { get; } = [];

    public Task SetTextAsync(string text)
    {
        Copied.Add(text);
        return Task.CompletedTask;
    }
}
