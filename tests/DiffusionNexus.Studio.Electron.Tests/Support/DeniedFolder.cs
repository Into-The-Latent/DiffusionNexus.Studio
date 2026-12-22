using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>A folder whose files and folders may not be listed, until this is disposed.</summary>
[SupportedOSPlatform("windows")] // the app and its CI are Windows-only; the access rules are Windows API
internal sealed class DeniedFolder : IDisposable
{
    private readonly DirectoryInfo _folder;
    private readonly FileSystemAccessRule _deny;

    private DeniedFolder(DirectoryInfo folder, FileSystemAccessRule deny) => (_folder, _deny) = (folder, deny);

    /// <summary>Null where it cannot be done: a file system without access rules, or an account the rule does not bind.</summary>
    public static DeniedFolder? Create(string path)
    {
        using var me = WindowsIdentity.GetCurrent();
        var denied = new DeniedFolder(new DirectoryInfo(path), new FileSystemAccessRule(me.User!, FileSystemRights.ListDirectory, AccessControlType.Deny));
        try
        {
            var rules = denied._folder.GetAccessControl();
            rules.AddAccessRule(denied._deny);
            denied._folder.SetAccessControl(rules);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }

        try
        {
            Directory.GetFileSystemEntries(path);
        }
        catch (UnauthorizedAccessException)
        {
            return denied;
        }

        denied.Dispose();
        return null;
    }

    public void Dispose()
    {
        var rules = _folder.GetAccessControl(AccessControlSections.Access);
        rules.RemoveAccessRuleSpecific(_deny);
        _folder.SetAccessControl(rules);
    }
}
