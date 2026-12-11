using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Data.Store.Entities;
using DiffusionNexus.Studio.Data.Tests.Support;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace DiffusionNexus.Studio.Data.Tests.Store;

public class SchemaTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    // No pooling, so the file is closed when a context is disposed and the temp folder can go.
    private StudioDbContext NewContext() => new(
        new DbContextOptionsBuilder<StudioDbContext>()
            .UseSqlite($"Data Source={_dir.File("studio.db")};Pooling=False")
            .Options);

    private async Task<StudioDbContext> MigratedContextAsync()
    {
        var ctx = NewContext();
        await ctx.Database.MigrateAsync();
        return ctx;
    }

    private static Model NewModel(string name, int? civitaiId = null) => new() { Name = name, CivitaiId = civitaiId };

    [Fact]
    public async Task Migrate_CreatesEveryTable()
    {
        await using var ctx = await MigratedContextAsync();

        // EF's own bookkeeping tables and SQLite's are not part of the schema.
        var tables = await ctx.Database
            .SqlQuery<string>($"SELECT name AS Value FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' AND name NOT IN ('__EFMigrationsHistory', '__EFMigrationsLock')")
            .ToListAsync();

        tables.Should().BeEquivalentTo(
            "Models", "ModelVersions", "ModelFiles", "ModelImages", "Creators", "Tags", "ModelTags",
            "TriggerWords", "ModelSyncStates", "LegacyImports", "DismissedLegacyModels");
    }

    [Fact]
    public async Task Model_HasNoPendingChanges()
    {
        await using var ctx = NewContext();

        ctx.Database.HasPendingModelChanges().Should().BeFalse();
    }

    [Fact]
    public async Task Dates_AreComparableInQueries()
    {
        var offset = TimeSpan.FromHours(2);
        await using (var ctx = await MigratedContextAsync())
        {
            var early = NewModel("early");
            early.CreatedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, offset);
            var late = NewModel("late");
            late.CreatedAt = new DateTimeOffset(2026, 6, 1, 0, 0, 0, offset);
            ctx.Models.AddRange(late, early);
            await ctx.SaveChangesAsync();
        }

        await using var read = NewContext();
        var cutoff = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);

        (await read.Models.Where(m => m.CreatedAt > cutoff).CountAsync()).Should().Be(1);
        (await read.Models.OrderBy(m => m.CreatedAt).Select(m => m.Name).ToListAsync())
            .Should().Equal("early", "late");
    }

    [Fact]
    public async Task Sha256_IsStoredLowerCase()
    {
        await using (var ctx = await MigratedContextAsync())
        {
            var model = NewModel("hashed");
            var version = new ModelVersion { Name = "v1", Model = model };
            version.Files.Add(new ModelFile { FileName = "x.safetensors", HashSHA256 = "ABCDEF0123456789" });
            ctx.ModelVersions.Add(version);
            await ctx.SaveChangesAsync();
        }

        await using var read = NewContext();
        var raw = await read.Database
            .SqlQuery<string>($"SELECT HashSHA256 AS Value FROM ModelFiles")
            .SingleAsync();

        raw.Should().Be("abcdef0123456789");
    }

    [Fact]
    public async Task LocalPath_ComparesWithoutCase()
    {
        await using (var ctx = await MigratedContextAsync())
        {
            var model = NewModel("pathed");
            var version = new ModelVersion { Name = "v1", Model = model };
            version.Files.Add(new ModelFile { FileName = "x.safetensors", LocalPath = @"D:\A\x.safetensors" });
            ctx.ModelVersions.Add(version);
            await ctx.SaveChangesAsync();
        }

        await using var read = NewContext();

        (await read.ModelFiles.CountAsync(f => f.LocalPath == @"d:\a\X.SAFETENSORS")).Should().Be(1);
    }

    [Fact]
    public async Task CivitaiIds_AreUnique()
    {
        await using (var ctx = await MigratedContextAsync())
        {
            ctx.Models.AddRange(NewModel("no id 1"), NewModel("no id 2"));
            await ctx.SaveChangesAsync();
        }

        await using var dup = NewContext();
        dup.Models.AddRange(NewModel("first", civitaiId: 42), NewModel("second", civitaiId: 42));

        var save = () => dup.SaveChangesAsync();

        await save.Should().ThrowAsync<DbUpdateException>();
    }
}
