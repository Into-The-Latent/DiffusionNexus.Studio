using DiffusionNexus.Studio.Data.Store.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DiffusionNexus.Studio.Data.Store.Configurations;

internal sealed class DismissedLegacyModelConfiguration : IEntityTypeConfiguration<DismissedLegacyModel>
{
    public void Configure(EntityTypeBuilder<DismissedLegacyModel> entity)
    {
        entity.ToTable("DismissedLegacyModels");
        // The old app's ID is the key, so it must never be generated here.
        entity.HasKey(e => e.LegacyId);
        entity.Property(e => e.LegacyId).ValueGeneratedNever();
    }
}
