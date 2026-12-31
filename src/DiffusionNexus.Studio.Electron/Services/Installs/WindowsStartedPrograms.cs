using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using DiffusionNexus.Studio.Core.Installations;
using Microsoft.Win32.SafeHandles;

namespace DiffusionNexus.Studio.Electron.Services.Installs;

/// <summary>
/// <para>
/// Each program is started inside a job object of its own, whose name is made of the installation's id. That job ends nothing by itself: the programs run on without Studio. A job's name is gone with
/// the last handle to it, so the program gets one, and whatever it starts gets it from there: as long as anything of it runs, any Studio can open the job by its name, ask whether something is in it,
/// and end that. So nothing has to be kept between two calls, and no process number, which Windows gives to another program one day.
/// </para>
/// <para>.NET's own Process can do none of this: neither a job from the first moment on, nor a file as the output.</para>
/// </summary>
public sealed class WindowsStartedPrograms : IStartedPrograms
{
    private const uint ExtendedStartup = 0x00080000, UnicodeEnvironment = 0x00000400, NoWindow = 0x08000000, Breakaway = 0x01000000;
    private const uint JobQuery = 0x0004, JobTerminate = 0x0008, QueryLimited = 0x1000;
    private const int UseStandardHandles = 0x0100, BasicAccounting = 1, AccessDenied = 5;
    private const nint HandleList = 0x00020002, JobList = 0x0002000D;

    // What the app was started with is no business of another program's: Electron's variables turn a node into something else.
    private static readonly string[] StudiosOwn = ["ELECTRON", "ASPNETCORE_", "DOTNET_", "DIFFUSIONNEXUS_"];

    private static readonly TimeSpan EndLimit = TimeSpan.FromSeconds(10);

    public bool Start(string id, LaunchCommand command, string outputFile)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        ArgumentNullException.ThrowIfNull(command);

