using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace DiffusionNexus.Studio.Data.Legacy;

/// <summary>
/// A read-only view of the old app's database (<c>Diffusion_Nexus-core.db</c>): the old table and column names,
/// only the columns the import reads, no tracking. Internal, like <c>StudioDbContext</c>: only this project
/// can hold one. The import reads a snapshot copy (<see cref="LegacySnapshot"/>), never the old app's file.
/// </summary>
/// <remarks>
/// Configured in <see cref="OnModelCreating"/>, not with <see cref="IEntityTypeConfiguration{TEntity}"/> classes:
/// <c>StudioDbContext</c> applies every configuration class of this assembly, and these tables must never become
/// part of Studio's schema.
/// </remarks>
internal sealed class LegacyDbContext(string connectionString) : DbContext
{
    private static readonly Lazy<IReadOnlyList<(string Table, string Column)>> s_requiredColumns = new(ReadRequiredColumns);

    public DbSet<LegacyModel> Models => Set<LegacyModel>();

    public DbSet<LegacyModelVersion> ModelVersions => Set<LegacyModelVersion>();

    public DbSet<LegacyModelFile> ModelFiles => Set<LegacyModelFile>();

    /// <summary>Pictures without their thumbnail bytes.</summary>
    public DbSet<LegacyModelImage> ModelImages => Set<LegacyModelImage>();

    /// <summary>The thumbnail bytes of the pictures, to be read a batch of IDs at a time.</summary>
    public DbSet<LegacyImageThumbnail> ImageThumbnails => Set<LegacyImageThumbnail>();

    public DbSet<LegacyTriggerWord> TriggerWords => Set<LegacyTriggerWord>();

    public DbSet<LegacyCreator> Creators => Set<LegacyCreator>();

    public DbSet<LegacyTag> Tags => Set<LegacyTag>();

    public DbSet<LegacyModelTag> ModelTags => Set<LegacyModelTag>();

    public DbSet<LegacyModelSyncState> ModelSyncStates => Set<LegacyModelSyncState>();

    public DbSet<LegacyAppSettings> AppSettings => Set<LegacyAppSettings>();

    public DbSet<LegacyLoraSource> LoraSources => Set<LegacyLoraSource>();

    public DbSet<LegacyImageGallery> ImageGalleries => Set<LegacyImageGallery>();

    public DbSet<LegacyBaseModelFolder> BaseModelFolders => Set<LegacyBaseModelFolder>();

    public DbSet<LegacyDatasetCategory> DatasetCategories => Set<LegacyDatasetCategory>();

    /// <summary>
    /// Every (table, column) this model maps, read from its own metadata, so the probe checks exactly what the
    /// import reads and can never disagree with it.
    /// </summary>
    internal static IReadOnlyList<(string Table, string Column)> RequiredColumns => s_requiredColumns.Value;

