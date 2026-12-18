using DiffusionNexus.Studio.Civitai.Models;

namespace DiffusionNexus.Studio.Civitai;

/// <summary>
/// What the client makes of an answer before it hands it out (Studio #44, review round 1): no model, version or page with a
/// null list, and no null entry in one. JSON's <c>null</c> where a list belongs reads without an error, and every caller
/// trusts the declared <c>[]</c>: one <c>"images": null</c> stopped a whole search and, once a page held it, every render
/// of Browse Civitai. Done here, in the one door, so the model classes stay as they were ported.
/// </summary>
internal static class CivitaiWholeAnswers
{
    /// <summary>
    /// The page with whole models. <c>"items": null</c> is an empty page; a <c>null</c> entry is left out and counted as
    /// unreadable (it has no id).
    /// </summary>
    public static CivitaiPagedResponse<CivitaiModel> Page(CivitaiPagedResponse<CivitaiModel>? page)
    {
        if (page is null)
            return new CivitaiPagedResponse<CivitaiModel>();

        var items = page.Items ?? [];
        var whole = new List<CivitaiModel>(items.Count);
        foreach (var item in items)
        {
            if (Model(item) is { } model)
                whole.Add(model);
        }

        return page with
        {
            Items = whole,
            Unreadable = page.Unreadable + (items.Count - whole.Count),
            UnreadableIds = page.UnreadableIds ?? [],
        };
    }

    public static CivitaiModel? Model(CivitaiModel? model) =>
        model is null
            ? null
            : model with
            {
                Tags = Texts(model.Tags),
                ModelVersions = [.. (model.ModelVersions ?? []).Select(Version).OfType<CivitaiModelVersion>()],
            };

    public static CivitaiModelVersion? Version(CivitaiModelVersion? version) =>
        version is null
            ? null
            : version with
            {
                TrainedWords = Texts(version.TrainedWords),
                Files = [.. (version.Files ?? []).OfType<CivitaiModelFile>()],
                Images = [.. (version.Images ?? []).OfType<CivitaiModelImage>()],
            };

    private static IReadOnlyList<string> Texts(IReadOnlyList<string>? texts) => [.. (texts ?? []).OfType<string>()];
}
