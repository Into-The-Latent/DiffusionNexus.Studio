using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DiffusionNexus.Studio.Engine.Tests.Support;

/// <summary>A file like a download's part: as long as the whole file from the beginning, and on the disk only what has arrived.</summary>
internal static class Sparse
{
    public static void Make(string path, long length, int arrived)
    {
        using var file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        if (!DeviceIoControl(file.SafeFileHandle, 0x900C4, 0, 0, 0, 0, out _, 0)) throw new Win32Exception(Marshal.GetLastPInvokeError());
        file.Write(new byte[arrived]);
        file.SetLength(length);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle file, uint code, nint input, uint inputBytes, nint output, uint outputBytes, out uint returned, nint overlapped);
}
