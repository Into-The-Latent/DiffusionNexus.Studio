using System.Security.Cryptography;
using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Data.Legacy;
using DiffusionNexus.Studio.Data.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Data.Tests.Legacy;

/// <summary>The old app's Installer Manager list (#166), read from made-up databases in its schema.</summary>
public sealed class LegacyInstallationsTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    // As the old app's migrations left the table.
    private const string Table = """
        CREATE TABLE "InstallerPackages" ("Id" INTEGER NOT NULL CONSTRAINT "PK_InstallerPackages" PRIMARY KEY AUTOINCREMENT, "Name" TEXT NOT NULL, "InstallationPath" TEXT NOT NULL,
        "Type" INTEGER NOT NULL, "Arguments" TEXT NOT NULL, "ExecutablePath" TEXT NULL, "IsDefault" INTEGER NOT NULL, "IsAppManaged" INTEGER NOT NULL);
        """;

    private string Database(params string[] rows)
    {
        var path = LegacyFixture.Create(_dir.Path, wal: true);
        using var connection = LegacyFixture.Open(path);
        LegacyFixture.Execute(connection, Table);
        foreach (var row in rows) LegacyFixture.Execute(connection, $"INSERT INTO \"InstallerPackages\" (Name, InstallationPath, Type, Arguments, ExecutablePath, IsDefault, IsAppManaged) VALUES ({row});");
        return path;
    }

    [Fact]
    public async Task ItsList_ComesInItsOrder_WithoutWhatTheAppMadeItself()
    {
        var path = Database(
            @"'Comfy', 'X:\C', 3, '', 'run.bat', 1, 0", @"'Trainer', 'X:\T', 8, '--x', NULL, 1, 0", @"'Own engine', 'X:\E', 3, '', NULL, 0, 1", @"'Core', 'X:\K', 9, '', NULL, 0, 0",
            @"'Future', 'X:\F', 77, '', '', 0, 0", @"'', 'X:\N', 2, '', NULL, 0, 0", @"'No folder', ' ', 2, '', NULL, 0, 0");
        var before = SHA256.HashData(File.ReadAllBytes(path));

        (await LegacyInstallations.ReadAsync(path, CancellationToken.None)).Should().Equal(
            new LegacyInstallation("Comfy", @"X:\C", InstallationKind.ComfyUi, "run.bat", true), new LegacyInstallation("Trainer", @"X:\T", InstallationKind.AiToolkit, null, true),
            new LegacyInstallation("Future", @"X:\F", InstallationKind.Other, null, false), new LegacyInstallation("", @"X:\N", InstallationKind.Forge, null, false));

        SHA256.HashData(File.ReadAllBytes(path)).Should().Equal(before);
        Directory.GetFiles(_dir.Path).Should().ContainSingle("no file of ours stays beside it");
    }

    [Fact]
    public async Task WithoutTheTable_OrTheFile_ThereAreNone()
    {
        (await LegacyInstallations.ReadAsync(LegacyFixture.Create(_dir.Path), CancellationToken.None)).Should().BeEmpty();
        (await LegacyInstallations.ReadAsync(_dir.File("none.db"), CancellationToken.None)).Should().BeEmpty();
        File.Exists(_dir.File("none.db")).Should().BeFalse();
    }

    // An older version of the old app had no such column.
    [Fact]
    public async Task ATableThatIsAnotherOne_IsNoList()
    {
        var path = LegacyFixture.Create(_dir.Path);
        using (var connection = LegacyFixture.Open(path)) LegacyFixture.Execute(connection, "CREATE TABLE \"InstallerPackages\" (\"Name\" TEXT);");
        (await LegacyInstallations.ReadAsync(path, CancellationToken.None)).Should().BeEmpty();
    }
}
