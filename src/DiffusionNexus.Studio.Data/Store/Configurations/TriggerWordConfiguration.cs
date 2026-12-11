using DiffusionNexus.Studio.Data.Store.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DiffusionNexus.Studio.Data.Store.Configurations;

internal sealed class TriggerWordConfiguration : IEntityTypeConfiguration<TriggerWord>
{
    public void Configure(EntityTypeBuilder<TriggerWord> entity)
    {
        entity.ToTable("TriggerWords");
        entity.HasKey(e => e.Id);

        entity.HasIndex(e => e.ModelVersionId);

        entity.Property(e => e.Word).IsRequired().HasMaxLength(500);
    }
}
