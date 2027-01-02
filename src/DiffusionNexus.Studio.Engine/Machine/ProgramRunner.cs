using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using DiffusionNexus.Installer.SDK.Services;

namespace DiffusionNexus.Studio.Engine.Machine;

/// <summary>
/// How the SDK's installation runs git, pip and the rest in Studio: as the SDK's own runner does it (its answers are the same), but every program is one
/// of <see cref="ChildProcesses"/> and ends with Studio.
/// </summary>
internal sealed partial class ProgramRunner(ChildProcesses children) : IProcessRunner
{
    private static readonly string[] Setups = ["GitInstaller.exe", "vc_redist.x64.exe", "winget", "winget.exe"];

    // For finding a program in the PATH, as the SDK looks for it.
    private readonly ProcessRunner _sdk = new();

    /// <summary>
    /// An installer of something Windows itself keeps (Git, Node.js, the Visual C++ runtime, a Python from python.org). It is never ended in the middle, not by "Stop" and not with Studio:
    /// that would leave the PC half changed.
    /// </summary>
    internal static bool IsSetup(string program) =>
        Path.GetFileName(program) is var name && (Setups.Contains(name, StringComparer.OrdinalIgnoreCase) || PythonSetup().IsMatch(name));

    [GeneratedRegex(@"^python-[0-9.]+-amd64\.exe$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PythonSetup();

    public Task<ProcessResult> RunAsync(ProcessRunOptions options, CancellationToken cancellationToken = default) =>
        RunWithOutputAsync(options, null, null, cancellationToken);

    public async Task<ProcessResult> RunWithOutputAsync(
        ProcessRunOptions options, Action<string>? onOutput = null, Action<string>? onError = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();

        var isSetup = IsSetup(options.FileName);
        var process = new Process { StartInfo = StartInfo(options) };
        try
        {
            process.Start();
            if (!isSetup) children.Add(process);

            StringBuilder output = new(), errors = new();
            var reading = Task.WhenAll(
                ReadAsync(process.StandardOutput, false, output, onOutput), ReadAsync(process.StandardError, options.SplitStderrOnCarriageReturn, errors, onError));

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (options.Timeout is { } most) limit.CancelAfter(most);

            try
            {
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);

                // Something it started may hold its output for as long as it likes.
                await reading.WaitAsync(limit.Token).ConfigureAwait(false);
                return new ProcessResult { ExitCode = process.ExitCode, StandardOutput = TextOf(output), StandardError = TextOf(errors) };
            }
            catch (OperationCanceledException)
            {
                int? code = process.HasExited ? process.ExitCode : null;
                if (!isSetup)
                {
                    End(process);

                    // What it still said. Not for long: a grandchild may hold the pipe.
                    await Task.WhenAny(reading, Task.Delay(TimeSpan.FromSeconds(2), CancellationToken.None)).ConfigureAwait(false);
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (code is { } itsOwn) return new ProcessResult { ExitCode = itsOwn, StandardOutput = TextOf(output), StandardError = TextOf(errors) };

                // Too slow is a failure, never a stop: the SDK would take the one for the other.
                return new ProcessResult
                {
                    ExitCode = -1, StandardOutput = TextOf(output), StandardError = $"Process timed out after {options.Timeout?.TotalSeconds}s. {TextOf(errors)}"
                };
            }
        }
        finally
        {
            process.Dispose();
        }
    }

    public bool IsExecutableInPath(string executableName) => _sdk.IsExecutableInPath(executableName);

    public string? GetExecutablePath(string executableName) => _sdk.GetExecutablePath(executableName);

    private static ProcessStartInfo StartInfo(ProcessRunOptions options)
    {
        var info = new ProcessStartInfo(options.FileName, options.Arguments)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
            StandardOutputEncoding = options.OutputEncoding, StandardErrorEncoding = options.OutputEncoding,
        };
        if (!string.IsNullOrWhiteSpace(options.WorkingDirectory)) info.WorkingDirectory = options.WorkingDirectory;
        foreach (var (name, value) in options.EnvironmentVariables ?? new Dictionary<string, string>()) info.Environment[name] = value;
        return info;
    }

    // Until the pipe is closed, also after nobody waits for it any more: a program whose pipe nobody reads stands still.
    private static async Task ReadAsync(StreamReader reader, bool splitAtReturn, StringBuilder all, Action<string>? seen)
    {
        try
        {
            if (!splitAtReturn)
            {
                while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line) Take(line);
                return;
            }

            var buffer = new char[4096];
            var part = new StringBuilder();
            int count;
            while ((count = await reader.ReadAsync(buffer).ConfigureAwait(false)) > 0)
            {
                foreach (var c in buffer.AsSpan(0, count))
                {
                    if (c is not ('\r' or '\n')) part.Append(c);
                    else End();
                }
            }

            End();

            void End()
            {
                if (part.Length > 0) Take(part.ToString());
                part.Clear();
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The program was ended and its pipe went with it.
        }

        void Take(string line)
        {
            lock (all) all.AppendLine(line);
            seen?.Invoke(line);
        }
    }

    private static string TextOf(StringBuilder text)
    {
        lock (text) return text.ToString().TrimEnd();
    }

    private static void End(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException)
        {
            // It has ended by itself.
        }
    }
}
