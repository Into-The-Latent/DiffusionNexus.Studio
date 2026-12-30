using DiffusionNexus.Installer.SDK.Models.History;
using DiffusionNexus.Studio.Electron.Services.Installs;

namespace DiffusionNexus.Studio.Electron.Components.Pages.InstallerManager;

/// <summary>What the list and a run's own page share of how a run looks (#25).</summary>
internal static class RunLook
{
    /// <summary>The colour of a run's badge.</summary>
    public static string Of(InstallRunStatus status) => status switch
    {
        InstallRunStatus.Completed => "ok",
        InstallRunStatus.Failed => "bad",
        InstallRunStatus.CompletedWithProblems => "warn",
        _ => "grey",
    };

    /// <summary>Why its folder cannot be opened; null: it can, or nothing is known yet.</summary>
    public static string? Of(RunFolder folder) => folder switch
    {
        RunFolder.Gone => "This folder does not exist.",
        RunFolder.Away => "This folder cannot be reached right now.",
        _ => null,
    };
}
