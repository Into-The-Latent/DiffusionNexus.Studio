using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Core.Installations.Updating;

namespace DiffusionNexus.Studio.Electron.Services.Installs;

/// <summary>Git, Python, pip and uv of this PC for one update (#169). What they write goes into the file the console shows.</summary>
/// <param name="id">Of the job they run in.</param>
/// <param name="output">Null for a look, which nobody watches.</param>
internal sealed class UpdateTools(IStartedPrograms programs, string id, string? output, Action<string>? onStep) : IUpdateTools
{
    public async Task<ToolAnswer> AskAsync(ToolCall call, CancellationToken cancellationToken)
    {
        if (Find(call.Program) is not { } program) return ToolAnswer.Missing;

        var start = new ProcessStartInfo(program)
        {
            WorkingDirectory = call.Folder, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in call.Arguments) start.ArgumentList.Add(argument);
        foreach (var name in start.Environment.Keys.Where(WindowsStartedPrograms.IsStudiosOwn).ToList()) start.Environment.Remove(name);
        foreach (var (name, value) in call.Variables)
        {
            if (value is null) start.Environment.Remove(name);
            else start.Environment[name] = value;
        }

        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            return new ToolAnswer(-1, "", ex.Message);
        }

        process.StandardInput.Close();
        var (said, error) = (process.StandardOutput.ReadToEndAsync(cancellationToken), process.StandardError.ReadToEndAsync(cancellationToken));
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return new ToolAnswer(process.ExitCode, await said.ConfigureAwait(false), await error.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or AggregateException) { }

            throw;
        }
    }

    public async Task<ToolAnswer> RunAsync(ToolCall call, CancellationToken cancellationToken)
    {
        if (output is null) return await AskAsync(call, cancellationToken).ConfigureAwait(false);
        if (Find(call.Program) is not { } program) return ToolAnswer.Missing;

        Tell($"> {Path.GetFileNameWithoutExtension(program)} {string.Join(' ', call.Arguments)}");
        var before = new FileInfo(output).Length;
        try
        {
            var code = await programs.RunAsync(id, program, call, output, cancellationToken).ConfigureAwait(false);
            return new ToolAnswer(code, Written(before), "");
        }
        catch (InstallationException ex)
        {
            Tell(ex.Message);
            return new ToolAnswer(-1, "", ex.Message);
        }
    }

    public void Step(string words)
    {
        Tell($"{Environment.NewLine}=== {words} ===");
        onStep?.Invoke(words);
    }

    public void Tell(string text)
    {
        if (output is null) return;

        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        using var file = new StreamWriter(new FileStream(output, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete));
        file.WriteLine(text);
    }

    private string Written(long from)
    {
        using var file = new FileStream(output!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        file.Position = Math.Min(from, file.Length);
        using var text = new StreamReader(file, Encoding.UTF8);
        return text.ReadToEnd();
    }

    /// <summary>Where it is; null: nowhere. Never in the folder of an installation: Windows itself would look there first.</summary>
    internal static string? Find(string program)
    {
        if (Path.IsPathFullyQualified(program)) return File.Exists(program) ? program : null;

        var file = $"{program}.exe";
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(f => f.Trim('"'))
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "cmd"))
            .Where(f => f.IndexOfAny(Path.GetInvalidPathChars()) < 0 && Path.IsPathFullyQualified(f)).Select(f => Path.Combine(f, file)).FirstOrDefault(File.Exists);
    }
}
