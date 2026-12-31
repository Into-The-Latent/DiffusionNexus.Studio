using DiffusionNexus.Studio.Core.Installations;

namespace DiffusionNexus.Studio.Data.Legacy;

/// <summary>One row of the old app's Installer Manager.</summary>
/// <param name="Script">What it was started with, as the old app has it; null: it chose by itself.</param>
/// <param name="IsDefault">The one of its kind the old app used.</param>
public sealed record LegacyInstallation(string Name, string Folder, InstallationKind Kind, string? Script, bool IsDefault);

/// <summary>Reads the old app's list of installations (#166) from its own file, which is not changed. The table is optional, as the gallery's are.</summary>
public static class LegacyInstallations
{
    // The old app's numbers (its InstallerType). 9 is its own engine.
    private const int Core = 9;

    private static readonly InstallationKind[] Kinds =
    [
        InstallationKind.Other, InstallationKind.Automatic1111, InstallationKind.Forge, InstallationKind.ComfyUi, InstallationKind.Fooocus, InstallationKind.InvokeAi, InstallationKind.FluxGym,
        InstallationKind.SwarmUi, InstallationKind.AiToolkit
    ];

    /// <summary>None when there is no such file or no such list. Throws when the file cannot be read.</summary>
    public static async Task<IReadOnlyList<LegacyInstallation>> ReadAsync(string path, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return [];

        await using var database = await ReadOnlyDatabase.OpenAsync(path, ct);
        await using var command = database.Connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM pragma_table_info('InstallerPackages') WHERE name IN ('Name', 'InstallationPath', 'Type', 'ExecutablePath', 'IsDefault', 'IsAppManaged');";
        if (Convert.ToInt32(await command.ExecuteScalarAsync(ct)) != 6) return [];

        command.CommandText = """
            SELECT "Name", "InstallationPath", "Type", "ExecutablePath", "IsDefault" FROM "InstallerPackages"
            WHERE "IsAppManaged" = 0 AND "Type" <> $core AND TRIM("InstallationPath") <> '' ORDER BY "Id";
            """;
        command.Parameters.AddWithValue("$core", Core);
        List<LegacyInstallation> found = [];
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var script = reader.IsDBNull(3) ? null : reader.GetString(3).Trim();
            found.Add(new LegacyInstallation(
                reader.GetString(0), reader.GetString(1), Kinds.ElementAtOrDefault((int)Math.Clamp(reader.GetInt64(2), -1, 99)), string.IsNullOrEmpty(script) ? null : script, reader.GetBoolean(4)));
        }

        return found;
    }
}
