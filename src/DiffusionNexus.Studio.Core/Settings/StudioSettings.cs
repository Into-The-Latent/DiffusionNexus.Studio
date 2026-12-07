namespace DiffusionNexus.Studio.Core.Settings;

/// <summary>What Studio keeps in its settings file.</summary>
/// <param name="Channel">The update channel the user picked.</param>
/// <param name="SidebarCollapsed">Whether the sidebar shows only its icons (slice 2). Absent in slice 1 files: open.</param>
public sealed record StudioSettings(UpdateChannel Channel, bool SidebarCollapsed = false);

/// <summary>A load result. <paramref name="WasReset"/>: the channel in the file could not be used, so Stable applies.</summary>
public sealed record SettingsLoad(StudioSettings Settings, bool WasReset);

public interface IStudioSettingsStore
{
    /// <summary>Never throws for a missing, unreadable or invalid file: those load as defaults.</summary>
    Task<SettingsLoad> LoadAsync(CancellationToken ct = default);

    /// <summary>
    /// Loads the file, applies <paramref name="change"/> and writes the result, all under one lock. The
    /// only way to write: each caller changes just its own field, so the update channel and the sidebar
    /// state, saved by different services, never overwrite each other. Throws when the file cannot be
    /// written; the caller decides what that means.
    /// </summary>
    Task UpdateAsync(Func<StudioSettings, StudioSettings> change, CancellationToken ct = default);
}

public static class StudioPaths
{
    /// <summary><c>%LocalAppData%\DiffusionNexus.Studio\settings.json</c>. Per app: the installer keeps its own.</summary>
    public static string SettingsFile { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DiffusionNexus.Studio",
        "settings.json");
}
