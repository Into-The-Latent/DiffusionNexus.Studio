using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Electron.Services.Viewer;

namespace DiffusionNexus.Studio.Electron.Services.Datasets;

/// <summary>The datasets in the header's search, by the Datasets page's own rule.</summary>
public sealed class DatasetSearchSource : ISearchSource
{
    private readonly IDatasetList _list;
    private readonly DatasetMediaKeys _keys;

    public DatasetSearchSource(IDatasetList list, DatasetMediaKeys keys)
    {
        _list = list;
        _keys = keys;

        // Both singletons: never unsubscribed.
        list.Changed += () => Changed?.Invoke();
    }

    public SearchKind Kind => SearchKind.Datasets;

    public string HomeHref => "datasets";

    public bool HasPictures => true;

    public event Action? Changed;

    // Never throws: the list reports a folder it cannot read in its state.
    public void Prepare() => _ = _list.RefreshAsync();

    public SearchAnswer Find(string text, ContentMode mode)
    {
        var state = _list.Current;
        if (state.Error is { } error) return new SearchAnswer([], $"Datasets cannot be searched: {error}");
        if (state is { Root: not null, RootFound: false }) return new SearchAnswer([], "The dataset folder cannot be found.");
        if (state.Datasets is not { } datasets) return new SearchAnswer([], state.IsKnown ? null : "Loading datasets…");

        return new SearchAnswer(
        [
            .. datasets.Select(d => (Dataset: d, Visible: ContentRules.Filter(d.Versions, v => v.IsNsfw, mode).Items))
                .Where(d => DatasetSearch.Matches(d.Dataset, d.Visible, text))
                .OrderByDescending(d => DatasetSearch.MatchesName(d.Dataset, text))
                .Select(d => new SearchEntry(
                    d.Dataset.Name, DatasetLinks.Page(d.Dataset.Name), d.Dataset.IsNsfw, Cover(d.Visible))),
        ]);
    }

    // The picture the dataset's card shows in the mode.
    private ViewerPicture? Cover(IReadOnlyList<DatasetVersion> visible) =>
        visible.MaxBy(v => v.Number)?.Cover is { } cover && (!cover.IsVideo || cover.VideoPreviewPath is not null)
            ? new ViewerPicture(_keys.Url(cover, MediaSize.Thumb), null)
            : null;
}
