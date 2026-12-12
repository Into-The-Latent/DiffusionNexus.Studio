using DiffusionNexus.Studio.Data.Store.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DiffusionNexus.Studio.Data.Store.Configurations;

internal sealed class ModelConfiguration : IEntityTypeConfiguration<Model>
{
    public void Configure(EntityTypeBuilder<Model> entity)
    {
        entity.ToTable("Models");
        entity.HasKey(e => e.Id);

        entity.HasIndex(e => e.CivitaiId).IsUnique().HasFilter("[CivitaiId] IS NOT NULL");
        entity.HasIndex(e => e.CivitaiModelPageId);
        // The old app's ID of an imported row. The import reads all of them into memory once per run (LegacyId IS NOT
        // NULL) to skip what it already brought over; it never looks one up on its own.
        entity.HasIndex(e => e.LegacyId);
        entity.HasIndex(e => e.Name);
        entity.HasIndex(e => e.Type);
        entity.HasIndex(e => e.CreatedAt);

        entity.Property(e => e.Name).IsRequired().HasMaxLength(500);
        entity.Property(e => e.OriginalNsfwRating).HasMaxLength(40);
        entity.Property(e => e.Description).HasColumnType("TEXT");
        entity.Property(e => e.Type).HasConversion<string>().HasMaxLength(50);
        entity.Property(e => e.Mode).HasConversion<string>().HasMaxLength(20);
        entity.Property(e => e.Source).HasConversion<string>().HasMaxLength(20);
        entity.Property(e => e.AllowCommercialUse).HasConversion<string>().HasMaxLength(20);
        entity.Property(e => e.IsUserEdited).HasDefaultValue(false);
        entity.Property(e => e.UserCategory).HasConversion<string?>().HasMaxLength(20);
        entity.Property(e => e.TotalVersionCount).HasDefaultValue(0);

        entity.HasOne(e => e.Creator)
            .WithMany(c => c.Models)
            .HasForeignKey(e => e.CreatorId)
            .OnDelete(DeleteBehavior.SetNull);

        entity.HasMany(e => e.Versions)
            .WithOne(v => v.Model)
            .HasForeignKey(v => v.ModelId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
