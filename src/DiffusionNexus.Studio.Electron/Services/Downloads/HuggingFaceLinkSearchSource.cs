using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Downloads.HuggingFace;

namespace DiffusionNexus.Studio.Electron.Services.Downloads;

/// <summary>
/// A Hugging Face link in the search box (#46), beside the Civitai link at the top of the list. A file link is one row,
/// "Download {file name} from Hugging Face", that opens the download dialog; a link that names no file is one line that
/// says to paste a file's link. It reads the text only: Hugging Face is asked when the dialog opens, never while typing.
/// </summary>
public sealed class HuggingFaceLinkSearchSource(IHuggingFaceOffers offers) : ISearchSource
{
    public SearchKind Kind => SearchKind.HuggingFaceLink;

    public string? HomeHref => null;

    public bool HasPictures => false;

    public SearchAnswer Find(string text, ContentMode mode)
    {
        if (!offers.IsLink(text))
            return new SearchAnswer([]);

        var link = text.Trim();
        return HuggingFaceLink.Parse(link) is { } file
            ? new SearchAnswer([new SearchEntry($"Download {file.FileName} from Hugging Face", "", ItemKey: link, Model: new CivitaiModelRef(link))])
            : new SearchAnswer([], HuggingFaceLink.KindOf(link) == HuggingFaceLinkKind.Other ? HuggingFaceLink.OtherText : HuggingFaceOffers.NotAFileText);
    }
}
