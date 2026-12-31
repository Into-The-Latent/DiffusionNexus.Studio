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
        var paths = lora.Files.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);
        var ids = (await context.ModelFiles.Where(f => f.LocalPath != null).Select(f => new { f.Id, f.LocalPath }).ToListAsync(ct)).Where(f => paths.ContainsKey(f.LocalPath!)).Select(f => f.Id).ToList();
        var there = await context.ModelFiles.Where(f => ids.Contains(f.Id)).Include(f => f.ModelVersion!.Model).OrderBy(f => f.Id).ToListAsync(ct);

        var mine = there.Find(f => IsOwn(f.ModelVersion!.Model!) && IsNamed(f.ModelVersion.Model!.Name, lora.Name))?.ModelVersion;
        var same = there.Where(f => IsTheSame(f, paths[f.LocalPath!])).ToList();
        if (mine is null && paths.Keys.All(p => same.Exists(f => string.Equals(f.LocalPath, p, StringComparison.OrdinalIgnoreCase))))
        {
            // The library has it already, as another LoRA. That one stays as it is; only what is NSFW never stops being so.
            foreach (var row in same)
            {
                Fill(row, paths[row.LocalPath!]);
                row.ModelVersion!.Model!.IsNsfw |= lora.IsNsfw;
            }
        }
        else
        {
            // Whatever had this place before is not there any more: somebody's LoRA must not become this one, with a page on Civitai that knows nothing of it.
            foreach (var row in there.Where(f => f.ModelVersion != mine)) (row.LocalPath, row.IsLocalFileValid) = (null, false);

            if (mine is null) await AddVersionAsync(context, lora, ct);
            else await RenewAsync(context, mine, lora, ct);
        }

        await context.SaveChangesAsync(ct);
        await transaction.CommitAsync(CancellationToken.None);
    }

    private static bool IsOwn(Model model) => model is { Source: DataSource.Manual, CivitaiId: null, CivitaiModelPageId: null };

    private static bool IsNamed(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    // Without a hash and without a page the row says nothing but that there is a file here: that is this one only when it was there before.
    private static bool IsTheSame(ModelFile row, OwnLoraFile file) =>
        string.IsNullOrEmpty(row.HashSHA256)
            ? !file.IsNew && row.ModelVersion is { CivitaiId: null, Model: { CivitaiId: null, CivitaiModelPageId: null } }
            : IsNamed(row.HashSHA256, file.Sha256.Trim());

    private static async Task AddVersionAsync(StudioDbContext context, OwnLora lora, CancellationToken ct)
    {
        var mine = await context.Models.Where(m => m.Source == DataSource.Manual && m.CivitaiId == null && m.CivitaiModelPageId == null).OrderBy(m => m.Id).Select(m => new { m.Id, m.Name }).ToListAsync(ct);
        var model = mine.Find(m => IsNamed(m.Name, lora.Name)) is { } known ? await context.Models.SingleAsync(m => m.Id == known.Id, ct) : null;
        if (model is null)
        {
            model = new Model { Name = lora.Name, Type = ModelType.LORA, Source = DataSource.Manual, IsUserEdited = true };
            context.Models.Add(model);
        }

        var version = new ModelVersion { IsUserEdited = true };
        model.Versions.Add(version);
        Describe(model, version, lora);
        AddPicture(version, lora);
        AddFiles(version, lora);
    }

    // The same place and the same name: what the user says of it now is what counts.
    private static async Task RenewAsync(StudioDbContext context, ModelVersion version, OwnLora lora, CancellationToken ct)
    {
        await context.Entry(version).Collection(v => v.Files).LoadAsync(ct);
        await context.Entry(version).Collection(v => v.Images).LoadAsync(ct);
        await context.Entry(version).Collection(v => v.TriggerWords).LoadAsync(ct);

        // A picture of the old bytes shows another LoRA.
        var isOther = lora.Files.Any(f => !version.Files.Any(r => string.Equals(r.LocalPath, f.Path, StringComparison.OrdinalIgnoreCase) && IsNamed(r.HashSHA256 ?? "", f.Sha256.Trim())));
        if (lora.Picture is not null || isOther)
        {
            context.ModelImages.RemoveRange(version.Images);
            version.Images.Clear();
        }

        context.TriggerWords.RemoveRange(version.TriggerWords);
        version.TriggerWords.Clear();
        Describe(version.Model!, version, lora);
        AddPicture(version, lora);
        AddFiles(version, lora);
    }

    private static void Describe(Model model, ModelVersion version, OwnLora lora)
    {
        model.IsNsfw |= lora.IsNsfw;
        (version.Name, version.BaseModelRaw) = (lora.VersionName, string.IsNullOrWhiteSpace(lora.BaseModel) ? null : lora.BaseModel);
        foreach (var (word, order) in lora.TriggerWords.Where(w => !string.IsNullOrWhiteSpace(w)).Select((w, i) => (w, i)))
            version.TriggerWords.Add(new TriggerWord { Word = word, Order = order });
    }

    private static void AddPicture(ModelVersion version, OwnLora lora)
    {
        if (lora.Picture is not { } picture) return;

        // Without a rating of its own it is judged like any local preview: nobody has looked at it.
        version.Images.Add(new ModelImage
        {
            Url = new Uri(picture.Path).AbsoluteUri,
            MediaType = "image",
            NsfwRating = lora.IsNsfw ? NsfwLevel.X : NsfwLevel.None,
            Width = picture.Width,
            Height = picture.Height
        });
    }

    private static void AddFiles(ModelVersion version, OwnLora lora)
    {
        foreach (var file in lora.Files)
        {
            var row = version.Files.FirstOrDefault(f => string.Equals(f.LocalPath, file.Path, StringComparison.OrdinalIgnoreCase));
            if (row is null) version.Files.Add(row = new ModelFile { LocalPath = file.Path, IsPrimary = !version.Files.Any(f => f.IsPrimary) });
            Fill(row, file);
        }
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
