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
    /// <summary>Asks Windows. Null: the file is not there, or cannot be opened right now.</summary>
    public static FileIdentity? Of(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!OperatingSystem.IsWindows()) return null;

        try
        {
            // Shares everything: whoever writes, renames or deletes the file in this moment is not held up.
            using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Ask(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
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
        GetFileInformationByHandle(file, out var info) ? new FileIdentity(info.VolumeSerialNumber, ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow) : null;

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

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out Information information);
}
