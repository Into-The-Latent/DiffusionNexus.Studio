using DiffusionNexus.Studio.Electron.Services;

namespace DiffusionNexus.Studio.Electron.Mockups;

/// <summary>MOCKUP (slice 2): the sample datasets in the Ctrl K search. A real dataset source replaces it.</summary>
public sealed class MockDatasetSearchSource(MockDatasetStore store) : ISearchSource
{
    public IEnumerable<SearchEntry> Entries => store.All.Select(d => new SearchEntry(d.Name, "datasets/" + d.Id, "Dataset",
        // A dataset is NSFW when none of its versions is safe: SFW mode then hides it entirely.
        IsNsfw: d.Versions.All(v => v.Nsfw)));
}
