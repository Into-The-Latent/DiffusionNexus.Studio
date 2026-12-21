using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Downloads.Civitai;
using DiffusionNexus.Studio.Downloads.HuggingFace;

namespace DiffusionNexus.Studio.Electron.Services.Downloads;

/// <summary>
/// Civitai in the search box (#44), the last group on every page: "Search Civitai for …" opens Browse Civitai with the
/// text, and for a model link "Show it in Browse Civitai" stands under the link's own row (the dialog, #43). Nothing is
/// asked here: Browse asks once it opens. On Browse itself the row is left out (<see cref="SearchIndex.Find"/>), because
/// that page already searches the text. A Hugging Face link (#46) gets no row: it is a download, not a Civitai search; nor
/// does a Civitai picture link (#48): it opens its recipe.
/// </summary>
public sealed class CivitaiSearchSource : ISearchSource
{
    public const string BrowseHref = "browse-civitai";

    public SearchKind Kind => SearchKind.Civitai;

    // Not a list of matches: one row that opens the page, so no "Show all".
    public string? HomeHref => null;

    public bool HasPictures => false;

    public SearchAnswer Find(string text, ContentMode mode)
    {
        ArgumentNullException.ThrowIfNull(text);
        // A picture link (#48) opens its recipe from the link's own row; it is no search of Civitai either.
        if (HuggingFaceLink.KindOf(text) != HuggingFaceLinkKind.None || CivitaiLinkSearchSource.PictureIdOf(text) is not null)
            return new SearchAnswer([]);

        var row = CivitaiOffers.IsModelLinkText(text)
            ? new SearchEntry("Show it in Browse Civitai", BrowseHref, HandOver: text)
            : new SearchEntry($"Search Civitai for \"{text}\"", BrowseHref, HandOver: text);
        return new SearchAnswer([row]);
    }
}
