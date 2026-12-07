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
}
