using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Legacy;
using DiffusionNexus.Studio.Downloads;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Electron.Services.Installs;

/// <inheritdoc/>
/// <param name="database">Where the old app's database is, by the import's rule.</param>
/// <param name="ownDataFolder">A run with a data folder of its own never reads the usual place (<see cref="OldAppFolder"/>).</param>
public sealed class OldInstallations(
    IStudioSettingsStore store, Func<Task<string>> database, Func<string, Task<IReadOnlyList<LegacyInstallation>>> read, bool ownDataFolder, string localAppData,
    ILogger<OldInstallations>? logger = null) : IOldInstallations
{
    private readonly ILogger _log = logger ?? NullLogger<OldInstallations>.Instance;

    public Task<IReadOnlyList<Installation>> FindAsync() => Task.Run<IReadOnlyList<Installation>>(async () =>
    {
        try
        {
            var load = await store.LoadAsync().ConfigureAwait(false);
            if (load.IsUnread || load.Settings.OldInstallationsSettled) return [];

            var path = await database().ConfigureAwait(false);
            if (OldAppFolder.Find(path, ownDataFolder, localAppData) is null) return [];

            List<Installation> found = [];
            foreach (var old in await read(path).ConfigureAwait(false))
            {
                var isKnown = load.Settings.Installations.Select(i => i.Folder).Concat(found.Select(f => f.Folder)).Any(f => FolderPaths.Same(f, old.Folder));
                if (!isKnown && Of(old) is { } installation) found.Add(installation);
            }

            return found;
        }
        catch (Exception ex)
        {
            _log.Warning("The old app's installations could not be read.", exception: ex);
            return [];
        }
    });

    public async Task SettleAsync()
    {
        try
        {
            await store.SaveOldInstallationsSettledAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            throw new InstallationException($"The settings could not be saved: {ex.Message}", ex);
        }
    }

    // Null: it is not there, or nothing in it starts it.
    private static Installation? Of(LegacyInstallation old)
    {
        var folder = old.Folder.Trim();
        if (!Path.IsPathFullyQualified(folder) || !Directory.Exists(folder)) return null;

        folder = Path.TrimEndingDirectorySeparator(folder);
        var look = InstallationFolder.Look(folder);
        var kind = old.Kind == InstallationKind.Other ? look.Kind : old.Kind;

        // The old app opened a window for AI-Toolkit's script. Studio needs neither.
        var isDirect = kind == InstallationKind.AiToolkit && look.CanStartDirectly;
        var script = isDirect ? null : look.Scripts.FirstOrDefault(s => string.Equals(s, old.Script, StringComparison.OrdinalIgnoreCase)) ?? look.Scripts.FirstOrDefault();
        if (script is null && !isDirect) return null;

        var name = string.IsNullOrWhiteSpace(old.Name) ? Path.GetFileName(folder) : old.Name.Trim();
        return new Installation("", name, folder, kind, script, old.IsDefault && kind == InstallationKind.AiToolkit);
    }
}
