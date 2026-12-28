using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using DiffusionNexus.Studio.Core.Logging;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32.SafeHandles;

namespace DiffusionNexus.Studio.Engine.Machine;

/// <summary>
/// The programs Studio started, and whatever they start: Windows ends all of them when Studio ends, also when it crashes or is ended in the Task
/// Manager (a job object that ends its processes with its last handle). A ComfyUI or a pip must never go on without the app that shows it.
/// </summary>
internal sealed unsafe partial class ChildProcesses : IDisposable
{
    private const uint KillOnJobClose = 0x2000, QueryLimitedInformation = 0x1000, SnapProcesses = 2;
    private const int BasicAccountingInformation = 1, ExtendedLimitInformation = 9;

    private readonly SafeFileHandle _job;
    private readonly ILogger _log;
    private int _isTold;

    public ChildProcesses(ILogger<ChildProcesses>? logger = null)
    {
        _log = logger ?? NullLogger<ChildProcesses>.Instance;

        // Without a name: a second Studio must get a job of its own.
        _job = CreateJobObject(0, null);
        if (_job.IsInvalid) throw new InvalidOperationException($"Windows gave no job object (error {Marshal.GetLastPInvokeError()}).");

        var limits = new ExtendedLimits { Basic = { LimitFlags = KillOnJobClose } };
        if (!SetInformationJobObject(_job, ExtendedLimitInformation, ref limits, (uint)Marshal.SizeOf<ExtendedLimits>()))
            throw new InvalidOperationException($"Windows did not take the job object's rule (error {Marshal.GetLastPInvokeError()}).");
    }

    /// <summary>
    /// Adds a program, and what it has started by now: it runs before Studio can add it, and Windows adds by itself only what is started after that. The
    /// python.exe of an environment starts the real one at once.
    /// </summary>
    /// <returns>False: it has ended already, or Windows does not allow it.</returns>
    public bool Add(Process process)
    {
        ArgumentNullException.ThrowIfNull(process);
        if (!Assign(process)) return false;

        // One after the other: once a program is in the job, nothing new of its own can stay outside, so what it had before is all there is to look for.
        var parents = new Queue<(int Id, DateTime StartedAt)>();
        if (StartedAt(process) is { } at) parents.Enqueue((process.Id, at));
        while (parents.TryDequeue(out var parent))
        {
            foreach (var id in ChildrenOf(parent.Id, parent.StartedAt, All(), StartedAt))
            {
                if (Holds(id) || Find(id) is not { } child) continue;
                using (child)
                {
                    if (Assign(child) && StartedAt(child) is { } childAt) parents.Enqueue((id, childAt));
                }
            }
        }

        return true;
    }

    private bool Assign(Process process)
    {
        try
        {
            if (!_job.IsClosed && AssignProcessToJobObject(_job, process.SafeHandle)) return true;

            // Once: pip starts many, and what Windows does not allow for one it allows for none.
            var error = Marshal.GetLastPInvokeError();
            if (!process.HasExited && Interlocked.Exchange(ref _isTold, 1) == 0)
                _log.Warning("Windows does not end a program of Studio's when Studio is ended", $"{process.ProcessName}, process {process.Id}, error {error}");
            return false;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or Win32Exception)
        {
            return false;
        }
    }

    /// <summary>The ones it has started. A number is given again: one that is older than its parent belongs to a former process of that number.</summary>
    /// <param name="startedAt">Null: it has ended, or is not the user's.</param>
    internal static IEnumerable<int> ChildrenOf(int parent, DateTime parentStarted, IEnumerable<(int Id, int Parent)> all, Func<int, DateTime?> startedAt) =>
        all.Where(p => p.Parent == parent && startedAt(p.Id) >= parentStarted).Select(p => p.Id);

    private static Process? Find(int id)
    {
        try { return Process.GetProcessById(id); }
        catch (ArgumentException) { return null; }
    }

    private static DateTime? StartedAt(int id)
    {
        using var process = Find(id);
        return process is null ? null : StartedAt(process);
    }

    private static DateTime? StartedAt(Process process)
    {
        try { return process.StartTime.ToUniversalTime(); }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { return null; }
    }

    /// <summary>Every program that is running now, with the number of the one that started it.</summary>
    private static List<(int Id, int Parent)> All()
    {
        List<(int, int)> all = [];
        using var now = CreateToolhelp32Snapshot(SnapProcesses, 0);
        if (now.IsInvalid) return all;

        var entry = new ProcessEntry { Size = (uint)sizeof(ProcessEntry) };
        for (var isOne = Process32First(now, ref entry); isOne; isOne = Process32Next(now, ref entry)) all.Add(((int)entry.Id, (int)entry.Parent));
        return all;
    }

    /// <summary>How many of them are running now, their own children included.</summary>
    public int Running =>
        !_job.IsClosed && QueryInformationJobObject(_job, BasicAccountingInformation, out var now, (uint)Marshal.SizeOf<Accounting>(), 0) ? (int)now.ActiveProcesses : 0;

    /// <summary>Whether a program is one of them, or was started by one.</summary>
    public bool Holds(int processId)
    {
        if (_job.IsClosed) return false;

        using var process = OpenProcess(QueryLimitedInformation, false, (uint)processId);
        return !process.IsInvalid && IsProcessInJob(process, _job, out var isInIt) && isInIt;
    }

    /// <summary>Ends all of them.</summary>
    public void Dispose() => _job.Dispose();

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public BasicLimits Basic;
        public IoCounters Io;
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Accounting
    {
        public long TotalUserTime, TotalKernelTime, ThisPeriodUserTime, ThisPeriodKernelTime;
        public uint TotalPageFaults, TotalProcesses, ActiveProcesses, TerminatedProcesses;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessEntry
    {
        public uint Size, Usage, Id;
        public nuint Heap;
        public uint Module, Threads, Parent;
        public int Priority;
        public uint Flags;
        public fixed ushort Name[260];
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeFileHandle CreateToolhelp32Snapshot(uint what, uint processId);

    [LibraryImport("kernel32.dll", EntryPoint = "Process32FirstW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Process32First(SafeFileHandle snapshot, ref ProcessEntry entry);

    [LibraryImport("kernel32.dll", EntryPoint = "Process32NextW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Process32Next(SafeFileHandle snapshot, ref ProcessEntry entry);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateJobObjectW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateJobObject(nint attributes, string? name);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetInformationJobObject(SafeFileHandle job, int what, ref ExtendedLimits limits, uint length);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryInformationJobObject(SafeFileHandle job, int what, out Accounting now, uint length, nint returned);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool isInherited, uint processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsProcessInJob(SafeProcessHandle process, SafeFileHandle job, [MarshalAs(UnmanagedType.Bool)] out bool isInIt);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);
}
