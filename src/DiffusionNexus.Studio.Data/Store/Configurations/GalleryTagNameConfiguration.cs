using DiffusionNexus.Studio.Data.Store.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DiffusionNexus.Studio.Data.Store.Configurations;

internal sealed class GalleryTagNameConfiguration : IEntityTypeConfiguration<GalleryTagName>
{
    public void Configure(EntityTypeBuilder<GalleryTagName> entity)
    {
        entity.ToTable("GalleryTags");
        entity.HasKey(e => e.Id);

        entity.HasIndex(e => e.Name).IsUnique();

        entity.Property(e => e.Name).IsRequired().HasMaxLength(200);
    }
}
