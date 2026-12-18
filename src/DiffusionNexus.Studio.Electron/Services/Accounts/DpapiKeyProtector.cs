using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using DiffusionNexus.Studio.Core.Settings;

namespace DiffusionNexus.Studio.Electron.Services.Accounts;

/// <summary>
/// The keys' protection: Windows DPAPI for the current user, in the old app's exact format
/// (<c>SecureStorageService</c>, Windows branch): <c>Base64(ProtectedData.Protect(UTF8(plain), null, CurrentUser))</c>.
/// So an imported key reads here, and a key Studio saves would read in the old app. Only this Windows user on this PC
/// can read it back; a settings file copied from elsewhere gives null, never an exception.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiKeyProtector : IKeyProtector
{
    public string Protect(string plain)
    {
        ArgumentNullException.ThrowIfNull(plain);
        return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser));
    }

    public string? Unprotect(string protectedText)
    {
        if (string.IsNullOrEmpty(protectedText)) return null;

        try
        {
            return Encoding.UTF8.GetString(
                ProtectedData.Unprotect(Convert.FromBase64String(protectedText), null, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            // Not Base64, not a DPAPI blob, or one of another user or PC: the page asks for the key again.
            return null;
        }
    }
}
