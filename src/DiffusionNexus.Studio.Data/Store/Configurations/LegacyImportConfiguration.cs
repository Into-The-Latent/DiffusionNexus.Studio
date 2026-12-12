using DiffusionNexus.Studio.Data.Store.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DiffusionNexus.Studio.Data.Store.Configurations;

internal sealed class LegacyImportConfiguration : IEntityTypeConfiguration<LegacyImport>
{
    public void Configure(EntityTypeBuilder<LegacyImport> entity)
    {
        entity.ToTable("LegacyImports");
        entity.HasKey(e => e.Id);

        entity.Property(e => e.SourcePath).IsRequired().HasMaxLength(1000);
        entity.Property(e => e.Outcome).IsRequired().HasMaxLength(20);
        entity.Property(e => e.Error).HasColumnType("TEXT");
        entity.Property(e => e.SettingsWritten).HasMaxLength(1000);
    }
}
