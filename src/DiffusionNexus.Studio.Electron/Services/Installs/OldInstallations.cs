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
    private int _hasSaid;
    private readonly ILogger _log = logger ?? NullLogger<OldInstallations>.Instance;

    public Task<IReadOnlyList<OldInstallation>> FindAsync() => Task.Run<IReadOnlyList<OldInstallation>>(async () =>
    {
        try
        {
            var load = await store.LoadAsync().ConfigureAwait(false);
            if (load.IsUnread || load.Settings.OldInstallationsSettled) return [];

            var path = await database().ConfigureAwait(false);
            if (OldAppFolder.Find(path, ownDataFolder, localAppData) is null) return [];

            List<OldInstallation> found = [];
            foreach (var old in await read(path).ConfigureAwait(false))
            {
                var isKnown = load.Settings.Installations.Select(i => i.Folder).Concat(found.Select(f => f.Installation.Folder)).Any(f => FolderPaths.Same(f, old.Folder));
                if (!isKnown && Of(old) is { } installation) found.Add(installation);
            }

            return found;
        }
        catch (Exception ex)
        {
            // The page asks at every opening. Once is enough.
            if (Interlocked.Exchange(ref _hasSaid, 1) == 0) _log.Warning("The old app's installations could not be read.", exception: ex);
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
    private static OldInstallation? Of(LegacyInstallation old)
    {
        var folder = old.Folder.Trim();
        if (!Path.IsPathFullyQualified(folder) || !Directory.Exists(folder)) return null;

        folder = Path.TrimEndingDirectorySeparator(folder);
        var look = InstallationFolder.Look(folder);
        var kind = old.Kind == InstallationKind.Other ? look.Kind : old.Kind;

        // The old app opened a window for AI-Toolkit's script. Studio needs neither.
        var isDirect = kind == InstallationKind.AiToolkit && look.CanStartDirectly;
        var same = isDirect || old.Script is null ? null : look.Scripts.FirstOrDefault(s => IsSame(folder, s, old.Script));
        var script = isDirect ? null : same ?? look.Best;
        if (look.Scripts.Count == 0 && !isDirect) return null;

        var name = string.IsNullOrWhiteSpace(old.Name) ? Path.GetFileName(folder) : old.Name.Trim();
        return new OldInstallation(new Installation("", name, folder, kind, script, old.IsDefault && kind == InstallationKind.AiToolkit), script is not null && same is null && old.Script is not null, script is null && !isDirect);
    }

    // The old app has a whole path for one that was picked, and the bare name also for one that lies one folder up.
    private static bool IsSame(string folder, string script, string old)
    {
        try
        {
            var path = Path.GetFullPath(Path.Combine(folder, script));
            return new[] { old, Path.Combine("..", old) }.Any(o => string.Equals(Path.GetFullPath(Path.Combine(folder, o)), path, StringComparison.OrdinalIgnoreCase));
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
