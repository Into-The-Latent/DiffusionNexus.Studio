using DiffusionNexus.Studio.Data.Store.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace DiffusionNexus.Studio.Data.Store;

/// <summary>
/// Studio's own library database (<c>studio.db</c>). Internal on purpose: nothing outside this project
/// can hold a context, so none lives longer than the one operation that created it.
/// </summary>
internal sealed class StudioDbContext(DbContextOptions<StudioDbContext> options) : DbContext(options)
{
    public DbSet<Model> Models => Set<Model>();

    public DbSet<ModelVersion> ModelVersions => Set<ModelVersion>();

    public DbSet<ModelFile> ModelFiles => Set<ModelFile>();

    public DbSet<ModelImage> ModelImages => Set<ModelImage>();

    public DbSet<Creator> Creators => Set<Creator>();

    public DbSet<Tag> Tags => Set<Tag>();

    public DbSet<ModelTag> ModelTags => Set<ModelTag>();

    public DbSet<TriggerWord> TriggerWords => Set<TriggerWord>();

    public DbSet<ModelSyncState> ModelSyncStates => Set<ModelSyncState>();

    /// <summary>One row per import run from the old app.</summary>
    public DbSet<LegacyImport> LegacyImports => Set<LegacyImport>();

    /// <summary>Old app models the missing-files cleanup removed; an import skips them.</summary>
    public DbSet<DismissedLegacyModel> DismissedLegacyModels => Set<DismissedLegacyModel>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // SQLite has no date type. As a UTC number a date compares and sorts in SQL; as text it would not.
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<DateTimeOffsetToBinaryConverter>();
        configurationBuilder.Properties<DateTimeOffset?>().HaveConversion<DateTimeOffsetToBinaryConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(StudioDbContext).Assembly);
    }

    /// <summary>
    /// Fills in the audit fields: <see cref="BaseEntity.CreatedAt"/> on a new row when it is still
    /// default (the import sets the old value, which is kept), <see cref="BaseEntity.UpdatedAt"/> on a changed row.
    /// </summary>
    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;

        foreach (var entry in ChangeTracker.Entries<BaseEntity>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    if (entry.Entity.CreatedAt == default)
                        entry.Entity.CreatedAt = now;
                    break;

                case EntityState.Modified:
                    entry.Entity.UpdatedAt = now;
                    break;
            }
        }

        return await base.SaveChangesAsync(cancellationToken);
    }
}
