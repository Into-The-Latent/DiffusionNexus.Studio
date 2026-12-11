using DiffusionNexus.Studio.Data.Store.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DiffusionNexus.Studio.Data.Store.Configurations;

internal sealed class ModelSyncStateConfiguration : IEntityTypeConfiguration<ModelSyncState>
{
    public void Configure(EntityTypeBuilder<ModelSyncState> entity)
    {
        entity.ToTable("ModelSyncStates");
        // The key is the foreign key: one state row per model, deleted with the model.
        entity.HasKey(e => e.ModelId);

        entity.Property(e => e.MetadataOutcome).HasConversion<string>().HasMaxLength(20);
        entity.Property(e => e.LastError).HasMaxLength(500);
        entity.Property(e => e.SidecarSignature).HasMaxLength(1100);

        entity.HasOne(e => e.Model)
            .WithOne(m => m.SyncState)
            .HasForeignKey<ModelSyncState>(e => e.ModelId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
