using System.ComponentModel;
using System.Runtime.InteropServices;

namespace DiffusionNexus.Studio.Core.Tests.Logging;

/// <summary>
/// What a piece of work costs its thread, in processor cycles. The time in which other programs have the processor is not in it, so a busy PC
/// gives about the same number.
/// </summary>
internal static class ThreadWork
{
    public static long Of(Action work)
    {
        var before = Now();
        work();
        return Now() - before;
    }

    private static long Now() => QueryThreadCycleTime(GetCurrentThread(), out var cycles) ? (long)cycles : throw new Win32Exception();

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentThread();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryThreadCycleTime(nint thread, out ulong cycles);
}
