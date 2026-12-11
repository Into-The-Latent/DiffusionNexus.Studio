using DiffusionNexus.Studio.Data.Store.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DiffusionNexus.Studio.Data.Store.Configurations;

internal sealed class ModelTagConfiguration : IEntityTypeConfiguration<ModelTag>
{
    public void Configure(EntityTypeBuilder<ModelTag> entity)
    {
        entity.ToTable("ModelTags");
        entity.HasKey(e => new { e.ModelId, e.TagId });

        entity.HasOne(e => e.Model)
            .WithMany(m => m.Tags)
            .HasForeignKey(e => e.ModelId)
            .OnDelete(DeleteBehavior.Cascade);

        entity.HasOne(e => e.Tag)
            .WithMany(t => t.Models)
            .HasForeignKey(e => e.TagId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
