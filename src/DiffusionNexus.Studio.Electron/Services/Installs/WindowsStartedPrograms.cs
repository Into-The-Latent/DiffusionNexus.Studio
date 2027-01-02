using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Core.Installations.Updating;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace DiffusionNexus.Studio.Electron.Services.Installs;

/// <summary>
/// <para>
/// Each program is started inside a job object of its own, whose name is made of the installation's id. That job ends nothing by itself: the programs run on without Studio. A job's name is gone with
/// the last handle to it, so the program gets one: as long as it runs, any Studio can open the job by its name, ask whether something is in it, and end that. So nothing has to be kept between two
/// calls, and no process number, which Windows gives to another program one day.
/// </para>
/// <para>
/// Known limit: what a program starts belongs to the job, but has the handle only when it was handed on (cmd and npm do, Python's subprocess does not). When all that have it are gone, what is left
/// cannot be found any more.
/// </para>
/// <para>
/// ComfyUI, Forge and others open their page in the browser themselves. When none was open, the whole browser is a child of theirs and in the job, with everything the user has opened in it since.
/// It is the user's: it is never ended, and does not count as the program.
/// </para>
/// <para>.NET's own Process can do none of this: neither a job from the first moment on, nor a file as the output.</para>
/// </summary>
public sealed class WindowsStartedPrograms : IStartedPrograms
{
    private const uint ExtendedStartup = 0x00080000, UnicodeEnvironment = 0x00000400, NoWindow = 0x08000000, Breakaway = 0x01000000;
    private const uint JobQuery = 0x0004, JobTerminate = 0x0008, QueryLimited = 0x1000, Terminate = 0x0001, AllProcesses = 0x0002;
    private const int UseStandardHandles = 0x0100, ProcessList = 3, FromTheEnd = 2, AccessDenied = 5, MoreData = 234;
    private const nint HandleList = 0x00020002, JobList = 0x0002000D;

    // What the app was started with is no business of another program's: Electron's variables turn a node into something else.
    private static readonly string[] StudiosOwn = ["ELECTRON", "ASPNETCORE_", "DOTNET_", "DIFFUSIONNEXUS_"];

    internal static bool IsStudiosOwn(string variable) => StudiosOwn.Any(s => variable.StartsWith(s, StringComparison.OrdinalIgnoreCase));

    private static readonly TimeSpan EndLimit = TimeSpan.FromSeconds(10);

    private readonly Func<IReadOnlyList<string>> _browsers;

    public WindowsStartedPrograms() : this(BrowserFolders)
    {
    }

    /// <param name="browsers">The folders of this PC's web browsers.</param>
    internal WindowsStartedPrograms(Func<IReadOnlyList<string>> browsers) => _browsers = browsers;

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

            var shell = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            Create(id, shell, $"\"{shell}\" {command.CommandLine}", command.Folder, VariablesFor(command.Variables, command.PathFirst), outputFile, isNew: true).Dispose();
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

