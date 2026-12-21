using System.Globalization;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Downloads.Civitai;

namespace DiffusionNexus.Studio.Downloads.Recipes;

/// <summary>
/// One card of the Recipes page (#49; the old app's <c>RecipeCardViewModel</c>, #667). A recipe folder that could not be read
/// is a card too: it is counted, selectable and deletable, but never Ready or Missing.
/// </summary>
/// <param name="IsBroken">The folder's recipe could not be read (also a newer version's file).</param>
/// <param name="IsNewerFormat">A newer Studio wrote it: listed and left alone, never kept, unkept or overwritten.</param>
/// <param name="IsNsfw">The picture is not PG / PG-13 (unrated counts as NSFW); an unreadable card is never NSFW, so it is always shown.</param>
/// <param name="SearchText">What the search looks through: prompt, creator, id, resource and LoRA names.</param>
/// <param name="Recipe">Null for a broken card.</param>
public sealed record RecipeCardInfo(
    long ImageId, bool IsKept, bool IsBroken, bool IsNewerFormat, bool IsNsfw,
    string Title, string Byline, string RatingBadge, string? BaseModel, DateTimeOffset PastedAt, long SizeBytes,
    string SearchText, bool HasPicture, CivitaiImageRecipe? Recipe);

/// <summary>
/// What a card says about the LoRAs it needs: <see cref="RecipeStatus"/> (the old app's), with the page's wording for Ready.
/// </summary>
/// <param name="Loras">LoRAs the recipe uses, listed or unlinked.</param>
/// <param name="Missing">Of those, the ones not in the library.</param>
/// <param name="NotOnCivitai">Of the missing, the ones Civitai has no page for (unlinked).</param>
/// <param name="Failed">Resources whose model could not be loaded, so their type is unknown.</param>
public sealed record RecipeNeeds(int Loras, int Missing, int NotOnCivitai, int Failed)
{
    public const string ReadyText = "Ready: all LoRAs are here";

    /// <summary>Every LoRA is installed and nothing is unchecked.</summary>
    public bool IsReady => Missing == 0 && Failed == 0 && Loras > 0;

    /// <summary>The card's status line.</summary>
    public string Text => IsReady ? ReadyText : new RecipeStatus(Loras, Missing, NotOnCivitai, Failed).Text;
}

/// <summary>
/// The LoRA versions a selection of recipes misses and can be asked for, each once, and what is left out.
/// </summary>
/// <param name="ToAsk">Each missing version once, with the model that lists it, in the order first met.</param>
/// <param name="NotOnCivitai">Unlinked LoRAs no installed file matches (each once).</param>
/// <param name="Failed">Resources that could not be loaded (each version once).</param>
/// <param name="EarlyAccessOrPaid">Missing versions in early access right now, or paid for good.</param>
public sealed record RecipeMissing(IReadOnlyList<(CivitaiModel Model, int VersionId)> ToAsk, int NotOnCivitai, int Failed, int EarlyAccessOrPaid);

/// <summary>
/// The Recipes page's cards as plain code (#49): a port of the logic of the old <c>RecipeCardViewModel</c> and
/// <c>RecipesTabViewModel</c>, without Avalonia. The page builds a card per stored recipe, judges it against what is
/// installed, filters it by the search and asks for what a selection misses.
/// </summary>
public static class RecipeList
{
    public const string BrokenTitle = "Recipe could not be read";

    /// <summary>The byline of a recipe a newer Studio saved.</summary>
    public const string NewerFormatText = "Made by a newer version of DiffusionNexus Studio";

    private const int TitleLength = 60;

    /// <summary>"1 recipe" / "3 recipes", the one wording every text of the page uses.</summary>
    public static string Count(int count) => count == 1 ? "1 recipe" : $"{count.ToString("N0", CultureInfo.InvariantCulture)} recipes";

