using DiffusionNexus.Studio.Core.Content;

namespace DiffusionNexus.Studio.Core.Settings;

/// <summary>What Studio keeps in its settings file.</summary>
/// <param name="Channel">The update channel the user picked.</param>
/// <param name="SidebarCollapsed">Whether the sidebar shows only its icons (slice 2). Absent in slice 1 files: open.</param>
/// <param name="ContentMode">The SFW / NSFW mode it was left in (slice 3). Missing or unusable: SFW.</param>
/// <param name="StartMode">The mode Studio starts in (slice 3). Missing: as it was left. There but unusable: SFW.</param>
public sealed record StudioSettings(
    UpdateChannel Channel,
    bool SidebarCollapsed = false,
    ContentMode ContentMode = ContentMode.Sfw,
    StartMode StartMode = StartMode.AsLeft);

/// <summary>A load result. <paramref name="WasReset"/>: the file, or the channel in it, could not be used, so Stable applies.</summary>
public sealed record SettingsLoad(StudioSettings Settings, bool WasReset);

public interface IStudioSettingsStore
{
    /// <summary>Never throws for a missing, unreadable or invalid file: those load as defaults.</summary>
    Task<SettingsLoad> LoadAsync(CancellationToken ct = default);

    // One save per field, each writing only its own key under one lock: the update channel and the
    // sidebar state are saved by different services and must never overwrite each other, also not
    // when a field holds a value this build cannot read. Both throw when the file cannot be read or
    // written; the caller decides what that means. A file that is there but unusable is replaced only
    // by a channel save; a sidebar save throws InvalidDataException instead.

    Task SaveChannelAsync(UpdateChannel channel, CancellationToken ct = default);

    Task SaveSidebarCollapsedAsync(bool collapsed, CancellationToken ct = default);

    Task SaveContentModeAsync(ContentMode mode, CancellationToken ct = default);

    Task SaveStartModeAsync(StartMode start, CancellationToken ct = default);
}

public static class StudioPaths
{
    // First, so the properties below are initialized after it.
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DiffusionNexus.Studio");

    /// <summary><c>%LocalAppData%\DiffusionNexus.Studio\settings.json</c>. Per app: the installer keeps its own.</summary>
    public static string SettingsFile { get; } = Path.Combine(Folder, "settings.json");

    /// <summary><c>%LocalAppData%\DiffusionNexus.Studio\studio.db</c>: Studio's own library database.</summary>
    public static string DatabaseFile { get; } = Path.Combine(Folder, "studio.db");

    /// <summary><c>%LocalAppData%\DiffusionNexus.Studio\cache\thumbnails</c>: the library's thumbnail files.</summary>
    public static string ThumbnailFolder { get; } = Path.Combine(Folder, "cache", "thumbnails");
}
