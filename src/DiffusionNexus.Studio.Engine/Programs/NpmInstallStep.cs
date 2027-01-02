using DiffusionNexus.Installer.SDK.Services;
using DiffusionNexus.Installer.SDK.Services.Installation;

namespace DiffusionNexus.Studio.Engine.Programs;

/// <summary>
/// Fetches the parts of AI-Toolkit's page, in place of the SDK's own step (2.9.0). That one starts npm by itself: it would go on after "Stop" and after Studio was
/// closed, with the folder's files open, and it reads npm's two outputs one after the other, so a talkative npm can stand still for ever.
/// </summary>
/// <param name="findNpm">Null: where it is in this PC's search path.</param>
internal sealed class NpmInstallStep(IProcessRunner programs, Func<string?>? findNpm = null) : InstallationStepHandlerBase
{
    private readonly Func<string?> _findNpm = findNpm ?? Find;

    public override InstallationStep Step => InstallationStep.BuildAIToolkitUI;

    public override async Task<InstallationStepResult> ExecuteAsync(InstallationContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        var page = Path.Combine(context.GetRepositoryPath(), "ui");
        if (!Directory.Exists(page)) return Failure("AI-Toolkit came without its page.");

        // No reason to end it: AI-Toolkit fetches what is missing itself when it is started.
        if (_findNpm() is not { } npm) return Failure("npm was not found. It comes with Node.js.", shouldContinue: true);

        LogCommand(context, $"\"{npm}\" install", page);
        var result = await programs.RunWithOutputAsync(
            new ProcessRunOptions { FileName = npm, Arguments = "install", WorkingDirectory = page }, line => LogInfo(context, line), line => LogInfo(context, line), cancellationToken)
            .ConfigureAwait(false);
        return result.IsSuccess ? Success("AI-Toolkit's page is ready.") : Failure($"npm ended with code {result.ExitCode}.", shouldContinue: true);
    }

    private static string? Find() =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)

            // One of a project is for that project.
            .Where(f => !f.Contains("node_modules", StringComparison.OrdinalIgnoreCase))
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs"))
            .Select(f => f.Trim('"')).Where(Path.IsPathFullyQualified).Select(f => Path.Combine(f, "npm.cmd")).FirstOrDefault(File.Exists);
}
