using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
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

    /// <summary>
    /// The meta line of a masked row (#69): "{base model} · {size}", each part left out when unknown; empty for an unlinked
    /// row (its meta line is its file name). Made with <see cref="Meta"/>, never parsed from it: the version's name is not in it.
    /// </summary>
    public string MaskedMeta { get; init; } = "";

    /// <summary>
    /// <see cref="Note"/> is one of Studio's fixed sentences (not linked, not listed, a type Studio does not download), never a
    /// load error's text from Civitai's answer or the client (#69): a masked row shows a fixed note, never free text.
    /// </summary>
    public bool HasFixedNote { get; init; }

    /// <summary>
    /// The model was loaded, so the row has a rating of its own (<see cref="IsNsfw"/>) (#69). Without one (an unlinked LoRA, a
    /// resource that failed to load) the row of a guarded recipe is masked in SFW mode: its name comes from the NSFW picture's
    /// own data, and nobody rated it.
    /// </summary>
    public bool HasOwnRating { get; init; }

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

    /// <summary>A masked row's note in place of a load error's text (#69): that text is free, it may name the model.</summary>
    internal const string CouldNotBeLoaded = "Could not be loaded";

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
                MaskedMeta = "",
                Weight = WeightText(use, isLora: true),
                IsLora = true,
                IsUnlinked = true,
                Note = UnlinkedNote,
                HasFixedNote = true,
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
            MaskedMeta = Join(BaseModelOf(version)),
            TypeChip = model is null || isLora ? null : TypeLabel(model.Type),
            Weight = WeightText(resource.Use, isLora),
            IsLora = isLora,
            IsNsfw = model is not null && CivitaiNsfw.IsCardNsfw(model),
            HasOwnRating = model is not null,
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
        var baseModel = listed?.BaseModel ?? BaseModelOf(version);
        var sizeText = listed?.SizeBytes is { } size ? SizeText.Of(size) : null;
        row = row with
        {
            Offer = offer,
            Version = listed,
            PictureUrl = picture,
            Meta = Join(listed?.Name ?? version?.Name, baseModel, sizeText),
            MaskedMeta = Join(baseModel, sizeText),
        };

        if (listed is null)
            return row with { Checking = false, Note = NotListedNote, HasFixedNote = true };

        // Only a LoRA waits for the library; a model is judged with what is known (nothing of the library yet).
        if (!known && isLora)
            return row;

        // A page that is neither a LoRA nor a model Studio downloads is listed, never offered (unless the library has it).
        if (!offer.IsLora && !offer.IsModel && listed.State != OfferState.Installed)
            return row with { Note = CivitaiOffers.NotDownloadedYetText(offer.Type), HasFixedNote = true };

        return row with { State = listed.State };
    }

    // <lora:name>, <lora:name:0.8>, <lyco:…>, <hypernet:…>: a name and a rest that never cross another bracket, so an
    // unclosed tag stays as it is and never takes a later one with it.
    private static readonly Regex LoraTag = new(
        @"<(lora|lyco|hypernet):[^:<>]*(:[^<>]*)?>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));

    /// <summary>
    /// A prompt as it is shown while a row is masked (#69, D11): every LoRA, LyCORIS or hypernetwork tag loses its name
    /// (<c>&lt;lora:mihaila:0.8&gt;</c> → <c>&lt;lora:…:0.8&gt;</c>), by the tag's syntax alone, never by comparing with a
    /// row's name; nothing else in the text is touched. A text without such a tag is returned as it is. Should the pattern
    /// time out, every <c>&lt;…&gt;</c> run is hidden (<see cref="WithoutAnyTag"/>). "Copy" copies the real text.
    /// </summary>
    public static string WithoutTagNames(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        try
        {
            return LoraTag.Replace(text, m => $"<{m.Groups[1].Value}:…{m.Groups[2].Value}>");
        }
        catch (RegexMatchTimeoutException)
        {
            return WithoutAnyTag(text);
        }
    }

    /// <summary>The fallback of <see cref="WithoutTagNames"/>: every run from a "&lt;" to the next "&gt;" is "&lt;…&gt;"; an unclosed "&lt;" stays.</summary>
    internal static string WithoutAnyTag(string text)
    {
        var shown = new StringBuilder(text.Length);
        var at = 0;
        while (at < text.Length)
        {
            var open = text.IndexOf('<', at);
            var close = open < 0 ? -1 : text.IndexOf('>', open + 1);
            if (close < 0)
            {
                shown.Append(text, at, text.Length - at);
                break;
            }

            shown.Append(text, at, open - at).Append("<…>");
            at = close + 1;
        }

        return shown.ToString();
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
