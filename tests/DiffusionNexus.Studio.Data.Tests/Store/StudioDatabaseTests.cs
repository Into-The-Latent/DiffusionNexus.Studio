using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Data.Tests.Support;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Data.Tests.Store;

public class StudioDatabaseTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly List<ServiceProvider> _providers = [];
    private readonly DiffusionNexus.Studio.Tests.Support.TestLog _log = new();

    public void Dispose()
    {
        foreach (var provider in _providers)
            provider.Dispose();

        // The registration pools its connections, which keep the files open; close them so the folder can go.
        SqliteConnection.ClearAllPools();
        _dir.Dispose();
    }

    private string DbFile => _dir.File("studio.db");

    /// <summary>The container as the app builds it, on a temp file.</summary>
    private ServiceProvider Container(string? databaseFile = null)
    {
        var provider = new ServiceCollection()
            .AddStudioData(new StudioDataOptions(databaseFile ?? DbFile, _dir.File("thumbnails")))
            .AddSingleton<Microsoft.Extensions.Logging.ILogger<StudioDatabase>>(_log.For<StudioDatabase>())
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        _providers.Add(provider);
        return provider;
    }

    private async Task<IStudioDatabase> InitializedAsync(string? databaseFile = null)
    {
        var database = Container(databaseFile).GetRequiredService<IStudioDatabase>();
        await database.InitializeAsync();
        return database;
    }

    // Pooling off, so the test's own connection never keeps the file open after it is disposed.
    private static async Task<SqliteConnection> OpenAsync(string file)
    {
        var connection = new SqliteConnection($"Data Source={file};Pooling=False");
        await connection.OpenAsync();
        return connection;
    }

    private static async Task<string?> ScalarAsync(string file, string sql)
    {
        await using var connection = await OpenAsync(file);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (await command.ExecuteScalarAsync())?.ToString();
    }

    private static async Task ExecuteAsync(string file, string sql)
    {
        await using var connection = await OpenAsync(file);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private async Task<string> FirstMigrationIdAsync()
    {
        var factory = Container().GetRequiredService<IDbContextFactory<StudioDbContext>>();
        await using var ctx = await factory.CreateDbContextAsync();
        return ctx.Database.GetMigrations().First();
    }

    private string[] Backups() => Directory.GetFiles(_dir.Path, "*.bak");

    private string[] FolderFiles() => [.. Directory.GetFiles(_dir.Path).Select(f => Path.GetFileName(f))];

    /// <summary>
    /// A created database whose <c>InitialCreate</c> is pending again while its tables partly exist, so running
    /// it again fails on the first table it creates. Returns the migration's id.
    /// </summary>
    private async Task<string> PendingMigrationThatFailsAsync()
    {
        (await InitializedAsync()).Status.Should().Be(DatabaseStatus.Ready);
        var migrationId = await FirstMigrationIdAsync();
        await ExecuteAsync(DbFile, $"DELETE FROM __EFMigrationsHistory WHERE MigrationId = '{migrationId}'; DROP TABLE DismissedLegacyModels;");
        return migrationId;
    }

    [Fact]
    public async Task NewFile_IsCreated_WithoutBackup()
    {
        var database = await InitializedAsync();

        database.Status.Should().Be(DatabaseStatus.Ready);
        database.Error.Should().BeNull();
        File.Exists(DbFile).Should().BeTrue();
        Backups().Should().BeEmpty("a brand-new file has nothing worth keeping");
        (await ScalarAsync(DbFile, "SELECT COUNT(*) FROM __EFMigrationsHistory")).Should().Be("3");
    }

    [Fact]
    public async Task NewFile_InMissingFolder_IsCreated()
    {
        // A fresh install has no folder for the database yet.
        var file = Path.Combine(_dir.Path, "not", "there", "studio.db");

        var database = await InitializedAsync(file);

        database.Status.Should().Be(DatabaseStatus.Ready);
        File.Exists(file).Should().BeTrue();
    }

    [Fact]
    public async Task ExistingFile_WithPendingMigration_IsBackedUpFirst()
    {
        var migrationId = await PendingMigrationThatFailsAsync();

        var database = await InitializedAsync();

        var backup = $"{DbFile}.before-{migrationId}.bak";
        File.Exists(backup).Should().BeTrue();
        database.Status.Should().Be(DatabaseStatus.Unavailable);
        database.Error.Should().NotBeNullOrWhiteSpace();

        // Compare the files before anything opens the database again; nothing holds it open now.
        File.Exists($"{DbFile}-wal").Should().BeFalse("the restored file must not pick up a write-ahead log of the failed state");
        (await File.ReadAllBytesAsync(DbFile)).Should().Equal(await File.ReadAllBytesAsync(backup), "the file is restored from the backup");

        // Neither file keeps a -wal, -shm, -journal or .tmp behind.
        FolderFiles().Should().BeEquivalentTo("studio.db", $"studio.db.before-{migrationId}.bak");

        (await ScalarAsync(DbFile, $"SELECT COUNT(*) FROM __EFMigrationsHistory WHERE MigrationId = '{migrationId}'"))
            .Should().Be("0", "nothing is stamped");
        (await ScalarAsync(DbFile, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'DismissedLegacyModels'"))
            .Should().Be("0", "the restored file is the backed-up state, not a half-migrated one");
    }

    // #75: the first migration after the first release's.
    [Fact]
    public async Task ALibraryOfTheFirstMigration_IsMigrated_WithABackup_AndKeepsItsRows()
    {
        var factory = Container().GetRequiredService<IDbContextFactory<StudioDbContext>>();
        string[] migrations;
        await using (var ctx = await factory.CreateDbContextAsync())
        {
            migrations = [.. ctx.Database.GetMigrations()];
            await ctx.Database.MigrateAsync(migrations[0]);
        }

        SqliteConnection.ClearAllPools();
        await ExecuteAsync(DbFile, "INSERT INTO LegacyImports (StartedAt, SourcePath, Added, Skipped, Pictures, Thumbnails, Outcome) VALUES (1, 'old.db', 5, 0, 7, 7, 'Completed');");
        migrations[1].Should().EndWith("_AddGalleryChecksAndMarks");

        var database = await InitializedAsync();

        database.Status.Should().Be(DatabaseStatus.Ready, database.Error);
        var backup = $"{DbFile}.before-{migrations[1]}.bak";
        Backups().Should().Equal(backup);
        (await ScalarAsync(backup, "SELECT COUNT(*) FROM sqlite_master WHERE name LIKE 'Gallery%'")).Should().Be("0", "the backup is the state before");
        (await ScalarAsync(backup, "SELECT Added FROM LegacyImports")).Should().Be("5");
        (await ScalarAsync(DbFile, "SELECT Added || ',' || GalleryChecks FROM LegacyImports")).Should().Be("5,0");
        (await ScalarAsync(DbFile, "SELECT COUNT(*) FROM GalleryMarks")).Should().Be("0");
    }

    // #101: nobody has looked at the ratings that are there, whoever made them.
    [Fact]
    public async Task ALibraryWithRatings_IsMigrated_WithABackup_AndNobodyHasLookedAtThem()
    {
        var factory = Container().GetRequiredService<IDbContextFactory<StudioDbContext>>();
        string[] migrations;
        await using (var ctx = await factory.CreateDbContextAsync())
        {
            migrations = [.. ctx.Database.GetMigrations()];
            await ctx.Database.MigrateAsync(migrations[1]);
        }

        SqliteConnection.ClearAllPools();
        await ExecuteAsync(DbFile, """
            INSERT INTO GalleryChecks (PathKey, FilePath, FileSize, FileLastWriteUtcTicks, RatingLabel, RatingScore, CheckedAt, Source)
            VALUES ('X:\A.PNG', 'X:\a.png', 5, 6, 'general', 0.5, 7, 'DiffusionNexus'), ('X:\B.PNG', 'X:\b.png', 5, 6, 'explicit', 0.5, 7, 'Studio');
            INSERT INTO GalleryTags (Name) VALUES ('dog');
            INSERT INTO GalleryCheckTags (CheckId, TagId, Confidence) VALUES (1, 1, 0.5);
            INSERT INTO GalleryMarks (PathKey, FilePath, IsNsfw, MarkedAt) VALUES ('X:\A.PNG', 'X:\a.png', 1, 7);
            """);
        migrations[2].Should().EndWith("_AddGalleryCheckIsStill");

        var database = await InitializedAsync();

        database.Status.Should().Be(DatabaseStatus.Ready, database.Error);
        var backup = $"{DbFile}.before-{migrations[2]}.bak";
        Backups().Should().Equal(backup);
        (await ScalarAsync(backup, "SELECT COUNT(*) FROM pragma_table_info('GalleryChecks') WHERE name = 'IsStill'")).Should().Be("0", "the backup is the state before");
        (await ScalarAsync(backup, "SELECT COUNT(*) FROM GalleryChecks")).Should().Be("2");
        (await ScalarAsync(DbFile, "SELECT group_concat(Id || ' ' || FilePath || ' ' || RatingLabel || ' ' || ifnull(IsStill, 'null'), ', ') FROM GalleryChecks"))
            .Should().Be(@"1 X:\a.png general null, 2 X:\b.png explicit null");
        (await ScalarAsync(DbFile, "SELECT (SELECT COUNT(*) FROM GalleryCheckTags) || ',' || (SELECT COUNT(*) FROM GalleryMarks)")).Should().Be("1,1");
    }

    // ---------- the log (#99) ----------

    [Fact]
    public async Task Log_ANewLibrary_SaysTheMigrationsAndTheTime()
    {
        await InitializedAsync();

        _log.Line("The library needs * migrations").Detail.Should().Contain("_AddGalleryChecksAndMarks");
        _log.Line("Migrating the library: done in *").Level.Should().Be(LineLevel.Info);
        _log.Line("Opening the library: started").Detail.Should().Be(DbFile);
        _log.Line("Opening the library: done in *").Level.Should().Be(LineLevel.Info);
        _log.Messages.Should().NotContain(m => m.Contains("Backing up"));
        _log.NoMessageHolds("studio.db", "_Add");
    }

    [Fact]
    public async Task Log_AFailedMigration_SaysTheBackupTheReasonAndTheRestore()
    {
        var migrationId = await PendingMigrationThatFailsAsync();

        var database = await InitializedAsync();

        _log.Line("Backing up the library before its migration: done in *").Detail.Should().EndWith($"studio.db.before-{migrationId}.bak");
        _log.Line("Migrating the library: failed after *").Should().Match<LogLine>(l => l.Level == LineLevel.Error && l.Detail!.Contains("Exception"));
        _log.Line("Putting back the library's backup: done in *").Level.Should().Be(LineLevel.Info);
        var failed = _log.Line("Opening the library: failed after *");
        failed.Detail.Should().Contain(database.Error).And.Contain("   at ", "the page shows the sentence, the log the stack");
        _log.NoMessageHolds("studio.db", migrationId);
    }

    [Fact]
    public async Task Log_AFileThatIsNoDatabase_SaysWhy()
    {
        await File.WriteAllTextAsync(DbFile, "this is no database, and it is long enough to be looked at");

        await InitializedAsync();

        _log.Line("Opening the library: failed after *").Detail.Should().Contain("studio.db").And.Contain("not a database");
        _log.NoMessageHolds("studio.db");
    }

    [Fact]
    public async Task Log_APageThatThrowsAtTheChange_IsAWarning()
    {
        var database = Container().GetRequiredService<IStudioDatabase>();
        database.Changed += () => throw new InvalidOperationException("Fixture: a page that went away.");

        await database.InitializeAsync();

        _log.Log.Lines.Where(l => l.Message == "A page could not follow a change of the library.").Should().HaveCount(2)
            .And.OnlyContain(l => l.Level == LineLevel.Warning && l.Detail!.Contains("went away"));
    }

    [Fact]
    public async Task ExistingBackup_IsNeverReplaced()
    {
        var migrationId = await PendingMigrationThatFailsAsync();
        var oldBackup = $"{DbFile}.before-{migrationId}.bak";
        byte[] oldContent = [1, 2, 3, 4];
        await File.WriteAllBytesAsync(oldBackup, oldContent);

        var database = await InitializedAsync();

        database.Status.Should().Be(DatabaseStatus.Unavailable);
        (await File.ReadAllBytesAsync(oldBackup)).Should().Equal(oldContent, "an older backup may be the only good copy");
        var newBackup = $"{DbFile}.before-{migrationId}.2.bak";
        (await File.ReadAllBytesAsync(DbFile)).Should().Equal(await File.ReadAllBytesAsync(newBackup), "the restore uses this run's backup");
        FolderFiles().Should().BeEquivalentTo("studio.db", $"studio.db.before-{migrationId}.bak", $"studio.db.before-{migrationId}.2.bak");
    }

    [Fact]
    public async Task ExistingBackups_NextOneTakesTheLowestFreeNumber()
    {
        var migrationId = await PendingMigrationThatFailsAsync();
        await File.WriteAllBytesAsync($"{DbFile}.before-{migrationId}.bak", [1]);
        await File.WriteAllBytesAsync($"{DbFile}.before-{migrationId}.2.bak", [2]);

        await InitializedAsync();

        (await File.ReadAllBytesAsync($"{DbFile}.before-{migrationId}.bak")).Should().Equal(1);
        (await File.ReadAllBytesAsync($"{DbFile}.before-{migrationId}.2.bak")).Should().Equal(2);
        (await File.ReadAllBytesAsync(DbFile)).Should().Equal(await File.ReadAllBytesAsync($"{DbFile}.before-{migrationId}.3.bak"));
    }

    [Fact]
    public async Task NothingPending_SetsWal()
    {
        (await InitializedAsync()).Status.Should().Be(DatabaseStatus.Ready);
        SqliteConnection.ClearAllPools();
        await ExecuteAsync(DbFile, "PRAGMA journal_mode=DELETE;");
        (await ScalarAsync(DbFile, "PRAGMA journal_mode")).Should().Be("delete");

        var database = await InitializedAsync();

        database.Status.Should().Be(DatabaseStatus.Ready);
        (await ScalarAsync(DbFile, "PRAGMA journal_mode")).Should().Be("wal");
        Backups().Should().BeEmpty("nothing was pending");
    }

    [Fact]
    public async Task Unavailable_KeepsMessage()
    {
        // Not a database at all: the app must still start, with the reason kept for the pages.
        await File.WriteAllTextAsync(DbFile, "this is not a SQLite database, it is long enough to have a header");

        var database = Container().GetRequiredService<IStudioDatabase>();
        var initialize = () => database.InitializeAsync();

        await initialize.Should().NotThrowAsync();
        database.Status.Should().Be(DatabaseStatus.Unavailable);
        database.Error.Should().NotBeNullOrWhiteSpace().And.Contain("not a database");
    }

    [Fact]
    public void ErrorMessage_KeepsTheWholeChain()
    {
        // The app has no log, so the inner messages are all that is left of a failure in the field.
        var error = new InvalidOperationException("outer", new IOException("middle", new UnauthorizedAccessException("inner")));

        StudioDatabase.Describe(error).Should().Be("outer: middle: inner");
    }

    [Fact]
    public void ErrorMessage_SkipsAnInnerMessageTheOuterAlreadySays()
    {
        var error = new InvalidOperationException("Migrating failed: disk full", new IOException("disk full"));

        StudioDatabase.Describe(error).Should().Be("Migrating failed: disk full");
    }

    [Fact]
    public void BeforeInitialize_IsNotInitialized()
    {
        var database = Container().GetRequiredService<IStudioDatabase>();

        database.Status.Should().Be(DatabaseStatus.NotInitialized);
        database.Error.Should().BeNull();
        File.Exists(DbFile).Should().BeFalse("resolving the service must not touch the file");
    }

    // ---- Owner's decision of 2026-12-11: the library opens in the background, and the pages follow its status ----

    /// <summary>Every status <see cref="IStudioDatabase.Changed"/> was raised for, in order, as each handler saw it.</summary>
    private static List<DatabaseStatus> Record(IStudioDatabase database)
    {
        var seen = new List<DatabaseStatus>();
        database.Changed += () =>
        {
            lock (seen)
                seen.Add(database.Status);
        };
        return seen;
    }

    [Fact]
    public async Task Status_GoesFromNotInitialized_ThroughOpening_ToReady_AndChangedFiresForEach()
    {
        var database = Container().GetRequiredService<IStudioDatabase>();
        var seen = Record(database);
        database.Status.Should().Be(DatabaseStatus.NotInitialized);

        await database.InitializeAsync();

        seen.Should().Equal(DatabaseStatus.Opening, DatabaseStatus.Ready);
        database.Status.Should().Be(DatabaseStatus.Ready);
    }

    [Fact]
    public async Task AFileThatIsNotADatabase_IsUnavailable_AfterOpening()
    {
        await File.WriteAllTextAsync(DbFile, "this is not a SQLite database, it is long enough to have a header");
        var database = Container().GetRequiredService<IStudioDatabase>();
        var seen = Record(database);

        await database.InitializeAsync();

        seen.Should().Equal(DatabaseStatus.Opening, DatabaseStatus.Unavailable);
        database.Error.Should().Contain("not a database");
    }

    [Fact]
    public async Task TwoCalls_OpenTheLibraryOnce_AndACallAfterItEndedDoesNothing()
    {
        var database = Container().GetRequiredService<IStudioDatabase>();
        var seen = Record(database);

        var first = database.InitializeAsync();
        var second = database.InitializeAsync();
        await Task.WhenAll(first, second);

        second.Should().BeSameAs(first, "a call while the opening runs gets the running opening");
        seen.Count(s => s == DatabaseStatus.Opening).Should().Be(1);

        var later = database.InitializeAsync();
        later.IsCompletedSuccessfully.Should().BeTrue();
        await later;
        seen.Should().Equal(DatabaseStatus.Opening, DatabaseStatus.Ready);
    }

    [Fact]
    public async Task AThrowingSubscriber_StopsNeitherTheOpening_NorTheNextSubscriber()
    {
        var database = Container().GetRequiredService<IStudioDatabase>();
        database.Changed += () => throw new InvalidOperationException("Fixture: a page that went away.");
        var seen = Record(database);

        var initialize = () => database.InitializeAsync();

        await initialize.Should().NotThrowAsync();
        database.Status.Should().Be(DatabaseStatus.Ready);
        seen.Should().Equal(DatabaseStatus.Opening, DatabaseStatus.Ready);
    }

    // Review of the owner's decisions, point 1: a cancelled opening gives up its slot, a second opening starts in it and
    // reaches Ready. The cancelled one must not write NotInitialized over that afterwards.
    [Fact]
    public async Task ACancelledOpening_NeverOverwritesTheStatusOfTheOpeningThatFollowedIt()
    {
        var factory = new HeldWhileCancellable(new StudioTestDb(DbFile));
        var database = new StudioDatabase(factory, new StudioDataOptions(DbFile, _dir.File("thumbnails")));
        Task? second = null;
        database.AfterCancelledOpeningReleased = () => second = database.InitializeAsync();
        using var cts = new CancellationTokenSource();

        var first = database.InitializeAsync(cts.Token);
        await factory.Held.Task.WaitAsync(TimeSpan.FromSeconds(60));
        await cts.CancelAsync();

        var cancelled = () => first;
        await cancelled.Should().ThrowAsync<OperationCanceledException>();
        second.Should().NotBeNull("the cancelled opening released its slot and the next call took it");
        await second!.WaitAsync(TimeSpan.FromSeconds(60));
        database.Status.Should().Be(DatabaseStatus.Ready);
    }

    /// <summary>
    /// Holds every context asked for with a token that can be cancelled until that token is cancelled; a call without one
    /// gets its context at once.
    /// </summary>
    private sealed class HeldWhileCancellable(StudioTestDb inner) : IDbContextFactory<StudioDbContext>
    {
        public TaskCompletionSource Held { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public StudioDbContext CreateDbContext() => inner.CreateDbContext();

        public async Task<StudioDbContext> CreateDbContextAsync(CancellationToken ct = default)
        {
            if (ct.CanBeCanceled)
            {
                Held.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
            }

            return inner.CreateDbContext();
        }
    }

    [Fact]
    public async Task Cancellation_Propagates()
    {
        var database = Container().GetRequiredService<IStudioDatabase>();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var initialize = () => database.InitializeAsync(cts.Token);

        await initialize.Should().ThrowAsync<OperationCanceledException>();
        database.Status.Should().Be(DatabaseStatus.NotInitialized);
    }
}
