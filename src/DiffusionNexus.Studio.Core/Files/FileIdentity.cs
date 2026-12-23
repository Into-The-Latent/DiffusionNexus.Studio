using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace DiffusionNexus.Studio.Core.Files;

/// <summary>
/// Which file a path leads to, whatever the path looks like (#80): one file can be reached through a junction, a drive made with <c>subst</c>, or
/// a share beside its local path. Whoever deletes or replaces a file because there is another one has to know that it is another one.
/// </summary>
/// <param name="Volume">The serial number of the volume.</param>
/// <param name="Index">The file's own number on it.</param>
public readonly record struct FileIdentity(uint Volume, ulong Index)
{
    /// <summary>Asks Windows. Null: there is no such file, it is a folder, or Windows does not say.</summary>
    public static FileIdentity? Of(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!OperatingSystem.IsWindows()) return null;

        try
        {
            // Without the right to read or write: so it opens also what another program holds for itself alone, which .NET's own way does not.
            // Shares everything: whoever writes, renames or deletes the file in this moment is not held up.
            using var file = CreateFile(ForWindows(Path.GetFullPath(path)), NoAccess, FileShare.ReadWrite | FileShare.Delete, 0, FileMode.Open, BackupSemantics, 0);
            return file.IsInvalid ? null : Ask(file);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Both paths lead to one file. False when Windows cannot say so, unless they are the same path.</summary>
    public static bool IsSameFile(string a, string b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase)
            || (Of(a) is { } one && Of(b) is { } other && one == other);
    }

    [SupportedOSPlatform("windows")]
    private static FileIdentity? Ask(SafeFileHandle file) =>
        GetFileInformationByHandle(file, out var info) && (info.Attributes & (uint)FileAttributes.Directory) == 0 ? new FileIdentity(info.VolumeSerialNumber, ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow) : null;

    /// <summary><c>BY_HANDLE_FILE_INFORMATION</c>. The times are two 32-bit halves each: as one 64-bit number they would lie elsewhere.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Information
    {
        public uint Attributes;
        public uint CreatedLow, CreatedHigh, AccessedLow, AccessedHigh, WrittenLow, WrittenHigh;
        public uint VolumeSerialNumber;
        public uint SizeHigh, SizeLow;
        public uint Links;
        public uint FileIndexHigh, FileIndexLow;
    }

    /// <summary>Windows takes a path of 260 characters or more only in its own spelling; .NET does the same for its files.</summary>
    internal static string ForWindows(string full) =>
        full.Length < 260 || full.StartsWith(@"\\?\", StringComparison.Ordinal) || full.StartsWith(@"\\.\", StringComparison.Ordinal) ? full
        : full.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + full[2..]
        : @"\\?\" + full;

    private const uint NoAccess = 0;

    // Without it Windows opens no folder, and says for one the same as for a file that is not there.
    private const uint BackupSemantics = 0x02000000;

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, FileShare share, nint security, FileMode mode, uint flags, nint template);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out Information information);
}
