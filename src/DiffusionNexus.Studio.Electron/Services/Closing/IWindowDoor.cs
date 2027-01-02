namespace DiffusionNexus.Studio.Electron.Services.Closing;

/// <summary>
/// Electron's side of the window's closing (#191, <c>ElectronHostHook/index.js</c>): only there can a closing be held. Nothing comes back but the window's own event
/// (<c>BrowserWindow.OnClose</c>). Whatever is not said in time ends in a closed window.
/// </summary>
public interface IWindowDoor
{
    /// <summary>From now on a closing waits for an answer, or does not. Throws when it cannot be said.</summary>
    /// <param name="number">Higher every time: messages may overtake each other.</param>
    void Hold(bool isOn, int number);

    /// <summary>The question is on the screen: the user takes the time they need.</summary>
    void Shown();

    /// <summary>The user's answer to the closing that waits.</summary>
    void Answer(bool closes);
}

/// <param name="windowId">The main window's. Never an undocked viewer's: that one closes as it likes.</param>
internal sealed class ElectronWindowDoor(int windowId) : IWindowDoor
{
    public void Hold(bool isOn, int number) => Call("dnx-closing-hold", windowId, isOn, number);

    public void Shown() => Call("dnx-closing-shown");

    public void Answer(bool closes) => Call("dnx-closing-answered", closes);

    // Never CallAsync: the hook answers nothing, and whoever waited would wait for ever.
    private static void Call(string name, params object[] arguments) => ElectronNET.API.Electron.HostHook.Call(name, arguments);
}
