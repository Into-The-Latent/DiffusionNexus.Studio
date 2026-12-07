using ElectronNET.API;

namespace DiffusionNexus.Studio.Electron.Services.Viewer;

/// <summary>Copies text, e.g. a prompt from the viewer's generation panel. No JavaScript involved.</summary>
public interface IClipboard
{
    Task SetTextAsync(string text);
}

/// <summary>Electron's own clipboard, through Electron.NET's bridge.</summary>
public sealed class ElectronClipboard : IClipboard
{
    public Task SetTextAsync(string text)
    {
        ElectronNET.API.Electron.Clipboard.WriteText(text);
        return Task.CompletedTask;
    }
}

/// <summary>Outside Electron (a browser during development, tests): copying does nothing.</summary>
public sealed class NullClipboard : IClipboard
{
    public Task SetTextAsync(string text) => Task.CompletedTask;
}
