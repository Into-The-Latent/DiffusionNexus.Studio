using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Viewer;

namespace DiffusionNexus.Studio.Electron.Mockups;

/// <summary>MOCKUP (slice 2): the sample datasets in the search. A real dataset source replaces it.</summary>
public sealed class MockDatasetSearchSource(MockDatasetStore store) : ISearchSource
{
    public SearchKind Kind => SearchKind.Datasets;

    public string HomeHref => "datasets";

    public bool HasPictures => true;

    public SearchAnswer Find(string text, ContentMode mode) => new(
    [
        .. store.All
            .Where(d => d.Name.Contains(text, StringComparison.OrdinalIgnoreCase))
            .Select(d => new SearchEntry(d.Name, "datasets/" + d.Id, d.IsNsfw, Cover(d, mode))),
    ]);

    // The cover the Datasets page shows: the first image of the newest version the mode shows.
    private static ViewerPicture? Cover(MockDataset dataset, ContentMode mode) =>
        ContentRules.Filter(dataset.Versions, v => v.Nsfw, mode).Items.MaxBy(v => v.Number)?.Images.FirstOrDefault() is { } image
            ? new ViewerPicture(null, image.Hue)
            : null;
}
