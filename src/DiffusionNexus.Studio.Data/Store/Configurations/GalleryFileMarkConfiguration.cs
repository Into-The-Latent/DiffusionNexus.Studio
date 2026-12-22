using DiffusionNexus.Studio.Data.Store.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DiffusionNexus.Studio.Data.Store.Configurations;

internal sealed class GalleryFileMarkConfiguration : IEntityTypeConfiguration<GalleryFileMark>
{
    public void Configure(EntityTypeBuilder<GalleryFileMark> entity)
    {
        entity.ToTable("GalleryMarks");
        entity.HasKey(e => e.PathKey);

        entity.Property(e => e.PathKey).IsRequired().HasMaxLength(1000);
        entity.Property(e => e.FilePath).IsRequired().HasMaxLength(1000);
    }
}
