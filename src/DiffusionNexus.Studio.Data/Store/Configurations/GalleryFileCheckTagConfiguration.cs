using DiffusionNexus.Studio.Data.Store.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DiffusionNexus.Studio.Data.Store.Configurations;

internal sealed class GalleryFileCheckTagConfiguration : IEntityTypeConfiguration<GalleryFileCheckTag>
{
    public void Configure(EntityTypeBuilder<GalleryFileCheckTag> entity)
    {
        entity.ToTable("GalleryCheckTags");
        entity.HasKey(e => new { e.CheckId, e.TagId });

        entity.HasOne(e => e.Check)
            .WithMany(c => c.Tags)
            .HasForeignKey(e => e.CheckId)
            .OnDelete(DeleteBehavior.Cascade);

        entity.HasOne(e => e.Tag)
            .WithMany()
            .HasForeignKey(e => e.TagId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
