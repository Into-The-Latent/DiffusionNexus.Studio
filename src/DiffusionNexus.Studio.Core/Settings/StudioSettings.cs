namespace DiffusionNexus.Studio.Core.Settings;

/// <summary>What Studio keeps in its settings file.</summary>
public sealed record StudioSettings(UpdateChannel Channel);

/// <summary>A load result. <paramref name="WasReset"/>: the file existed but could not be used, so defaults apply.</summary>
public sealed record SettingsLoad(StudioSettings Settings, bool WasReset);

public interface IStudioSettingsStore
{
    /// <summary>Never throws for a missing, unreadable or invalid file: those load as defaults.</summary>
    Task<SettingsLoad> LoadAsync(CancellationToken ct = default);

    /// <summary>Throws when the file cannot be written; the caller decides what that means.</summary>
    Task SaveAsync(StudioSettings settings, CancellationToken ct = default);
}

public static class StudioPaths
{
    /// <summary><c>%LocalAppData%\DiffusionNexus.Studio\settings.json</c>. Per app: the installer keeps its own.</summary>
    public static string SettingsFile { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DiffusionNexus.Studio",
        "settings.json");
}
