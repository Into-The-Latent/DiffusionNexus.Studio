using DiffusionNexus.Installer.SDK.Models.Configuration;
using DiffusionNexus.Studio.Core.Installations;

namespace DiffusionNexus.Studio.Engine.Programs;

/// <summary>What Studio knows of a program beside its entry in the catalog.</summary>
/// <param name="FolderName">
/// What its folder is called. Never the repository's own name: the SDK takes a folder of that name for the program itself and installs one folder higher.
/// </param>
/// <param name="Repository">The folder the SDK makes in it.</param>
/// <param name="Gigabytes">
/// What it takes, with room to spare. Measured on 2027-01-02 on the owner's PC: AI-Toolkit 9.9, ComfyUI 6.6, Forge 8.5. The others are estimates; ACE-Step's
/// has its model in it, which comes with the installation.
/// </param>
internal sealed record ProgramKind(
    InstallationKind Kind, string Name, string Short, string About, string FolderName, string Repository, double Gigabytes, bool NeedsNode = false, bool NeedsVcRuntime = false, bool NeedsOwnPython = false)
{
    /// <summary>In the order they are shown.</summary>
    private static readonly (RepositoryType Type, ProgramKind Kind)[] All =
    [
        (RepositoryType.AIToolkit, new(
            InstallationKind.AiToolkit, "AI-Toolkit", "Trains LoRAs", "Trains LoRAs from your own pictures. Studio hands your datasets to it.", "Toolkit", "AI-Toolkit", 10.5, NeedsNode: true, NeedsVcRuntime: true)),
        (RepositoryType.ComfyUI, new(
            InstallationKind.ComfyUi, "ComfyUI", "Empty, with its Manager", "Makes pictures and videos with workflows you can change. Comes with its Manager and without models.", "Comfy", "ComfyUI", 7, NeedsVcRuntime: true)),
        (RepositoryType.Forge, new(
            InstallationKind.Forge, "Forge", "Pictures, an easy page", "Makes pictures on a simple page, and needs less graphics memory than Automatic1111. Comes without models.", "Forge", "stable-diffusion-webui-forge", 9)),
        (RepositoryType.A1111, new(
            InstallationKind.Automatic1111, "Automatic1111", "Pictures, the classic page", "The classic page for Stable Diffusion, with the most extensions. Comes without models.", "Automatic1111", "stable-diffusion-webui", 9,
            NeedsOwnPython: true)),
        (RepositoryType.Fooocus, new(
            InstallationKind.Fooocus, "Fooocus", "Pictures, few settings", "Makes SDXL pictures from a prompt alone, with hardly any settings. Fetches its model at the first start.", "Fooocus-App", "Fooocus", 7)),
        (RepositoryType.AceStep, new(
            InstallationKind.AceStep, "ACE-Step 1.5", "Music from text", "Makes whole songs from a description or from lyrics. Its model comes with it.", "ACE-Step", "ACE-Step-1.5", 28))
    ];

    /// <summary>Null: Studio does not install it.</summary>
    public static ProgramKind? Of(RepositoryType type) => Array.Find(All, k => k.Type == type).Kind;

    /// <summary>Null: Studio does not install it.</summary>
    public static ProgramKind? Of(InstallationKind kind) => Array.Find(All, k => k.Kind.Kind == kind).Kind;

    public static int OrderOf(RepositoryType type) => Array.FindIndex(All, k => k.Type == type);

    public long Bytes => (long)(Gigabytes * (1L << 30));
}