    /// <summary>
    /// <c>Mode=ReadOnly;Pooling=False</c> for a snapshot copy made by <see cref="LegacySnapshot.CopyAsync"/>, the only
    /// file this context may open. Never pass the old app's own file: EF would leave a <c>-wal</c> and a <c>-shm</c>
    /// beside it. Only <see cref="LegacyProber"/> and <see cref="LegacySnapshot"/> touch that file, through
    /// <see cref="ReadOnlyDatabase"/>, which cleans up after itself.
    /// </summary>
    internal static string SnapshotConnectionString(string snapshotCopy) => ReadOnlyDatabase.ConnectionString(snapshotCopy);

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) => optionsBuilder
        .UseSqlite(connectionString)
        .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTimeOffset?>().HaveConversion<LegacyDateConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LegacyModel>(e =>
        {
            e.ToTable("Models");
            e.HasKey(m => m.Id);
            e.HasOne(m => m.Creator).WithMany().HasForeignKey(m => m.CreatorId);
            e.HasMany(m => m.Versions).WithOne().HasForeignKey(v => v.ModelId);
            e.HasMany(m => m.Tags).WithOne().HasForeignKey(t => t.ModelId);
            e.HasOne(m => m.SyncState).WithOne().HasForeignKey<LegacyModelSyncState>(s => s.ModelId);
        });

        modelBuilder.Entity<LegacyModelVersion>(e =>
        {
            e.ToTable("ModelVersions");
            e.HasKey(v => v.Id);
            e.HasMany(v => v.Files).WithOne().HasForeignKey(f => f.ModelVersionId);
            e.HasMany(v => v.Images).WithOne().HasForeignKey(i => i.ModelVersionId);
            e.HasMany(v => v.TriggerWords).WithOne().HasForeignKey(t => t.ModelVersionId);
        });

        modelBuilder.Entity<LegacyModelFile>(e =>
        {
            e.ToTable("ModelFiles");
            e.HasKey(f => f.Id);
        });

        // Table splitting: one table, two entity types. A picture query reads no thumbnail bytes unless it asks.
        modelBuilder.Entity<LegacyModelImage>(e =>
        {
            e.ToTable("ModelImages");
            e.HasKey(i => i.Id);
            e.HasOne(i => i.Thumbnail).WithOne().HasForeignKey<LegacyImageThumbnail>(t => t.Id);
            e.Navigation(i => i.Thumbnail).IsRequired();
        });

        modelBuilder.Entity<LegacyImageThumbnail>(e =>
        {
            e.ToTable("ModelImages");
            e.HasKey(t => t.Id);
        });

        modelBuilder.Entity<LegacyTriggerWord>(e =>
        {
            e.ToTable("TriggerWords");
            e.HasKey(t => t.Id);
        });

        modelBuilder.Entity<LegacyCreator>(e =>
        {
            e.ToTable("Creators");
            e.HasKey(c => c.Id);
        });

        modelBuilder.Entity<LegacyTag>(e =>
        {
            e.ToTable("Tags");
            e.HasKey(t => t.Id);
        });

        modelBuilder.Entity<LegacyModelTag>(e =>
        {
            e.ToTable("ModelTags");
            e.HasKey(t => new { t.ModelId, t.TagId });
            e.HasOne(t => t.Tag).WithMany().HasForeignKey(t => t.TagId);
        });

        modelBuilder.Entity<LegacyModelSyncState>(e =>
        {
            e.ToTable("ModelSyncStates");
            e.HasKey(s => s.ModelId);
        });

        modelBuilder.Entity<LegacyAppSettings>(e =>
        {
            e.ToTable("AppSettings");
            e.HasKey(s => s.Id);
        });

        modelBuilder.Entity<LegacyLoraSource>(e =>
        {
            e.ToTable("LoraSources");
            e.HasKey(s => s.Id);
        });

        modelBuilder.Entity<LegacyImageGallery>(e =>
        {
            e.ToTable("ImageGalleries");
            e.HasKey(g => g.Id);
        });

        modelBuilder.Entity<LegacyBaseModelFolder>(e =>
        {
            e.ToTable("BaseModelFolders");
            e.HasKey(f => f.Id);
        });

        modelBuilder.Entity<LegacyDatasetCategory>(e =>
        {
            e.ToTable("DatasetCategories");
            e.HasKey(c => c.Id);
        });
    }

    private static IReadOnlyList<(string Table, string Column)> ReadRequiredColumns()
    {
        // Never opened: building the model needs no file.
        using var context = new LegacyDbContext(SnapshotConnectionString("legacy-model-only.db"));

        return
        [
            .. context.Model.GetRelationalModel().Tables
                .SelectMany(table => table.Columns.Select(column => (Table: table.Name, Column: column.Name)))
                .OrderBy(c => c.Table, StringComparer.Ordinal)
                .ThenBy(c => c.Column, StringComparer.Ordinal),
        ];
    }

    /// <summary>
    /// Reads the old app's date texts. The old app's EF Core wrote <c>yyyy-MM-dd HH:mm:ss.FFFFFFFzzz</c> for a
    /// <see cref="DateTimeOffset"/> and the same without the offset for a <see cref="DateTime"/>; its only
    /// <see cref="DateTime"/> column (<c>LastCheckedForUpdatesUtc</c>) was always UTC, so a text without an offset
    /// is read as UTC. A text that is no date at all reads as null instead of failing the whole read.
    /// </summary>
    internal sealed class LegacyDateConverter() : ValueConverter<DateTimeOffset?, string>(
        value => value!.Value.ToString(TextFormat, CultureInfo.InvariantCulture),
        text => Parse(text))
    {
        private const string TextFormat = @"yyyy\-MM\-dd HH\:mm\:ss.FFFFFFFzzz";

        public static DateTimeOffset? Parse(string text) =>
            DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var value) ? value : null;
    }
}