    /// <summary>The card of a stored recipe, its time label as seen at <paramref name="now"/>.</summary>
    public static RecipeCardInfo Card(StoredRecipe stored, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(stored);
        var nowLocal = now.LocalDateTime;
        var id = stored.ImageId.ToString(CultureInfo.InvariantCulture);

        if (stored.Saved is not { } saved)
            return Broken(stored, stored.IsNewerFormat ? NewerFormatText : stored.ReadError ?? "", now);

        try
        {
            var recipe = saved.Recipe;
            return new RecipeCardInfo(
                stored.ImageId,
                saved.Kept,
                IsBroken: false,
                IsNewerFormat: false,
                IsNsfw: !recipe.IsSafe,
                TitleOf(recipe),
                $"{recipe.Image.Username ?? "unknown creator"} · {RecipeDateGrouper.TimeLabel(saved.PastedAt, nowLocal)}"
                    + (recipe.Data.Prompt is null ? " · no prompt" : ""),
                $"{(recipe.IsSafe ? "SFW" : "NSFW")} · {recipe.RatingLabel}",
                BaseModelOf(recipe),
                saved.PastedAt,
                stored.SizeBytes,
                string.Join('\n', new[] { recipe.Data.Prompt, recipe.Image.Username, id }
                    .Concat(recipe.Resources.Select(r => r.Model?.Name))
                    .Concat(recipe.Resources.Select(r => r.Use?.Name))
                    .Concat(recipe.Data.Loras.Select(l => l.Name))
                    .Concat(recipe.UnlinkedLoras.Select(u => u.Name))
                    .Where(s => !string.IsNullOrEmpty(s))),
                recipe.OriginalFilePath is not null,
                recipe);
        }
        catch (Exception ex) when (ex is NullReferenceException or ArgumentException or InvalidOperationException)
        {
            // A recipe the card cannot show (a member deeper than the store checks is null) is a broken card, not a page
            // that fails to build.
            return Broken(stored, "recipe.json holds no recipe.", now);
        }
    }

    private static RecipeCardInfo Broken(StoredRecipe stored, string byline, DateTimeOffset now) => new(
        stored.ImageId,
        IsKept: false,
        IsBroken: true,
        stored.IsNewerFormat,
        IsNsfw: false,
        BrokenTitle,
        byline,
        RatingBadge: "",
        BaseModel: null,
        BrokenPastedAt(stored.Folder, now),
        stored.SizeBytes,
        stored.ImageId.ToString(CultureInfo.InvariantCulture),
        HasPicture: false,
        Recipe: null);

