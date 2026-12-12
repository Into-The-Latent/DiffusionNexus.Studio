using System.Security.Cryptography;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Data.Legacy;
using DiffusionNexus.Studio.Data.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Data.Tests.Legacy;

/// <summary>
/// The probe and the snapshot only ever read the old app's database: every test that touches a fixture runs
/// against a rollback-journal and a WAL file (the old app leaves its file in WAL mode).
/// </summary>
public class LegacyProberTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    /// <summary>The old app's folder; only the fixture lives here, so a new side file shows.</summary>
    private string SourceFolder => Path.Combine(_dir.Path, "source");

    /// <summary>Where snapshots go, apart from the source.</summary>
    private string TempFolder => Path.Combine(_dir.Path, "temp");

    /// <summary>Three models with five pictures between them.</summary>
    private string ThreeModelsFivePictures(bool wal) => LegacyFixture.Create(SourceFolder, b =>
    {
        for (var m = 0; m < 3; m++)
        {
            var version = b.AddVersion(b.AddModel());
            b.AddFile(version);
            b.AddImage(version, thumbnailData: [1, 2, 3], thumbnailMimeType: "image/webp");
            if (m < 2)
                b.AddImage(version, sortOrder: 1);
        }
    }, wal);

    private static byte[] Hash(string file) => SHA256.HashData(File.ReadAllBytes(file));

    private static string[] FilesIn(string folder) => [.. Directory.GetFiles(folder).Select(f => Path.GetFileName(f)).Order()];

    [Fact]
    public async Task Probe_NoFile_NotFound()
    {
        var path = _dir.File("missing.db");

        var probe = await LegacyProber.ProbeAsync(path, CancellationToken.None);

        probe.Should().Be(new LegacyProbe(LegacyProbeOutcome.NotFound, path, 0, 0, null));
        File.Exists(path).Should().BeFalse("a probe never creates the file");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Probe_Fixture_Found_WithCounts(bool wal)
    {
        var path = ThreeModelsFivePictures(wal);

        var probe = await LegacyProber.ProbeAsync(path, CancellationToken.None);

        probe.Should().Be(new LegacyProbe(LegacyProbeOutcome.Found, path, 3, 5, null));
    }

    [Fact]
    public async Task Probe_CountsEveryModelType()
    {
        // The surface says "N LoRAs" for the old app's whole model count, VAEs and text encoders included.
        var path = LegacyFixture.Create(SourceFolder, b =>
        {
            b.AddModel(type: "LORA");
            b.AddModel(type: "VAE");
            b.AddModel(type: "TextEncoder");
        });

        var probe = await LegacyProber.ProbeAsync(path, CancellationToken.None);

        probe.LoraCount.Should().Be(3);
        probe.PictureCount.Should().Be(0);
    }

    [Fact]
    public async Task Probe_MissingColumn_TooOld()
    {
        var path = LegacyFixture.Create(SourceFolder, b =>
        {
            b.AddModel();
            b.Execute("ALTER TABLE \"Models\" DROP COLUMN \"UserNsfwRating\";");
        });

        var probe = await LegacyProber.ProbeAsync(path, CancellationToken.None);

        probe.Outcome.Should().Be(LegacyProbeOutcome.TooOld);
        probe.Path.Should().Be(path);
        probe.Message.Should().Contain("Models.UserNsfwRating");
        probe.LoraCount.Should().Be(0);
        probe.PictureCount.Should().Be(0);
    }

    [Fact]
    public async Task Probe_MissingTable_TooOld()
    {
        var path = LegacyFixture.Create(SourceFolder, b => b.Execute("DROP TABLE \"ModelSyncStates\";"));

        var probe = await LegacyProber.ProbeAsync(path, CancellationToken.None);

        probe.Outcome.Should().Be(LegacyProbeOutcome.TooOld);
        probe.Message.Should().Contain("ModelSyncStates.ModelId");
    }

    [Fact]
    public async Task Probe_Garbage_Unreadable()
    {
        Directory.CreateDirectory(SourceFolder);
        var path = Path.Combine(SourceFolder, LegacyFixture.DefaultFileName);
        await File.WriteAllTextAsync(path, "this is not a SQLite database, it is long enough to have a header");

        var probe = await LegacyProber.ProbeAsync(path, CancellationToken.None);

        probe.Outcome.Should().Be(LegacyProbeOutcome.Unreadable);
        probe.Path.Should().Be(path);
        probe.Message.Should().NotBeNullOrWhiteSpace().And.Contain("not a database");
        FilesIn(SourceFolder).Should().Equal(LegacyFixture.DefaultFileName);
    }

    [Fact]
    public async Task Probe_Cancelled_Throws()
    {
        var path = ThreeModelsFivePictures(wal: false);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var probe = () => LegacyProber.ProbeAsync(path, cts.Token);

        await probe.Should().ThrowAsync<OperationCanceledException>();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Probe_DoesNotChangeTheFile(bool wal)
    {
        var path = ThreeModelsFivePictures(wal);
        var hash = Hash(path);
        var files = FilesIn(SourceFolder);

        (await LegacyProber.ProbeAsync(path, CancellationToken.None)).Outcome.Should().Be(LegacyProbeOutcome.Found);

        Hash(path).Should().Equal(hash);
        FilesIn(SourceFolder).Should().Equal(files, "no -wal, -shm or -journal is left beside the old app's file");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Snapshot_CopiesConsistently(bool wal)
    {
        var path = ThreeModelsFivePictures(wal);

        var copy = await LegacySnapshot.CopyAsync(path, TempFolder, CancellationToken.None);

        Path.GetDirectoryName(copy).Should().Be(TempFolder);
        (await LegacyProber.ProbeAsync(copy, CancellationToken.None))
            .Should().Be(new LegacyProbe(LegacyProbeOutcome.Found, copy, 3, 5, null));

        // A single file in rollback-journal mode: reading it leaves no side files for the caller to clean up.
        await using (var connection = LegacyFixture.Open(copy))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "PRAGMA journal_mode;";
            (await command.ExecuteScalarAsync()).Should().Be("delete");
        }

        FilesIn(TempFolder).Should().Equal(Path.GetFileName(copy));
    }

    [Fact]
    public async Task Snapshot_WhileWriterHoldsTransaction()
    {
        var path = ThreeModelsFivePictures(wal: true);

        // The old app in the middle of a write: a write lock taken and a row not yet committed.
        await using var writer = LegacyFixture.Open(path);
        LegacyFixture.Execute(writer, "BEGIN IMMEDIATE;");
        new LegacyFixtureBuilder(writer).AddModel(name: "Not committed yet");

        var copy = await LegacySnapshot.CopyAsync(path, TempFolder, CancellationToken.None);

        (await LegacyProber.ProbeAsync(copy, CancellationToken.None)).LoraCount.Should().Be(3, "the copy holds the committed state only");

        var commit = () => LegacyFixture.Execute(writer, "COMMIT;");
        commit.Should().NotThrow("the snapshot must not keep the old app from committing");
        await writer.CloseAsync();

        (await LegacyProber.ProbeAsync(path, CancellationToken.None)).LoraCount.Should().Be(4);
    }

    [Fact]
    public async Task Snapshot_WhileWriterHoldsTransaction_RollbackJournal()
    {
        // Without WAL a reader and a writer share the file only while the write is still in the writer's cache:
        // the write lock (RESERVED) lets readers in, and the commit waits until the copy has closed. A writer that is
        // already committing (EXCLUSIVE) would make the copy fail with "database is locked" instead. The old app
        // runs in WAL mode; this documents what a file in the other mode gets.
        var path = ThreeModelsFivePictures(wal: false);

        await using var writer = LegacyFixture.Open(path);
        LegacyFixture.Execute(writer, "BEGIN IMMEDIATE;");
        new LegacyFixtureBuilder(writer).AddModel(name: "Not committed yet");

        var copy = await LegacySnapshot.CopyAsync(path, TempFolder, CancellationToken.None);

        (await LegacyProber.ProbeAsync(copy, CancellationToken.None)).LoraCount.Should().Be(3);
        var commit = () => LegacyFixture.Execute(writer, "COMMIT;");
        commit.Should().NotThrow();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Snapshot_DoesNotChangeTheSource(bool wal)
    {
        var path = ThreeModelsFivePictures(wal);
        var hash = Hash(path);
        var files = FilesIn(SourceFolder);

        await LegacySnapshot.CopyAsync(path, TempFolder, CancellationToken.None);

        Hash(path).Should().Equal(hash);
        FilesIn(SourceFolder).Should().Equal(files, "no -wal, -shm or -journal is left beside the old app's file");
    }

    [Fact]
    public async Task Snapshot_MissingSource_ThrowsAndLeavesNothing()
    {
        var copy = () => LegacySnapshot.CopyAsync(_dir.File("missing.db"), TempFolder, CancellationToken.None);

        await copy.Should().ThrowAsync<Exception>();
        File.Exists(_dir.File("missing.db")).Should().BeFalse("the source is opened read-only, so it is never created");
        (Directory.Exists(TempFolder) ? FilesIn(TempFolder) : []).Should().BeEmpty("a failed copy is deleted");
    }
}
