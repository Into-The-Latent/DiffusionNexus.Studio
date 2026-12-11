using DiffusionNexus.Studio.Data.Store.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DiffusionNexus.Studio.Data.Store.Configurations;

internal sealed class ModelImageConfiguration : IEntityTypeConfiguration<ModelImage>
{
    public void Configure(EntityTypeBuilder<ModelImage> entity)
    {
        entity.ToTable("ModelImages");
        entity.HasKey(e => e.Id);

        entity.HasIndex(e => e.CivitaiId);
        // Also serves every lookup by version alone, so there is no index on ModelVersionId by itself.
        entity.HasIndex(e => new { e.ModelVersionId, e.SortOrder });

        entity.Property(e => e.Url).IsRequired().HasMaxLength(2000);
        entity.Property(e => e.MediaType).HasMaxLength(20);
        // Civitai's bitmask as a plain number. Whether a picture counts as NSFW is worked out from it, never stored.
        entity.Property(e => e.NsfwRating).HasConversion<int>();
        entity.Property(e => e.BlurHash).HasMaxLength(100);
        entity.Property(e => e.Username).HasMaxLength(200);

        entity.Property(e => e.ThumbnailFile).HasMaxLength(100);
        entity.Property(e => e.ThumbnailMimeType).HasMaxLength(50);
        entity.Property(e => e.ThumbnailFailure).HasMaxLength(30);

        entity.Property(e => e.Prompt).HasColumnType("TEXT");
        entity.Property(e => e.NegativePrompt).HasColumnType("TEXT");
        entity.Property(e => e.Sampler).HasMaxLength(100);
        entity.Property(e => e.GenerationModel).HasMaxLength(200);
    }
}
