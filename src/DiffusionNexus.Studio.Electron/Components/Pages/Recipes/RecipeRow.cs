using System.Globalization;
using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Downloads.Civitai;
using DiffusionNexus.Studio.Downloads.Recipes;
using DiffusionNexus.Studio.Electron.Services.Downloads;

namespace DiffusionNexus.Studio.Electron.Components.Pages.Recipes;

/// <summary>
/// One row of a recipe's "LoRAs and models used" (#48): a resource Civitai lists for the picture, or a LoRA the file names
/// that Civitai does not link. Its state is the offers' (<see cref="ICivitaiOffers.OfferFor"/>), judged with the library the
/// page read; the texts are the old recipe row's (<c>CivitaiRecipeResourceRowViewModel</c>).
/// </summary>
public sealed record RecipeRow
{
    /// <summary>What the page keeps a user's tick by: the version, or the unlinked LoRA's place and name.</summary>
    public required string Key { get; init; }

    public required string Name { get; init; }

    /// <summary>"{version} · {base model} · {size}", each part left out when unknown.</summary>
    public required string Meta { get; init; }

    /// <summary>The type of a resource that is not a LoRA ("Checkpoint"); null for a LoRA or when it is unknown.</summary>
    public string? TypeChip { get; init; }

    /// <summary>"weight 0.65", "weight 1 / 0.8", "weight unknown"; null for a resource that is not a LoRA.</summary>
    public string? Weight { get; init; }

    public bool IsLora { get; init; }

    /// <summary>
    /// The model is NSFW (<see cref="CivitaiNsfw.IsCardNsfw"/>, as Browse judges a card): SFW mode lists the row all the same,
    /// with an "NSFW" badge and its safe picture or none (#66; it replaced review round 1 of #48, which left it out). A failed
    /// resource and an unlinked LoRA have no rating.
    /// </summary>
    public bool IsNsfw { get; init; }

    /// <summary>A LoRA the file names that Civitai does not list.</summary>
    public bool IsUnlinked { get; init; }

    /// <summary>The library is not known yet: the row says "Checking your library" in place of its state.</summary>
    public bool Checking { get; init; }

    /// <summary>The version's state; null when it could not be judged (a failure, a version the page does not list, unlinked).</summary>
    public OfferState? State { get; init; }

    public ModelOffer? Offer { get; init; }

    public VersionOffer? Version { get; init; }

    /// <summary>Said in place of the state: why it could not be loaded, or why it is not offered.</summary>
    public string? Note { get; init; }

    /// <summary>It failed for a reason that may pass: "Try again" asks once more.</summary>
    public bool CanRetry { get; init; }

    /// <summary>An unlinked LoRA the library has a file of (its SHA-256 begins with the file's hash).</summary>
    public bool InstalledByHash { get; init; }

    /// <summary>The model's small picture in the mode the page is in; null for none.</summary>
    public string? PictureUrl { get; init; }

    /// <summary>The version's page on Civitai; null when there is no model to name.</summary>
    public string? PageUrl { get; init; }

    /// <summary>A free LoRA: the only row that can be ticked and downloaded with "Download the missing".</summary>
    public bool CanTick => IsLora && !Checking && State == OfferState.Free && Offer is not null && Version is not null;

    /// <summary>A model Studio downloads (#46) whose file is free: its own "Download…" opens the dialog.</summary>
    public bool CanDownloadModel => !IsLora && !Checking && Offer is { IsModel: true } && State == OfferState.Free;

    public long? SizeBytes => Version?.SizeBytes;
}

/// <summary>The rows of a recipe, and the texts they share.</summary>
public static class RecipeRows
{
    internal const string UnlinkedNote = "not linked on Civitai";
    internal const string NotListedNote = "version not listed on the model page";
    public const string CheckingText = "Checking your library";

    /// <summary>
    /// The rows in the recipe's order: the resources Civitai lists, then the LoRAs it does not. <paramref name="installed"/> is
    /// what the page read of the library: while it opens a LoRA's row says "Checking your library"; when it cannot be read, a
    /// LoRA's row has no state (the foot says why). Never a made-up "nothing installed". A model Studio downloads never waits
    /// for the library (review round 1): it is judged at once with what is known, the queue's finished downloads included.
    /// Every row is made, NSFW ones too, and the page shows them all in every mode (#66); the mode only picks a row's picture:
    /// in SFW mode the safe one or none.
    /// </summary>
    public static IReadOnlyList<RecipeRow> Of(CivitaiImageRecipe recipe, InstalledAnswer installed, ICivitaiOffers offers, ContentMode mode)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        ArgumentNullException.ThrowIfNull(installed);
        ArgumentNullException.ThrowIfNull(offers);

