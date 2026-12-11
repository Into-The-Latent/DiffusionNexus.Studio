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

    [Fact]
    public async Task NewFile_IsCreated_WithoutBackup()
    {
        var database = await InitializedAsync();

        database.Status.Should().Be(DatabaseStatus.Ready);
        database.Error.Should().BeNull();
        File.Exists(DbFile).Should().BeTrue();
        Backups().Should().BeEmpty("a brand-new file has nothing worth keeping");
        (await ScalarAsync(DbFile, "SELECT COUNT(*) FROM __EFMigrationsHistory")).Should().Be("1");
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
        (await InitializedAsync()).Status.Should().Be(DatabaseStatus.Ready);
        var migrationId = await FirstMigrationIdAsync();

        // A pending migration whose tables partly exist: running it again fails on the first table it creates.
        await ExecuteAsync(DbFile, $"DELETE FROM __EFMigrationsHistory WHERE MigrationId = '{migrationId}'; DROP TABLE DismissedLegacyModels;");

        var database = await InitializedAsync();

        var backup = $"{DbFile}.before-{migrationId}.bak";
        File.Exists(backup).Should().BeTrue();
        database.Status.Should().Be(DatabaseStatus.Unavailable);
        database.Error.Should().NotBeNullOrWhiteSpace();

        // Compare the files before anything opens the database again; nothing holds it open now.
        File.Exists($"{DbFile}-wal").Should().BeFalse("the restored file must not pick up a write-ahead log of the failed state");
        (await File.ReadAllBytesAsync(DbFile)).Should().Equal(await File.ReadAllBytesAsync(backup), "the file is restored from the backup");

        (await ScalarAsync(DbFile, $"SELECT COUNT(*) FROM __EFMigrationsHistory WHERE MigrationId = '{migrationId}'"))
            .Should().Be("0", "nothing is stamped");
        (await ScalarAsync(DbFile, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'DismissedLegacyModels'"))
            .Should().Be("0", "the restored file is the backed-up state, not a half-migrated one");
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
        database.Error.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void BeforeInitialize_IsNotInitialized()
    {
        var database = Container().GetRequiredService<IStudioDatabase>();

        database.Status.Should().Be(DatabaseStatus.NotInitialized);
        database.Error.Should().BeNull();
        File.Exists(DbFile).Should().BeFalse("resolving the service must not touch the file");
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
