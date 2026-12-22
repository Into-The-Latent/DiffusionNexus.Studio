using DiffusionNexus.Studio.Data.Store.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DiffusionNexus.Studio.Data.Store.Configurations;

internal sealed class GalleryFileCheckConfiguration : IEntityTypeConfiguration<GalleryFileCheck>
{
    public void Configure(EntityTypeBuilder<GalleryFileCheck> entity)
    {
        entity.ToTable("GalleryChecks");
        entity.HasKey(e => e.Id);

        // Upper case already, so the plain comparison is right for a path with an umlaut too.
        entity.HasIndex(e => e.PathKey).IsUnique();

        entity.Property(e => e.PathKey).IsRequired().HasMaxLength(1000);
        entity.Property(e => e.FilePath).IsRequired().HasMaxLength(1000);
        entity.Property(e => e.RatingLabel).IsRequired().HasMaxLength(50);
        entity.Property(e => e.Source).IsRequired().HasMaxLength(50);
    }
}