    public async Task<int> RunAsync(string id, string program, ToolCall call, string outputFile, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        ArgumentNullException.ThrowIfNull(call);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using var process = await Task.Run(() => Create(id, program, ToolCommand.Line(program, call.Arguments), call.Folder, VariablesFor(call.Variables, pathFirst: null), outputFile, isNew: false), CancellationToken.None).ConfigureAwait(false);
            using var hasEnded = new ProcessWait(process);
            var end = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var wait = ThreadPool.RegisterWaitForSingleObject(hasEnded, (_, _) => end.TrySetResult(), null, Timeout.Infinite, executeOnlyOnce: true);
            try
            {
                await end.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await Task.Run(() => End(id), CancellationToken.None).ConfigureAwait(false);
                throw;
            }
            finally
            {
                wait.Unregister(null);
            }

            return GetExitCodeProcess(process, out var code) ? (int)code : -1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            throw new InstallationException($"Windows did not start it: {ex.Message}", ex);
        }
    }

    public bool IsRunning(string id)
    {
        using var job = OpenJobObject(JobQuery, false, NameOf(id));
        return !job.IsInvalid && OwnIn(job).Own.Count > 0;
    }

    /// <summary>For tests: how many processes of the program there are.</summary>
    internal int CountOf(string id)
    {
        using var job = OpenJobObject(JobQuery, false, NameOf(id));
        return job.IsInvalid ? 0 : OwnIn(job).Own.Count;
    }

    public bool End(string id)
    {
        using var job = OpenJobObject(JobQuery | JobTerminate, false, NameOf(id));
        if (job.IsInvalid) return true;

        // Again and again: one that is about to end may start another one.
        for (var clock = Stopwatch.StartNew(); ; Thread.Sleep(20))
        {
            var (own, hasBrowser) = OwnIn(job);
            if (own.Count == 0) return true;
            if (clock.Elapsed > EndLimit) return false;

            if (!hasBrowser) TerminateJobObject(job, 1);
            else own.ForEach(p => EndOne(job, p));
        }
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

                foreach (var folder in folders)
                {
                    if (IsIn(path.AsSpan(0, (int)length), folder)) found.Add(folder);
                }
            }
        }

        return found;
    }

    private static string NameOf(string id) => $@"Local\DiffusionNexus.Studio.Program.{id}";

    private static bool IsIn(ReadOnlySpan<char> file, string folder)
    {
        var name = Path.TrimEndingDirectorySeparator(folder);
        return file.Length > name.Length && file[name.Length] == '\\' && file.StartsWith(name, StringComparison.OrdinalIgnoreCase);
    }

    // All that is in the job but the browser and what was started from that. Nor Windows' console host: it goes with the last one that uses it, and whoever ends it ends all of them.
    private (List<uint> Own, bool HasBrowser) OwnIn(SafeFileHandle job)
    {
        var all = AllIn(job);
        if (all.Count == 0) return (all, false);

        var consoleHost = Path.Combine(Environment.SystemDirectory, "conhost.exe");
        HashSet<uint> hosts = [];

        var folders = _browsers();
        var since = new Dictionary<uint, long>();
        HashSet<uint> browser = [];
        var path = new char[32 * 1024];
        foreach (var id in all)
        {
            // Nobody may say what it is: then it counts as the program's.
            using var handle = OpenProcess(QueryLimited, false, id);
            if (handle.IsInvalid) continue;

            if (GetProcessTimes(handle, out var created, out _, out _, out _)) since[id] = created;
            var length = (uint)path.Length;
            if (!QueryFullProcessImageName(handle, 0, path, ref length)) continue;

            var file = path.AsSpan(0, (int)length);
            if (file.Equals(consoleHost, StringComparison.OrdinalIgnoreCase)) hosts.Add(id);
            else if (IsOneOf(file)) browser.Add(id);
        }

        all.RemoveAll(hosts.Contains);
        if (browser.Count == 0) return (all, false);

        var parents = Parents();
        for (var before = 0; before != browser.Count;)
        {
            before = browser.Count;

            // One that is older than its "parent" has only inherited the number of somebody who is gone.
            browser.UnionWith(all.Where(id => parents.TryGetValue(id, out var parent) && browser.Contains(parent) && since.GetValueOrDefault(parent) <= since.GetValueOrDefault(id)));
        }

        return ([.. all.Where(id => !browser.Contains(id))], true);

        bool IsOneOf(ReadOnlySpan<char> file)
        {
            foreach (var folder in folders)
            {
                if (IsIn(file, folder)) return true;
            }

            return false;
        }
    }

    // It has to be in the job at this very moment: a number may be another program's by now.
    private static void EndOne(SafeFileHandle job, uint id)
    {
        using var handle = OpenProcess(QueryLimited | Terminate, false, id);
        if (!handle.IsInvalid && IsProcessInJob(handle, job, out var isIn) && isIn) TerminateProcess(handle, 1);
    }

    private static List<uint> AllIn(SafeFileHandle job)
    {
        // Two counts, then a number as wide as a pointer for each process.
        for (var room = 256; ; room *= 4)
        {
            var length = 8 + room * nint.Size;
            var buffer = Marshal.AllocHGlobal(length);
            try
            {
                if (QueryInformationJobObject(job, ProcessList, buffer, (uint)length, 0)) return [.. Enumerable.Range(0, Marshal.ReadInt32(buffer, 4)).Select(i => (uint)Marshal.ReadIntPtr(buffer, 8 + i * nint.Size))];
                if (Marshal.GetLastPInvokeError() != MoreData || room > 100_000) return [];
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }

    private static Dictionary<uint, uint> Parents()
    {
        var parents = new Dictionary<uint, uint>();
        using var all = CreateToolhelp32Snapshot(AllProcesses, 0);
        var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>() };
        for (var isThere = !all.IsInvalid && Process32First(all, ref entry); isThere; isThere = Process32Next(all, ref entry)) parents[entry.Id] = entry.Parent;
        return parents;
    }

    /// <summary>Of every browser that has told Windows it is one, and of whatever opens web pages here.</summary>
    internal static IReadOnlyList<string> BrowserFolders()
    {
        if (!OperatingSystem.IsWindows()) return [];

        List<string?> commands = [];
        try
        {
            foreach (var root in new[] { Registry.LocalMachine, Registry.CurrentUser })
            {
                using var clients = root.OpenSubKey(@"SOFTWARE\Clients\StartMenuInternet");
                foreach (var name in clients?.GetSubKeyNames() ?? [])
                {
                    using var command = clients!.OpenSubKey($@"{name}\shell\open\command");
                    commands.Add(command?.GetValue(null) as string);
                }
            }

            using var choice = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice");
            if (choice?.GetValue("ProgId") is string chosen)
            {
                using var command = Registry.ClassesRoot.OpenSubKey($@"{chosen}\shell\open\command");
                commands.Add(command?.GetValue(null) as string);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // What was found until then has to do.
        }

        return [.. commands.Select(c => c is null ? null : FolderOf(c)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The folder of the program in a command as the registry has it; null: there is none, or it is one many programs share.</summary>
    internal static string? FolderOf(string command)
    {
        var text = Environment.ExpandEnvironmentVariables(command.Trim());
        var end = text.StartsWith('"') ? text.IndexOf('"', 1) : text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase) is >= 0 and var at ? at + 4 : -1;
        if (end < 0) return null;

        var file = text[..end].Trim('"');
        if (!Path.IsPathFullyQualified(file) || Path.GetDirectoryName(file) is not { } folder || Path.GetDirectoryName(folder) is null) return null;

        // Windows' own folder has cmd in it.
        string[] shared = [Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)];
        return IsIn(file, Environment.GetFolderPath(Environment.SpecialFolder.Windows)) || shared.Contains(folder, StringComparer.OrdinalIgnoreCase) ? null : folder;
    }

    // The handle of what was started; the caller closes it.
    private static SafeProcessHandle Create(string id, string program, string commandLine, string folder, string environment, string outputFile, bool isNew)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outputFile)!);
        using var output = File.OpenHandle(outputFile, isNew ? FileMode.Create : FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete | FileShare.Inheritable);

        if (!isNew && !SetFilePointerEx(output, 0, 0, FromTheEnd)) throw new Win32Exception();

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
            const uint Flags = ExtendedStartup | UnicodeEnvironment | NoWindow;

            // Whatever has put Studio into a job of its own may end that with Studio. Not every job lets go.
            if (!Create(Flags | Breakaway, out var started) && (Marshal.GetLastPInvokeError() != AccessDenied || !Create(Flags, out started))) throw new Win32Exception();

            CloseHandle(started.Thread);
            return new SafeProcessHandle(started.Process, ownsHandle: true);

            bool Create(uint flags, out ProcessInformation process) =>
                CreateProcess(program, new StringBuilder(commandLine), 0, 0, true, flags, environment, folder, ref startup, out process);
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
    private static string VariablesFor(IReadOnlyDictionary<string, string?> changed, string? pathFirst)
    {
        var all = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry variable in Environment.GetEnvironmentVariables())
        {
            if (variable.Key is string name && !IsStudiosOwn(name)) all[name] = variable.Value as string ?? "";
        }

        foreach (var (name, value) in changed)
        {
            if (value is null) all.Remove(name);
            else all[name] = value;
        }

        if (pathFirst is { } first) all["PATH"] = all.TryGetValue("PATH", out var path) ? $"{first};{path}" : first;
        return string.Concat(all.Select(v => $"{v.Key}={v.Value}\0")) + "\0";
    }

    // Windows sets a process's own handle when it has ended.
    private sealed class ProcessWait : WaitHandle
    {
        public ProcessWait(SafeProcessHandle process) => SafeWaitHandle = new SafeWaitHandle(process.DangerousGetHandle(), ownsHandle: false);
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

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public uint Size, Usage, Id;
        public nuint Heap;
        public uint Module, Threads, Parent;
        public int Priority;
        public uint Flags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string File;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateJobObject(ref SecurityAttributes attributes, string name);

    [DllImport("kernel32.dll", EntryPoint = "OpenJobObjectW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle OpenJobObject(uint access, bool isInherited, string name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateJobObject(SafeFileHandle job, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool QueryInformationJobObject(SafeFileHandle job, int what, nint answer, uint length, nint returned);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool IsProcessInJob(SafeProcessHandle process, SafeFileHandle job, out bool isIn);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(SafeProcessHandle process, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessTimes(SafeProcessHandle process, out long created, out long ended, out long kernel, out long user);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeFileHandle CreateToolhelp32Snapshot(uint what, uint processId);

    [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32First(SafeFileHandle all, ref ProcessEntry entry);

    [DllImport("kernel32.dll", EntryPoint = "Process32NextW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32Next(SafeFileHandle all, ref ProcessEntry entry);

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

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(SafeProcessHandle process, out uint code);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFilePointerEx(SafeFileHandle file, long distance, nint position, int from);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool isInherited, uint processId);

    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, [Out] char[] path, ref uint length);
}