        // Between "does it run" and "it runs" nobody else may start it, not a second Studio either.
        using var turn = new Mutex(false, $"{NameOf(id)}.Start");
        var hasTurn = false;
        try
        {
            try { hasTurn = turn.WaitOne(EndLimit); }
            catch (AbandonedMutexException) { hasTurn = true; }
            if (!hasTurn || IsRunning(id)) return false;

            Create(id, command, outputFile);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            throw new InstallationException($"Windows did not start it: {ex.Message}", ex);
        }
        finally
        {
            if (hasTurn) turn.ReleaseMutex();
        }
    }

    public bool IsRunning(string id)
    {
        using var job = OpenJobObject(JobQuery, false, NameOf(id));
        return !job.IsInvalid && CountIn(job) > 0;
    }

    public bool End(string id)
    {
        using var job = OpenJobObject(JobQuery | JobTerminate, false, NameOf(id));
        if (job.IsInvalid || CountIn(job) == 0) return true;

        TerminateJobObject(job, 1);
        for (var clock = Stopwatch.StartNew(); CountIn(job) > 0; Thread.Sleep(20))
        {
            if (clock.Elapsed > EndLimit) return false;
        }

        return true;
    }

    public IReadOnlySet<string> RunningFrom(IReadOnlyList<string> folders)
    {
        ArgumentNullException.ThrowIfNull(folders);
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (folders.Count == 0) return found;

        var path = new char[32 * 1024];
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                // Others' programs do not say, and are not asked twice.
                using var handle = OpenProcess(QueryLimited, false, (uint)process.Id);
                var length = (uint)path.Length;
                if (handle.IsInvalid || !QueryFullProcessImageName(handle, 0, path, ref length)) continue;

                var file = path.AsSpan(0, (int)length);
                foreach (var folder in folders)
                {
                    var name = Path.TrimEndingDirectorySeparator(folder);
                    if (file.Length > name.Length && file[name.Length] == '\\' && file.StartsWith(name, StringComparison.OrdinalIgnoreCase)) found.Add(folder);
                }
            }
        }

        return found;
    }

    private static string NameOf(string id) => $@"Local\DiffusionNexus.Studio.Program.{id}";

    private static int CountIn(SafeFileHandle job) =>
        QueryInformationJobObject(job, BasicAccounting, out var now, (uint)Marshal.SizeOf<Accounting>(), 0) ? (int)now.ActiveProcesses : 0;

    private static void Create(string id, LaunchCommand command, string outputFile)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outputFile)!);
        using var output = File.OpenHandle(outputFile, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete | FileShare.Inheritable);

        // Nobody can press a key for it.
        using var input = File.OpenHandle("NUL", FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Inheritable);

        var inherited = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>(), IsInherited = 1 };
        using var job = CreateJobObject(ref inherited, NameOf(id));
        if (job.IsInvalid) throw new Win32Exception();

        nint size = 0;
        InitializeProcThreadAttributeList(0, 2, 0, ref size);
        var list = Marshal.AllocHGlobal(size);
        var jobs = Marshal.AllocHGlobal(nint.Size);
        var handles = Marshal.AllocHGlobal(3 * nint.Size);
        var isInitialized = false;
        try
        {
            if (!InitializeProcThreadAttributeList(list, 2, 0, ref size)) throw new Win32Exception();

            isInitialized = true;
            Marshal.WriteIntPtr(jobs, job.DangerousGetHandle());
            Marshal.Copy([job.DangerousGetHandle(), output.DangerousGetHandle(), input.DangerousGetHandle()], 0, handles, 3);

            // These three and nothing else of Studio's: an open file of a dataset would be held for as long as the program runs.
            if (!UpdateProcThreadAttribute(list, 0, HandleList, handles, 3 * nint.Size, 0, 0) || !UpdateProcThreadAttribute(list, 0, JobList, jobs, nint.Size, 0, 0)) throw new Win32Exception();

            var startup = new StartupInfoEx
            {
                Info = new StartupInfo
                {
                    Size = Marshal.SizeOf<StartupInfoEx>(), Flags = UseStandardHandles, Input = input.DangerousGetHandle(), Output = output.DangerousGetHandle(), Error = output.DangerousGetHandle()
                },
                Attributes = list
            };
            var shell = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            var environment = VariablesFor(command);
            const uint Flags = ExtendedStartup | UnicodeEnvironment | NoWindow;

            // Whatever has put Studio into a job of its own may end that with Studio. Not every job lets go.
            if (!Create(Flags | Breakaway, out var started) && (Marshal.GetLastPInvokeError() != AccessDenied || !Create(Flags, out started))) throw new Win32Exception();

            CloseHandle(started.Thread);
            CloseHandle(started.Process);

            bool Create(uint flags, out ProcessInformation process) =>
                CreateProcess(shell, new StringBuilder($"\"{shell}\" {command.CommandLine}"), 0, 0, true, flags, environment, command.Folder, ref startup, out process);
        }
        finally
        {
            if (isInitialized) DeleteProcThreadAttributeList(list);
            Marshal.FreeHGlobal(list);
            Marshal.FreeHGlobal(jobs);
            Marshal.FreeHGlobal(handles);
        }
    }

    // "name=value", sorted by name as Windows wants it, each ended by a zero, and one more at the end.
    private static string VariablesFor(LaunchCommand command)
    {
        var all = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry variable in Environment.GetEnvironmentVariables())
        {
            if (variable.Key is string name && !StudiosOwn.Any(s => name.StartsWith(s, StringComparison.OrdinalIgnoreCase))) all[name] = variable.Value as string ?? "";
        }

        foreach (var (name, value) in command.Variables)
        {
            if (value is null) all.Remove(name);
            else all[name] = value;
        }

        if (command.PathFirst is { } first) all["PATH"] = all.TryGetValue("PATH", out var path) ? $"{first};{path}" : first;
        return string.Concat(all.Select(v => $"{v.Key}={v.Value}\0")) + "\0";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public nint Descriptor;
        public int IsInherited;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int Size;
        public nint Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, MoreSize;
        public nint More, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfoEx
    {
        public StartupInfo Info;
        public nint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public nint Process, Thread;
        public int ProcessId, ThreadId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Accounting
    {
        public long TotalUserTime, TotalKernelTime, ThisPeriodUserTime, ThisPeriodKernelTime;
        public uint TotalPageFaults, TotalProcesses, ActiveProcesses, TerminatedProcesses;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateJobObject(ref SecurityAttributes attributes, string name);

    [DllImport("kernel32.dll", EntryPoint = "OpenJobObjectW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle OpenJobObject(uint access, bool isInherited, string name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateJobObject(SafeFileHandle job, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool QueryInformationJobObject(SafeFileHandle job, int what, out Accounting now, uint length, nint returned);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(nint list, int count, int flags, ref nint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(nint list, uint flags, nint attribute, nint value, nint size, nint previous, nint returned);

    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(nint list);

    [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(
        string application, StringBuilder commandLine, nint processAttributes, nint threadAttributes, bool inheritHandles, uint flags, string environment, string folder, ref StartupInfoEx startup,
        out ProcessInformation process);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool isInherited, uint processId);

    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, [Out] char[] path, ref uint length);
}
