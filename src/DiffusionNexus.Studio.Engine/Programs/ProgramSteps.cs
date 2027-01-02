using DiffusionNexus.Installer.SDK.Models.Installation;
using DiffusionNexus.Installer.SDK.Services;
using DiffusionNexus.Studio.Engine.Installing;

namespace DiffusionNexus.Studio.Engine.Programs;

/// <summary>The SDK's steps in Studio's words: "{words} did not work." is a sentence too.</summary>
internal static class ProgramSteps
{
    public static string Of(InstallationStep step, string program) => step switch
    {
        InstallationStep.GitSetup => "Looking for Git",
        InstallationStep.NodeJsSetup => "Looking for Node.js",
        InstallationStep.PythonCheck or InstallationStep.InstallPythonEmbedded => "Getting Python",
        InstallationStep.InstallUv => "Getting uv, which sets Python up",
        InstallationStep.CloneMainRepository => $"Fetching {program}",
        InstallationStep.CloneAdditionalRepositories => "Fetching its custom nodes",
        InstallationStep.CreateVirtualEnvironment => "Setting up its own Python",
        InstallationStep.VcRuntimeSetup => "Looking for the Visual C++ runtime",
        InstallationStep.InstallTorch => "Installing PyTorch",
        InstallationStep.InstallTriton => "Installing Triton",
        InstallationStep.InstallSageAttention => "Installing SageAttention",
        InstallationStep.InstallRequirements or InstallationStep.InstallPoetryCore or InstallationStep.InstallClip or InstallationStep.InstallLlamaCpp
            or InstallationStep.ReapplySupplementaryPins or InstallationStep.UvSync => "Installing the packages it needs",
        InstallationStep.PatchA1111Repos => "Repairing addresses that are gone",
        InstallationStep.RunInitialSetup => "Setting it up for its first start",
        InstallationStep.BuildAIToolkitUI => "Fetching the parts of its page",
        InstallationStep.DownloadModels or InstallationStep.DownloadHuggingFaceModels => "Downloading its model",
        InstallationStep.PostInstall => "Writing its start scripts",
        _ => "Finishing"
    };

    // By the names the SDK's report has for its steps: there are no others. A test compares them with the SDK.
    internal static readonly IReadOnlyDictionary<InstallationStep, string> Reported = new Dictionary<InstallationStep, string>(SdkSteps.Names)
    {
        [InstallationStep.BuildAIToolkitUI] = "Building AI-Toolkit UI",
        [InstallationStep.DownloadHuggingFaceModels] = "Downloading models from HuggingFace",
        [InstallationStep.PostInstall] = "Running post-installation tasks",
        [InstallationStep.RunInitialSetup] = "Running initial setup (launch.py --exit)",
        [InstallationStep.PatchA1111Repos] = "Patching A1111 repositories"
    };

    /// <summary>What is missing when this did not work, for "Ready, but … could not be installed".</summary>
    public static string MissingOf(InstallReportEntry row)
    {
        const string Node = "Installing custom node ", Other = "Installing ";
        if (row.PlannedOperation.StartsWith(Node, StringComparison.Ordinal)) return row.PlannedOperation[Node.Length..];

        return Reported.FirstOrDefault(r => r.Value == row.PlannedOperation).Key switch
        {
            InstallationStep.VcRuntimeSetup => "Microsoft's Visual C++ runtime",
            InstallationStep.BuildAIToolkitUI => "a part of its page",
            InstallationStep.DownloadHuggingFaceModels => "its model",
            InstallationStep.PostInstall => "a start script",
            InstallationStep.RunInitialSetup => "a part of its first set-up",
            InstallationStep.PatchA1111Repos => "a repair of its addresses",
            _ => row.PlannedOperation.StartsWith(Other, StringComparison.Ordinal) ? row.PlannedOperation[Other.Length..] : row.PlannedOperation
        };
    }
}
