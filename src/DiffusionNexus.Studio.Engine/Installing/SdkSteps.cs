using DiffusionNexus.Installer.SDK.Models.Installation;
using DiffusionNexus.Installer.SDK.Services;

namespace DiffusionNexus.Studio.Engine.Installing;

/// <summary>The SDK's many steps as the few the user sees, and the ones its report is asked about.</summary>
internal static class SdkSteps
{
    /// <summary>What the SDK's report calls them: it has no other name for a step. A test compares them with the SDK.</summary>
    public static readonly IReadOnlyDictionary<InstallationStep, string> Names = new Dictionary<InstallationStep, string>
    {
        [InstallationStep.VcRuntimeSetup] = "Checking the Visual C++ runtime",
        [InstallationStep.InstallTriton] = "Installing Triton",
        [InstallationStep.InstallSageAttention] = "Installing SageAttention",
        [InstallationStep.InstallLlamaCpp] = "Installing LlamaCpp",
    };

    private static readonly (InstallationStep Step, string Warning)[] NotNeeded =
    [
        (InstallationStep.InstallTriton, "Triton could not be installed; captions do not need it"),
        (InstallationStep.InstallSageAttention, "SageAttention could not be installed; captions do not need it"),
        (InstallationStep.VcRuntimeSetup, "The Visual C++ runtime could not be installed; the test caption shows whether it is missed"),
    ];

    /// <summary>Which of the seven steps it belongs to.</summary>
    public static int Of(InstallationStep step) => step switch
    {
        InstallationStep.GitSetup or InstallationStep.PythonCheck or InstallationStep.CloneMainRepository => 2,
        InstallationStep.CreateVirtualEnvironment or InstallationStep.VcRuntimeSetup => 3,
        InstallationStep.InstallTorch or InstallationStep.InstallTriton or InstallationStep.InstallSageAttention => 4,
        _ => 5,
    };

    /// <summary>What did not work and is not needed: the line for the log; null: this row is something else.</summary>
    public static string? WarningOf(InstallReportEntry row) =>
        row is { Outcome: InstallReportOutcome.Failed, Category: InstallReportCategory.Step }
            ? NotNeeded.FirstOrDefault(n => Names[n.Step] == row.PlannedOperation).Warning
            : null;

    /// <summary>
    /// What makes the engine useless although the SDK reports success: it goes on without the llama.cpp package or a node pack. The pack loads that package
    /// only when it writes, so asking the engine for its nodes would not show it.
    /// </summary>
    public static bool IsFatal(InstallReportEntry row) =>
        row.Outcome == InstallReportOutcome.Failed
        && (row.Category == InstallReportCategory.CustomNode || row.PlannedOperation == Names[InstallationStep.InstallLlamaCpp]);
}
