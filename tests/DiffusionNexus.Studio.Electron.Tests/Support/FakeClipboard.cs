using DiffusionNexus.Studio.Electron.Services.Viewer;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>A clipboard that remembers what was copied.</summary>
internal sealed class FakeClipboard : IClipboard
{
    public List<string> Copied { get; } = [];

    /// <summary>When set, nothing can be copied: Electron's bridge is gone.</summary>
    public Exception? Error { get; set; }

    public Task SetTextAsync(string text)
    {
        if (Error is not null) throw Error;

        Copied.Add(text);
        return Task.CompletedTask;
    }
}
