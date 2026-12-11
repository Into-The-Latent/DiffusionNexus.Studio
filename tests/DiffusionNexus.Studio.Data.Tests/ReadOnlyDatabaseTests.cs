using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Data.Legacy;
using DiffusionNexus.Studio.Data.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Data.Tests;

/// <summary>
/// The cleanup after a read-only open removes only the empty side files that open created. Everything else beside
/// the old app's file may hold its data: a rollback journal of a commit it has not finished, or a -wal with commits.
/// </summary>
public class ReadOnlyDatabaseTests : IDisposable
{
    private static readonly byte[] JournalBytes = [0xD9, 0xD5, 0x05, 0xF9, 0x20, 0xA1, 0x63, 0xD7, 1, 2, 3, 4];

    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private string Source(bool wal) => LegacyFixture.Create(Path.Combine(_dir.Path, "source"), b =>
    {
        for (var i = 0; i < 3; i++)
            b.AddImage(b.AddVersion(b.AddModel()));
    }, wal);

    private static async Task ReadAsync(ReadOnlyDatabase database)
    {
        await using var command = database.Connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM \"Models\";";
        await command.ExecuteScalarAsync();
    }

    [Fact]
    public async Task Journal_AppearingWhileOpen_IsKept()
    {
        // A read-only connection never creates a journal, so one that appears is the old app's (for example a commit
        // it crashed in the middle of). Deleting it would leave the old app's file half-written.
        var path = Source(wal: false);
        var journal = $"{path}-journal";

        var database = await ReadOnlyDatabase.OpenAsync(path, CancellationToken.None);
        await ReadAsync(database);
        await File.WriteAllBytesAsync(journal, JournalBytes);
        await database.DisposeAsync();

        File.Exists(journal).Should().BeTrue();
        (await File.ReadAllBytesAsync(journal)).Should().Equal(JournalBytes);
    }

    [Fact]
    public async Task Journal_ThereBeforeTheProbe_IsKept()
    {
        var path = Source(wal: false);
        var journal = $"{path}-journal";
        await File.WriteAllBytesAsync(journal, JournalBytes);

        await LegacyProber.ProbeAsync(path, CancellationToken.None);

        (await File.ReadAllBytesAsync(journal)).Should().Equal(JournalBytes);
    }

    [Fact]
    public async Task Journal_ThereBeforeTheSnapshot_IsKept()
    {
        var path = Source(wal: false);
        var journal = $"{path}-journal";
        await File.WriteAllBytesAsync(journal, JournalBytes);

        try
        {
            await LegacySnapshot.CopyAsync(path, Path.Combine(_dir.Path, "temp"), CancellationToken.None);
        }
        catch (Exception)
        {
            // A journal SQLite takes for a hot one may make the read-only copy fail; the journal must survive either way.
        }

        (await File.ReadAllBytesAsync(journal)).Should().Equal(JournalBytes);
    }

    [Fact]
    public async Task Wal_WithCommitsOfAWriterThatCameAndWent_IsKept()
    {
        // The old app opens, commits and closes while Studio reads. Studio's open still holds the file, so the old app
        // could not fold its commits into the database on close: they exist only in the -wal that Studio's open created.
        var path = Source(wal: true);
        var wal = $"{path}-wal";
        File.Exists(wal).Should().BeFalse("the fixture leaves no side files");

        var reader = await ReadOnlyDatabase.OpenAsync(path, CancellationToken.None);
        await ReadAsync(reader);

        await using (var writer = LegacyFixture.Open(path))
            new LegacyFixtureBuilder(writer).AddModel(name: "Committed while Studio read");

        await reader.DisposeAsync();

        File.Exists(wal).Should().BeTrue("the -wal holds the old app's commit");
        new FileInfo(wal).Length.Should().BeGreaterThan(0);
        (await LegacyProber.ProbeAsync(path, CancellationToken.None))
            .Should().BeEquivalentTo(new { Outcome = LegacyProbeOutcome.Found, LoraCount = 4 });
    }

    [Fact]
    public async Task EmptySideFiles_TheOpenCreated_AreRemoved()
    {
        var path = Source(wal: true);

        var database = await ReadOnlyDatabase.OpenAsync(path, CancellationToken.None);
        await ReadAsync(database);
        File.Exists($"{path}-wal").Should().BeTrue("a read-only open of a WAL file creates the side files");
        await database.DisposeAsync();

        File.Exists($"{path}-wal").Should().BeFalse();
        File.Exists($"{path}-shm").Should().BeFalse();
    }

    [Fact]
    public async Task CleanupHandle_DoesNotKeepTheOldAppFromWriting()
    {
        // The cleanup holds a handle on the -wal while it decides. The old app may open and write at that very moment;
        // it must neither wait nor fail (a SQLite connection that cannot open the -wal read-write falls back to read-only).
        var path = Source(wal: true);
        var wal = $"{path}-wal";
        await File.WriteAllBytesAsync(wal, []);

        await using (new FileStream(wal, FileMode.Open, FileAccess.Read, ReadOnlyDatabase.CleanupShare))
        {
            var write = () =>
            {
                using var writer = LegacyFixture.Open(path);
                new LegacyFixtureBuilder(writer).AddModel(name: "Written beside the cleanup handle");
            };

            write.Should().NotThrow();
        }

        (await LegacyProber.ProbeAsync(path, CancellationToken.None)).LoraCount.Should().Be(4);
    }
}
