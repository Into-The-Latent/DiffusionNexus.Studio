using DiffusionNexus.Studio.Data.Store.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DiffusionNexus.Studio.Data.Store.Configurations;

internal sealed class CreatorConfiguration : IEntityTypeConfiguration<Creator>
{
    public void Configure(EntityTypeBuilder<Creator> entity)
    {
        entity.ToTable("Creators");
        entity.HasKey(e => e.Id);

        entity.HasIndex(e => e.Username).IsUnique();

        entity.Property(e => e.Username).IsRequired().HasMaxLength(200);
        entity.Property(e => e.AvatarUrl).HasMaxLength(2000);
    }
}
