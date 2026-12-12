namespace DiffusionNexus.Studio.Data;

/// <summary>Where the library keeps its files. The app passes <c>StudioPaths</c>; tests pass temp paths.</summary>
/// <param name="DatabaseFile">Studio's own database, created on first start.</param>
/// <param name="ThumbnailFolder">The folder of the thumbnail files.</param>
/// <param name="LegacyDefaultDatabaseFile">
/// Where the old app's database is looked for first. Null means
/// <c>%LocalAppData%\DiffusionNexus\Data\Diffusion_Nexus-core.db</c>.
/// </param>
public sealed record StudioDataOptions(string DatabaseFile, string ThumbnailFolder, string? LegacyDefaultDatabaseFile = null);
