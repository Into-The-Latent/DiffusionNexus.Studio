using DiffusionNexus.Installer.SDK.Models.Configuration;
using DiffusionNexus.Installer.SDK.Models.Installation;
using DiffusionNexus.Installer.SDK.Services;
using SdkLogLevel = DiffusionNexus.Installer.SDK.Models.Enums.LogLevel;

namespace DiffusionNexus.Studio.Engine.Programs;

/// <param name="Configuration">The entry itself, for the SDK. A copy of the caller's own.</param>
/// <param name="Catalog">For a line of the log.</param>
internal sealed record ProgramEntry(InstallationConfiguration Configuration, ProgramKind Kind, string Catalog);

/// <summary>All that Studio asks of the Installer SDK for the programs. An interface so that no test installs anything.</summary>
internal interface IProgramSdk
{
    /// <summary>One for each kind, in the order they are shown.</summary>
    Task<IReadOnlyList<ProgramEntry>> ProgramsAsync(CancellationToken ct);

    bool HasGit { get; }

    bool HasNode { get; }

    bool NeedsVcRuntime { get; }

    Task<bool> HasPythonAsync(string version, CancellationToken ct);

    /// <summary>Installs it into <paramref name="folder"/>. A stop is an answer that says so, no exception.</summary>
    /// <param name="step">Before each of the SDK's steps, in its order, and once after the last.</param>
    /// <param name="row">What the SDK reports as done, skipped or failed.</param>
    /// <param name="line">What it and its programs print.</param>
    Task<InstallationResult> InstallProgramAsync(
        ProgramEntry entry, string folder, bool isForProcessor, Action<InstallationProgress> step, Action<InstallReportEntry> row, Action<SdkLogLevel, string> line, CancellationToken ct);

    /// <summary>Takes the folder's line out of the user's Git settings again, where the installation wrote it.</summary>
    Task ForgetSafeDirectoryAsync(string folder, CancellationToken ct);
}
