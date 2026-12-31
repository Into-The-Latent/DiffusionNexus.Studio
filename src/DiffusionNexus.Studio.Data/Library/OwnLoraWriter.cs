using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Data.Store.Entities;
using Microsoft.EntityFrameworkCore;

namespace DiffusionNexus.Studio.Data.Library;

/// <summary>Stores a LoRA the user has made himself: the write side of <see cref="ILoraLibrary.AddOwnAsync"/>. Its rows have no Civitai id and are marked as the user's, so nothing that asks Civitai writes over them.</summary>
internal static class OwnLoraWriter
{
    public static async Task AddAsync(IDbContextFactory<StudioDbContext> factory, OwnLora lora, CancellationToken ct)
    {
        await using var context = await factory.CreateDbContextAsync(ct);

        // It takes the write lock before the lookups, as LoraLibraryWriter: two that come at once cannot both find nothing.
        await using var transaction = await context.Database.BeginTransactionAsync(ct);

        // Paths are compared here and not in SQL: NOCASE folds ASCII only.
        var kept = await context.ModelFiles.Where(f => f.LocalPath != null).Select(f => new { f.Id, f.LocalPath }).ToListAsync(ct);
        var known = lora.Files.Select(f => (File: f, Row: kept.Find(k => string.Equals(k.LocalPath, f.Path, StringComparison.OrdinalIgnoreCase)))).ToList();
        if (known.Exists(k => k.Row is not null))
        {
            foreach (var (file, row) in known)
                if (row is not null) Fill(await context.ModelFiles.SingleAsync(f => f.Id == row.Id, ct), file);
        }
        else
        {
            await AddVersionAsync(context, lora, ct);
        }

        await context.SaveChangesAsync(ct);
        await transaction.CommitAsync(CancellationToken.None);
    }

    private static async Task AddVersionAsync(StudioDbContext context, OwnLora lora, CancellationToken ct)
    {
        var model = await context.Models
            .Where(m => m.Name == lora.Name && m.Source == DataSource.Manual && m.CivitaiId == null && m.CivitaiModelPageId == null)
            .OrderBy(m => m.Id)
            .FirstOrDefaultAsync(ct);
        if (model is null)
        {
            model = new Model { Name = lora.Name, Type = ModelType.LORA, Source = DataSource.Manual, IsUserEdited = true };
            context.Models.Add(model);
        }

        model.IsNsfw |= lora.IsNsfw;

        var version = new ModelVersion { Name = lora.VersionName, BaseModelRaw = string.IsNullOrWhiteSpace(lora.BaseModel) ? null : lora.BaseModel, IsUserEdited = true };
        foreach (var (word, order) in lora.TriggerWords.Where(w => !string.IsNullOrWhiteSpace(w)).Select((w, i) => (w, i)))
            version.TriggerWords.Add(new TriggerWord { Word = word, Order = order });

        // Without a rating of its own it is judged like any local preview: nobody has looked at it.
        if (lora.Picture is { } picture)
        {
            version.Images.Add(new ModelImage
            {
                Url = new Uri(picture.Path).AbsoluteUri,
                MediaType = "image",
                NsfwRating = lora.IsNsfw ? NsfwLevel.X : NsfwLevel.None,
                Width = picture.Width,
                Height = picture.Height
            });
        }

        foreach (var file in lora.Files)
        {
            var row = new ModelFile { LocalPath = file.Path, IsPrimary = version.Files.Count == 0 };
            Fill(row, file);
            version.Files.Add(row);
        }

        model.Versions.Add(version);
    }

    private static void Fill(ModelFile row, OwnLoraFile file)
    {
        row.FileName = Path.GetFileName(file.Path);
        row.FileSizeBytes = file.SizeBytes;
        row.Format = LoraLibraryWriter.FileFormatOf(file.Path);
        row.HashSHA256 = file.Sha256.Trim().ToLowerInvariant();
        row.IsLocalFileValid = true;
        row.LocalFileVerifiedAt = DateTimeOffset.UtcNow;
    }
}
