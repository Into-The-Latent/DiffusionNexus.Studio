using DiffusionNexus.Studio.Data.Store;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace DiffusionNexus.Studio.Data.Tests.Support;

/// <summary>
/// A Studio database in a temp file, for the services that take a context factory. Unpooled, so the file is
/// closed when a context is disposed and the temp folder can go. Interceptors let a test break a save.
/// </summary>
internal sealed class StudioTestDb(string file, params IInterceptor[] interceptors) : IDbContextFactory<StudioDbContext>
{
    public string File { get; } = file;

    /// <summary>Creates and migrates the database, as startup does.</summary>
    public static async Task<StudioTestDb> CreateAsync(string file, params IInterceptor[] interceptors)
    {
        var db = new StudioTestDb(file, interceptors);
        await using var ctx = db.CreateDbContext();
        await ctx.Database.MigrateAsync();
        return db;
    }

    public StudioDbContext CreateDbContext() => new(
        new DbContextOptionsBuilder<StudioDbContext>()
            .UseSqlite(new SqliteConnectionStringBuilder { DataSource = File, Pooling = false }.ToString())
            .AddInterceptors(interceptors)
            .Options);
}
