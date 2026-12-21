using DiffusionNexus.Studio.Civitai.Models;

namespace DiffusionNexus.Studio.Downloads.Civitai.Browse;

/// <summary>The order Browse Civitai asks for. Civitai applies it only without a search text; with one it is applied here.</summary>
public enum BrowseSort
{
    Newest,
    MostDownloaded,
    HighestRated,
}

/// <summary>
/// Which types are asked for: the LoRA side's, then the Models side's (#46: checkpoints and VAEs). The saved filter stores
/// the names, so new ones are appended and none is renamed.
/// </summary>
public enum BrowseTypes
{
    AllLoras,
    Lora,
    LoCon,
    DoRA,
    AllModels,
    Checkpoint,
    Vae,
}

/// <summary>
/// The Browse Civitai filter. Types, base models, sort and period go to Civitai (a change is a new search); the three
/// "Show" ticks only hide what was loaded, so changing them asks Civitai nothing. NSFW is not part of it: the app's one
/// content mode hides that.
/// </summary>
/// <param name="BaseModels">Civitai's names. Empty means every base model, and so does a list that names every known one.</param>
public sealed record BrowseFilter(
    BrowseTypes Types,
    IReadOnlyList<string> BaseModels,
    BrowseSort Sort,
    CivitaiPeriod Period,
    bool ShowInstalled,
    bool ShowEarlyAccess,
    bool ShowPaid)
{
    /// <summary>The old app's defaults: every LoRA type, every base model, newest first, all time, nothing hidden.</summary>
    public static BrowseFilter Default { get; } = new(BrowseTypes.AllLoras, [], BrowseSort.Newest, CivitaiPeriod.AllTime, true, true, true);

    /// <summary>The same filter with all three ticks on: "Show them".</summary>
    public BrowseFilter ShowingAll => this with { ShowInstalled = true, ShowEarlyAccess = true, ShowPaid = true };

    /// <summary>Whether the two ask Civitai for the same models: everything but the ticks.</summary>
    public bool AsksTheSame(BrowseFilter other) =>
        Types == other.Types && Sort == other.Sort && Period == other.Period && SameBaseModels(BaseModels, other.BaseModels);

    /// <summary>The types as Civitai's query sends them: repeated parameters, never a comma list.</summary>
    public IReadOnlyList<CivitaiModelType> CivitaiTypes => Types switch
    {
        BrowseTypes.Lora => [CivitaiModelType.LORA],
        BrowseTypes.LoCon => [CivitaiModelType.LoCon],
        BrowseTypes.DoRA => [CivitaiModelType.DoRA],
        BrowseTypes.AllModels => [CivitaiModelType.Checkpoint, CivitaiModelType.VAE],
        BrowseTypes.Checkpoint => [CivitaiModelType.Checkpoint],
        BrowseTypes.Vae => [CivitaiModelType.VAE],
        _ => [CivitaiModelType.LORA, CivitaiModelType.LoCon, CivitaiModelType.DoRA],
    };

    /// <summary>The filter is on the Models side ("LoRAs | Models", #46): its types are model types.</summary>
    public bool IsModels => IsModelTypes(Types);

    /// <summary>Whether the types belong to the Models side.</summary>
    public static bool IsModelTypes(BrowseTypes types) => types is BrowseTypes.AllModels or BrowseTypes.Checkpoint or BrowseTypes.Vae;

    /// <summary>A side's "all" entry: what switching to it sets.</summary>
    public static BrowseTypes AllOf(bool models) => models ? BrowseTypes.AllModels : BrowseTypes.AllLoras;

    /// <summary>Civitai's word for the sort.</summary>
    public string CivitaiSort => Sort switch
    {
        BrowseSort.MostDownloaded => CivitaiModelSort.MostDownloaded,
        BrowseSort.HighestRated => CivitaiModelSort.HighestRated,
        _ => CivitaiModelSort.Newest,
    };

    /// <summary>
    /// The base models to send, or null for no filter: none chosen, or every base model Civitai is known to have (the old
    /// app's rule). A chosen name Civitai no longer lists is still sent, never dropped.
    /// </summary>
    public IReadOnlyList<string>? CivitaiBaseModels(IReadOnlyCollection<string>? known)
    {
        if (BaseModels.Count == 0) return null;
        if (known is { Count: > 0 } && known.All(k => BaseModels.Contains(k, StringComparer.OrdinalIgnoreCase))) return null;
        return BaseModels;
    }

    // The base models are a set: the same names in another order or case are the same filter, so "Save filter" is off
    // after the panel ticked them in another order.
    public bool Equals(BrowseFilter? other) =>
        other is not null
        && AsksTheSame(other)
        && ShowInstalled == other.ShowInstalled && ShowEarlyAccess == other.ShowEarlyAccess && ShowPaid == other.ShowPaid;

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Types);
        hash.Add(Sort);
        hash.Add(Period);
        hash.Add(ShowInstalled);
        hash.Add(ShowEarlyAccess);
        hash.Add(ShowPaid);
        foreach (var name in BaseModels.Select(b => b.ToUpperInvariant()).Distinct().Order(StringComparer.Ordinal))
            hash.Add(name);
        return hash.ToHashCode();
    }

    private static bool SameBaseModels(IReadOnlyList<string> a, IReadOnlyList<string> b) =>
        a.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(b);
}
