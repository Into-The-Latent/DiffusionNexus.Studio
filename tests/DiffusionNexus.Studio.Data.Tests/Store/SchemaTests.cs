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
            "TriggerWords", "ModelSyncStates", "LegacyImports", "DismissedLegacyModels",
            "GalleryChecks", "GalleryTags", "GalleryCheckTags", "GalleryMarks");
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
    public async Task Dates_AcrossOffsets_CompareAndSortByInstant()
    {
        // 01:00 at +02:00 is 23:00 UTC the day before: earlier than midnight UTC, though its clock reads later.
        // The extra tick checks that nothing below a millisecond is lost on the way.
        var earlier = new DateTimeOffset(2026, 3, 1, 1, 0, 0, TimeSpan.FromHours(2)).AddTicks(1);
        var later = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero).AddTicks(1);
        await using (var ctx = await MigratedContextAsync())
        {
            var a = NewModel("earlier");
            a.CreatedAt = earlier;
            var b = NewModel("later");
            b.CreatedAt = later;
            ctx.Models.AddRange(b, a);
            await ctx.SaveChangesAsync();
        }

        await using var read = NewContext();
        var cutoff = new DateTimeOffset(2026, 2, 28, 23, 30, 0, TimeSpan.Zero);

        (await read.Models.Where(m => m.CreatedAt > cutoff).Select(m => m.Name).ToListAsync())
            .Should().Equal("later");
        (await read.Models.OrderBy(m => m.CreatedAt).Select(m => m.Name).ToListAsync())
            .Should().Equal("earlier", "later");
        var stored = await read.Models.OrderBy(m => m.CreatedAt).Select(m => m.CreatedAt).ToListAsync();
        stored[0].UtcTicks.Should().Be(earlier.UtcTicks);
        stored[1].UtcTicks.Should().Be(later.UtcTicks);
    }

    [Fact]
    public async Task AuditFields_AreFilledOnSave()
    {
        var explicitCreated = new DateTimeOffset(2025, 5, 5, 12, 0, 0, TimeSpan.Zero);
        var before = DateTimeOffset.UtcNow;
        await using (var ctx = await MigratedContextAsync())
        {
            var stamped = NewModel("stamped");
            var kept = NewModel("kept");
            kept.CreatedAt = explicitCreated;
            ctx.Models.AddRange(stamped, kept);
            await ctx.SaveChangesAsync();

            stamped.CreatedAt.Should().BeOnOrAfter(before);
            kept.CreatedAt.Should().Be(explicitCreated);
            stamped.UpdatedAt.Should().BeNull();

            // The other async overload must stamp too: callers and EF itself use both.
            stamped.Name = "changed";
            await ctx.SaveChangesAsync(acceptAllChangesOnSuccess: true);

            stamped.UpdatedAt.Should().NotBeNull().And.BeOnOrAfter(before);
            kept.UpdatedAt.Should().BeNull();
        }

        await using var read = NewContext();
        (await read.Models.SingleAsync(m => m.Name == "kept")).CreatedAt.Should().Be(explicitCreated);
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

    [Fact]
    public async Task VersionCivitaiIds_AreUnique()
    {
        await using (var ctx = await MigratedContextAsync())
        {
            var model = NewModel("versions");
            ctx.ModelVersions.AddRange(
                new ModelVersion { Name = "no id 1", Model = model },
                new ModelVersion { Name = "no id 2", Model = model });
            await ctx.SaveChangesAsync();
        }

        await using var dup = NewContext();
        var owner = await dup.Models.SingleAsync();
        dup.ModelVersions.AddRange(
            new ModelVersion { Name = "first", CivitaiId = 7, Model = owner },
            new ModelVersion { Name = "second", CivitaiId = 7, Model = owner });

        var save = () => dup.SaveChangesAsync();

        await save.Should().ThrowAsync<DbUpdateException>();
    }
}