        var known = installed.Is == InstalledKnowledge.Known;
        var checking = installed.Is == InstalledKnowledge.NotYet;
        var rows = new List<RecipeRow>(recipe.Resources.Count + recipe.UnlinkedLoras.Count);
        foreach (var resource in recipe.Resources)
            rows.Add(Resource(resource, known, checking, installed.Loras, offers, mode));

        var place = 0;
        foreach (var use in recipe.UnlinkedLoras)
        {
            rows.Add(new RecipeRow
            {
                Key = $"unlinked:{place++}:{use.Name}",
                Name = use.Name,
                Meta = use.FileName ?? "",
                Weight = WeightText(use, isLora: true),
                IsLora = true,
                IsUnlinked = true,
                Note = UnlinkedNote,
                InstalledByHash = known && RecipeStatus.HasFileHashPrefix(installed.Loras, use.Hash),
            });
        }

        return rows;
    }

    private static RecipeRow Resource(CivitaiRecipeResource resource, bool known, bool checking, InstalledLoras installed, ICivitaiOffers offers, ContentMode mode)
    {
        var model = resource.Model;
        var version = resource.Version;
        var isLora = model is not null && RecipeStatus.LoraTypes.Contains(model.Type);
        var row = new RecipeRow
        {
            Key = $"version:{resource.VersionId.ToString(CultureInfo.InvariantCulture)}",
            Name = model?.Name ?? version?.Model?.Name ?? $"Version {resource.VersionId.ToString(CultureInfo.InvariantCulture)}",
            Meta = Join(version?.Name, BaseModelOf(version)),
            TypeChip = model is null || isLora ? null : TypeLabel(model.Type),
            Weight = WeightText(resource.Use, isLora),
            IsLora = isLora,
            IsNsfw = model is not null && CivitaiNsfw.IsCardNsfw(model),
            Checking = checking && isLora,
            PageUrl = (model?.Id ?? version?.ModelId) is > 0 and var modelId
                ? $"https://{(model is not null && CivitaiNsfw.IsCardNsfw(model) ? "civitai.red" : "civitai.com")}/models/{modelId}?modelVersionId={resource.VersionId}"
                : null,
        };

        // Civitai's answer for it: gone for good, or a failure that may pass.
        if (resource.LoadError is { } error)
            return row with { Checking = false, Note = error, CanRetry = !resource.IsDefiniteFailure };

        // Never without a load error (the service sets one); nothing to judge all the same.
        if (model is null)
            return row with { Checking = false };

        // Pictures and sizes need no library: while it is not known the offer is made with nothing installed and its states
        // are not shown.
        var offer = offers.OfferFor(model, known ? installed : InstalledLoras.None, resource.VersionId);
        var picture = mode == ContentMode.Sfw ? offer.SafePictureUrl : offer.PictureUrl ?? offer.SafePictureUrl;
        var listed = offer.Versions.FirstOrDefault(v => v.VersionId == resource.VersionId);
        row = row with
        {
            Offer = offer,
            Version = listed,
            PictureUrl = picture,
            Meta = Join(listed?.Name ?? version?.Name, listed?.BaseModel ?? BaseModelOf(version), listed?.SizeBytes is { } size ? SizeText.Of(size) : null),
        };

        if (listed is null)
            return row with { Checking = false, Note = NotListedNote };

        // Only a LoRA waits for the library; a model is judged with what is known (nothing of the library yet).
        if (!known && isLora)
            return row;

        // A page that is neither a LoRA nor a model Studio downloads is listed, never offered (unless the library has it).
        if (!offer.IsLora && !offer.IsModel && listed.State != OfferState.Installed)
            return row with { Note = CivitaiOffers.NotDownloadedYetText(offer.Type) };

        return row with { State = listed.State };
    }

    /// <summary>"Checkpoint", "VAE", "Embedding" (the old row's names).</summary>
    private static string TypeLabel(CivitaiModelType type) => type switch
    {
        CivitaiModelType.LORA => "LoRA",
        CivitaiModelType.TextualInversion => "Embedding",
        _ => type.ToString(),
    };

    /// <summary>A LoRA the graph loads twice with different weights shows both ("weight 1 / 0.8"); never a weight that was not read.</summary>
    internal static string? WeightText(RecipeLoraUse? use, bool isLora)
    {
        if (use?.AllWeights is { Count: > 1 } all)
            return "weight " + string.Join(" / ", all.Select(w => Number(w) ?? "unknown"));

        return Number(use?.Weight) is { } weight ? $"weight {weight}" : isLora ? "weight unknown" : null;

        static string? Number(double? weight) => weight?.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private static string? BaseModelOf(CivitaiModelVersion? version) =>
        string.IsNullOrWhiteSpace(version?.BaseModel) ? null : version.BaseModel;

    private static string Join(params string?[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
}