    /// <summary>Judges a card's recipe against what the library holds; a broken card needs nothing.</summary>
    public static RecipeNeeds Needs(RecipeCardInfo card, InstalledLoras installed)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (card.Recipe is not { } recipe) return new RecipeNeeds(0, 0, 0, 0);
        var status = RecipeStatus.Compute(recipe, installed);
        return new RecipeNeeds(status.Loras, status.Missing, status.MissingNotOnCivitai, status.FailedToLoad);
    }

    /// <summary>
    /// The LoRA versions the given recipes miss and can be asked for, each once: (model, version id). Left out, and counted:
    /// not on Civitai, failed to load, early access, paid. Left out and not counted: a version its model does not list (the
    /// queue could not ask for it), a model that is not a LoRA.
    /// </summary>
    /// <param name="now">Early access is judged at this time.</param>
    public static RecipeMissing Missing(IReadOnlyList<RecipeCardInfo> cards, InstalledLoras installed, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(cards);
        var toAsk = new List<(CivitaiModel Model, int VersionId)>();
        var asked = new HashSet<int>();
        var gated = new HashSet<int>();
        var failed = new HashSet<int>();
        var notOnCivitai = new HashSet<string>(StringComparer.Ordinal);

        foreach (var recipe in cards.Select(c => c.Recipe).OfType<CivitaiImageRecipe>())
        {
            foreach (var resource in recipe.Resources)
            {
                if (resource.LoadError is not null)
                {
                    failed.Add(resource.VersionId);
                    continue;
                }
                if (resource.Model is null || !RecipeStatus.LoraTypes.Contains(resource.Model.Type)) continue;
                if (resource.Version is not null && CivitaiOffers.IsInstalled(resource.Version, installed)) continue;
                var versionId = resource.Version?.Id ?? resource.VersionId;
                if (resource.Model.ModelVersions.FirstOrDefault(v => v?.Id == versionId) is not { } listed) continue;
                if (listed.IsPermanentlyPaid() || listed.IsEarlyAccessActive(now))
                {
                    gated.Add(versionId);
                    continue;
                }
                if (asked.Add(versionId)) toAsk.Add((resource.Model, versionId));
            }

            // As on the card: while a recipe has a resource that failed to load, its unlinked entries may be that LoRA.
            if (recipe.Resources.Any(r => r.LoadError is not null)) continue;
            foreach (var use in recipe.UnlinkedLoras)
            {
                if (RecipeStatus.HasFileHashPrefix(installed, use.Hash)) continue;
                notOnCivitai.Add((use.Hash ?? use.Name).ToLowerInvariant());
            }
        }

        // A version asked for in one recipe is never also "early access" from another's stale copy.
        gated.ExceptWith(asked);
        return new RecipeMissing(toAsk, notOnCivitai.Count, failed.Count, gated.Count);
    }

    /// <summary>
    /// What <see cref="Missing"/> asks for, one pick per model (review round 1 of #49): the versions asked of it, in the order
    /// first met, and one model that lists every one of them. Two recipes can hold different snapshots of one model, and an
    /// older one does not list a newer version, so the snapshot with the most versions is the base (the first of them on a
    /// tie), and the versions the others list that it lacks are added after its own. The picks ask exactly
    /// <c>ToAsk.Count</c> versions: the number on the button.
    /// </summary>
    public static IReadOnlyList<(CivitaiModel Model, IReadOnlyList<int> VersionIds)> Picks(RecipeMissing missing)
    {
        ArgumentNullException.ThrowIfNull(missing);
        var picks = new List<(CivitaiModel Model, IReadOnlyList<int> VersionIds)>();
        foreach (var group in missing.ToAsk.GroupBy(a => a.Model.Id))
        {
            var snapshots = group.Select(a => a.Model).Distinct().ToList();
            var model = snapshots.MaxBy(m => m.ModelVersions.Count)!;
            var listed = model.ModelVersions.Where(v => v is not null).Select(v => v.Id).ToHashSet();
            var added = snapshots
                .SelectMany(m => m.ModelVersions)
                .Where(v => v is not null && listed.Add(v.Id))
                .ToList();
            if (added.Count > 0)
                model = model with { ModelVersions = [.. model.ModelVersions, .. added] };

            picks.Add((model, [.. group.Select(a => a.VersionId).Distinct()]));
        }

        return picks;
    }

    /// <summary>Whether the card matches the search: case ignored, anywhere in <see cref="RecipeCardInfo.SearchText"/>; a blank search matches all.</summary>
    public static bool Matches(RecipeCardInfo card, string? search)
    {
        ArgumentNullException.ThrowIfNull(card);
        return string.IsNullOrWhiteSpace(search) || card.SearchText.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static string TitleOf(CivitaiImageRecipe recipe)
    {
        var line = recipe.Data.Prompt?
            .Split('\n', StringSplitOptions.TrimEntries)
            .FirstOrDefault(l => l.Length > 0);
        if (line is null) return $"Image {recipe.ImageId.ToString(CultureInfo.InvariantCulture)}";
        return line.Length > TitleLength ? line[..TitleLength].TrimEnd() : line;
    }

    private static string? BaseModelOf(CivitaiImageRecipe recipe)
    {
        if (!string.IsNullOrWhiteSpace(recipe.Image.BaseModel)) return recipe.Image.BaseModel;
        var checkpoint = recipe.Resources.FirstOrDefault(r => r.Model?.Type == CivitaiModelType.Checkpoint && r.Version?.BaseModel is { Length: > 0 });
        var any = checkpoint ?? recipe.Resources.FirstOrDefault(r => r.Version?.BaseModel is { Length: > 0 });
        return any?.Version?.BaseModel;
    }

    /// <summary>A broken recipe has no paste date: its folder's write time stands in, else now.</summary>
    private static DateTimeOffset BrokenPastedAt(string folder, DateTimeOffset now)
    {
        try
        {
            return Directory.Exists(folder) ? new DateTimeOffset(Directory.GetLastWriteTimeUtc(folder), TimeSpan.Zero) : now;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return now;
        }
    }
}
