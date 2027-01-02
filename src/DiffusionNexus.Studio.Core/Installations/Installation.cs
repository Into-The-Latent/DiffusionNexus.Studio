namespace DiffusionNexus.Studio.Core.Installations;

/// <summary>What an installation is. The names stand in the settings file.</summary>
public enum InstallationKind
{
    /// <summary>Something Studio does not know: it can be started and stopped all the same.</summary>
    Other,
    AiToolkit,
    ComfyUi,
    Forge,
    Automatic1111,
    Fooocus,
    InvokeAi,
    SwarmUi,
    FluxGym,
    AceStep
}

/// <summary>An AI program of the user's on this PC (#166).</summary>
/// <param name="Id">Studio's own, for as long as the entry is in the list.</param>
/// <param name="Script">What starts it, from its folder on ("..\run.bat" is one up). Null: Studio starts it directly, which only an AI-Toolkit can.</param>
/// <param name="IsForTraining">"Train with AI-Toolkit…" uses this one. At most one in the list.</param>
public sealed record Installation(string Id, string Name, string Folder, InstallationKind Kind, string? Script, bool IsForTraining = false);

/// <summary>Why a program cannot be started or changed, as a sentence for the page.</summary>
public sealed class InstallationException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>What the kinds are called, and what they are for.</summary>
public static class InstallationKinds
{
    public static string Name(InstallationKind kind) => kind switch
    {
        InstallationKind.AiToolkit => "AI-Toolkit",
        InstallationKind.ComfyUi => "ComfyUI",
        InstallationKind.Forge => "Stable Diffusion WebUI Forge",
        InstallationKind.Automatic1111 => "Stable Diffusion WebUI (Automatic1111)",
        InstallationKind.Fooocus => "Fooocus",
        InstallationKind.InvokeAi => "InvokeAI",
        InstallationKind.SwarmUi => "SwarmUI",
        InstallationKind.FluxGym => "FluxGym",
        InstallationKind.AceStep => "ACE-Step",
        _ => "Something else"
    };

    public static string Purpose(InstallationKind kind) => kind switch
    {
        InstallationKind.AiToolkit or InstallationKind.FluxGym => "Trains LoRAs",
        InstallationKind.ComfyUi or InstallationKind.SwarmUi => "Makes pictures and videos",
        InstallationKind.AceStep => "Makes music",
        InstallationKind.Other => "Something Studio does not know",
        _ => "Makes pictures"
    };
}
