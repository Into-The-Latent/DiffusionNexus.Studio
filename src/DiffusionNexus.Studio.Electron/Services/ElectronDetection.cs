namespace DiffusionNexus.Studio.Electron.Services;

/// <summary>
/// Whether the app runs inside Electron. Electron.NET's own check throws (instead of returning false)
/// in a host that was not built for Electron, such as the test runner; that counts as "not in Electron".
/// </summary>
public static class ElectronDetection
{
    public static bool IsActive
    {
        get
        {
            try
            {
                return ElectronNET.API.HybridSupport.IsElectronActive;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Whether Studio has a window on the screen. <b>Asked before every call that reaches the desktop by itself</b> (Windows' clipboard, a file
    /// drag): <see cref="IsActive"/> only says that the app was built for Electron. Started without it, for a check in a headless browser, most
    /// calls to Electron end nowhere, but the clipboard's wrote over that of whoever sat at the PC (#79).
    /// </summary>
    public static bool HasWindow
    {
        get
        {
            try
            {
                return ElectronNET.API.Electron.WindowManager.BrowserWindows.Count > 0;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
