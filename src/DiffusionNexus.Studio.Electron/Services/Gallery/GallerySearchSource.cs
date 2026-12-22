using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Downloads.Civitai;
using DiffusionNexus.Studio.Downloads.HuggingFace;
using DiffusionNexus.Studio.Electron.Services.Downloads;

namespace DiffusionNexus.Studio.Electron.Services.Gallery;

/// <summary>
/// The Gallery in the search box (#76): one row, "Search your gallery for …", that opens the Gallery narrowed to the text. Never a
/// row per file: their names are machine-made, there are tens of thousands, and whether one is NSFW is known in the window's
/// session, not here. On the Gallery itself the row is left out (<see cref="SearchIndex.Find"/>), because that page already
/// narrows by the text. A link gets no row: no file is called one.
/// </summary>
public sealed class GallerySearchSource : ISearchSource
{
    public const string GalleryHref = "gallery";

    public SearchKind Kind => SearchKind.Gallery;

    // Not a list of matches: one row that opens the page, so no "Show all".
    public string? HomeHref => null;

    public bool HasPictures => false;

    public SearchAnswer Find(string text, ContentMode mode)
    {
        ArgumentNullException.ThrowIfNull(text);
        return IsLink(text) ? new SearchAnswer([]) : new SearchAnswer([new SearchEntry($"Search your gallery for \"{text}\"", GalleryHref, HandOver: text)]);
    }

    // The links the box knows are often pasted without their "https://".
    private static bool IsLink(string text) =>
        text.Contains("://", StringComparison.Ordinal)
        || CivitaiOffers.IsModelLinkText(text)
        || HuggingFaceLink.KindOf(text) != HuggingFaceLinkKind.None
        || CivitaiLinkSearchSource.PictureIdOf(text) is not null;
}
