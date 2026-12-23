using System.Text.Json;

namespace DiffusionNexus.Studio.Electron.Services.Gallery;

/// <summary>What came of asking for a drag.</summary>
public enum FileDragResult
{
    /// <summary>Electron was asked. Whether it could is never known here.</summary>
    Started,

    /// <summary>The list is longer than one drag can take: the user can do something about it, so the page says it.</summary>
    TooMany,

    /// <summary>No window, no mouse button down any more, or no way to Electron. Nothing the user could do, and nothing is said.</summary>
    NotPossible
}

/// <summary>Drags files out of Studio's window into another program (#81): the files themselves, as Explorer does.</summary>
public interface IFileDrag
{
    /// <summary>Starts the drag. The mouse button is down: it goes on from where the mouse is.</summary>
    /// <param name="paths">Full paths, in the order they are to have.</param>
    /// <param name="picturePng">The picture beside the mouse, a PNG.</param>
    /// <returns>Never throws.</returns>
    FileDragResult Start(IReadOnlyList<string> paths, byte[] picturePng);
}

/// <summary>
/// Electron's own file drag, through the hook in Electron's main process (<c>ElectronHostHook/index.js</c>): Electron.NET has no call for it.
/// The hook takes the window that has the focus and leaves out what is no file by then.
/// </summary>
public sealed class ElectronFileDrag : IFileDrag
{
    /// <summary>The hook refuses a longer list.</summary>
    internal const int MostFiles = 5000;

    /// <summary>
    /// Electron.NET's host takes messages of 1,000,000 bytes at most. A longer one is not refused there: it ends the connection, and with it
    /// everything Studio asks of Electron.
    /// </summary>
    internal const int MostBytes = 900_000;

    private readonly Func<bool> _hasWindow;
    private readonly Func<bool> _isButtonDown;
    private readonly Action<string[], string> _call;

    public ElectronFileDrag()
        : this(() => ElectronDetection.HasWindow, MouseButtons.IsOneDown, CallTheHook)
    {
    }

    /// <param name="hasWindow">Whether Studio has a window on the screen.</param>
    /// <param name="isButtonDown">Whether the user still holds a mouse button. Asked only when there is a window.</param>
    /// <param name="call">Gets the paths and the picture as a data URL. Tests replace it: a real drag has the user's mouse.</param>
    internal ElectronFileDrag(Func<bool> hasWindow, Func<bool> isButtonDown, Action<string[], string> call) =>
        (_hasWindow, _isButtonDown, _call) = (hasWindow, isButtonDown, call);

    public FileDragResult Start(IReadOnlyList<string> paths, byte[] picturePng)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(picturePng);
        if (paths.Count == 0) return FileDragResult.NotPossible;

        try
        {
            if (!_hasWindow()) return FileDragResult.NotPossible;
            if (paths.Count > MostFiles) return FileDragResult.TooMany;

            string[] files = [.. paths];
            var picture = "data:image/png;base64," + Convert.ToBase64String(picturePng);

            // As it is written on the way: a backslash takes two bytes there, a letter with an accent up to six.
            if (JsonSerializer.SerializeToUtf8Bytes(files).Length + picture.Length > MostBytes) return FileDragResult.TooMany;

            // Last, right before the call (review round 1): the way here took a moment. A drag that starts with no button down is dropped at
            // once, on whatever is under the mouse by then, where the user never meant to drop anything.
            if (!_isButtonDown()) return FileDragResult.NotPossible;

            _call(files, picture);
            return FileDragResult.Started;
        }
        catch (Exception)
        {
            // The bridge to Electron is gone.
            return FileDragResult.NotPossible;
        }
    }

    // Never CallAsync: the hook answers nothing, and whoever waited would wait for ever.
    private static void CallTheHook(string[] files, string picture) => ElectronNET.API.Electron.HostHook.Call("dnx-start-drag", files, picture);
}

/// <summary>Outside Electron (a browser during development, tests): nothing is dragged.</summary>
public sealed class NullFileDrag : IFileDrag
{
    public FileDragResult Start(IReadOnlyList<string> paths, byte[] picturePng) => FileDragResult.NotPossible;
}
