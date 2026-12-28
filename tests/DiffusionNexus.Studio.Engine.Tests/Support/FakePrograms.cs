using DiffusionNexus.Installer.SDK.Services;

namespace DiffusionNexus.Studio.Engine.Tests.Support;

/// <summary>Programs that are not run: the test says what each one answers.</summary>
internal sealed class FakePrograms : IProcessRunner
{
    public List<ProcessRunOptions> Runs { get; } = [];

    /// <summary>What a run answers. Null: there is no such program, as Windows says it.</summary>
    public Func<ProcessRunOptions, ProcessResult?> Answer { get; set; } = _ => null;

    public Task<ProcessResult> RunAsync(ProcessRunOptions options, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (Runs) Runs.Add(options);
        return Answer(options) is { } result
            ? Task.FromResult(result)
            : Task.FromException<ProcessResult>(new System.ComponentModel.Win32Exception(2));
    }

    public Task<ProcessResult> RunWithOutputAsync(
        ProcessRunOptions options, Action<string>? onOutput = null, Action<string>? onError = null, CancellationToken cancellationToken = default) =>
        RunAsync(options, cancellationToken);

    public bool IsExecutableInPath(string executableName) => false;

    public string? GetExecutablePath(string executableName) => null;

    public static ProcessResult Says(string output, int exitCode = 0) =>
        new() { ExitCode = exitCode, StandardOutput = output, StandardError = "" };
}
